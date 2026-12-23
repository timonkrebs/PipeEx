using PipeEx;
using PipeEx.StructuredConcurrency;

// Outside the PipeEx namespace on purpose, like the code that uses the packages
// (see StructuredConcurrencyOverloadResolutionTests).
namespace Consumer.Tests;

// A value that Let has started belongs to the pipe, even if no Await joins it: later stages do not wait for
// it, but the pipe ends only when the value is there, and fails if it fails.
public class StructuredConcurrencyLetWithoutAwaitTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static StructuredTask<T> Pipe<T>(Task<T> source) => new(source, CancellationToken.None);

    private static Task<int> Job() => Task.FromResult(1);

    private static async Task<int> FailAsync(string message = "boom")
    {
        await Task.Yield();
        throw new InvalidOperationException(message);
    }

    // Every kind of Let: on a value, on a pipe and on a chain that already has a value.
    private static StructuredTask<int>[] Lets(Func<Task<int>> job) =>
    [
        1.Let(() => job()),
        1.Let(_ => job()),
        1.Let((_, ct) => job()),
        1.Let(_ => Pipe(job())),
        1.Let(_ => 2.Let(() => job())),
        Pipe(Job()).Let(() => job()),
        Pipe(Job()).Let(_ => job()),
        Pipe(Job()).Let((_, ct) => job()),
        Pipe(Job()).Let(_ => Pipe(job())),
        1.Let(() => Job()).Let(() => job()),
        1.Let(() => Job()).Let(_ => job()),
        1.Let(() => Job()).Let((_, ct) => job()),
        1.Let(() => Job()).Let(_ => Pipe(job())),
    ];

    // Everything that can follow a pipe. Here, Await only joins the values of the Lets after the pipe.
    private static StructuredTask<int>[] Continue(StructuredTask<int> pipe) =>
    [
        pipe.I(v => v),
        pipe.I(v => Task.FromResult(v)),
        pipe.I((v, ct) => Task.FromResult(v)),
        pipe.I(v => Pipe(Task.FromResult(v))),
        pipe.I(v => (v, v)).I((a, b) => a + b),
        pipe.I(v => (v, v)).I((a, b) => Task.FromResult(a + b)),
        pipe.I(v => (v, v)).I((a, b, ct) => Task.FromResult(a + b)),
        pipe.I(v => (v, v)).I((a, b) => Pipe(Task.FromResult(a + b))),
        pipe.Let(() => Job()).Await((a, b) => a + b),
        pipe.Let(_ => Job()).Await((a, b) => a + b),
        pipe.Let((_, ct) => Job()).Await((a, b) => a + b),
        pipe.Let(_ => Pipe(Job())).Await((a, b) => a + b),
        pipe.Let(() => Job()).Let(() => Job()).Await((a, b, c) => a + b + c),
    ];

    [Fact]
    public async Task FailureOfTheLetValue_FailsThePipe()
    {
        StructuredTask<int>[] pipes = [.. Lets(() => FailAsync()), .. Continue(1.Let(() => FailAsync()))];

        await Assert.AllAsync(pipes, pipe =>
            Assert.ThrowsAsync<InvalidOperationException>(() => ((Task<int>)pipe).WaitAsync(Timeout)));
    }

    [Fact]
    public async Task ThePipeEndsOnlyWhenTheLetValueIsThere()
    {
        var letValue = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<int>[] pipes = [.. Lets(() => letValue.Task), .. Continue(1.Let(() => letValue.Task))];

        await Task.Delay(50);
        Assert.All(pipes, pipe => Assert.False(pipe.IsCompleted));
        letValue.SetResult(1);
        await Task.WhenAll(pipes).WaitAsync(Timeout);
    }

    [Fact]
    public async Task LaterStagesDoNotWaitForTheLetValue()
    {
        var letValue = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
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
            1.Let(_ => Failing()).Await((a, b) => a + b),
            Pipe(Job()).Let(_ => Failing()).Await((a, b) => a + b),
        ];
        await Assert.AllAsync(pipes, pipe =>
            Assert.ThrowsAsync<InvalidOperationException>(() => ((Task<int>)pipe).WaitAsync(Timeout)));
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
        var letValue = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        var lets = Lets(() => { Interlocked.Increment(ref started); return letValue.Task; });
        Task<int>[] pipes = [.. lets.Select(let => let.I(v => v))];
        for (var i = 0; i < 1000 && Volatile.Read(ref started) < lets.Length; i++)
            await Task.Delay(10);
        Assert.Equal(lets.Length, started);

        foreach (var let in lets)
            let.CancellationTokenSource.Cancel();
        Assert.All(pipes, pipe => Assert.False(pipe.IsCompleted));
        letValue.SetResult(1);
        await Assert.AllAsync(pipes, pipe =>
            Assert.ThrowsAnyAsync<OperationCanceledException>(() => pipe.WaitAsync(Timeout)));

        // This one takes the token, so it can stop early.
        var interruptible = 1.Let(async (v, ct) => { await Task.Delay(System.Threading.Timeout.Infinite, ct); return v; }).I(v => v);
        interruptible.CancellationTokenSource.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ((Task<int>)interruptible).WaitAsync(Timeout));
    }

    [Fact]
    public void Let_OnACancelledPipe_ThrowsWithoutStartingTheJob()
    {
        var started = 0;
        Task<int> Start() { started++; return Job(); }

        var pipe = Pipe(Job());
        var chain = 1.Let(() => Job());
        pipe.CancellationTokenSource.Cancel();
        chain.CancellationTokenSource.Cancel();

        Action[] lets =
        [
            () => pipe.Let(() => Start()), () => pipe.Let(_ => Start()), () => pipe.Let((_, ct) => Start()), () => pipe.Let(_ => Pipe(Start())),
            () => chain.Let(() => Start()), () => chain.Let(_ => Start()), () => chain.Let((_, ct) => Start()), () => chain.Let(_ => Pipe(Start())),
        ];
        Assert.All(lets, let => Assert.ThrowsAny<OperationCanceledException>(let));
        Assert.Equal(0, started);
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
                await Pipe(failed).Let(() => FailAsync(message)).Let(() => FailAsync(message)).Await((a, b, c) => a + b + c));
        }
    }
}
