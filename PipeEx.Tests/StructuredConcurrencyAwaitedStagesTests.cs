using System.Threading.Tasks.Sources;
using PipeEx;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// A stage must not start before the one before it has finished, and it must not be left running, or its
// failure gets lost. A function that ignores its value is the difficult case: it fits the task just as well
// as the result of the task, and with both packages imported it fits the I of PipeEx too.
public class StructuredConcurrencyAwaitedStagesTests : StructuredConcurrencyTestBase
{
    // One stage for each kind of function. All of them ignore their value.
    private static Case<Task>[] NextStages(StructuredTask<int> pipe, Action started) =>
    [
        new(pipe.I(_ => { started(); return 0; })),
        new(pipe.I(_ => { started(); return Task.CompletedTask; })),
        new(pipe.I(_ => { started(); return Task.FromResult(0); })),
        new(pipe.I(async _ => { started(); await Task.Yield(); return 0; })),
        new(pipe.I(_ => { started(); return Pipe(Task.FromResult(0)); })),
    ];

    // The same for the type that Let returns. The declared type matters: without the I members, these calls
    // would compile, but use the I of PipeEx.
    private static Case<Task>[] NextStages(StructuredDeferredTask<int, int> chain, Action started) =>
    [
        new(chain.I(_ => { started(); return 0; })),
        new(chain.I(_ => { started(); return Task.CompletedTask; })),
        new(chain.I(_ => { started(); return Task.FromResult(0); })),
        new(chain.I(async _ => { started(); await Task.Yield(); return 0; })),
        new(chain.I(_ => { started(); return Pipe(Task.FromResult(0)); })),
    ];

    // Stages that take the values of the Lets, too, but ignore everything.
    private static Case<Task>[] StagesTakingLetValues(StructuredDeferredTask<int, int> chain, Action started) =>
    [
        new(chain.I((_, _) => { started(); return 0; })),
        new(chain.I((_, _) => { started(); return Task.CompletedTask; })),
        new(chain.I((_, _) => { started(); return Task.FromResult(0); })),
        new(chain.I(async (_, _) => { started(); await Task.Yield(); return 0; })),
        new(chain.I((_, _) => { started(); return Pipe(Task.FromResult(0)); })),
        new(chain.I((_, _, ct) => { started(); return Task.FromResult(0); })),
    ];

    private static Case<Task>[] StagesTakingLetValues(StructuredDeferredTask<int, int, int> chain, Action started) =>
    [
        new(chain.I((_, _, _) => { started(); return 0; })),
        new(chain.I((_, _, _) => { started(); return Task.CompletedTask; })),
        new(chain.I((_, _, _) => { started(); return Task.FromResult(0); })),
        new(chain.I(async (_, _, _) => { started(); await Task.Yield(); return 0; })),
        new(chain.I((_, _, _) => { started(); return Pipe(Task.FromResult(0)); })),
        new(chain.I((_, _, _, ct) => { started(); return Task.FromResult(0); })),
    ];

    [Fact]
    public async Task TasksWithoutAResult_InOneChain_RunOneAfterTheOther()
    {
        var log = new List<string>();
        async Task Save(int value) { await Task.Yield(); log.Add($"saved {value}"); }
        async Task Notify() { log.Add("notifying"); await Task.Yield(); log.Add("notified"); }
        async ValueTask Close() { await Task.Yield(); log.Add("closed"); }

        Assert.Equal(4, await 1.I(Save).I(_ => Notify()).I(_ => Close()).I(_ => log.Count));
        Assert.Equal(["saved 1", "notifying", "notified", "closed"], log);
    }

    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task StageIgnoringItsValue_RunsOnlyOnceTheOneBeforeItHasSucceeded(TaskStatus outcome)
    {
        var source = NewSource();
        var started = 0;
        void Started() => Interlocked.Increment(ref started);

        Case<Task>[] stages =
        [
            .. NextStages(Pipe(source.Task), Started),
            .. NextStages(Pipe(source.Task).Let(() => Job()), Started),
            .. NextStages(source.Task.Let(() => Job()), Started),
            .. StagesTakingLetValues(Pipe(source.Task).Let(() => Job()), Started),
            .. StagesTakingLetValues(1.Let(() => source.Task), Started),
            .. StagesTakingLetValues(1.Let(() => Job()).Let(() => source.Task), Started),
            new(source.Task.I(async _ => { Started(); await Task.Yield(); return 0; })),
        ];

        Assert.Equal(0, started);
        End(source, outcome);
        await AssertAllEnd(stages, outcome);
        Assert.Equal(outcome == TaskStatus.RanToCompletion ? stages.Length : 0, started);
    }

