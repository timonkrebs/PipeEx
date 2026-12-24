using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using PipeEx;
using PipeEx.StructuredConcurrency;

// Outside the PipeEx namespace on purpose, like the code that uses the packages
// (see StructuredConcurrencyOverloadResolutionTests).
namespace Consumer.Tests;

// A pipe can be disposed while it is still running, for example by a method that declares it with "using"
// and returns it without awaiting it. That must not change how it ends, and above all, it must not hang.
public class StructuredConcurrencyDisposeTests : StructuredConcurrencyTestBase
{
    // The mistake: "using" disposes the pipe as soon as the method returns it.
    private static StructuredTask<int> DisposedTooEarly(Task<int> source)
    {
        using var pipe = Pipe(source).I(v => v);
        return pipe;
    }

    // Every kind of stage and of Let, all of them waiting for the source.
    private static StructuredTask<int>[] PipesOn(Task<int> source)
    {
        async Task<(int, int)> Pair() { var v = await source; return (v, v); }

        return
        [
            .. Continue(Pipe(source)),
            .. Lets(() => source),
            source.I((int _, CancellationToken ct) => Job()),
            source.I((int _) => Pipe(Job())),
            Pair().I((a, b, ct) => Job()),
            Pair().I((a, b) => Pipe(Job())),
            .. StagesWithAPipeAsResult().Select(stage => stage(() => Pipe(source)).I(inner => inner)),
        ];
    }

    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task Dispose_WhileThePipeIsRunning_DoesNotChangeHowItEnds(TaskStatus outcome)
    {
        var source = NewSource();
        var pipes = PipesOn(source.Task);

        foreach (var pipe in pipes)
            pipe.Dispose();
        End(source, outcome);

        await AssertAllEnd([.. pipes], outcome);
    }

    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task FunctionReturningADisposedPipe_DoesNotChangeHowThePipeEnds(TaskStatus outcome)
    {
        var source = NewSource();
        Task<int>[] pipes =
        [
            1.I(_ => DisposedTooEarly(source.Task)),
            Job().I((int _) => DisposedTooEarly(source.Task)),
            Pipe(Job()).I(_ => DisposedTooEarly(source.Task)),
            1.Let(_ => DisposedTooEarly(source.Task)),
            Pipe(Job()).Let(_ => DisposedTooEarly(source.Task)),
            .. StagesWithAPipeAsResult().Select(stage => stage(() => DisposedTooEarly(source.Task)).I(inner => inner)),
        ];

        End(source, outcome);
        await AssertAllEnd(pipes, outcome);
    }

    [Fact]
    public async Task Dispose_BeforeTheFunctionOfALetHasStarted_StillRunsIt()
    {
        // Let posts its function to the current context. This one holds it back until the pipe is disposed.
        var testContext = SynchronizationContext.Current;
        var context = new HoldingContext();
        SynchronizationContext.SetSynchronizationContext(context);
        var pipe = Pipe(Job()).Let(_ => Pipe(Job()));
        SynchronizationContext.SetSynchronizationContext(testContext);

        pipe.Dispose();
        context.Release();

        await AssertAllEnd([pipe], TaskStatus.RanToCompletion);
    }

    private sealed class HoldingContext : SynchronizationContext
    {
        private readonly Queue<Action> held = [];

        public override void Post(SendOrPostCallback callback, object? state) => held.Enqueue(() => callback(state));

        public void Release()
        {
            Assert.NotEmpty(held);
            while (held.TryDequeue(out var callback))
                callback();
        }
    }

    [Fact]
    public async Task Cancel_AndThenDispose_EndsThePipeAsCanceled()
    {
        var source = NewSource();
        var pipes = PipesOn(source.Task);

        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        foreach (var pipe in pipes)
            pipe.Dispose();
        source.SetResult(1);

        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
    }

