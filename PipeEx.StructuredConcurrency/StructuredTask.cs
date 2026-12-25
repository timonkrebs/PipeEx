using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PipeEx.StructuredConcurrency;

/// <summary>What all pipes have in common, whatever the type of their result: how they are cancelled.</summary>
public abstract class StructuredTask
{
    // Read when the pipe is created, because CancellationTokenSource is public: once somebody has disposed it, it does not
    // hand out its token. Such a pipe goes on, but it cannot be cancelled any more.
    private protected readonly CancellationToken token;

    // The token that the pipe was created with. It is only linked to the pipe while something in it is running. So a pipe
    // that has ended leaves nothing behind at the source of that token, and nobody has to dispose it.
    private protected readonly CancellationToken outsideToken;

    // The values that Let has started. A stage that does not take them does not wait for them, but the end of the pipe
    // does, see StructuredTask<T>.Completion.
    private protected Task[] deferredTasks = [];

    /// <summary>
    /// Cancels the stages of the pipe, the values that <c>Let</c> has added, and the pipes that their functions have returned. A
    /// stage that is already running is only interrupted if its function takes the token of the pipe. Otherwise the pipe waits for
    /// it, and then ends as cancelled.
    /// </summary>
    public CancellationTokenSource CancellationTokenSource { get; }

    /// <summary>For a class that derives from this one. <paramref name="mustHandleDisposing"/> has no effect.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public StructuredTask(CancellationTokenSource cancellationTokenSource, bool mustHandleDisposing = true)
    {
        CancellationTokenSource = cancellationTokenSource;
        token = cancellationTokenSource.Token;
    }

    private protected StructuredTask(CancellationToken outsideToken) : this(new CancellationTokenSource()) => this.outsideToken = outsideToken;

    // Continues previousTask. Several pipes can continue the same one.
    private protected StructuredTask(StructuredTask previousTask)
    {
        CancellationTokenSource = previousTask.CancellationTokenSource;
        token = previousTask.token;
        outsideToken = previousTask.outsideToken;
        deferredTasks = previousTask.deferredTasks;
    }

    /// <summary>Does nothing: a pipe does not hold anything that has to be released.</summary>
    public void Dispose() { }

    // Every function of a pipe runs in here, with the result of the stage before it. Nothing that happens surfaces at the
    // call of I or Let: a cancelled pipe does not run the function, and if the function fails, so does the pipe. While it is
    // running, the token from outside cancels the pipe, too. The stage still waits for it then, and ends as cancelled.
    private protected async Task<TResult> Run<TArgument, TResult>(Task<TArgument> previous, Func<TArgument, CancellationToken, Task<TResult>> func)
    {
        var argument = await previous;
        var link = outsideToken.UnsafeRegister(Cancel, CancellationTokenSource);
        try
        {
            token.ThrowIfCancellationRequested();
            var result = await func(argument, token);
            if (result is StructuredTask pipe)
                await pipe.EndInside(token);
            token.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            // Unlike Dispose, this does not wait for a callback that is still running, which could wait for this pipe.
            link.Unregister();
        }
    }

    // Waits for something in this pipe that is already running, so it never ends before that. In the meantime, outside
    // cancels the pipe, too. Afterwards, the result does not count if inside has been cancelled. If it is a pipe itself, that
    // one still has to end here, because nobody else gets it.
    private protected async Task<TResult> WaitFor<TResult>(Task<TResult> task, CancellationToken outside, CancellationToken inside = default)
    {
        CancellationTokenRegistration link = default;
        try
        {
            // Fails if outside has already been cancelled, and a callback of somebody else throws.
            link = outside.UnsafeRegister(Cancel, CancellationTokenSource);
        }
        finally
        {
            await ((Task)task).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            link.Unregister();
        }

        var result = await task;
        if (!inside.IsCancellationRequested)
            return result;
        if (result is StructuredTask pipe)
            await pipe.EndInside(inside);
        throw new OperationCanceledException(inside);
    }

    // Waits for the end of this pipe as a part of the one with the token ct. A class that somebody else derives from this
    // one has no end.
    internal virtual Task EndInside(CancellationToken ct) => Task.CompletedTask;

