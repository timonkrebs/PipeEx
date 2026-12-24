using System.Threading.Tasks.Sources;
using PipeEx;
using PipeEx.StructuredConcurrency;

// Outside the PipeEx namespace on purpose, like the code that uses the packages
// (see StructuredConcurrencyOverloadResolutionTests).
namespace Consumer.Tests;

// A stage must not start before the one before it has finished, and it must not be left running, or its
// failure gets lost. A function that ignores its value is the difficult case: it fits the task just as well
// as the result of the task, and with both packages imported it fits the I of PipeEx too.
public class StructuredConcurrencyAwaitedStagesTests : StructuredConcurrencyTestBase
{
    // One stage for each kind of function. All of them ignore their value.
    private static Task[] NextStages(StructuredTask<int> pipe, Action started) =>
    [
        pipe.I(_ => { started(); return 0; }),
        pipe.I(_ => { started(); return Task.CompletedTask; }),
        pipe.I(_ => { started(); return Task.FromResult(0); }),
        pipe.I(async _ => { started(); await Task.Yield(); return 0; }),
        pipe.I(_ => { started(); return Pipe(Task.FromResult(0)); }),
    ];

    // The same for the type that Let returns. The declared type matters: without the I members, these calls
    // would compile, but use the I of PipeEx.
    private static Task[] NextStages(StructuredDeferredTask<int, int> chain, Action started) =>
    [
        chain.I(_ => { started(); return 0; }),
        chain.I(_ => { started(); return Task.CompletedTask; }),
        chain.I(_ => { started(); return Task.FromResult(0); }),
        chain.I(async _ => { started(); await Task.Yield(); return 0; }),
        chain.I(_ => { started(); return Pipe(Task.FromResult(0)); }),
    ];

    // Stages that take the values of the Lets, too, but ignore everything.
    private static Task[] StagesTakingLetValues(StructuredDeferredTask<int, int> chain, Action started) =>
    [
        chain.I((_, _) => { started(); return 0; }),
        chain.I((_, _) => { started(); return Task.CompletedTask; }),
        chain.I((_, _) => { started(); return Task.FromResult(0); }),
        chain.I(async (_, _) => { started(); await Task.Yield(); return 0; }),
        chain.I((_, _) => { started(); return Pipe(Task.FromResult(0)); }),
        chain.I((_, _, ct) => { started(); return Task.FromResult(0); }),
    ];

    private static Task[] StagesTakingLetValues(StructuredDeferredTask<int, int, int> chain, Action started) =>
    [
        chain.I((_, _, _) => { started(); return 0; }),
        chain.I((_, _, _) => { started(); return Task.CompletedTask; }),
        chain.I((_, _, _) => { started(); return Task.FromResult(0); }),
        chain.I(async (_, _, _) => { started(); await Task.Yield(); return 0; }),
        chain.I((_, _, _) => { started(); return Pipe(Task.FromResult(0)); }),
        chain.I((_, _, _, ct) => { started(); return Task.FromResult(0); }),
    ];

    // Everything that has to wait for the task that the pipe starts with. A task without a result has nothing to
    // pass on. All that a function can get is the task itself, once it has ended.
    private static Task[] FunctionsAfterATask(Task<int> task, Action started, bool cancel = false)
    {
        Task plainTask = task;
        ValueTask NewValueTask() => new(task);
        Task<int> Run() { started(); return Job(); }
        Task Started<T>(StructuredTask<T> pipe)
        {
            if (cancel) pipe.CancellationTokenSource.Cancel();
            return pipe;
        }

        return
        [
            Started(task.I((int _) => Run())),
            Started(task.I((int _) => Pipe(Run()))),
            Started(task.I((_, ct) => Run())),
            Started(task.Let(_ => Run())),
            Started(task.Let(_ => Pipe(Run()))),
            Started(task.Let((_, ct) => Run())),
            Started(plainTask.I(_ => { started(); return 5; })),
            Started(plainTask.I(_ => (Task)Run())),
            Started(plainTask.I(_ => new ValueTask(Run()))),
            Started(plainTask.I(_ => Run())),
            Started(plainTask.I(_ => Pipe(Run()))),
            Started(plainTask.I((_, ct) => Run())),
            Started(plainTask.Let(_ => Run())),
            Started(plainTask.Let(_ => Pipe(Run()))),
            Started(plainTask.Let((_, ct) => Run())),
            Started(NewValueTask().I(_ => { started(); return 5; })),
            Started(NewValueTask().I(_ => (Task)Run())),
            Started(NewValueTask().I(_ => Run())),
            Started(NewValueTask().Let(_ => Run())),
        ];
    }

    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task FunctionAfterATask_RunsOnlyOnceThatTaskHasSucceeded(TaskStatus outcome)
    {
        var source = NewSource();
        var started = 0;
        var pipes = FunctionsAfterATask(source.Task, () => Interlocked.Increment(ref started));

        Assert.Equal(0, started);
        End(source, outcome);
        await AssertAllEnd(pipes, outcome);
        Assert.Equal(outcome == TaskStatus.RanToCompletion ? pipes.Length : 0, started);
    }

