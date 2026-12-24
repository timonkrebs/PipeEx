using System.Runtime.CompilerServices;

namespace PipeEx.StructuredConcurrency;

/// <summary>
/// What all pipes have in common, whatever the type of their result: how they are cancelled and disposed.
/// </summary>
public abstract class StructuredTask
{
    internal bool MustHandleDisposing { get; set; }

    // The values that Let has started in this pipe. A stage that does not take them does not wait for them, but
    // the end of the pipe does, see StructuredTask<T>.Completion.
    internal Task[] DeferredTasks { get; private protected set; } = [];

    internal Disposal Disposal { get; }

    /// <summary>
    /// Cancels all stages of the pipe, and the pipes that they have returned. A stage that is already running is only
    /// interrupted if its function takes the token of the pipe. Otherwise the pipe waits for it, and then ends as
    /// cancelled.
    /// </summary>
    public CancellationTokenSource CancellationTokenSource { get; }

    /// <summary>Creates a pipe that <paramref name="cancellationTokenSource"/> cancels.</summary>
    /// <param name="cancellationTokenSource">The source that all stages of the pipe share.</param>
    /// <param name="mustHandleDisposing">
    /// Whether <see cref="Dispose"/> disposes <paramref name="cancellationTokenSource"/>.
    /// </param>
    public StructuredTask(CancellationTokenSource cancellationTokenSource, bool mustHandleDisposing = true)
    {
        MustHandleDisposing = mustHandleDisposing;
        CancellationTokenSource = cancellationTokenSource;
        Disposal = new Disposal();
    }

    // Continues previousTask: takes over its CancellationTokenSource, including the duty to dispose it, and
    // the Let values that the pipe still has to wait for. Several pipes can continue the same one. Only the
    // first of them takes over the Disposal too, so that a shared pipe does not collect what the others add.
    private protected StructuredTask(StructuredTask previousTask)
    {
        CancellationTokenSource = previousTask.CancellationTokenSource;
        DeferredTasks = previousTask.DeferredTasks;
        Disposal = previousTask.MustHandleDisposing ? previousTask.Disposal : new Disposal();
        previousTask.MustHandleDisposing = false;
        MustHandleDisposing = true;
    }

    /// <summary>
    /// Disposes the <see cref="CancellationTokenSource"/> and everything else that the pipe holds. Only its last stage
    /// does this, so dispose the final pipe, and await it first: a pipe that is still running goes on to its end, but
    /// can no longer be cancelled.
    /// </summary>
    public void Dispose()
    {
        if (!MustHandleDisposing)
            return;

        Disposal.Run();
        CancellationTokenSource.Dispose();
    }

    // Takes over a pipe that a stage of this one has returned, once it has ended. Nobody else can dispose it.
    // This has to wait until this pipe is disposed, because the result can still use the token of the returned
    // pipe, for example if it is a stream.
    internal void TakeOver(StructuredTask returnedPipe)
    {
        // Let values that are still running, which is only possible after a failure, can add something later.
        var hasRunningValues = returnedPipe.DeferredTasks.Any(task => !task.IsCompleted);
        if (returnedPipe.MustHandleDisposing && (hasRunningValues || !returnedPipe.Disposal.IsEmpty))
            Disposal.Add(returnedPipe.Disposal.Run);
    }

    // Waits for the end of this pipe as a part of the pipe outer, see StructuredConcurrency.RunInnerStructured.
    // For stages that do not know the type of its result.
    internal virtual Task RunInside(StructuredTask? outer, CancellationToken ct) => Task.CompletedTask;

    // Like a stage, a Let value ends as canceled if the pipe has been cancelled while it was running. A pipe can
    // live long and get many values, so it does not keep their results, or tasks that no longer matter.
    private protected Task<TDeferred> AddDeferred<TDeferred>(Task<TDeferred> deferredTask)
    {
        var checkedTask = deferredTask.CheckedAwait(CancellationTokenSource.Token);
        DeferredTasks = [.. DeferredTasks.Where(task => !task.IsCompletedSuccessfully), WithoutResult(checkedTask)];
        return checkedTask;

        static async Task WithoutResult(Task task) => await task.ConfigureAwait(false);
    }
}

/// <summary>
/// What has to be disposed together with a pipe. The source of a token from outside keeps a pipe that was created
/// with it in memory until then. That can be the pipe itself, or one that a stage has returned.
/// </summary>
internal sealed class Disposal
{
    private readonly CancellationTokenSource disposed = new();

