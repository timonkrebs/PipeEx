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

    // The same for the type that Let and Await return. The declared type matters: without the I members,
    // these calls would compile, but use the I of PipeEx.
    private static Task[] NextStages(StructuredDeferredTask<int, int> chain, Action started) =>
    [
        chain.I(_ => { started(); return 0; }),
        chain.I(_ => { started(); return Task.CompletedTask; }),
        chain.I(_ => { started(); return Task.FromResult(0); }),
        chain.I(async _ => { started(); await Task.Yield(); return 0; }),
        chain.I(_ => { started(); return Pipe(Task.FromResult(0)); }),
    ];

    [Fact]
    public async Task I_StageIgnoringItsValue_WaitsForTheStageBefore()
    {
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        void Started() => Interlocked.Increment(ref started);

        Task[] stages =
        [
            .. NextStages(Pipe(gate.Task), Started),
            .. NextStages(Pipe(gate.Task).Let(() => Task.FromResult(1)).Await((a, b) => a + b), Started),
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
            .. NextStages(1.Let(() => FailAsync()).Await((a, b) => a + b), Started),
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

        var chain = 2.Let(() => Task.FromResult(3)).Await((a, b) => a + b);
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

        Task<Task<int>> fromTask = never.I(t => Task.WhenAny(t, fallback));
        Task<Task<int>> fromPipe = Pipe(never).I(p => Task.WhenAny(p, fallback));

        Assert.Same(fallback, await fromTask.WaitAsync(Timeout));
        Assert.Same(fallback, await fromPipe.WaitAsync(Timeout));
    }

    [Fact]
    public async Task StageReturningAPlainTask_EndsAndFailsWithThatTask()
    {
        var work = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task Work(int value) => work.Task;

        Task[] stages =
        [
            Task.FromResult(1).I(v => Work(v)),
            Pipe(Task.FromResult(1)).I(v => Work(v)),
            Task.FromResult((1, 2)).I((a, b) => Work(a + b)),
            Pipe(Task.FromResult((1, 2))).I((a, b) => Work(a + b)),
            1.Let(() => Task.FromResult(2)).Await((a, b) => Work(a + b)),
            1.Let(() => Task.FromResult(2)).Let(() => Task.FromResult(3)).Await((a, b, c) => Work(a + b + c)),
        ];

        Assert.All(stages, stage => Assert.False(stage.IsCompleted));
        work.SetException(new InvalidOperationException("boom"));
        foreach (var stage in stages)
            await Assert.ThrowsAsync<InvalidOperationException>(() => stage.WaitAsync(Timeout));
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
    public async Task Await_WithATaskOrAPipeAsResult_PassesItOn()
    {
        var chain = 1.Let(() => Task.FromResult(2));

        Assert.Equal(3, await await chain.Await((a, b) => Task.FromResult(a + b)));
        Assert.Equal(3, await await chain.Await((a, b) => Pipe(Task.FromResult(a + b))));
        Assert.Equal(3, await chain.Await((a, b) => Task.FromResult(a + b)).I(sum => sum));
        Assert.Equal(3, await chain.Await((a, b) => Pipe(Task.FromResult(a + b))).I(sum => sum));
    }

    [Fact]
    public async Task Let_OnATask_AwaitPropagatesTheFailureOfThatTask()
    {
        // The projections ignore the source, so only Await itself can notice that it failed.
        Task[] chains =
        [
            FailAsync().Let(() => Job()).Await((_, a) => a),
            FailAsync().Let(_ => Job()).Await((_, a) => a),
            FailAsync().Let(_ => Pipe(Job())).Await((_, a) => a),
            FailAsync().Let((_, ct) => Job().WaitAsync(ct)).Await((_, a) => a),
            FailAsync().Let(() => Job()).Let(() => Job()).Await((_, a, b) => a + b),
        ];

        foreach (var chain in chains)
            await Assert.ThrowsAsync<InvalidOperationException>(() => chain.WaitAsync(Timeout));
    }

    [Fact]
    public async Task Let_ReturningAChain_TakesTheResultOfThatChain()
    {
        static async Task AssertValue(int expected, Func<StructuredTask<int>> chain)
        {
            StructuredTask<int>[] values =
            [
                1.Let(_ => chain()).Await((_, value) => value),
                Pipe(Job()).Let(_ => chain()).Await((_, value) => value),
                1.Let(() => Job()).Let(_ => chain()).Await((_, _, value) => value),
            ];
            foreach (var value in values)
                Assert.Equal(expected, await value);
        }

        await AssertValue(5, () => 2.Let(() => Task.FromResult(3)).Await((a, b) => a + b));
        await AssertValue(9, () => 2.Let(() => Task.FromResult(3)).Let(() => Task.FromResult(4)).Await((a, b, c) => a + b + c));
        // A value that no Await joins is not part of the result.
        static StructuredDeferredTask<int, int> NotJoined() => 2.Let(() => Task.FromResult(3));
        Assert.Equal(2, await 1.Let(_ => NotJoined()).Await((_, value) => value));
        Assert.Equal(2, await Pipe(Job()).Let(_ => NotJoined()).Await((_, value) => value));
        Assert.Equal(2, await 1.Let(() => Job()).Let(_ => NotJoined()).Await((_, _, value) => value));
    }

    // After an Await, a pipe is an ordinary one, so a stage passes on its result and not the pipe itself.
    [Fact]
    public async Task I_ReturningAPipeAfterAwait_PassesOnItsResult()
    {
        StructuredTask<int>[] stages =
        [
            1.I(v => v.Let(() => Task.FromResult(3)).Await((a, b) => a + b)),
            Job().I(v => v.Let(() => Task.FromResult(3)).Await((a, b) => a + b)),
            Pipe(Job()).I(v => v.Let(() => Task.FromResult(1)).Let(() => Task.FromResult(2)).Await((a, b, c) => a + b + c)),
            Task.FromResult((1, 3)).I((x, y) => x.Let(() => Task.FromResult(y)).Await((a, b) => a + b)),
            Pipe(Task.FromResult((1, 3))).I((x, y) => x.Let(() => Task.FromResult(y)).Await((a, b) => a + b)),
        ];
        foreach (var stage in stages)
            Assert.Equal(40, await stage.I(sum => sum * 10));
    }

    [Fact]
    public async Task Let_ReturningAChain_PropagatesEveryFailure()
    {
        Task failingSource = 1.Let(_ => Pipe(FailAsync()).Let(() => Task.FromResult(99))).Await((_, d) => d);
        await Assert.ThrowsAsync<InvalidOperationException>(() => failingSource.WaitAsync(Timeout));

        // Joined only after it has failed: this must still report the failure and not a cancellation.
        var failingDeferred = 1.Let(_ => 2.Let(() => Task.FromException<int>(new InvalidOperationException("boom"))));
        await Task.Delay(50);
        Task joined = failingDeferred.Await((_, d) => d);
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
            chain.Await((_, _) => Cancel(chain)),
            longChain.Await((_, _, _) => Cancel(longChain)),
        ], TaskStatus.Canceled);
    }
}