    [Fact]
    public async Task FunctionAfterATask_PipeCancelledInTheMeantime_DoesNotRun()
    {
        var source = NewSource();
        var started = 0;
        var pipes = FunctionsAfterATask(source.Task, () => Interlocked.Increment(ref started), cancel: true);

        End(source, TaskStatus.RanToCompletion);
        await AssertAllEnd(pipes, TaskStatus.Canceled);
        Assert.Equal(0, started);
    }

    [Fact]
    public async Task FunctionAfterATaskWithoutAResult_PassesOnItsOwnResult()
    {
        var task = Task.CompletedTask;
        var valueTask = default(ValueTask);
        StructuredTask<int>[] stages =
        [
            task.I(_ => 21),
            task.I(_ => Task.FromResult(21)),
            task.I(async _ => { await Task.Yield(); return 21; }),
            task.I(_ => Pipe(Task.FromResult(21))),
            task.I((_, ct) => Task.FromResult(21)),
            valueTask.I(_ => 21),
            valueTask.I(_ => Task.FromResult(21)),
            valueTask.I(async _ => { await Task.Yield(); return 21; }),
            valueTask.I(_ => Pipe(Task.FromResult(21))),
            valueTask.I((_, ct) => Task.FromResult(21)),
        ];
        foreach (var stage in stages)
            Assert.Equal(42, await stage.I(v => v * 2));
    }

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

    [Fact]
    public async Task I_StageIgnoringItsValue_WaitsForTheStageBefore()
    {
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        void Started() => Interlocked.Increment(ref started);

        Task[] stages =
        [
            .. NextStages(Pipe(gate.Task), Started),
            .. NextStages(Pipe(gate.Task).Let(() => Job()), Started),
            .. NextStages(gate.Task.Let(() => Job()), Started),
            .. StagesTakingLetValues(Pipe(gate.Task).Let(() => Job()), Started),
            .. StagesTakingLetValues(1.Let(() => gate.Task), Started),
            .. StagesTakingLetValues(1.Let(() => Job()).Let(() => gate.Task), Started),
        ];

        Assert.Equal(0, started);
        gate.SetResult(5);
        await Task.WhenAll(stages).WaitAsync(Timeout);
        Assert.Equal(stages.Length, started);
    }

    [Fact]
    public async Task I_StageIgnoringItsValue_PropagatesTheFailureBefore()
    {
        var started = 0;
        void Started() => Interlocked.Increment(ref started);

        Task[] stages =
        [
            .. NextStages(Pipe(FailAsync()), Started),
            .. NextStages(Pipe(FailAsync()).Let(() => Job()), Started),
            .. StagesTakingLetValues(Pipe(FailAsync()).Let(() => Job()), Started),
            .. StagesTakingLetValues(1.Let(() => FailAsync()), Started),
            .. StagesTakingLetValues(1.Let(() => Job()).Let(() => FailAsync()), Started),
        ];

        foreach (var stage in stages)
            await Assert.ThrowsAsync<InvalidOperationException>(() => stage.WaitAsync(Timeout));
        Assert.Equal(0, started);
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
    public async Task I_AsyncStageIgnoringItsValue_WaitsForTheTask()
    {
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = false;

        Task stage = gate.Task.I(async _ => { started = true; await Task.Yield(); return 0; });
        Task afterFailure = FailAsync().I(async _ => { await Task.Yield(); return 0; });

        Assert.False(started);
        gate.SetResult(5);
        await stage.WaitAsync(Timeout);
        Assert.True(started);
        await Assert.ThrowsAsync<InvalidOperationException>(() => afterFailure.WaitAsync(Timeout));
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
        Task[] stages = [.. StagesWithAPipeAsResult().Select(stage => stage(() => Pipe(source.Task)))];

        Assert.All(stages, stage => Assert.False(stage.IsCompleted));
        End(source, outcome);
        await AssertAllEnd(stages, outcome);
    }

    [Fact]
    public async Task I_TakingLetValues_PassesOnTheResultOfItsFunction()
    {
        var one = 1.Let(() => Task.FromResult(20));
        var two = 1.Let(() => Task.FromResult(4)).Let(() => Task.FromResult(16));
        StructuredTask<int>[] sums =
        [
            one.I((a, b) => a + b),
            one.I((a, b) => Task.FromResult(a + b)),
            one.I(async (a, b) => { await Task.Yield(); return a + b; }),
            one.I((a, b) => Pipe(Task.FromResult(a + b))),
            one.I((a, b, ct) => Task.FromResult(a + b)),
            two.I((a, b, c) => a + b + c),
            two.I((a, b, c) => Task.FromResult(a + b + c)),
            two.I(async (a, b, c) => { await Task.Yield(); return a + b + c; }),
            two.I((a, b, c) => Pipe(Task.FromResult(a + b + c))),
            two.I((a, b, c, ct) => Task.FromResult(a + b + c)),
        ];
        foreach (var sum in sums)
            Assert.Equal(42, await sum.I(v => v * 2));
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
        ];

        foreach (var chain in chains)
            await Assert.ThrowsAsync<InvalidOperationException>(() => chain.WaitAsync(Timeout));
    }

