using PipeEx.StructuredConcurrency;

// Only PipeEx.StructuredConcurrency is imported here. With PipeEx imported too, these calls do not compile:
// its I fits the task, the ones tested here fit its result, and C# cannot choose between two packages.
namespace Consumer.Tests;

public class StructuredConcurrencySingleImportTests
{
    [Fact]
    public async Task I_StageIgnoringItsValue_WaitsForTheTask()
    {
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        void Started() => Interlocked.Increment(ref started);

        Task[] stages =
        [
            gate.Task.I(_ => { Started(); return 0; }),
            gate.Task.I(_ => { Started(); return Task.CompletedTask; }),
            gate.Task.I(_ => { Started(); return Task.FromResult(0); }),
            gate.Task.I(_ => { Started(); return new StructuredTask<int>(Task.FromResult(0), CancellationToken.None); }),
        ];

        Assert.Equal(0, started);
        gate.SetResult(5);
        await Task.WhenAll(stages).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(stages.Length, started);
    }

    [Fact]
    public async Task I_OnAValue_StartsThePipeOfItsFunction()
    {
        static StructuredTask<int> Pipe(int result) => new(Task.FromResult(result), CancellationToken.None);

        Assert.Equal(5, await 5.I(v => Pipe(v)).I(v => v));
        Assert.Equal(5, await (2, 3).I((a, b) => Pipe(a + b)).I(v => v));
    }
}