    public bool IsEmpty { get; private set; } = true;

    // If the pipe has already been disposed, this calls dispose right away.
    public void Add(Action dispose)
    {
        IsEmpty = false;
        disposed.Token.Register(dispose);
    }

    public void Run() => StructuredConcurrency.RunWithEnoughStack(disposed.Cancel);
}

/// <summary>
/// An asynchronous pipe. It can be awaited like a <see cref="Task{TResult}"/>, and an <c>async</c> method can return
/// it. All of its stages share one <see cref="StructuredTask.CancellationTokenSource"/>.
/// </summary>
/// <typeparam name="T">The type of the result.</typeparam>
[AsyncMethodBuilder(typeof(AsyncStructuredTaskMethodBuilder<>))]
public class StructuredTask<T> : StructuredTask, IDisposable
{
    private Task<T>? completion;

    /// <summary>
    /// Continues <paramref name="previousTask"/> with the result of <paramref name="task"/>. The new pipe shares its
    /// <see cref="StructuredTask.CancellationTokenSource"/>, and is the one to dispose from now on.
    /// </summary>
    public StructuredTask(Task<T> task, StructuredTask previousTask) : base(previousTask) { Task = task; }

    /// <summary>
    /// Starts a pipe with <paramref name="task"/> that <paramref name="cancellationToken"/> cancels, too. Always
    /// dispose the final pipe: otherwise, a part of it stays in memory for as long as the source of that token lives.
    /// </summary>
    public StructuredTask(Task<T> task, CancellationToken cancellationToken)
        : this(task, CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
    {
        if (cancellationToken.CanBeCanceled)
            Disposal.Add(CancellationTokenSource.Dispose);
    }

    internal StructuredTask(Task<T> task) : this(task, new CancellationTokenSource()) { }

    // Every new pipe is created here. Like after each later stage, it observes a cancellation once its task has
    // ended, because there does not have to be a later stage that does it.
    internal StructuredTask(Task<T> task, CancellationTokenSource cancellationTokenSource)
        : base(cancellationTokenSource) { Task = task.CheckedAwait(cancellationTokenSource.Token); }

    // The result of this stage alone. The next stage builds on it, so it runs alongside open Let values.
    internal Task<T> Task { get; }

    // A new pipe with the same result, for a stage whose function can return a pipe. The new pipe takes that
    // one over. This pipe must not do that, because others can continue it too. As with every stage, both share
    // one CancellationTokenSource. If the new one was only linked to it, cancelling the new pipe would not reach
    // the stages before it, and the pipe would hang if one of them ends only through its token.
    internal StructuredTask<T> Continue() => new(Task, this);

    internal override Task RunInside(StructuredTask? outer, CancellationToken ct) => StructuredConcurrency.RunInnerStructured(this, outer, ct);

    // The end of the pipe, which is what callers await: the result, but only once every Let value is there
    // too. Otherwise a value that no stage takes could be left running, and its failure would get lost.
    // Created on demand, because only the last stage of a pipe needs it.
    private Task<T> Completion => completion ??= DeferredTasks.Length == 0 ? Task : AwaitDeferredTasks();

    private async Task<T> AwaitDeferredTasks()
    {
        try
        {
            var result = await Task.ConfigureAwait(false);
            foreach (var deferredTask in DeferredTasks)
                await deferredTask.ConfigureAwait(false);
            return result;
        }
        catch
        {
            // The first failure (or cancellation) ends the pipe. Reading the exceptions of the values it did
            // not get to keeps their failures from surfacing as an UnobservedTaskException.
            foreach (var deferredTask in DeferredTasks)
                _ = deferredTask.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    /// <summary>Awaits the end of the pipe: its last stage, and every value that <c>Let</c> has added.</summary>
    public TaskAwaiter<T> GetAwaiter() => Completion.GetAwaiter();

    /// <summary>Configures how the end of the pipe is awaited, see <see cref="GetAwaiter"/>.</summary>
    /// <param name="continueOnCapturedContext">true to attempt to marshal the continuation back to the original context captured; otherwise, false.</param>
    public ConfiguredTaskAwaitable<T> ConfigureAwait(bool continueOnCapturedContext) => Completion.ConfigureAwait(continueOnCapturedContext);

    /// <summary>
    /// Converts the pipe to a task that completes at the end of the pipe, see <see cref="GetAwaiter"/>.
    /// </summary>
    public static implicit operator Task<T>(StructuredTask<T> structuredTask) => structuredTask.Completion;

    // The I overloads for a pipe are members too, because C# only considers extension methods when no member
    // fits. With the extension methods alone, a stage that ignores its value, e.g. pipe.I(_ => NotifyAsync()),
    // also fits the I of the PipeEx package, which would start it without waiting for this pipe.

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, TResult})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, TResult> func) => StructuredConcurrency.I(this, func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, Task{TResult}})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, Task<TResult>> func) => StructuredConcurrency.I(this, func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, StructuredTask{TResult}})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, StructuredTask<TResult>> func) => StructuredConcurrency.I(this, func);
}