    [Fact]
    public async Task Let_OnATask_PassesOnItsResult()
    {
        var task = Task.FromResult(20);
        StructuredTask<int>[] sums =
        [
            task.Let(() => Task.FromResult(22)).I((a, b) => a + b),
            task.Let(v => Task.FromResult(v + 2)).I((a, b) => a + b),
            task.Let(async v => { await Task.Yield(); return v + 2; }).I((a, b) => a + b),
            task.Let(v => Pipe(Task.FromResult(v + 2))).I((a, b) => a + b),
            task.Let((v, ct) => Task.FromResult(v + 2).WaitAsync(ct)).I((a, b) => a + b),
            task.Let(v => Task.FromResult(v - 10)).Let(v => Task.FromResult(v - 8)).I((a, b, c) => a + b + c),
        ];
        foreach (var sum in sums)
            Assert.Equal(42, await sum);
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
        var started = 0;
        StructuredTask<int> Inner() => 1.I(async (v, ct) =>
        {
            Interlocked.Increment(ref started);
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
            .. StagesWithAPipeAsResult().Select(stage => stage(Inner).I(inner => inner)),
        ];
        for (var i = 0; i < 1000 && Volatile.Read(ref started) < pipes.Length; i++)
            await Task.Delay(10);
        Assert.Equal(pipes.Length, started);

        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
    }

    [Fact]
    public async Task Cancel_BeforeAStageHasStarted_DoesNotStartIt()
    {
        var source = NewSource();
        async Task<(int, int)> Pair() { var v = await source.Task; return (v, v); }
        // A stage of your own. It decides itself whether it observes a cancellation at its end.
        StructuredTask<int> OwnStage() => new(source.Task, Pipe(Job()));
        var started = 0;
        int Start() => Interlocked.Increment(ref started);
        StructuredTask<int>[] pipes =
        [
            source.Task.I((int _) => Start()),
            source.Task.I((int _) => Task.FromResult(Start())),
            source.Task.I((int _) => Pipe(Task.FromResult(Start()))),
            source.Task.I((int _, CancellationToken ct) => Task.FromResult(Start())),
            Pair().I((a, b) => Start()),
            Pair().I((a, b) => Task.FromResult(Start())),
            Pair().I((a, b) => Pipe(Task.FromResult(Start()))),
            Pair().I((a, b, ct) => Task.FromResult(Start())),
            OwnStage().I(_ => Start()),
            OwnStage().I(_ => Task.FromResult(Start())),
            OwnStage().I(_ => Pipe(Task.FromResult(Start()))),
            OwnStage().I((_, ct) => Task.FromResult(Start())),
        ];

        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        source.SetResult(1);

        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
        Assert.Equal(0, started);
    }

    [Fact]
    public async Task Cancel_WhileTheOnlyTaskOfAPipeIsRunning_EndsThePipeAsCanceledAfterIt()
    {
        static async StructuredTask<int> Wait(Task<int> task) => await task;

        var work = NewSource();
        StructuredTask<int>[] pipes =
        [
            Pipe(work.Task),
            Wait(work.Task),
            1.I(_ => work.Task),
            1.I((_, ct) => work.Task),
            1.I(_ => Pipe(work.Task)),
            1.I(_ => Wait(work.Task)),
            (1, 2).I((a, b) => work.Task),
            Job().I((int _) => work.Task),
            Job().I((int _, CancellationToken ct) => work.Task),
            Job().I((int _) => Pipe(work.Task)),
        ];
        var let = work.Task.Let(() => Job());

        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        let.CancellationTokenSource.Cancel();
        Task[] ends = [.. pipes, let];
        Assert.All(ends, end => Assert.False(end.IsCompleted));
        work.SetResult(1);

        await AssertAllEnd(ends, TaskStatus.Canceled);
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

    [Fact]
    public async Task Cancel_WhileASynchronousFunctionRuns_EndsAsCanceled()
    {
        static int Cancel(StructuredTask pipe)
        {
            pipe.CancellationTokenSource.Cancel();
            return 0;
        }

        var pipe = Pipe(Job());
        var chain = 1.Let(() => Job());
        var longChain = 1.Let(() => Job()).Let(() => Job());
        await AssertAllEnd(
        [
            pipe.I(_ => Cancel(pipe)),
            chain.I((_, _) => Cancel(chain)),
            longChain.I((_, _, _) => Cancel(longChain)),
        ], TaskStatus.Canceled);
    }
}
