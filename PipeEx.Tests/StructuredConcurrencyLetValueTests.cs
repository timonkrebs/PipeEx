using PipeEx;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// A value that Let has started belongs to the pipe, even if no stage takes it: later stages do not wait for it, but the pipe
// ends only when the value is there, and fails if it fails.
public class StructuredConcurrencyLetValueTests : StructuredConcurrencyTestBase
{
    // Pipes with a value that no stage takes: as the last thing in the pipe, before every kind of stage, and in a pipe that a
    // function returns. Another part of the pipe is the job.
    private static Case<StructuredTask<int>>[] PipesWith(Func<Task<int>> letValue, Func<Task<int>> job) =>
    [
        new(job().Let(letValue)),
        new(1.Let(letValue).Let(job)),
        new(1.Let(job).Let(letValue)),
        .. Add([.. Stages, .. SynchronousStages], () => 1.Let(letValue), (_, _) => job()),
        new(1.I(_ => 2.Let(letValue).I(_ => job()))),
        new(1.Let(_ => 2.Let(letValue).I(_ => job())).I((a, b) => a + b)),
        new(1.I(async _ => await Task.FromResult(2.Let(letValue).I(_ => job()))).I(_ => 1)),
    ];

    [Fact]
    public async Task FailureOfTheLetValue_FailsThePipe() =>
        await AssertAllEnd(PipesWith(() => FailAsync(), Job), TaskStatus.Faulted);

    // Otherwise, the value could still use something that the caller releases after the end of the pipe.
    [Theory]
    [InlineData(TaskStatus.RanToCompletion)]
    [InlineData(TaskStatus.Faulted)]
    [InlineData(TaskStatus.Canceled)]
    public async Task HoweverThePipeEnds_ItEndsOnlyWhenTheLetValueIsThere(TaskStatus expected)
    {
        var letValue = NewSource();
        var job = expected == TaskStatus.Faulted ? Task.FromException<int>(new InvalidOperationException()) : Job();
        var pipes = PipesWith(() => letValue.Task, () => job);

        // Nothing interrupts the value, because its function does not take the token. So the pipe waits for it.
        if (expected == TaskStatus.Canceled)
            Assert.All(pipes, pipe => pipe.Value.CancellationTokenSource.Cancel());
        Assert.All(pipes, pipe => Assert.False(pipe.Value.AsTask().IsCompleted));
        letValue.SetResult(1);
        await AssertAllEnd(pipes, expected);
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
        await Assert.ThrowsAsync<InvalidOperationException>(() => Failing().AsTask());
    }

    [Fact]
    public async Task LetValues_AfterAStageHasTakenTheOnesBefore() =>
        Assert.Equal(1 + 2 + 3 + 4, await 1.Let(() => Task.FromResult(2)).I((a, b) => a + b)
            .Let(() => Task.FromResult(3)).Let(sum => Task.FromResult(sum + 1)).I((sum, a, b) => sum + a + b));

    [Fact]
    public async Task APipe_HasOnlyOneTask()
    {
        // Callers compare tasks, for example with the result of Task.WhenAny. Several threads can ask for it at the same time: here,
        // each one catches up with the first, because it finds the tasks that already exist.
        var never = new TaskCompletionSource<int>().Task;
        StructuredTask<int>[] pipes = [.. Enumerable.Range(0, 10_000).Select(_ => 1.Let(() => never).I(v => v))];
        using var together = new Barrier(4);
        Task<int>[] GetTasks()
        {
            together.SignalAndWait(Timeout);
            return [.. pipes.Select(pipe => pipe.AsTask())];
        }

        var tasks = await Task.WhenAll(Enumerable.Range(0, together.ParticipantCount).Select(_ => Task.Run(GetTasks)));
        Assert.All(tasks, others => Assert.Equal(tasks[0], others));
    }

    [Fact]
    public async Task FailuresThatThePipeDoesNotReport_AreObserved()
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
            // Without a context, everything that follows from a failure happens in SetException.
            await Task.Run(() => RunPipes(message));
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
            var value = new TaskCompletionSource<int>();
            Task<int>[] pipes =
            [
                1.Let(() => value.Task).Let(() => value.Task).I(_ => FailAsync()),
                FailAsync().Let(() => value.Task).Let(() => value.Task).I((a, b, c) => a + b + c),
            ];
            value.SetException(new InvalidOperationException(message));
            await AssertAllEnd(pipes, TaskStatus.Faulted);
        }
    }
}