    // Cancels a pipe when another token is cancelled. Pipes can nest thousands of levels deep, for example in a function
    // that calls itself to poll something. So if the stack is almost full, another thread goes on. Waiting for that thread
    // could cause a deadlock: what ends there can wait for this one.
    private static void Cancel(object? source)
    {
        try
        {
            if (RuntimeHelpers.TryEnsureSufficientExecutionStack())
                ((CancellationTokenSource)source!).Cancel();
            else
                Task.Run(() => Cancel(source));
        }
        catch (ObjectDisposedException)
        {
            // Somebody has disposed the source, so nothing can cancel this pipe any more.
        }
    }

    // A pipe can live long and get many values, so it does not keep their results, or tasks that no longer matter.
    private protected void AddDeferred(Task deferredTask)
    {
        deferredTasks = [.. deferredTasks.Where(task => !task.IsCompletedSuccessfully), WithoutResult(deferredTask)];

        static async Task WithoutResult(Task task) => await task;
    }
}

/// <summary>
/// An asynchronous pipe. It can be awaited like a <see cref="Task{TResult}"/>, and an <c>async</c> method can return it. All of
/// its stages share one <see cref="StructuredTask.CancellationTokenSource"/>.
/// </summary>
[AsyncMethodBuilder(typeof(AsyncStructuredTaskMethodBuilder<>))]
public class StructuredTask<T> : StructuredTask, IDisposable
{
    private Task<T>? completion;
    private object? completionLock;

    /// <summary>
    /// Continues <paramref name="previousTask"/> with the result of <paramref name="task"/>. The new pipe shares its
    /// <see cref="StructuredTask.CancellationTokenSource"/>.
    /// </summary>
    public StructuredTask(Task<T> task, StructuredTask previousTask) : base(previousTask) => Task = WaitFor(task, outsideToken, token);

    /// <summary>Starts a pipe with <paramref name="task"/> that <paramref name="cancellationToken"/> cancels, too.</summary>
    public StructuredTask(Task<T> task, CancellationToken cancellationToken) : base(cancellationToken) => Task = WaitFor(task, outsideToken, token);

    internal StructuredTask(Task<T> task) : this(task, CancellationToken.None) { }

    // Continues previousTask with a task from Next, which already observes a cancellation.
    internal StructuredTask(StructuredTask previousTask, Task<T> task) : base(previousTask) => Task = task;

    // The result of this stage alone. The next stage builds on it, so it runs alongside open Let values.
    internal Task<T> Task { get; }

    // The result of a function that comes after this stage.
    internal Task<TResult> Next<TResult>(Func<T, CancellationToken, Task<TResult>> func) => Run(Task, func);

    // The result of a function that does not wait for this stage.
    internal Task<TResult> Alongside<TResult>(Func<CancellationToken, Task<TResult>> func) =>
        Run(System.Threading.Tasks.Task.FromResult(func), static (func, ct) => func(ct));

    // Others can use this pipe too, so a cancellation does not touch it once it has ended.
    internal override Task<T> EndInside(CancellationToken ct) => Completion.IsCompleted ? Completion : WaitFor(Completion, ct);

    // The end of the pipe, which is what callers await: the result, but only once every Let value is there, too. Otherwise a
    // value that no stage takes could be left running, and its failure would get lost. Only the last stage of a pipe needs
    // it, so it is created on demand, and only once, because several threads can use the same pipe.
    private Task<T> Completion => deferredTasks.Length == 0
        ? Task
        : LazyInitializer.EnsureInitialized(ref completion, ref completionLock, AwaitDeferredTasks);

