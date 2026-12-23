using System.Runtime.CompilerServices;
using PipeEx;
using PipeEx.StructuredConcurrency;

// Outside the PipeEx namespace on purpose, like the code that uses the packages
// (see StructuredConcurrencyOverloadResolutionTests).
namespace Consumer.Tests;

// What pipes leave behind in memory. No other test runs at the same time, because it would change the result.
[CollectionDefinition(nameof(StructuredConcurrencyMemoryTests), DisableParallelization = true)]
[Collection(nameof(StructuredConcurrencyMemoryTests))]
public class StructuredConcurrencyMemoryTests : StructuredConcurrencyTestBase
{
    private static async Task AssertLeavesNothingBehind(Func<Task> step)
    {
        const int steps = 10_000;
        for (var i = 0; i < 100; i++)
            await step();
        var before = GC.GetTotalMemory(forceFullCollection: true);

        for (var i = 0; i < steps; i++)
            await step();

        var bytesPerStep = (GC.GetTotalMemory(forceFullCollection: true) - before) / steps;
        GC.KeepAlive(step);
        Assert.True(bytesPerStep < 20, $"Each step leaves {bytesPerStep} bytes behind.");
    }

    [Fact]
    public async Task DisposedPipe_WithAReturnedPipeThatHasATokenFromOutside()
    {
        using var outside = new CancellationTokenSource();
        await AssertLeavesNothingBehind(async () =>
        {
            using var pipe = Job().I((int _) => new StructuredTask<int>(Job(), outside.Token));
            await pipe;
        });
    }

    [Fact]
    public async Task SharedPipe_WhenOthersContinueIt()
    {
        var shared = Pipe(Job());
        await AssertLeavesNothingBehind(async () =>
        {
            using var outside = new CancellationTokenSource();
            await shared.I(_ => new StructuredTask<int>(Job(), outside.Token));
        });
    }

    [Fact]
    public async Task LongPipe_WithManyReturnedPipes()
    {
        var pipe = Pipe(Job());
        await AssertLeavesNothingBehind(async () => await (pipe = pipe.I(_ => Pipe(Job()))));
    }

    [Fact]
    public async Task LongPipe_WithManyLetValues()
    {
        static async Task<byte[]> LoadAsync()
        {
            await Task.Yield();
            return new byte[100];
        }

        var pipe = Pipe(Job());
        await AssertLeavesNothingBehind(async () => await (pipe = pipe.Let(_ => LoadAsync()).Await((v, _) => v)));
    }

    [Fact]
    public async Task FinishedPipe_DoesNotKeepItsLetValues()
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        static (StructuredTask<int>, WeakReference) Create()
        {
            var value = new object();
            return (1.Let(() => Task.FromResult(value)).Await((v, _) => v).I(v => v), new WeakReference(value));
        }

        var (pipe, value) = Create();
        await pipe;

        for (var i = 0; i < 100 && value.IsAlive; i++)
        {
            GC.Collect();
            await Task.Delay(10);
        }
        Assert.False(value.IsAlive);
        GC.KeepAlive(pipe);
    }
}
