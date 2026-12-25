using System.Runtime.CompilerServices;
using PipeEx;
using PipeEx.StructuredConcurrency;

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
        var before = SizeOfAllObjects();

        for (var i = 0; i < steps; i++)
            await step();

        var bytesPerStep = (SizeOfAllObjects() - before) / steps;
        GC.KeepAlive(step);
        Assert.True(bytesPerStep < 20, $"Each step leaves {bytesPerStep} bytes behind.");
    }

    // GC.GetTotalMemory is not exact enough: with the segment-based GC, which .NET 9 uses on macOS, it can change
    // by 1 MB although the objects stay the same.
    private static long SizeOfAllObjects()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var info = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        return info.HeapSizeBytes - info.FragmentedBytes;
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
        var pipe = Pipe(Job());
        await AssertLeavesNothingBehind(async () =>
        {
            // The value ends after it has been added. Much less would stay behind of one that has already ended by then.
            var value = new TaskCompletionSource<byte[]>();
            pipe = pipe.Let(_ => value.Task).I((v, _) => v);
            value.SetResult(new byte[100]);
            await pipe;
        });
    }

    [Fact]
    public async Task FinishedPipe_DoesNotKeepItsLetValues()
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        static (StructuredTask<int>, WeakReference) Create()
        {
            var value = new object();
            return (1.Let(() => Task.FromResult(value)).I((v, _) => v).I(v => v), new WeakReference(value));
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