    private async Task<T> AwaitDeferredTasks()
    {
        try
        {
            var result = await Task;
            foreach (var deferredTask in deferredTasks)
                await deferredTask;
            return result;
        }
        catch
        {
            // The first failure in this order ends the pipe. Reading the exceptions of the values after it keeps their
            // failures from surfacing as an UnobservedTaskException.
            foreach (var deferredTask in deferredTasks)
                _ = deferredTask.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    /// <summary>Awaits the end of the pipe: its last stage, and every value that <c>Let</c> has added.</summary>
    /// <remarks>
    /// If several of them fail, the pipe ends with the first failure in the order of the chain, as soon as it gets there: the
    /// stages come first, and then the values.
    /// </remarks>
    public TaskAwaiter<T> GetAwaiter() => Completion.GetAwaiter();

    /// <summary>Configures how the end of the pipe is awaited, see <see cref="GetAwaiter"/>.</summary>
    /// <param name="continueOnCapturedContext">Whether the code after the <c>await</c> runs where it was before, for example on the UI thread.</param>
    public ConfiguredTaskAwaitable<T> ConfigureAwait(bool continueOnCapturedContext) => Completion.ConfigureAwait(continueOnCapturedContext);

    /// <summary>
    /// Returns a task that completes at the end of the pipe, see <see cref="GetAwaiter"/>. C# also converts the pipe to such a
    /// task on its own, but not everywhere: <c>pipe.AsTask().WaitAsync(timeout)</c> needs this method.
    /// </summary>
    public Task<T> AsTask() => Completion;

    /// <inheritdoc cref="AsTask"/>
    public static implicit operator Task<T>(StructuredTask<T> structuredTask) => structuredTask.Completion;

    // The I overloads for a pipe are members too, because C# only considers extension methods when no member fits. With the
    // extension methods alone, a stage that ignores its value, e.g. pipe.I(_ => NotifyAsync()), also fits the I of the
    // PipeEx package, which would start it without waiting for this pipe. All members follow the same scheme of priorities
    // as the extension methods.

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, TResult})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, TResult> func) => StructuredConcurrency.I(this, func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, Task{TResult}})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, Task<TResult>> func) => StructuredConcurrency.I(this, func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, StructuredTask{TResult}})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, StructuredTask<TResult>> func) => StructuredConcurrency.I(this, func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, ValueTask{TResult}})"/>
    [OverloadResolutionPriority(1)]
    public StructuredTask<TResult> I<TResult>(Func<T, ValueTask<TResult>> func) => StructuredConcurrency.I(this, func);

    // If, When and Guard of the PipeEx.ConditionalExpressions package take any value, so also the pipe itself. A call like
    // pipe.When(_ => true, _ => NotifyAsync()) would notify right away, and lose a failure of the pipe. These members win over
    // them for every function that fits the result, and point to a stage, where all of that package works.
    private const string UseAStage = "A pipe is not its result yet. Use If, When and Guard inside of a stage, with everything that " +
        "follows them: .I(v => v.When(...)), .I(v => v.If(...).Else(...)) or .I(v => v.Guard(...).Else(...)).";

    /// <summary>Not supported: a pipe is not its result yet.</summary>
    [Obsolete(UseAStage, true), EditorBrowsable(EditorBrowsableState.Never)]
    public void When(Func<T, bool> predicate, Action<T> action) => throw new NotSupportedException();

    /// <inheritdoc cref="When(Func{T, bool}, Action{T})"/>
    [Obsolete(UseAStage, true), EditorBrowsable(EditorBrowsableState.Never)]
    public void When<TResult>(Func<T, bool> predicate, Func<T, TResult> action) => throw new NotSupportedException();

    /// <inheritdoc cref="When(Func{T, bool}, Action{T})"/>
    [Obsolete(UseAStage, true), EditorBrowsable(EditorBrowsableState.Never)]
    public void Guard(Func<T, bool> predicate, Action<T> action) => throw new NotSupportedException();

    /// <inheritdoc cref="When(Func{T, bool}, Action{T})"/>
    [Obsolete(UseAStage, true), EditorBrowsable(EditorBrowsableState.Never)]
    public void Guard<TResult>(Func<T, bool> predicate, Func<T, TResult> action) => throw new NotSupportedException();

    /// <inheritdoc cref="When(Func{T, bool}, Action{T})"/>
    [Obsolete(UseAStage, true), EditorBrowsable(EditorBrowsableState.Never)]
    public void If<TResult>(Func<T, bool> predicate, Func<T, TResult> transform) => throw new NotSupportedException();

    /// <inheritdoc cref="When(Func{T, bool}, Action{T})"/>
    [Obsolete(UseAStage, true), EditorBrowsable(EditorBrowsableState.Never)]
    public void If<TResult>(Func<T, bool> predicate, TResult value) => throw new NotSupportedException();

    /// <inheritdoc cref="When(Func{T, bool}, Action{T})"/>
    [Obsolete(UseAStage, true), EditorBrowsable(EditorBrowsableState.Never)]
    public void If<TThen, TElse>(Func<T, bool> predicate, Func<T, TThen> transform, Func<T, TElse> elseTransform) => throw new NotSupportedException();

    /// <inheritdoc cref="When(Func{T, bool}, Action{T})"/>
    [Obsolete(UseAStage, true), EditorBrowsable(EditorBrowsableState.Never)]
    public void If<TResult>(Func<T, bool> predicate, TResult thenValue, TResult elseValue) => throw new NotSupportedException();
}