    // A stage that is added to a cancelled pipe throws right away or returns a pipe that ends as cancelled.
    // Either way, disposing the pipe that the caller is left with has to be enough.
    [Fact]
    public void Dispose_AfterAddingAStageToACancelledPipe_StillDisposesIt()
    {
        static void AssertStaysDisposable<TPipe>(Func<TPipe> create, Func<TPipe, StructuredTask>[] stages) where TPipe : StructuredTask
        {
            foreach (var stage in stages)
            {
                var pipe = create();
                pipe.CancellationTokenSource.Cancel();
                StructuredTask last = pipe;
                try
                {
                    last = stage(pipe);
                }
                catch (OperationCanceledException)
                {
                }

                last.Dispose();
                Assert.True(IsDisposed(pipe));
            }
        }

        AssertStaysDisposable(() => Pipe(Job()),
        [
            pipe => pipe.I(v => v),
            pipe => pipe.I(_ => Job()),
            pipe => pipe.I((_, ct) => Job()),
            pipe => pipe.I(_ => Pipe(Job())),
            pipe => pipe.Let(() => Job()),
            pipe => pipe.Let(_ => Job()),
            pipe => pipe.Let((_, ct) => Job()),
            pipe => pipe.Let(_ => Pipe(Job())),
        ]);
        AssertStaysDisposable(() => 1.Let(() => Job()),
        [
            chain => chain.I((a, b) => a + b),
            chain => chain.I((a, b) => Job()),
            chain => chain.I((a, b, ct) => Job()),
            chain => chain.I((a, b) => Pipe(Job())),
            chain => chain.Let(() => Job()),
            chain => chain.Let(_ => Job()),
            chain => chain.Let((_, ct) => Job()),
            chain => chain.Let(_ => Pipe(Job())),
        ]);
        AssertStaysDisposable(() => 1.Let(() => Job()).Let(() => Job()),
        [
            chain => chain.I((a, b, c) => a + b + c),
            chain => chain.I((a, b, c) => Job()),
            chain => chain.I((a, b, c, ct) => Job()),
            chain => chain.I((a, b, c) => Pipe(Job())),
        ]);
    }

    [Fact]
    public async Task Cancel_WhileADisposedInnerPipeIsRunning_EndsThePipeAsCanceled()
    {
        var source = NewSource();
        StructuredTask<int>[] pipes =
        [
            Job().I((int _) => DisposedTooEarly(source.Task)),
            Pipe(Job()).I(_ => DisposedTooEarly(source.Task)),
            1.Let(_ => DisposedTooEarly(source.Task)),
        ];

        // The inner pipe can no longer be cancelled, so the pipe has to wait for it.
        foreach (var pipe in pipes)
            pipe.CancellationTokenSource.Cancel();
        source.SetResult(1);

        await AssertAllEnd([.. pipes], TaskStatus.Canceled);
    }

