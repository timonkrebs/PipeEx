using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using PipeEx;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// What applies to every stage and every Let value. Each test goes through all overloads.
public class StructuredConcurrencyStageTests : StructuredConcurrencyTestBase
{
    [Fact]
    public Task Stage_PassesOnTheResultOfItsFunction() =>
        Assert.AllAsync(Add([.. Stages, .. SynchronousStages, .. StagesThatDoNotWait], () => Pipe(Job()), (v, _) => Task.FromResult(v + 41)),
            async pipe => Assert.Equal(42, await pipe.Value));

    // Adds every stage that has to wait to a pipe of its own. started gets the code of each one whose function runs.
    private static Case<StructuredTask<int>>[] AddAll(Func<StructuredTask<int>> pipe, ConcurrentQueue<string> started) =>
        [.. Stages.Concat(SynchronousStages).Select(stage => stage.Select(add => add(pipe(), (_, _) => { started.Enqueue(stage.Code); return Job(); })))];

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
    }

    [Fact]
    public Task Stage_FailsThePipeIfItsFunctionFails()
    {
        return Assert.AllAsync([.. Stages, .. SynchronousStages, .. StagesThatDoNotWait], async stage =>
        {
            await AssertFails(stage.Value, (_, _) => throw new TimeoutException());
            await AssertFails(stage.Value, (_, _) => Task.FromException<int>(new TimeoutException()));
        });

        static async Task AssertFails(Stage add, Func<int, CancellationToken, Task<int>> job)
        {
            var pipe = Pipe(Job());
            await Assert.ThrowsAsync<TimeoutException>(async () => await add(pipe, job));
            Assert.False(pipe.CancellationTokenSource.IsCancellationRequested);
        }
    }

    [Fact]
    public async Task FirstStage_ThatThrows()
    {
        static Task<int> Throw(int _) => throw new TimeoutException();

        // The function belongs to the pipe, so the call does not throw.
        Task[] pipes = [1.I(Throw), 1.I((v, ct) => Throw(v)), (1, 2).I((a, b) => Throw(a)), (1, 2).I((a, b, ct) => Throw(a))];
        await Assert.AllAsync(pipes, pipe => Assert.ThrowsAsync<TimeoutException>(() => pipe));

        // Here, the function is what creates the pipe, or it runs alongside the pipe.
        Case<Func<object>>[] calls =
        [
            new(() => 1.I(v => Pipe(Throw(v)))),
            new(() => (1, 2).I((a, b) => Pipe(Throw(a)))),
            new(() => 1.Let(() => Throw(1))),
            new(() => 1.Let(Throw)),
            new(() => 1.Let((v, ct) => Throw(v))),
            new(() => 1.Let(v => Pipe(Throw(v)))),
        ];
        Assert.All(calls, call => Assert.Throws<TimeoutException>(call.Value));
    }

    [Fact]
    public async Task IfMoreThanOnePartFails_ThePipeFailsWithTheFirstOne()
    {
        static Task<int> Fail(string message) => Task.FromException<int>(new TimeoutException(message));
        static async Task AssertFails(string expected, StructuredTask<int> pipe) =>
            Assert.Equal(expected, (await Assert.ThrowsAsync<TimeoutException>(() => pipe)).Message);

        await AssertFails("source", Fail("source").Let(() => Fail("value")).I((v, _) => v));
        await AssertFails("source", Fail("source").Let(() => Fail("value 1")).Let(() => Fail("value 2")).I((v, _, _) => v));
        await AssertFails("value 1", 1.Let(() => Fail("value 1")).Let(() => Fail("value 2")).I((v, _, _) => v));
        await AssertFails("value 1", 1.Let(() => Fail("value 1")).Let(() => Fail("value 2")));
        await AssertFails("stage", 1.Let(() => Fail("value 1")).I(_ => Fail("stage")));
    }

    [Fact]
    public async Task Cancel_BeforeAStageHasStarted_DoesNotStartIt()
    {
        var source = NewSource();
        var started = new ConcurrentQueue<string>();
        // They follow a stage of your own, which does not observe the cancellation itself.
        var pipes = AddAll(() => new(source.Task, Pipe(Job())), started);

        foreach (var pipe in pipes)
            pipe.Value.CancellationTokenSource.Cancel();
        source.SetResult(1);

        await AssertAllEnd(pipes, TaskStatus.Canceled);
        Assert.Empty(started);
    }

    [Fact]
    public async Task Cancel_WhileAStageIsRunning_InterruptsItOnlyThroughTheToken()
    {
        Case<Stage>[] stages = [.. Stages, .. StagesThatDoNotWait];
        var work = NewSource();
        var tokens = new ConcurrentDictionary<string, CancellationToken>();
        using var started = new SemaphoreSlim(0);
        Case<StructuredTask<int>>[] pipes = [.. stages.Select(stage => stage.Select(add => add(Pipe(Job()), (_, ct) =>
        {
            tokens[stage.Code] = ct;
            started.Release();
            return work.Task.WaitAsync(ct);
        })))];
        foreach (var _ in pipes)
            Assert.True(await started.WaitAsync(Timeout));

        foreach (var pipe in pipes)
            pipe.Value.CancellationTokenSource.Cancel();
        Assert.All(pipes, pipe =>
        {
            if (pipe.Code.Contains("ct)"))
                Assert.Equal(pipe.Value.CancellationTokenSource.Token, tokens[pipe.Code]);
            else
                Assert.False(((Task<int>)pipe.Value).IsCompleted);
        });
        work.SetResult(1);

        await AssertAllEnd(pipes, TaskStatus.Canceled);
    }

    [Fact]
    public async Task Cancel_WhileASynchronousFunctionRuns_EndsThePipeAsCanceled()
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
    public async Task StageOnACancelledPipe_DoesNotRunItsFunction()
    {
        static Task<int> Run() => throw new InvalidOperationException("The function runs.");
        static TPipe Cancelled<TPipe>(TPipe pipe) where TPipe : StructuredTask
        {
            pipe.CancellationTokenSource.Cancel();
            return pipe;
        }
        static void AssertThrow<TPipe>(Func<TPipe> create, Case<Func<TPipe, StructuredTask>>[] stages) where TPipe : StructuredTask =>
            Assert.All(stages, stage =>
            {
                var pipe = Cancelled(create());
                Assert.ThrowsAny<OperationCanceledException>(() => stage.Value(pipe));
                // Disposing the pipe that the caller is left with has to be enough.
                pipe.Dispose();
                Assert.True(IsDisposed(pipe));
            });

        AssertThrow(() => Pipe(Job()),
        [
            new(pipe => pipe.I(v => v)),
            new(pipe => pipe.I(_ => Run())),
            new(pipe => pipe.I((_, ct) => Run())),
            new(pipe => pipe.Let(() => Run())),
            new(pipe => pipe.Let(_ => Run())),
            new(pipe => pipe.Let((_, ct) => Run())),
            new(pipe => pipe.Let(_ => Pipe(Run()))),
        ]);
        AssertThrow(() => Pipe(Task.FromResult((1, 2))),
        [
            new(pair => pair.I((a, b) => a + b)),
            new(pair => pair.I((_, _) => Run())),
            new(pair => pair.I((_, _, ct) => Run())),
        ]);
        AssertThrow(() => 1.Let(() => Job()),
        [
            new(chain => chain.I((a, b) => a + b)),
            new(chain => chain.I((_, _) => Run())),
            new(chain => chain.I((_, _, ct) => Run())),
            new(chain => chain.I((_, _) => Pipe(Run()))),
            new(chain => chain.Let(() => Run())),
            new(chain => chain.Let(_ => Run())),
            new(chain => chain.Let((_, ct) => Run())),
            new(chain => chain.Let(_ => Pipe(Run()))),
        ]);
        AssertThrow(() => 1.Let(() => Job()).Let(() => Job()),
        [
            new(chain => chain.I((a, b, c) => a + b + c)),
            new(chain => chain.I((_, _, _) => Run())),
            new(chain => chain.I((_, _, _, ct) => Run())),
            new(chain => chain.I((_, _, _) => Pipe(Run()))),
        ]);

        // Only these return a pipe that ends as cancelled.
        StructuredTask<int>[] pipes = [Cancelled(Pipe(Job())).I(_ => Pipe(Run())), Cancelled(Pipe(Task.FromResult((1, 2)))).I((_, _) => Pipe(Run()))];
        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
        Assert.All(pipes, pipe => { pipe.Dispose(); Assert.True(IsDisposed(pipe)); });
    }

    [Fact]
    public async Task FunctionThatIsCancelledByAnotherToken_EndsThePipeAsCanceled()
    {
        var pipe = 5.Let(_ => 7.Let(() => Task.FromCanceled<int>(new CancellationToken(true)))).I((a, b) => a + b);

        await AssertAllEnd([pipe], TaskStatus.Canceled);
        Assert.False(pipe.CancellationTokenSource.IsCancellationRequested);
    }

    [Fact]
    public async Task LetValues_AfterAStageHasTakenTheOnesBefore() =>
        Assert.Equal(1 + 2 + 3 + 4, await 1.Let(() => Task.FromResult(2)).I((a, b) => a + b)
            .Let(() => Task.FromResult(3)).Let(sum => Task.FromResult(sum + 1)).I((sum, a, b) => sum + a + b));

    [Fact]
    public async Task AsyncMethodThatReturnsAPipe_CanAwaitAnything()
    {
        static async StructuredTask<int> Run()
        {
            await default(MinimalAwaitable);
            return 5;
        }
        Assert.Equal(5, await ((Task<int>)Run()).WaitAsync(Timeout));
    }

    // Most awaitables also implement ICriticalNotifyCompletion.
    private readonly struct MinimalAwaitable : INotifyCompletion
    {
        public MinimalAwaitable GetAwaiter() => this;
        public bool IsCompleted => false;
        public void GetResult() { }
        public void OnCompleted(Action continuation) => Task.Run(continuation);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public async Task ConfigureAwait_DecidesWhetherTheCallerReturnsToItsContext(bool continueOnCapturedContext, int posts)
    {
        var source = NewSource();
        async Task Wait() => await Pipe(source.Task).I(v => v).ConfigureAwait(continueOnCapturedContext);

        var context = new CountingContext();
        var testContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        var waiting = Wait();
        SynchronizationContext.SetSynchronizationContext(testContext);
        source.SetResult(1);

        await waiting.WaitAsync(Timeout);
        Assert.Equal(posts, context.Posts);
    }

    private sealed class CountingContext : SynchronizationContext
    {
        public int Posts;

        public override void Post(SendOrPostCallback callback, object? state)
        {
            Interlocked.Increment(ref Posts);
            base.Post(callback, state);
        }
    }
}