/// <summary>A pipe with a value that <c>Let</c> has added. The next stage can take it as a further parameter.</summary>
public class StructuredDeferredTask<T, TDeferred> : StructuredTask<T>
{
    private protected readonly Task<TDeferred> deferredTask1;

    internal StructuredDeferredTask(StructuredTask<T> source, Task<TDeferred> deferredTask) : base(source, source.Task) =>
        AddDeferred(deferredTask1 = deferredTask);

    // Continues a pipe that already has the value.
    private protected StructuredDeferredTask(StructuredDeferredTask<T, TDeferred> source) : base(source, source.Task) =>
        deferredTask1 = source.deferredTask1;

    // The result together with the value, so that the overloads for a tuple can do the rest.
    private StructuredTask<(T, TDeferred)> Joined()
    {
        return new(this, Join());

        async Task<(T, TDeferred)> Join() => (await Task, await deferredTask1);
    }

    // Right after a Let, further parameters of a function mean its value. These overloads are members, so they win over the
    // ones for a tuple or a token if a function fits both.

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, TResult})"/>
    /// <remarks>The stage also waits for the value that <c>Let</c> has added. <paramref name="func"/> gets it as its second parameter.</remarks>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, TResult> func) => Joined().I(func);

    /// <inheritdoc cref="I{TResult}(Func{T, TDeferred, TResult})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, Task<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="I{TResult}(Func{T, TDeferred, TResult})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, StructuredTask<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="I{TResult}(Func{T, TDeferred, TResult})"/>
    [OverloadResolutionPriority(1)]
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, ValueTask<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, CancellationToken, Task{TResult}})"/>
    /// <remarks>The stage also waits for the value that <c>Let</c> has added. <paramref name="func"/> gets it as its second parameter.</remarks>
    [OverloadResolutionPriority(-1)]
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, CancellationToken, Task<TResult>> func) => Joined().I(func);
}

/// <summary>A pipe with two values that <c>Let</c> has added. The next stage can take them as further parameters.</summary>
public class StructuredDeferredTask<T, TDeferred1, TDeferred2> : StructuredDeferredTask<T, TDeferred1>
{
    private readonly Task<TDeferred2> deferredTask2;

    internal StructuredDeferredTask(StructuredDeferredTask<T, TDeferred1> source, Task<TDeferred2> deferredTask) : base(source) =>
        AddDeferred(deferredTask2 = deferredTask);