    // If the source or the function of a stage is cancelled, the stage cancels the rest of the pipe.
    [Fact]
    public async Task CanceledStage_CancelsTheRestOfThePipe()
    {
        Func<StructuredTask<int>, StructuredTask<int>>[] canceledStages =
        [
            pipe => pipe.I(_ => Task.FromCanceled<int>(new CancellationToken(true))).I(_ => Pipe(Job())),
            pipe => pipe.I(StructuredTask<int> (_) => throw new OperationCanceledException()),
        ];

        foreach (var cancel in canceledStages)
        {
            var interrupted = NewSource();
            var pipe = cancel(1.Let(async (v, ct) =>
            {
                try { await Task.Delay(System.Threading.Timeout.Infinite, ct); }
                finally { interrupted.SetResult(v); }
                return v;
            }));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ((Task<int>)pipe).WaitAsync(Timeout));
            Assert.True(pipe.CancellationTokenSource.IsCancellationRequested);
            await interrupted.Task.WaitAsync(Timeout);
        }
    }

    // Every way for a stage to return a pipe.
    private static StructuredTask<T>[] PipesAround<T>(Func<StructuredTask<T>> create) =>
    [
        Job().I((int _) => create()),
        Pipe(Job()).I(_ => create()),
        Task.FromResult((1, 2)).I((a, b) => create()),
        Pipe(Task.FromResult((1, 2))).I((a, b) => create()),
        1.Let(() => Job()).I((_, _) => create()),
        1.Let(() => Job()).Let(() => Job()).I((_, _, _) => create()),
        1.Let(_ => create()).I((_, value) => value),
        1.Let(_ => 2.Let(_ => create()).I((_, value) => value)).I((_, value) => value),
        Pipe(Job()).Let(_ => create()).I((_, value) => value),
        1.Let(() => Job()).Let(_ => create()).I((_, _, value) => value),
        Job().I((int _) => Pipe(Job()).I(_ => create())).I(value => value),
    ];

    // The source of a token from outside keeps every pipe that was created with it in memory until that pipe
    // is disposed. If a stage has returned the pipe, only the pipe around it can do that.
    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task Dispose_AlsoDisposesReturnedPipesWithATokenFromOutside(TaskStatus outcome)
    {
        using var outside = new CancellationTokenSource();
        var source = NewSource();
        var returned = new ConcurrentBag<StructuredTask<int>>();
        var pipes = PipesAround(() => AddTo(returned, new StructuredTask<int>(source.Task, outside.Token)));
        End(source, outcome);
        await AssertAllEnd([.. pipes], outcome);
        Assert.Equal(pipes.Length, returned.Count);
        Assert.All(returned, pipe => Assert.False(IsDisposed(pipe)));

        foreach (var pipe in pipes)
            pipe.Dispose();

        Assert.All(returned, pipe => Assert.True(IsDisposed(pipe)));
    }

    private static StructuredTask<int> AddTo(ConcurrentBag<StructuredTask<int>> pipes, StructuredTask<int> pipe)
    {
        pipes.Add(pipe);
        return pipe;
    }

    private static bool IsDisposed(StructuredTask pipe)
    {
        try
        {
            _ = pipe.CancellationTokenSource.Token;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    [Fact]
    public async Task Dispose_LeavesPipesAloneThatOthersHaveReturnedOnTheSameSource()
    {
        using var outside = new CancellationTokenSource();
        var source = Pipe(Job());
        var sourceWithValue = 1.Let(() => Job());
        StructuredTask<int>[] Build(ConcurrentBag<StructuredTask<int>> returned) =>
        [
            source.I(_ => AddTo(returned, new StructuredTask<int>(Job(), outside.Token))),
            source.Let(_ => AddTo(returned, new StructuredTask<int>(Job(), outside.Token))).I((_, value) => value),
            sourceWithValue.Let(_ => AddTo(returned, new StructuredTask<int>(Job(), outside.Token))).I((_, _, value) => value),
        ];
        ConcurrentBag<StructuredTask<int>> returned = [], returnedToOthers = [];
        var others = Build(returnedToOthers);
        var pipes = Build(returned);
        await AssertAllEnd([.. others, .. pipes], TaskStatus.RanToCompletion);

        foreach (var pipe in pipes)
            pipe.Dispose();

        Assert.All(returned, pipe => Assert.True(IsDisposed(pipe)));
        Assert.All(returnedToOthers, pipe => Assert.False(IsDisposed(pipe)));
    }

    [Fact]
    public async Task Dispose_OfAPipeWithAPipeAsResult_DisposesOnlyThatOne()
    {
        using var outside = new CancellationTokenSource();
        ConcurrentBag<StructuredTask<int>> returned = [], returnedToOthers = [];
        var stages = StagesWithAPipeAsResult();
        StructuredTask<StructuredTask<int>>[] Build(ConcurrentBag<StructuredTask<int>> returned) =>
            [.. stages.Select(stage => stage(() => AddTo(returned, new StructuredTask<int>(Job(), outside.Token))))];
        var others = Build(returnedToOthers);
        var pipes = Build(returned);
        await AssertAllEnd([.. others, .. pipes], TaskStatus.RanToCompletion);

        foreach (var pipe in pipes)
            pipe.Dispose();

        Assert.Equal(pipes.Length, returned.Count);
        Assert.All(returned, pipe => Assert.True(IsDisposed(pipe)));
        Assert.All(returnedToOthers, pipe => Assert.False(IsDisposed(pipe)));
    }

    [Fact]
    public async Task Dispose_AfterAReturnedPipeHasFailed_AlsoDisposesThePipeOfItsLetValue()
    {
        // The failure ends the returned pipe, although its Let value is still running.
        using var outside = new CancellationTokenSource();
        var source = NewSource();
        var value = new StructuredTask<int>(source.Task, outside.Token);
        var pipe = Job().I((int _) => 1.Let(_ => value).I((int _) => FailAsync()));
        await AssertAllEnd([pipe], TaskStatus.Faulted);

        pipe.Dispose();
        source.SetResult(1);

        await AssertGetsDisposed(value);
    }

    private static async Task AssertGetsDisposed(StructuredTask pipe)
    {
        for (var i = 0; i < 1000 && !IsDisposed(pipe); i++)
            await Task.Delay(10);
        Assert.True(IsDisposed(pipe));
    }

    [Fact]
    public async Task ReturnedPipe_StaysLinkedToItsToken_UntilThePipeAroundItIsDisposed()
    {
        // The result can use the token even after the pipe has ended, for example a stream that is read later.
        using var outside = new CancellationTokenSource();
        var pipes = PipesAround(() => new StructuredTask<int>(Job(), outside.Token).I((_, ct) => Task.FromResult(ct)));
        var tokens = await Task.WhenAll(pipes.Select(pipe => (Task<CancellationToken>)pipe)).WaitAsync(Timeout);

        outside.Cancel();

        Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
    }

    [Fact]
    public async Task Dispose_WhileAReturnedPipeIsRunning_DisposesItAtItsEnd()
    {
        using var outside = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        StructuredTask<int>? returned = null;
        var pipe = Job().I((int _) => returned = new StructuredTask<int>(Job(), outside.Token).I(async (v, ct) =>
        {
            started.SetResult();
            await Task.Delay(System.Threading.Timeout.Infinite, ct);
            return v;
        }));
        await started.Task.WaitAsync(Timeout);

        // The token from outside is the only way left to stop the job.
        pipe.Dispose();
        outside.Cancel();

        await AssertAllEnd([pipe], TaskStatus.Canceled);
        Assert.True(IsDisposed(returned!));
    }

    // Only a pipe with a token from outside has to be disposed. Others can be shared.
    [Fact]
    public async Task Dispose_LeavesReturnedPipesWithoutATokenFromOutsideAlone()
    {
        var shared = Pipe(Job());

        for (var i = 0; i < 2; i++)
        {
            var pipes = PipesAround(() => shared.I(v => v + 1));
            await AssertAllEnd([.. pipes], TaskStatus.RanToCompletion);
            foreach (var pipe in pipes)
                pipe.Dispose();
        }
    }

    [Fact]
    public async Task Dispose_LeavesAReturnedPipeThatAnotherPipeHasTakenOverAlone()
    {
        using var outside = new CancellationTokenSource();
        var returned = new StructuredTask<int>(Job(), outside.Token);
        using var owner = returned.I(v => v + 1);
        var pipes = PipesAround(() => returned);
        await AssertAllEnd([.. pipes], TaskStatus.RanToCompletion);

        foreach (var pipe in pipes)
            pipe.Dispose();
        outside.Cancel();

        Assert.True(owner.CancellationTokenSource.Token.IsCancellationRequested);
    }

    // A function that calls itself, for example to poll something, can nest pipes very deeply. Cancelling and
    // disposing go through all of them. If that overflows the stack, the whole test run crashes.
    private static StructuredTask<int> Nest(int depth, Func<StructuredTask<int>> innermost)
    {
        if (depth == 0)
            return innermost();

        // The source ends after the pipe has been created. Otherwise, this method could call itself directly
        // for every level, and overflow the stack on its own.
        var source = NewSource();
        var pipe = source.Task.I((int _) => Nest(depth - 1, innermost));
        source.SetResult(1);
        return pipe;
    }

    private static Task RunWithAlmostFullStack(Action action)
    {
        static void Run(Action action)
        {
            if (RuntimeHelpers.TryEnsureSufficientExecutionStack())
                Run(action);
            else
                action();
            GC.KeepAlive(action); // Without it, the compiler could turn the recursion into a loop.
        }

        return Task.Run(() => Run(action)).WaitAsync(Timeout);
    }

    [Fact]
    public async Task Dispose_WithVeryDeeplyNestedPipes_ReachesTheInnermost()
    {
        using var outside = new CancellationTokenSource();
        var innermost = new StructuredTask<int>(Job(), outside.Token);
        var pipe = Nest(5_000, () => innermost);
        await AssertAllEnd([pipe], TaskStatus.RanToCompletion);

        await RunWithAlmostFullStack(pipe.Dispose);

        await AssertGetsDisposed(innermost);
    }

    [Fact]
    public async Task Cancel_WithVeryDeeplyNestedPipes_ReachesTheInnermost()
    {
        TaskCompletionSource<int> reached = NewSource(), cancelled = NewSource();
        var innermost = Pipe(NewSource().Task);
        innermost.CancellationTokenSource.Token.Register(() => cancelled.SetResult(1));
        var pipe = Nest(5_000, () =>
        {
            reached.SetResult(1);
            return innermost;
        });
        await reached.Task.WaitAsync(Timeout);

        await RunWithAlmostFullStack(pipe.CancellationTokenSource.Cancel);

        await cancelled.Task.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Cancel_WithAnAlmostFullStack_EndsThePipesWithoutADeadlock()
    {
        // The cancellation continues on another thread, where this source ends the pipes. Each of them waits
        // until its cancellation callback has returned, also the one that runs on the first thread.
        TaskCompletionSource<int> reached = NewSource(), source = new();
        var innermost = Pipe(source.Task);
        innermost.CancellationTokenSource.Token.Register(() => source.SetCanceled());
        var pipe = Nest(10, () =>
        {
            reached.SetResult(1);
            return innermost;
        });
        await reached.Task.WaitAsync(Timeout);

        await RunWithAlmostFullStack(pipe.CancellationTokenSource.Cancel);

        await AssertAllEnd([pipe], TaskStatus.Canceled);
    }

    // Nothing is disposed here, but Cancel can also fail because of what others have registered on the token.
    [Fact]
    public async Task CanceledStage_WithACancellationCallbackThatThrows_StillEndsThePipe()
    {
        var source = NewSource();
        var pipe = Pipe(source.Task).I(_ => Pipe(Job()));
        pipe.CancellationTokenSource.Token.Register(() => throw new InvalidOperationException("callback"));

        source.SetCanceled();

        var exception = await Assert.ThrowsAsync<AggregateException>(() => ((Task<int>)pipe).WaitAsync(Timeout));
        Assert.Equal("callback", exception.InnerException!.Message);
    }
}
