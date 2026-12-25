using PipeEx;
using PipeEx.ConditionalExpressions;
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

    [Fact]
    public Task ConditionalExpressions() => AssertRunOnTheContext(functions: 46, here =>
    [
        Load(1).If(_ => { here(); return true; }, _ => { here(); return 1; }, _ => 2),
        Load(1).If(_ => { here(); return true; }, _ => { here(); return Load(1); }, _ => Load(2)),
        Load(1).If(_ => { here(); return false; }, _ => Load(1), _ => { here(); return 2; }),
        Load(1).If(_ => { here(); return false; }, _ => 1, _ => { here(); return Load(2); }),
        Load(1).If(_ => { here(); return true; }, 1, 2),
        Load(1).If(_ => { here(); return true; }, _ => { here(); return 1; }).Else(2),
        Load(1).If(_ => { here(); return true; }, _ => { here(); return Load(1); }).Else(2),
        Load(1).If(_ => { here(); return false; }, 1).ElseIf(_ => { here(); return true; }, _ => { here(); return 2; }).Else(3),
        Load(1).If(_ => { here(); return false; }, 1).ElseIf(_ => { here(); return true; }, _ => { here(); return Load(2); }).Else(3),
        Load(1).If(_ => { here(); return false; }, 1).ElseIf(_ => { here(); return false; }, 2).Else(_ => { here(); return 3; }),
        Load(1).If(_ => { here(); return false; }, 1).ElseIf(_ => { here(); return false; }, _ => throw new TimeoutException()).Else(_ => { here(); return Load(3); }),
        Assert.ThrowsAsync<TimeoutException>(() => Load(1).If(_ => { here(); return false; }, 1).Else(_ => { here(); throw new TimeoutException(); })),
        Load(1).When(_ => { here(); return true; }, _ => here()),
        Load(1).When(_ => { here(); return true; }, _ => { here(); return Load(1); }),
        Load(1).When(_ => { here(); return true; }, _ => { here(); return new ValueTask(Load(1)); }),
        Load(1).When(_ => { here(); return false; }, _ => throw new TimeoutException()),
        Load(1).Guard(_ => { here(); return true; }, _ => here()).Guard(_ => { here(); return true; }, _ => { here(); return Load(1); }),
        Load(1).Guard(_ => { here(); return true; }, _ => { here(); return Load(1); }).Guard(_ => { here(); return false; }, _ => { }).Else(_ => here()),
        Load(1).Guard(_ => { here(); return false; }, _ => throw new TimeoutException()).Else(_ => { here(); return new ValueTask<int>(Load(1)); }),
        Load(1).Guard(_ => { here(); return true; }, _ => { }).Guard(_ => { here(); return false; }, _ => throw new TimeoutException()),
    ]);
}
