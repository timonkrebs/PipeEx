using System.Runtime.CompilerServices;

namespace PipeEx.StructuredConcurrency;

public abstract class StructuredTask
{
    internal bool MustHandleDisposing { get; set; }

    // The values that Let has started in this pipe. Later stages do not wait for them, but the end of the
    // pipe does, see StructuredTask<T>.Completion.
    internal Task[] DeferredTasks { get; private protected set; } = [];

    internal Disposal Disposal { get; }

    public CancellationTokenSource CancellationTokenSource { get; }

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

[AsyncMethodBuilder(typeof(AsyncStructuredTaskMethodBuilder<>))]
public class StructuredTask<T> : StructuredTask, IDisposable
{
    private Task<T>? completion;

    public StructuredTask(Task<T> task, StructuredTask previousTask) : base(previousTask) { Task = task; }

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
    // too. Otherwise a value that no Await joins could be left running, and its failure would get lost.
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

    public TaskAwaiter<T> GetAwaiter() => Completion.GetAwaiter();

    /// <summary>
    /// Configures how awaits on this task are performed, delegating to the underlying <see cref="System.Threading.Tasks.Task{T}"/>.
    /// </summary>
    /// <param name="continueOnCapturedContext">true to attempt to marshal the continuation back to the original context captured; otherwise, false.</param>
    public ConfiguredTaskAwaitable<T> ConfigureAwait(bool continueOnCapturedContext) => Completion.ConfigureAwait(continueOnCapturedContext);

    public static implicit operator Task<T>(StructuredTask<T> structuredTask) => structuredTask.Completion;

    // The I overloads for a pipe are members too, because C# only considers extension methods when no member
    // fits. With the extension methods alone, a stage that ignores its value, e.g. pipe.I(_ => NotifyAsync()),
    // also fits the I of the PipeEx package, which would start it without waiting for this pipe.

    /// <summary>Applies <paramref name="func"/> to the result of this pipe as its next stage.</summary>
    public StructuredTask<TResult> I<TResult>(Func<T, TResult> func) => StructuredConcurrency.I(this, func);

    /// <inheritdoc cref="I{TResult}(Func{T, TResult})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, Task<TResult>> func) => StructuredConcurrency.I(this, func);

    /// <inheritdoc cref="I{TResult}(Func{T, TResult})"/>
    public StructuredTask<TResult> I<TResult>(Func<T, StructuredTask<TResult>> func) => StructuredConcurrency.I(this, func);
}

public class StructuredDeferredTask<T, TDeferred> : StructuredTask<T>
{
    internal readonly Task<TDeferred> deferredTask1;

    // Let on a value: starts a pipe.
    internal StructuredDeferredTask(Task<T> task, Task<TDeferred> deferredTask, CancellationTokenSource cancellationTokenSource)
        : base(task, cancellationTokenSource) { deferredTask1 = AddDeferred(deferredTask); }

    // Let on a pipe: adds a value to it.
    internal StructuredDeferredTask(StructuredTask<T> source, Task<TDeferred> deferredTask)
        : base(source.Task, source) { deferredTask1 = AddDeferred(deferredTask); }

    // Await: a new result for the same pipe, which already has the value.
    internal StructuredDeferredTask(Task<T> task, StructuredTask previousTask, Task<TDeferred> deferredTask1)
        : base(task, previousTask) { this.deferredTask1 = deferredTask1; }
}

public class StructuredDeferredTask<T, TDeferred1, TDeferred2> : StructuredDeferredTask<T, TDeferred1>
{
    internal readonly Task<TDeferred2> deferredTask2;

    // Let on a chain that has one value: adds the second one.
    internal StructuredDeferredTask(StructuredDeferredTask<T, TDeferred1> source, Task<TDeferred2> deferredTask)
        : base(source.Task, source, source.deferredTask1) { deferredTask2 = AddDeferred(deferredTask); }

    // Await: a new result for the same pipe, which already has both values.
    internal StructuredDeferredTask(Task<T> task, StructuredTask previousTask, Task<TDeferred1> deferredTask1, Task<TDeferred2> deferredTask2)
        : base(task, previousTask, deferredTask1) { this.deferredTask2 = deferredTask2; }
}

/// <summary>
/// Async method builder that lets <c>async</c> methods return a <see cref="StructuredTask{T}"/>;
/// it forwards to <see cref="AsyncTaskMethodBuilder{T}"/> and wraps the resulting task.
/// </summary>
/// <typeparam name="T">The type of the result.</typeparam>
public struct AsyncStructuredTaskMethodBuilder<T>
{
    private AsyncTaskMethodBuilder<T> _builder;

    public static AsyncStructuredTaskMethodBuilder<T> Create() => default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine =>
        _builder.Start(ref stateMachine);

    public void SetStateMachine(IAsyncStateMachine stateMachine) =>
        _builder.SetStateMachine(stateMachine);

    public void SetResult(T result) =>
        _builder.SetResult(result);

    public void SetException(Exception exception) =>
        _builder.SetException(exception);

    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion
        where TStateMachine : IAsyncStateMachine =>
        _builder.AwaitOnCompleted(ref awaiter, ref stateMachine);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion
        where TStateMachine : IAsyncStateMachine =>
        _builder.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);

    public StructuredTask<T> Task => new StructuredTask<T>(_builder.Task);
}
