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
        ];
    }

    private static TaskCompletionSource<int> NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static void End(TaskCompletionSource<int> source, TaskStatus outcome)
    {
        if (outcome == TaskStatus.RanToCompletion) source.SetResult(1);
        else if (outcome == TaskStatus.Faulted) source.SetException(new InvalidOperationException("boom"));
        else source.SetCanceled();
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