    private StructuredTask<(T, TDeferred1, TDeferred2)> Joined()
    {
        return new(this, Join());

        async Task<(T, TDeferred1, TDeferred2)> Join() => (await Task, await deferredTask1, await deferredTask2);
    }

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, TResult})"/>
    /// <remarks>The stage also waits for the two values that <c>Let</c> has added. <paramref name="func"/> gets them after the result.</remarks>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, TResult> func) => Joined().I(func);

    /// <inheritdoc cref="I{TResult}(Func{T, TDeferred1, TDeferred2, TResult})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, Task<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="I{TResult}(Func{T, TDeferred1, TDeferred2, TResult})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, StructuredTask<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="I{TResult}(Func{T, TDeferred1, TDeferred2, TResult})"/>
    [OverloadResolutionPriority(1)]
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, ValueTask<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, CancellationToken, Task{TResult}})"/>
    /// <remarks>The stage also waits for the two values that <c>Let</c> has added. <paramref name="func"/> gets them after the result.</remarks>
    [OverloadResolutionPriority(-1)]
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, CancellationToken, Task<TResult>> func) => Joined().I(func);

    // The inherited overloads would silently leave out the second value, for example if the function in
    // x.Let(A).Let(B).I((a, b) => ...) is meant for the two values, and not for x and the first one.
    private const string TakeBothOrNone =
        "This pipe has two Let values, and a stage takes both or none: .I((source, a, b) => ...). Use a discard for one that you do not need.";

    /// <summary>Not supported: a stage takes both <c>Let</c> values or none.</summary>
    [Obsolete(TakeBothOrNone, true), EditorBrowsable(EditorBrowsableState.Never)]
    public new StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TResult> func) => throw new NotSupportedException();

    /// <inheritdoc cref="I{TResult}(Func{T, TDeferred1, TResult})"/>
    [OverloadResolutionPriority(-1)]
    [Obsolete(TakeBothOrNone, true), EditorBrowsable(EditorBrowsableState.Never)]
    public new StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, CancellationToken, Task<TResult>> func) =>
        throw new NotSupportedException();

    // The Let for a pipe with one value would silently leave out the second one.
    private const string AtMostTwo =
        "A pipe can have at most two Let values. Take them in a stage, .I((source, a, b) => ...), before you add another one.";

    /// <summary>Not supported: a pipe can have at most two <c>Let</c> values.</summary>
    [Obsolete(AtMostTwo, true), EditorBrowsable(EditorBrowsableState.Never)]
    public StructuredDeferredTask<T, TDeferred1, TDeferred2> Let<TResult>(Func<TResult> func) => throw new NotSupportedException();

    /// <inheritdoc cref="Let{TResult}(Func{TResult})"/>
    [Obsolete(AtMostTwo, true), EditorBrowsable(EditorBrowsableState.Never)]
    public StructuredDeferredTask<T, TDeferred1, TDeferred2> Let<TResult>(Func<T, TResult> func) => throw new NotSupportedException();

    /// <inheritdoc cref="Let{TResult}(Func{TResult})"/>
    [OverloadResolutionPriority(-1)]
    [Obsolete(AtMostTwo, true), EditorBrowsable(EditorBrowsableState.Never)]
    public StructuredDeferredTask<T, TDeferred1, TDeferred2> Let<TResult>(Func<T, CancellationToken, TResult> func) => throw new NotSupportedException();
}

/// <summary>Lets an <c>async</c> method return a <see cref="StructuredTask{T}"/>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct AsyncStructuredTaskMethodBuilder<T>
{
    private AsyncTaskMethodBuilder<T> _builder;

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.Create"/>
    public static AsyncStructuredTaskMethodBuilder<T> Create() => default;

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.Start{TStateMachine}(ref TStateMachine)"/>
    public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine =>
        _builder.Start(ref stateMachine);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.SetStateMachine(IAsyncStateMachine)"/>
    public void SetStateMachine(IAsyncStateMachine stateMachine) => _builder.SetStateMachine(stateMachine);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.SetResult(TResult)"/>
    public void SetResult(T result) => _builder.SetResult(result);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.SetException(Exception)"/>
    public void SetException(Exception exception) => _builder.SetException(exception);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.AwaitOnCompleted{TAwaiter, TStateMachine}(ref TAwaiter, ref TStateMachine)"/>
    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine =>
        _builder.AwaitOnCompleted(ref awaiter, ref stateMachine);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.AwaitUnsafeOnCompleted{TAwaiter, TStateMachine}(ref TAwaiter, ref TStateMachine)"/>
    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine =>
        _builder.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.Task"/>
    public StructuredTask<T> Task => new(_builder.Task);
}
