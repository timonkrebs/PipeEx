using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using PipeEx;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// What applies to every stage and every Let value. Each test goes through all overloads.
public class StructuredConcurrencyStageTests : StructuredConcurrencyTestBase
{
    private static readonly Case<Stage>[] AllStages = [.. Stages, .. SynchronousStages, .. StagesThatDoNotWait];

    // Adds every stage that has to wait to a pipe of its own. started gets the code of each one whose function runs.
    private static Case<StructuredTask<int>>[] AddAll(Func<StructuredTask<int>> pipe, ConcurrentQueue<string> started) =>
        [.. Stages.Concat(SynchronousStages).Select(stage => stage.Select(add => add(pipe(), (_, _) => { started.Enqueue(stage.Code); return Job(); })))];

    [Fact]
    public Task Stage_PassesOnTheResultOfItsFunction() =>
        Assert.AllAsync(Add(AllStages, () => Pipe(Job()), (v, _) => Task.FromResult(v + 41)), async pipe =>
        {
            // Nothing is deferred: without anything to wait for, the pipe has ended when the call returns.
            Assert.True(pipe.Value.AsTask().IsCompleted);
            Assert.Equal(42, await pipe.Value);
        });

    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task Stage_RunsOnlyOnceTheOneBeforeItHasSucceeded(TaskStatus outcome)
    {
        var source = NewSource();
        var started = new ConcurrentQueue<string>();
        var pipes = AddAll(() => Pipe(source.Task), started);

        Assert.Empty(started);
        End(source, outcome);
        await AssertAllEnd(pipes, outcome);
        Assert.Equal(outcome == TaskStatus.RanToCompletion ? pipes.Select(pipe => pipe.Code).Order() : [], started.Order());
        AssertNotCancelled(pipes);
    }

    [Fact]
    public async Task StageThatDoesNotWait_StartsRightAwayButStillFailsWithTheSource()
    {
        var source = NewSource();
        var started = 0;
        var pipes = Add(StagesThatDoNotWait, () => Pipe(source.Task), (_, _) => { started++; return Job(); });

        Assert.Equal(pipes.Length, started);
        End(source, TaskStatus.Faulted);
        await AssertAllEnd(pipes.Where(pipe => pipe.Code.StartsWith("(pipe")), TaskStatus.Faulted);
    }

    // Nothing surfaces at the call, even if a function throws right away. Otherwise nobody could wait for the stages before it.
    [Fact]
    public async Task Stage_EndsThePipeLikeItsFunction()
    {
        await AssertEnds(TaskStatus.Faulted, (_, _) => throw new InvalidOperationException());
        await AssertEnds(TaskStatus.Faulted, (_, _) => Task.FromException<int>(new InvalidOperationException()));
        await AssertEnds(TaskStatus.Canceled, (_, _) => throw new OperationCanceledException());
        await AssertEnds(TaskStatus.Canceled, (_, _) => Task.FromCanceled<int>(new CancellationToken(true)));

        static async Task AssertEnds(TaskStatus expected, Func<int, CancellationToken, Task<int>> job)
        {
            var pipes = Add(AllStages, () => Pipe(Job()), job);
            await AssertAllEnd(pipes, expected);
            AssertNotCancelled(pipes);
        }
    }

    // A stage can also be cancelled by a timeout of its own. That does not cancel others that share the pipe.
    private static void AssertNotCancelled(Case<StructuredTask<int>>[] pipes) =>
        Assert.All(pipes, pipe => Assert.False(pipe.Value.CancellationTokenSource.IsCancellationRequested));

    [Fact]
    public async Task IfMoreThanOnePartFails_ThePipeFailsWithTheFirstOneInTheOrderOfTheChain()
    {
        static Task<int> Fail(string message) => Task.FromException<int>(new TimeoutException(message));
        static async Task AssertFails(string expected, Task<int> pipe) =>
            Assert.Equal(expected, (await Assert.ThrowsAsync<TimeoutException>(() => pipe.WaitAsync(Timeout))).Message);

        await AssertFails("source", Fail("source").Let(() => Fail("value")).I((v, _) => v));
        await AssertFails("source", Fail("source").Let(() => Fail("value 1")).Let(() => Fail("value 2")).I((v, _, _) => v));
        await AssertFails("value 1", 1.Let(() => Fail("value 1")).Let(() => Fail("value 2")).I((v, _, _) => v));
        await AssertFails("value 1", 1.Let(() => Fail("value 1")).Let(() => Fail("value 2")));
        await AssertFails("stage", 1.Let(() => Fail("value 1")).I(_ => Fail("stage")));
        // It ends as soon as it gets to a failure, but not before.
        await AssertFails("stage", 1.Let(() => NewSource().Task).I(_ => Fail("stage")));
        Assert.False(1.Let(() => Fail("value")).I(_ => NewSource().Task).AsTask().IsCompleted);
        var value = NewSource();
        var pipe = 1.Let(() => value.Task).Let(() => Fail("value 2"));
        Assert.False(pipe.AsTask().IsCompleted);
        value.SetResult(1);
        await AssertFails("value 2", pipe);
    }

    [Fact]
    public async Task Cancel_BeforeAStageHasStarted_DoesNotStartIt()
    {
        var source = NewSource();
        var started = new ConcurrentQueue<string>();
        var pipes = AddAll(() => Pipe(source.Task), started);

        foreach (var pipe in pipes)
            pipe.Value.CancellationTokenSource.Cancel();
        Assert.All(pipes, pipe => Assert.False(pipe.Value.AsTask().IsCompleted));
        source.SetResult(1);

        await AssertAllEnd(pipes, TaskStatus.Canceled);
        Assert.Empty(started);
    }

