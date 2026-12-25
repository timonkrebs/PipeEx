using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using PipeEx;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// How a cancellation gets through all parts of a pipe, and what it leaves alone.
public class StructuredConcurrencyCancellationTests : StructuredConcurrencyTestBase
{
    [Fact]
    public async Task Cancel_WhileOnlyTheSourceIsRunning_EndsThePipeAsCancelledAfterIt()
    {
        static async StructuredTask<int> Wait(Task<int> task) => await task;

        using var outside = new CancellationTokenSource();
        var work = NewSource();
        StructuredTask<int>[] pipes =
        [
            // The token from outside cancels the first two.
            new(work.Task, outside.Token), new(work.Task, new StructuredTask<int>(Job(), outside.Token)),
            Pipe(work.Task), new(work.Task, Pipe(Job())), Wait(work.Task), 1.I(_ => Wait(work.Task)), work.Task.Let(() => Job()),
        ];

        outside.Cancel();
        foreach (var pipe in pipes[2..])
            pipe.CancellationTokenSource.Cancel();
        Assert.All(pipes, pipe => Assert.False(pipe.AsTask().IsCompleted));
        work.SetResult(1);

        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
    }

    [Fact]
    public async Task Cancel_WhileAStageIsStarting_StillWaitsForThatStage()
    {
        var work = NewSource();
        var first = Pipe(Job());

        // Cancels the pipe when the function has been called, but its task is not awaited yet.
        var pipe = first.I(_ => { first.CancellationTokenSource.Cancel(); return work.Task; });

        Assert.False(pipe.AsTask().IsCompleted);
        work.SetResult(1);
        await AssertAllEnd([pipe], TaskStatus.Canceled);
    }

    [Fact]
    public async Task PipeThatHasEnded_KeepsItsResult()
    {
        using var outside = new CancellationTokenSource();
        StructuredTask<int> NewPipe() => new(Job(), outside.Token);
        StructuredTask<int>[] pipes = [NewPipe(), NewPipe().I(v => v), NewPipe().Let(() => Job()), 1.I(_ => NewPipe())];

        // The token from outside does not reach them any more. Only a stage that comes later still sees it.
        outside.Cancel();
        Assert.All(pipes, pipe => Assert.False(pipe.CancellationTokenSource.IsCancellationRequested));
        await AssertAllEnd(Add(OnThePipe(Stages), () => pipes[0], (_, _) => throw new InvalidOperationException()), TaskStatus.Canceled);

        // Not even a cancellation of its own changes the result, neither for those who ask later, nor for a pipe that already waits.
        var work = NewSource();
        var last = Pipe(work.Task);
        _ = last.AsTask().ContinueWith(_ => last.CancellationTokenSource.Cancel(), TaskContinuationOptions.ExecuteSynchronously);
        var waiting = 1.I(_ => last);
        work.SetResult(1);
        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        await AssertAllEnd([.. pipes, 1.I(_ => pipes[0]), waiting], TaskStatus.RanToCompletion);
    }

    // For example one from a cache, that others go on to use.
    [Fact]
    public async Task Cancel_DoesNotTouchAReturnedPipeThatHasEnded()
    {
        var tokens = new List<CancellationToken>();
        Case<StructuredTask<int>>[] pipes = [.. OnThePipe(Stages).Where(stage => stage.Code.Contains(".I(job)")).Select(stage => stage.Select(add =>
        {
            var pipe = Pipe(Job());
            return add(pipe, (_, ct) => { tokens.Add(ct); pipe.CancellationTokenSource.Cancel(); return Job(); });
        }))];

        await AssertAllEnd(pipes, TaskStatus.Canceled);
        Assert.Equal(pipes.Length, tokens.Count);
        Assert.All(tokens, token => Assert.False(token.IsCancellationRequested));
    }

    // The function goes on, because it does not take the token. Nobody gets the pipe that it returns, so nobody else could wait
    // for it, or notice that it fails.
    [Fact]
    public async Task Cancel_WhileAnAsyncFunctionRuns_StillReachesAndWaitsForThePipeThatItReturns()
    {
        var source = NewSource();
        var returned = new ConcurrentQueue<StructuredTask<int>>();
        async Task<StructuredTask<int>> Load()
        {
            await source.Task;
            var pipe = 1.I((_, ct) => NewSource().Task.WaitAsync(ct));
            returned.Enqueue(pipe);
            return pipe;
        }
        StructuredTask<int>[] pipes =
        [
            1.I(async _ => await Load()).I(_ => 1),
            1.I((_, _) => Load()).I(_ => 1),
            (1, 2).I(async (_, _) => await Load()).I(_ => 1),
            Pipe(Job()).I(async _ => await Load()).I(_ => 1),
            Pipe(Job()).I(_ => Load()).I(_ => 1),
            1.Let(async () => await Load()),
            1.Let(async _ => await Load()),
            1.Let((_, _) => Load()),
            Pipe(Job()).Let(async () => await Load()),
            Pipe(Job()).Let(async _ => await Load()),
            1.Let(() => Job()).Let(async () => await Load()),
            1.Let(() => Job()).Let(async _ => await Load()),
        ];

        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        source.SetResult(1);

        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
        Assert.Equal(pipes.Length, returned.Count);
        Assert.All(returned, pipe => Assert.Equal(TaskStatus.Canceled, pipe.AsTask().Status));
    }