    [Fact]
    public async Task I_StageTakingAnything_GetsTheValueAndNotThePipe()
    {
        static string Describe(object value) => $"{value}";
        static Task<string> DescribeAsync(object value) => Task.FromResult($"{value}");

        var pipe = Pipe(Task.FromResult(5));
        Assert.Equal("5", await pipe.I(v => Describe(v)));
        Assert.Equal("5", await pipe.I(v => DescribeAsync(v)));

        var chain = 5.Let(() => Job());
        Assert.Equal("5", await chain.I(v => Describe(v)));
        Assert.Equal("5", await chain.I(v => DescribeAsync(v)));
    }

    [Fact]
    public async Task I_StageTakingTheTaskItself_GetsItWithoutWaiting()
    {
        // For example to add a timeout. The source never finishes, so waiting for it first would hang.
        var never = new TaskCompletionSource<int>().Task;
        var fallback = Task.FromResult(-1);

        Task<Task<int>>[] stages =
        [
            never.I(t => Task.WhenAny(t, fallback)),
            never.I(t => Pipe(Task.WhenAny(t, fallback))),
            never.I((t, ct) => Task.WhenAny(t, fallback)),
            Pipe(never).I(p => Task.WhenAny(p, fallback)),
        ];

        foreach (var stage in stages)
            Assert.Same(fallback, await stage.WaitAsync(Timeout));
    }

    [Fact]
    public async Task StageReturningATaskWithoutAResult_EndsAndFailsWithThatTask()
    {
        var work = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task[] stages = [.. StagesWith(_ => work.Task), .. StagesWith(_ => new ValueTask(work.Task))];

        Assert.All(stages, stage => Assert.False(stage.IsCompleted));
        work.SetException(new InvalidOperationException("boom"));
        foreach (var stage in stages)
            await Assert.ThrowsAsync<InvalidOperationException>(() => stage.WaitAsync(Timeout));

        static Task[] StagesWith<TResult>(Func<int, TResult> work) =>
        [
            Task.CompletedTask.I(_ => work(1)),
            default(ValueTask).I(_ => work(1)),
            Task.FromResult(1).I(v => work(v)),
            Pipe(Task.FromResult(1)).I(v => work(v)),
            Task.FromResult((1, 2)).I((a, b) => work(a + b)),
            Pipe(Task.FromResult((1, 2))).I((a, b) => work(a + b)),
            1.Let(() => Task.FromResult(2)).I((a, b) => work(a + b)),
            1.Let(() => Task.FromResult(2)).Let(() => Task.FromResult(3)).I((a, b, c) => work(a + b + c)),
        ];
    }

    // Like the ValueTasks of sockets and channels, this one can only be awaited once.
    private sealed class SingleUseSource : IValueTaskSource
    {
        private ManualResetValueTaskSourceCore<int> core;

        public static ValueTask NewValueTask()
        {
            var source = new SingleUseSource();
            source.core.SetResult(0);
            return new ValueTask(source, source.core.Version);
        }

        public void GetResult(short token)
        {
            core.GetResult(token);
            core.Reset();
        }

        public ValueTaskSourceStatus GetStatus(short token) => core.GetStatus(token);

        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
            core.OnCompleted(continuation, state, token, flags);
    }

