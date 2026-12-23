using System.Runtime.CompilerServices;

namespace PipeEx.StructuredConcurrency;

public abstract class StructuredTask
{
    internal bool MustHandleDisposing { get; set; }

    // The values that Let has started in this pipe. Later stages do not wait for them, but the end of the
    // pipe does, see StructuredTask<T>.Completion.
    internal Task[] DeferredTasks { get; private protected set; } = [];

    public CancellationTokenSource CancellationTokenSource { get; }

    public StructuredTask(CancellationTokenSource cancellationTokenSource, bool mustHandleDisposing = true)
    {
        MustHandleDisposing = mustHandleDisposing;
        CancellationTokenSource = cancellationTokenSource;
    }

    public void Dispose() { if (MustHandleDisposing) CancellationTokenSource.Dispose(); }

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

[AsyncMethodBuilder(typeof(AsyncStructuredTaskMethodBuilder<>))]
public class StructuredTask<T> : StructuredTask, IDisposable
{
    private Task<T>? completion;

    // Continues previousTask: takes over its CancellationTokenSource, including the duty to dispose it, and
    // the Let values that the pipe still has to wait for.
    public StructuredTask(Task<T> task, StructuredTask previousTask)
        : this(task, previousTask.CancellationTokenSource)
    {
        previousTask.MustHandleDisposing = false;
        DeferredTasks = previousTask.DeferredTasks;
    }

    // Owns the linked source it creates: disposing the StructuredTask releases the registration the
    // linked source holds on the external token. (With mustHandleDisposing: false nothing ever owned
    // it, so that registration leaked for the external token's lifetime.)
    public StructuredTask(Task<T> task, CancellationToken cancellationToken)
        : this(task, CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)) { }

    internal StructuredTask(Task<T> task) : this(task, new CancellationTokenSource()) { }

    internal StructuredTask(Task<T> task, CancellationTokenSource cancellationTokenSource, bool mustHandleDisposing = true) 
        : base(cancellationTokenSource, mustHandleDisposing) { Task = task; }

    // The result of this stage alone. The next stage builds on it, so it runs alongside open Let values.
    internal Task<T> Task { get; }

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
    internal Task<TDeferred> deferredTask1;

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
    internal Task<TDeferred2> deferredTask2;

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