    // CancellationTokenSource is public, so somebody can dispose it. Then nothing cancels the pipe any more, but it still works.
    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task PipeWithADisposedSource_CanBeContinuedAndEndsAsUsual(TaskStatus outcome)
    {
        using var outside = new CancellationTokenSource();
        var source = NewSource();
        StructuredTask<int> NewPipe()
        {
            var pipe = new StructuredTask<int>(source.Task, outside.Token);
            pipe.CancellationTokenSource.Dispose();
            return pipe;
        }
        Case<StructuredTask<int>>[] pipes = [.. Add([.. Stages, .. SynchronousStages], NewPipe), new(1.I(_ => NewPipe()))];

        outside.Cancel();
        End(source, outcome);
        await AssertAllEnd(pipes, outcome);
    }

    [Fact]
    public async Task Dispose_ChangesNothing()
    {
        var work = NewSource();
        var pipe = Pipe(work.Task);

        pipe.Dispose();
        Assert.False(pipe.CancellationTokenSource.IsCancellationRequested);
        var next = pipe.I(v => v);
        pipe.CancellationTokenSource.Cancel();
        work.SetResult(1);

        await AssertAllEnd([pipe, next], TaskStatus.Canceled);
    }

    // For example the Stop method of a server that only returns after the server has stopped.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_WithACallbackThatWaitsForTheJob_DoesNotHang(bool fromOutside)
    {
        using var outside = new CancellationTokenSource();
        var stages = OnThePipe(Stages).Where(stage => !stage.Code.Contains("default"));
        var pipes = Add(stages, () => new(Job(), outside.Token), (_, ct) =>
        {
            var running = new TaskCompletionSource<int>();
            ct.Register(() =>
            {
                var server = new Thread(() => running.SetResult(1)) { IsBackground = true };
                server.Start();
                server.Join();
            });
            return running.Task;
        });

        CancellationTokenSource[] sources = fromOutside ? [outside] : [.. pipes.Select(pipe => pipe.Value.CancellationTokenSource)];
        await Task.WhenAll(sources.Select(source => Task.Run(source.Cancel))).WaitAsync(Timeout);
        await AssertAllEnd(pipes, TaskStatus.Canceled);
    }

    [Fact]
    public async Task Cancel_WithACallbackThatThrows_StillWaitsForAReturnedPipe()
    {
        var work = NewSource();
        Case<StructuredTask<int>>[] pipes = [.. OnThePipe(Stages).Where(stage => stage.Code.Contains(".I(job)")).Select(stage => stage.Select(add =>
        {
            var pipe = Pipe(Job());
            return add(pipe, (_, ct) =>
            {
                ct.Register(() => throw new TimeoutException());
                // The callback runs as soon as the pipe around this one gets it.
                pipe.CancellationTokenSource.Cancel();
                return work.Task;
            });
        }))];

        Assert.All(pipes, pipe => Assert.False(pipe.Value.AsTask().IsCompleted));
        work.SetResult(1);
        await Assert.AllAsync(pipes, pipe => Assert.ThrowsAsync<AggregateException>(() => pipe.Value.AsTask().WaitAsync(Timeout)));
    }

    // A function that calls itself, for example to poll something, can nest pipes very deeply. Cancelling goes through all of
    // them. If that overflows the stack, the whole test run crashes.
    [Fact]
    public async Task Cancel_WithVeryDeeplyNestedPipes_ReachesTheInnermost()
    {
        TaskCompletionSource<int> reached = NewSource(), cancelled = NewSource();
        using var returned = new ManualResetEventSlim();
        var innermost = Pipe(NewSource().Task);
        // With an almost full stack, the cancellation goes on in another thread. The first one does not wait for that, because
        // whatever ends there can wait for the first one, too.
        innermost.CancellationTokenSource.Token.Register(() => { if (returned.Wait(Timeout)) cancelled.SetResult(1); });
        var pipe = Nest(5_000);
        await reached.Task.WaitAsync(Timeout);

        await Task.Run(() => RunWithAlmostFullStack(pipe.CancellationTokenSource.Cancel)).WaitAsync(Timeout);
        returned.Set();

        await cancelled.Task.WaitAsync(Timeout);

        StructuredTask<int> Nest(int depth)
        {
            if (depth == 0)
            {
                reached.SetResult(1);
                return innermost;
            }
            // The source ends after the pipe has been created. Otherwise, this method could call itself directly for every
            // level, and overflow the stack on its own.
            var source = NewSource();
            var pipe = source.Task.I(_ => Nest(depth - 1));
            source.SetResult(1);
            return pipe;
        }

        static void RunWithAlmostFullStack(Action action)
        {
            if (RuntimeHelpers.TryEnsureSufficientExecutionStack())
                RunWithAlmostFullStack(action);
            else
                action();
            GC.KeepAlive(action); // Without it, the compiler could turn the recursion into a loop.
        }
    }

    // The base class of all pipes has a public constructor.
    private sealed class OwnPipe(CancellationTokenSource source) : StructuredTask(source);

    [Fact]
    public async Task PipeOfAnotherClass_CanBeContinuedAndReturned()
    {
        using var source = new CancellationTokenSource();
        var own = new OwnPipe(source);
        Assert.Same(own, await Pipe(Job()).I(_ => own));

        var pipe = new StructuredTask<int>(Job(), own).I((_, ct) => NewSource().Task.WaitAsync(ct));
        source.Cancel();
        await AssertAllEnd([pipe], TaskStatus.Canceled);
    }
}