    [Fact]
    public async Task ValueTask_ThatAStageHasWaitedFor_CanStillBeAwaited()
    {
        static ValueTask New() => SingleUseSource.NewValueTask();
        static async Task<int> AwaitAgain(ValueTask valueTask)
        {
            await valueTask;
            return 5;
        }

        await New().I(valueTask => valueTask.AsTask());
        Assert.Equal(5, await New().I(AwaitAgain));
        Assert.Equal(5, await New().I(valueTask => Pipe(AwaitAgain(valueTask))));
        Assert.Equal(5, await New().I((valueTask, ct) => AwaitAgain(valueTask)));
        Assert.Equal(5, await New().Let(AwaitAgain).I((_, value) => value));
        Assert.Equal(5, await New().Let(() => Task.FromResult(5)).I(async (valueTask, value) => { await valueTask; return value; }));
        Assert.Equal(5, await Pipe(Job()).I(_ => New()).I(AwaitAgain));
        await (await Pipe(Job()).I(_ => New()));
    }

    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task StageWithAPipeAsResult_EndsLikeThatPipe(TaskStatus outcome)
    {
        var source = NewSource();
        Case<Task>[] stages = [.. StagesWithAPipeAsResult().Select(stage => stage.Select(Task (add) => (Task<StructuredTask<int>>)add(() => Pipe(source.Task))))];

        Assert.All(stages, stage => Assert.False(stage.Value.IsCompleted));
        End(source, outcome);
        await AssertAllEnd(stages, outcome);
    }

    [Fact]
    public async Task Let_OnATask_TheNextStageFailsLikeThatTask()
    {
        // The functions ignore the source, so only the stage itself can notice that it failed.
        Task[] chains =
        [
            FailAsync().Let(() => Job()).I((_, a) => a),
            FailAsync().Let(_ => Job()).I((_, a) => a),
            FailAsync().Let(_ => Pipe(Job())).I((_, a) => a),
            FailAsync().Let((_, ct) => Job().WaitAsync(ct)).I((_, a) => a),
            FailAsync().Let(() => Job()).Let(() => Job()).I((_, a, b) => a + b),
            ((Task)FailAsync()).Let(() => Job()).I((_, a) => a),
            new ValueTask(FailAsync()).Let(() => Job()).I((_, a) => a),
            // These take the task itself. The next stage still has to wait for it.
            FailAsync().Let((Task<int> _) => Job()).I((_, a) => a),
            FailAsync().Let((Task<int> _) => Pipe(Job())).I((_, a) => a),
            FailAsync().Let((Task<int> _, CancellationToken ct) => Job()).I((_, a) => a),
        ];

        foreach (var chain in chains)
            await Assert.ThrowsAsync<InvalidOperationException>(() => chain.WaitAsync(Timeout));
    }

    [Fact]
    public void Let_OnATask_WithoutTakingItsResult_StartsRightAway()
    {
        var never = NewSource().Task;
        var started = 0;
        Task<int> Run() { started++; return Job(); }

        _ = never.Let(() => Run());
        _ = ((Task)never).Let(() => Run());
        _ = new ValueTask(never).Let(() => Run());
        _ = never.Let((Task<int> _) => Run());   // takes the task itself, for example to add a timeout
        Assert.Equal(4, started);
    }

    [Fact]
    public async Task Let_ReturningAChain_TakesTheResultOfThatChain()
    {
        static async Task AssertValue(int expected, Func<StructuredTask<int>> chain)
        {
            StructuredTask<int>[] values =
            [
                1.Let(_ => chain()).I((_, value) => value),
                Pipe(Job()).Let(_ => chain()).I((_, value) => value),
                1.Let(() => Job()).Let(_ => chain()).I((_, _, value) => value),
            ];
            foreach (var value in values)
                Assert.Equal(expected, await value);
        }

        await AssertValue(5, () => 2.Let(() => Task.FromResult(3)).I((a, b) => a + b));
        await AssertValue(9, () => 2.Let(() => Task.FromResult(3)).Let(() => Task.FromResult(4)).I((a, b, c) => a + b + c));
        // A value that no stage has taken is not part of the result.
        static StructuredDeferredTask<int, int> WithOpenValue() => 2.Let(() => Task.FromResult(3));
        Assert.Equal(2, await 1.Let(_ => WithOpenValue()).I((_, value) => value));
        Assert.Equal(2, await Pipe(Job()).Let(_ => WithOpenValue()).I((_, value) => value));
        Assert.Equal(2, await 1.Let(() => Job()).Let(_ => WithOpenValue()).I((_, _, value) => value));
    }