    [Fact]
    public async Task StageOnACancelledPipe_DoesNotStart()
    {
        var pipe = Pipe(Job());
        pipe.CancellationTokenSource.Cancel();
        await AssertAllEnd(Add(OnThePipe(AllStages), () => pipe, (_, _) => throw new InvalidOperationException()), TaskStatus.Canceled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_WhileAStageIsRunning_InterruptsItOnlyThroughTheToken(bool fromOutside)
    {
        using var outside = new CancellationTokenSource();
        using var started = new SemaphoreSlim(0);
        var work = NewSource();
        var pipes = Add(fromOutside ? OnThePipe(Stages) : [.. Stages, .. StagesThatDoNotWait], () => new(Job(), outside.Token), (_, ct) =>
        {
            started.Release();
            return work.Task.WaitAsync(ct);
        });
        foreach (var _ in pipes)
            Assert.True(await started.WaitAsync(Timeout));

        if (fromOutside)
            outside.Cancel();
        else
            Assert.All(pipes, pipe => pipe.Value.CancellationTokenSource.Cancel());

        await AssertAllEnd(pipes.Where(pipe => !pipe.Code.Contains("default")), TaskStatus.Canceled);
        Assert.All(pipes.Where(pipe => pipe.Code.Contains("default")), pipe => Assert.False(pipe.Value.AsTask().IsCompleted));
        work.SetResult(1);
        await AssertAllEnd(pipes, TaskStatus.Canceled);
    }

    [Fact]
    public async Task Cancel_WhileASynchronousFunctionRuns_EndsThePipeAsCancelled()
    {
        var source = NewSource();
        Case<StructuredTask<int>>[] pipes = [.. SynchronousStages.Select(stage => stage.Select(add =>
        {
            StructuredTask<int> pipe = null!;
            return pipe = add(Pipe(source.Task), (_, _) => { pipe.CancellationTokenSource.Cancel(); return Job(); });
        }))];

        source.SetResult(1);
        await AssertAllEnd(pipes, TaskStatus.Canceled);
    }

    [Fact]
    public async Task StageReturningATaskWithoutAResult_EndsAndFailsWithThatTask()
    {
        var work = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task[] stages = [.. StagesWith(_ => work.Task), .. StagesWith(_ => new ValueTask(work.Task))];

        Assert.All(stages, stage => Assert.False(stage.IsCompleted));
        work.SetException(new InvalidOperationException("boom"));
        await AssertAllEnd(stages, TaskStatus.Faulted);

        static Task[] StagesWith<TResult>(Func<int, TResult> work) =>
        [
            Pipe(Job()).I(v => work(v)),
            Pipe(Task.FromResult((1, 2))).I((a, b) => work(a + b)),
            1.Let(() => Job()).I((a, b) => work(a + b)),
            1.Let(() => Job()).Let(() => Job()).I((a, b, c) => work(a + b + c)),
            Job().I(v => work(v)),
            Task.FromResult((1, 2)).I((a, b) => work(a + b)),
            new ValueTask<int>(1).I(v => work(v)),
            new ValueTask<(int, int)>((1, 2)).I((a, b) => work(a + b)),
            Task.CompletedTask.I(_ => work(1)),
            default(ValueTask).I(_ => work(1)),
        ];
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
    public async Task ValueTask_ThatAStageHasWaitedFor_CanStillBeAwaited()
    {
        await New().I(valueTask => valueTask.AsTask());
        Assert.Equal(5, await New().I(AwaitAgain));
        Assert.Equal(5, await New().I(valueTask => Pipe(AwaitAgain(valueTask))));
        Assert.Equal(5, await New().I((valueTask, ct) => AwaitAgain(valueTask)));
        Assert.Equal(5, await New().Let(AwaitAgain).I((_, value) => value));
        Assert.Equal(5, await New().Let(() => Task.FromResult(5)).I(async (valueTask, value) => { await valueTask; return value; }));
        Assert.Equal(5, await Pipe(Job()).I(_ => New()).I(AwaitAgain));
        await (await Pipe(Job()).I(_ => New()));

        static async Task<int> AwaitAgain(ValueTask valueTask)
        {
            await valueTask;
            return 5;
        }

        // Like most ValueTasks that had to wait for something, this one can only be awaited once.
        static ValueTask New()
        {
            var channel = Channel.CreateBounded<int>(1);
            channel.Writer.TryWrite(1);
            var waiting = channel.Writer.WriteAsync(2);
            channel.Reader.TryRead(out _);
            return waiting;
        }
    }

    [Fact]
    public async Task AsyncMethodThatReturnsAPipe_CanAwaitAnything()
    {
        static async StructuredTask<int> Run()
        {
            await default(MinimalAwaitable);
            return 5;
        }
        Assert.Equal(5, await Run().AsTask().WaitAsync(Timeout));
    }

    // Most awaitables also implement ICriticalNotifyCompletion.
    private readonly struct MinimalAwaitable : INotifyCompletion
    {
        public MinimalAwaitable GetAwaiter() => this;
        public bool IsCompleted => false;
        public void GetResult() { }
        public void OnCompleted(Action continuation) => Task.Run(continuation);
    }
}