/// <summary>A pipe with a value that <c>Let</c> has added. The next stage can take it as a further parameter.</summary>
/// <typeparam name="T">The type of the result.</typeparam>
/// <typeparam name="TDeferred">The type of the value.</typeparam>
public class StructuredDeferredTask<T, TDeferred> : StructuredTask<T>
{
    private protected readonly Task<TDeferred> deferredTask1;

    // Let on a value: starts a pipe.
    internal StructuredDeferredTask(Task<T> task, Task<TDeferred> deferredTask, CancellationTokenSource cancellationTokenSource)
        : base(task, cancellationTokenSource) { deferredTask1 = AddDeferred(deferredTask); }

    // Let on a pipe: adds a value to it.
    internal StructuredDeferredTask(StructuredTask<T> source, Task<TDeferred> deferredTask)
        : base(source.Task, source) { deferredTask1 = AddDeferred(deferredTask); }

    // Continues a chain that already has the value, like StructuredTask<T>.Continue.
    internal StructuredDeferredTask(StructuredDeferredTask<T, TDeferred> source)
        : base(source.Task, source) { deferredTask1 = source.deferredTask1; }

    // The result together with the value, so that the overloads for a tuple can do the rest. On a cancelled pipe,
    // they would throw only after this new pipe has taken over the duty to dispose, so this checks before that.
    private StructuredTask<(T, TDeferred)> Joined()
    {
        CancellationTokenSource.Token.ThrowIfCancellationRequested();
        return new StructuredTask<(T, TDeferred)>(Join(), this);

        async Task<(T, TDeferred)> Join() =>
            (await Task.ConfigureAwait(false), await deferredTask1.ConfigureAwait(false));
    }

    // Right after a Let, further parameters of a function mean its value. These overloads are members, so they win
    // over the ones for a tuple or a token if a function fits both.

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, TResult})"/>
    /// <remarks>The stage also waits for the value that <c>Let</c> has added. <paramref name="func"/> gets it as its second parameter.</remarks>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, TResult> func) => Joined().I(func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, Task{TResult}})"/>
    /// <remarks>The stage also waits for the value that <c>Let</c> has added. <paramref name="func"/> gets it as its second parameter.</remarks>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, Task<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, StructuredTask{TResult}})"/>
    /// <remarks>The stage also waits for the value that <c>Let</c> has added. <paramref name="func"/> gets it as its second parameter.</remarks>
    /// <exception cref="OperationCanceledException">The pipe has already been cancelled.</exception>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, StructuredTask<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, CancellationToken, Task{TResult}})"/>
    /// <remarks>The stage also waits for the value that <c>Let</c> has added. <paramref name="func"/> gets it as its second parameter.</remarks>
    [OverloadResolutionPriority(-1)]
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred, CancellationToken, Task<TResult>> func) => Joined().I(func);
}

/// <summary>
/// A pipe with two values that <c>Let</c> has added. The next stage can take them as further parameters.
/// </summary>
/// <typeparam name="T">The type of the result.</typeparam>
/// <typeparam name="TDeferred1">The type of the first value.</typeparam>
/// <typeparam name="TDeferred2">The type of the second value.</typeparam>
public class StructuredDeferredTask<T, TDeferred1, TDeferred2> : StructuredDeferredTask<T, TDeferred1>
{
    private readonly Task<TDeferred2> deferredTask2;

    // Let on a chain that has one value: adds the second one.
    internal StructuredDeferredTask(StructuredDeferredTask<T, TDeferred1> source, Task<TDeferred2> deferredTask)
        : base(source) { deferredTask2 = AddDeferred(deferredTask); }

