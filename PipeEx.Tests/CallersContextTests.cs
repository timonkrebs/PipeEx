using PipeEx;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// The functions of the caller run where they would run after an await, for example on the UI thread. So they can change the UI,
// and code in an actor stays in it.
public class CallersContextTests : StructuredConcurrencyTestBase
{
    // Like the context of a UI: everything that is posted to it runs with it as the current one.
    private sealed class Context : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => ThreadPool.QueueUserWorkItem(_ =>
        {
            SetSynchronizationContext(this);
            try { callback(state); }
            finally { SetSynchronizationContext(null); }
        });
    }

    private readonly TaskCompletionSource allCallsAreMade = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Leaves the context, like most library code. It does not end before all calls are made: a call that gets an ended task goes
    // on immediately, and so in the context.
    private async Task<T> Load<T>(T value)
    {
        await allCallsAreMade.Task.ConfigureAwait(false);
        await Task.Delay(1).ConfigureAwait(false);
        return value;
    }

    private async Task AssertRunOnTheContext(int functions, Func<Action, Task[]> run)
    {
        var testContext = SynchronizationContext.Current;
        var context = new Context();
        var calls = 0;
        SynchronizationContext.SetSynchronizationContext(context);
        var tasks = run(() =>
        {
            Assert.Same(context, SynchronizationContext.Current);
            Interlocked.Increment(ref calls);
        });
        SynchronizationContext.SetSynchronizationContext(testContext);
        allCallsAreMade.SetResult();

        await Task.WhenAll(tasks).WaitAsync(Timeout);
        Assert.Equal(functions, calls);
    }

    [Fact]
    public Task StructuredConcurrency() => AssertRunOnTheContext(functions: Stages.Length + SynchronousStages.Length, here =>
    [
        .. Add(Stages, () => Pipe(Load(1)), (v, _) => { here(); return Load(v); }).Select(pipe => pipe.Value.AsTask()),
        .. Add(SynchronousStages, () => Pipe(Load(1)), (_, _) => { here(); return Job(); }).Select(pipe => pipe.Value.AsTask()),
    ]);

    [Fact]
    public Task ConfigureAwait_DecidesWhereTheCodeAfterItRuns()
    {
        return AssertRunOnTheContext(functions: 1, here => [Await(true, here), Await(false, () => Assert.Null(SynchronizationContext.Current))]);

        async Task Await(bool continueOnCapturedContext, Action next)
        {
            await Pipe(Load(1)).I(v => v).ConfigureAwait(continueOnCapturedContext);
            next();
        }
    }

    // An actor, for example in Orleans, uses a TaskScheduler instead.
    [Fact]
    public async Task ACustomTaskScheduler_IsKeptToo()
    {
        allCallsAreMade.SetResult();
        var actor = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;

        async Task<TaskScheduler> Run() => await 1.I(Load).I(_ => TaskScheduler.Current);

        Assert.Same(actor, await Task.Factory.StartNew(Run, default, TaskCreationOptions.None, actor).Unwrap());
    }
}