    // Once a stage has taken the values, the pipe is an ordinary one. So the stage around it passes on the result
    // of that pipe, and not the pipe itself.
    [Fact]
    public async Task I_ReturningAPipeWithoutOpenLetValues_PassesOnItsResult()
    {
        StructuredTask<int>[] stages =
        [
            1.I(v => v.Let(() => Task.FromResult(3)).I((a, b) => a + b)),
            Job().I((int v) => v.Let(() => Task.FromResult(3)).I((a, b) => a + b)),
            Pipe(Job()).I(v => v.Let(() => Task.FromResult(1)).Let(() => Task.FromResult(2)).I((a, b, c) => a + b + c)),
            Task.FromResult((1, 3)).I((x, y) => x.Let(() => Task.FromResult(y)).I((a, b) => a + b)),
            Pipe(Task.FromResult((1, 3))).I((x, y) => x.Let(() => Task.FromResult(y)).I((a, b) => a + b)),
        ];
        foreach (var stage in stages)
            Assert.Equal(40, await stage.I(sum => sum * 10));
    }

    [Fact]
    public async Task Let_ReturningAChain_PropagatesEveryFailure()
    {
        Task failingSource = 1.Let(_ => Pipe(FailAsync()).Let(() => Task.FromResult(99))).I((_, d) => d);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failingSource.WaitAsync(Timeout));

        // Joined only after it has failed: this must still report the failure and not a cancellation.
        var failingDeferred = 1.Let(_ => 2.Let(() => Task.FromException<int>(new InvalidOperationException("boom"))));
        await Task.Delay(50);
        Task joined = failingDeferred.I((_, d) => d);
        await Assert.ThrowsAsync<InvalidOperationException>(() => joined.WaitAsync(Timeout));
    }

    [Fact]
    public async Task Cancel_ReachesTheJobOfAPipeThatAStageHasReturned()
    {
        using var started = new SemaphoreSlim(0);
        StructuredTask<int> Inner() => 1.I(async (v, ct) =>
        {
            started.Release();
            await Task.Delay(System.Threading.Timeout.Infinite, ct);
            return v;
        });
        StructuredTask<int>[] pipes =
        [
            Job().I((int _) => Inner()),
            Pipe(Job()).I(_ => Inner()),
            Pipe(Task.FromResult((1, 2))).I((a, b) => Inner()),
            1.Let(_ => Inner()),
            Pipe(Job()).Let(_ => Inner()),
            1.Let(() => Job()).Let(_ => Inner()),
            1.Let(() => Job()).I((_, _) => Inner()),
            1.Let(() => Job()).Let(() => Job()).I((_, _, _) => Inner()),
            .. StagesWithAPipeAsResult().Select(stage => stage.Value(Inner).I(inner => inner)),
        ];
        foreach (var _ in pipes)
            Assert.True(await started.WaitAsync(Timeout));

        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
    }

    [Fact]
    public async Task Cancel_WhileTheOnlyTaskOfAPipeIsRunning_EndsThePipeAsCanceledAfterIt()
    {
        static async StructuredTask<int> Wait(Task<int> task) => await task;

        var work = NewSource();
        StructuredTask<int>[] pipes = [Pipe(work.Task), Wait(work.Task), 1.I(_ => Wait(work.Task)), work.Task.Let(() => Job())];

        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        Assert.All(pipes, pipe => Assert.False(((Task<int>)pipe).IsCompleted));
        work.SetResult(1);

        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
    }

    [Fact]
    public async Task Cancel_AfterTheEnd_KeepsTheResult()
    {
        StructuredTask<int>[] pipes = [Pipe(Job()), 1.I(_ => Job()), Job().I((int v) => v), Pipe(Job()).I(v => v)];

        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();

        await AssertAllEnd([.. pipes], TaskStatus.RanToCompletion);
    }

    [Fact]
    public async Task Cancel_WhileAStageIsStarting_StillWaitsForThatStage()
    {
        var running = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Pipe(Task.FromResult(1));

        // Cancels the pipe when the stage has been called, but its task is not awaited yet.
        Task<int> chain = first.I(_ => { first.CancellationTokenSource.Cancel(); return running.Task; });

        Assert.False(chain.IsCompleted);
        running.SetResult(2);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => chain.WaitAsync(Timeout));
    }
}