    private StructuredTask<(T, TDeferred1, TDeferred2)> Joined()
    {
        CancellationTokenSource.Token.ThrowIfCancellationRequested();
        return new StructuredTask<(T, TDeferred1, TDeferred2)>(Join(), this);

        async Task<(T, TDeferred1, TDeferred2)> Join() =>
            (await Task.ConfigureAwait(false), await deferredTask1.ConfigureAwait(false), await deferredTask2.ConfigureAwait(false));
    }

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, TResult})"/>
    /// <remarks>The stage also waits for the two values that <c>Let</c> has added. <paramref name="func"/> gets them after the result.</remarks>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, TResult> func) => Joined().I(func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, Task{TResult}})"/>
    /// <remarks>The stage also waits for the two values that <c>Let</c> has added. <paramref name="func"/> gets them after the result.</remarks>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, Task<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, StructuredTask{TResult}})"/>
    /// <remarks>The stage also waits for the two values that <c>Let</c> has added. <paramref name="func"/> gets them after the result.</remarks>
    /// <exception cref="OperationCanceledException">The pipe has already been cancelled.</exception>
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, StructuredTask<TResult>> func) => Joined().I(func);

    /// <inheritdoc cref="StructuredConcurrency.I{TSource, TResult}(StructuredTask{TSource}, Func{TSource, CancellationToken, Task{TResult}})"/>
    /// <remarks>The stage also waits for the two values that <c>Let</c> has added. <paramref name="func"/> gets them after the result.</remarks>
    [OverloadResolutionPriority(-1)]
    public StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TDeferred2, CancellationToken, Task<TResult>> func) => Joined().I(func);

    // The inherited overloads would silently leave out the second value, for example if the function in
    // x.Let(A).Let(B).I((a, b) => ...) is meant for the two values, and not for x and the first one.
    private const string TakeBothOrNone = "this pipe has two Let values, and a stage takes both or none: .I((source, a, b) => ...). Use a discard for one that you do not need.";

    /// <summary>Not supported: a stage takes both <c>Let</c> values or none.</summary>
    [Obsolete(TakeBothOrNone, true)]
    public new StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, TResult> func) => throw new NotSupportedException();

    /// <summary>Not supported: a stage takes both <c>Let</c> values or none.</summary>
    [OverloadResolutionPriority(-1)]
    [Obsolete(TakeBothOrNone, true)]
    public new StructuredTask<TResult> I<TResult>(Func<T, TDeferred1, CancellationToken, Task<TResult>> func) => throw new NotSupportedException();
}

/// <summary>
/// Async method builder that lets <c>async</c> methods return a <see cref="StructuredTask{T}"/>;
/// it forwards to <see cref="AsyncTaskMethodBuilder{T}"/> and wraps the resulting task.
/// </summary>
/// <typeparam name="T">The type of the result.</typeparam>
public struct AsyncStructuredTaskMethodBuilder<T>
{
    private AsyncTaskMethodBuilder<T> _builder;

    /// <summary>Creates an instance of this builder.</summary>
    public static AsyncStructuredTaskMethodBuilder<T> Create() => default;

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.Start{TStateMachine}(ref TStateMachine)"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine =>
        _builder.Start(ref stateMachine);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.SetStateMachine(IAsyncStateMachine)"/>
    public void SetStateMachine(IAsyncStateMachine stateMachine) =>
        _builder.SetStateMachine(stateMachine);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.SetResult(TResult)"/>
    public void SetResult(T result) =>
        _builder.SetResult(result);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.SetException(Exception)"/>
    public void SetException(Exception exception) =>
        _builder.SetException(exception);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.AwaitOnCompleted{TAwaiter, TStateMachine}(ref TAwaiter, ref TStateMachine)"/>
    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion
        where TStateMachine : IAsyncStateMachine =>
        _builder.AwaitOnCompleted(ref awaiter, ref stateMachine);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.AwaitUnsafeOnCompleted{TAwaiter, TStateMachine}(ref TAwaiter, ref TStateMachine)"/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion
        where TStateMachine : IAsyncStateMachine =>
        _builder.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);

    /// <inheritdoc cref="AsyncTaskMethodBuilder{TResult}.Task"/>
    public StructuredTask<T> Task => new StructuredTask<T>(_builder.Task);
}
