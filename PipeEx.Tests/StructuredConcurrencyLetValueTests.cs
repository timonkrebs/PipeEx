using PipeEx;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// A value that Let has started belongs to the pipe, even if no stage takes it: later stages do not wait for
// it, but the pipe ends only when the value is there, and fails if it fails.
public class StructuredConcurrencyLetValueTests : StructuredConcurrencyTestBase
{
    // Every pipe with a value that no stage takes.
    private static Case<StructuredTask<int>>[] PipesWith(Func<Task<int>> letValue) =>
        [.. Lets(letValue), .. Add([.. StagesOnAPipe, .. SynchronousStages], () => 1.Let(letValue))];

    [Fact]
    public async Task FailureOfTheLetValue_FailsThePipe() =>
        await AssertAllEnd(PipesWith(() => FailAsync()), TaskStatus.Faulted);

    [Fact]
    public async Task ThePipeEndsOnlyWhenTheLetValueIsThere()
    {
        var letValue = NewSource();
        var pipes = PipesWith(() => letValue.Task);

        await Task.Delay(50);
        Assert.All(pipes, pipe => Assert.False(((Task<int>)pipe.Value).IsCompleted));
        letValue.SetResult(1);
        await AssertAllEnd(pipes, TaskStatus.RanToCompletion);
    }

    [Fact]
    public async Task LaterStagesDoNotWaitForTheLetValue()
    {
        var letValue = NewSource();
        var lastStage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<int> pipe = 1.Let(() => letValue.Task)
            .I(v => Task.FromResult(v + 1))
            .I(v => (v, v)).I((a, b) => a + b)
            .I(v => { lastStage.SetResult(); return v; });

        await lastStage.Task.WaitAsync(Timeout);
        letValue.SetResult(0);
        Assert.Equal(4, await pipe.WaitAsync(Timeout));
    }

    [Fact]
    public async Task EveryWayToWaitForAPipe_IncludesTheLetValue()
    {
        static StructuredTask<int> Failing() => 1.Let(() => FailAsync()).I(v => v);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Failing());
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await Failing().ConfigureAwait(true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Failing());   // converts it to a Task

        // A function can also return such a pipe.
        StructuredTask<int>[] pipes =
        [
            1.I(_ => Failing()),
            Job().I((int _) => Failing()),
            Pipe(Job()).I(_ => Failing()),
            1.Let(_ => Failing()).I((a, b) => a + b),
            Pipe(Job()).Let(_ => Failing()).I((a, b) => a + b),
        ];
        await AssertAllEnd([.. pipes], TaskStatus.Faulted);
    }

    [Fact]
    public void ConvertingAPipeTwice_GivesTheSameTask()
    {
        // Callers compare tasks, for example with the result of Task.WhenAny.
        var pipe = 1.Let(() => new TaskCompletionSource<int>().Task).I(v => v);
        Assert.Same((Task<int>)pipe, (Task<int>)pipe);
    }

    [Fact]
    public async Task FailureOfAStage_EndsThePipeRightAway()
    {
        var never = new TaskCompletionSource<int>().Task;
        Task<int> pipe = 1.Let(() => never).I(_ => FailAsync());

        await Assert.ThrowsAsync<InvalidOperationException>(() => pipe.WaitAsync(Timeout));
    }

    [Fact]
    public async Task Cancel_WhileOnlyTheLetValueIsRunning_EndsThePipeAsCanceled()
    {
        // These jobs ignore the token, so the pipe has to wait for them.
        var letValue = NewSource();
        using var started = new SemaphoreSlim(0);
        Case<StructuredTask<int>>[] pipes = [.. Lets(() => { started.Release(); return letValue.Task; }).Select(let => let.Select(let => let.I(v => v)))];
        foreach (var _ in pipes)
            Assert.True(await started.WaitAsync(Timeout));

        foreach (var pipe in pipes)
            pipe.Value.CancellationTokenSource.Cancel();
        Assert.All(pipes, pipe => Assert.False(((Task<int>)pipe.Value).IsCompleted));
        letValue.SetResult(1);
        await AssertAllEnd(pipes, TaskStatus.Canceled);

        // This one takes the token, so it can stop early.
        var interruptible = 1.Let(async (v, ct) => { await Task.Delay(System.Threading.Timeout.Infinite, ct); return v; }).I(v => v);
        interruptible.CancellationTokenSource.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ((Task<int>)interruptible).WaitAsync(Timeout));
    }

    [Fact]
    public async Task Cancel_AfterThePipeHasEnded_KeepsItsResult()
    {
        var pipe = 1.Let(() => Job()).I(v => v + 1);

        pipe.CancellationTokenSource.Cancel();
        Assert.Equal(2, await pipe);
    }

    [Fact]
    public async Task FailuresThatThePipeDidNotGetTo_AreObserved()
    {
        var message = Guid.NewGuid().ToString();
        var unobserved = 0;
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.ToString().Contains(message)) Interlocked.Increment(ref unobserved);
        }

        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            await RunPipes(message);
            await Task.Delay(50);
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.Equal(0, unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }

        // Separate, so that nothing keeps the tasks of these pipes alive.
        static async Task RunPipes(string message)
        {
            var failed = Task.FromException<int>(new ArgumentException());
            await Assert.ThrowsAsync<ArgumentException>(async () =>
                await 1.Let(() => FailAsync(message)).Let(() => FailAsync(message)).I(_ => failed));
            await Assert.ThrowsAsync<ArgumentException>(async () =>
                await Pipe(failed).Let(() => FailAsync(message)).Let(() => FailAsync(message)).I((a, b, c) => a + b + c));
        }
    }
}
