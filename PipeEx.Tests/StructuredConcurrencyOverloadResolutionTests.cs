using PipeEx;
using PipeEx.StructuredConcurrency;

// Outside the PipeEx namespace on purpose, like the code that uses the packages. Inside it, C# finds the
// base package's I first and never looks at the overloads tested here.
namespace Consumer.Tests;

// The overloads that take a CancellationToken also fit many calls meant for the ones that do not. The
// token-free overload has to win then; if nothing ranks them, these calls fail to compile (CS0121). So
// this file guards most of the behaviour just by compiling, and the asserts check which overload ran.
public class StructuredConcurrencyOverloadResolutionTests
{
    // Each job exists with and without a token, like most asynchronous .NET APIs.
    private static Task<string> Job(int v) => Task.FromResult($"{v}");
    private static Task<string> Job(int v, CancellationToken ct) => Task.FromResult($"{v} with token");

    private static Task<string> PairJob(int a, int b) => Task.FromResult($"{a}, {b}");
    private static Task<string> PairJob(int a, int b, CancellationToken ct) => Task.FromResult($"{a}, {b} with token");
    private static Task<string> PairJob((int, int) pair, CancellationToken ct) => Task.FromResult($"{pair} with token");

    private static Task<string> TripleJob(int a, int b, int c) => Task.FromResult($"{a}, {b}, {c}");
    private static Task<string> TripleJob(int a, int b, int c, CancellationToken ct) => Task.FromResult($"{a}, {b}, {c} with token");

    // Accepts anything, so it does not tell the compiler what type its argument should have.
    private static Task<string> Describe(object value) => Task.FromResult($"{value}");
    private static Task<string> DescribeWithToken(object value, CancellationToken ct) => Task.FromResult($"{value} with token");

    private static StructuredTask<T> Pipe<T>(Task<T> source) => new(source, CancellationToken.None);

    [Fact]
    public async Task I_JobWithTokenOverload_RunsTheTokenFreeOne()
    {
        Assert.Equal("5", await 5.I(Job));
        Assert.Equal("5", await Task.FromResult(5).I(Job));
        Assert.Equal("5", await Pipe(Task.FromResult(5)).I(Job));
    }

    [Fact]
    public async Task Let_JobWithTokenOverload_RunsTheTokenFreeOne()
    {
        Assert.Equal("5", await 5.Let(Job).I((_, d) => d));
        Assert.Equal("5", await Task.FromResult(5).Let(Job).I((_, d) => d));
        Assert.Equal("5", await Pipe(Task.FromResult(5)).Let(Job).I((_, d) => d));
        Assert.Equal("5 and 5", await 5.Let(Job).Let(Job).I((_, d1, d2) => $"{d1} and {d2}"));
    }

    [Fact]
    public async Task I_TupleJobWithTokenOverload_RunsTheTokenFreeOne()
    {
        Assert.Equal("1, 2", await (1, 2).I(PairJob));
        Assert.Equal("1, 2", await Task.FromResult((1, 2)).I(PairJob));
        Assert.Equal("1, 2", await Pipe(Task.FromResult((1, 2))).I(PairJob));

        Assert.Equal("1, 2, 3", await (1, 2, 3).I(TripleJob));
        Assert.Equal("1, 2, 3", await Task.FromResult((1, 2, 3)).I(TripleJob));
        Assert.Equal("1, 2, 3", await Pipe(Task.FromResult((1, 2, 3))).I(TripleJob));
    }

    [Fact]
    public async Task I_TwoParameterLambdaOnPair_DestructuresIt()
    {
        // (a, b) could also be read as the whole pair and a token, which would describe "(1, 2)".
        Assert.Equal("1", await (1, 2).I((a, b) => Describe(a)));
        Assert.Equal("1", await Task.FromResult((1, 2)).I((a, b) => Describe(a)));
        Assert.Equal("1", await Pipe(Task.FromResult((1, 2))).I((a, b) => Describe(a)));
    }

    [Fact]
    public async Task I_TwoParameterLambdaOnPair_UsingTheTokenGetsPairAndToken()
    {
        Assert.Equal("(1, 2) with token", await (1, 2).I((pair, ct) => DescribeWithToken(pair, ct)));
        Assert.Equal("(1, 2) with token", await Task.FromResult((1, 2)).I((pair, ct) => DescribeWithToken(pair, ct)));
        Assert.Equal("(1, 2) with token", await Pipe(Task.FromResult((1, 2))).I((pair, ct) => DescribeWithToken(pair, ct)));
    }

    [Fact]
    public async Task I_RightAfterLet_GetsItsValues()
    {
        var one = 1.Let(() => Task.FromResult(2));
        Assert.Equal("1, 2", await one.I(PairJob));
        Assert.Equal("2", await one.I((v, value) => Describe(value)));   // and not the token

        // On a pair, (v, value) could also be its two elements.
        var pair = (1, 2).Let(() => Task.FromResult(3));
        Assert.Equal("(1, 2)", await pair.I((v, value) => Describe(v)));
        Assert.Equal("3", await pair.I((v, value) => Describe(value)));

        var two = 1.Let(() => Task.FromResult(2)).Let(() => Task.FromResult(3));
        Assert.Equal("1, 2, 3", await two.I(TripleJob));
        Assert.Equal("3", await two.I((v, a, b) => Describe(b)));
    }

    [Fact]
    public async Task I_RightAfterLet_UsingTheTokenGetsIt()
    {
        var one = 1.Let(() => Task.FromResult(2));
        Assert.Equal("1 with token", await one.I((v, ct) => DescribeWithToken(v, ct)));
        Assert.Equal("2 with token", await one.I((v, value, ct) => DescribeWithToken(value, ct)));

        var two = 1.Let(() => Task.FromResult(2)).Let(() => Task.FromResult(3));
        Assert.Equal("1 with token", await two.I((v, ct) => DescribeWithToken(v, ct)));
        Assert.Equal("3 with token", await two.I((v, a, b, ct) => DescribeWithToken(b, ct)));
    }

    [Fact]
    public async Task I_TokenLambdaIgnoringTheValue_StillAwaitsTheSource()
    {
        // Ignoring the value leaves open whether it is the awaited result or the task itself. The awaited
        // result has to win, or the job would start before the previous stage has finished.
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;

        var fromTask = gate.Task.I((_, ct) => { Interlocked.Increment(ref started); return Task.FromResult(ct); });
        var fromPipe = Pipe(gate.Task).I((_, ct) => { Interlocked.Increment(ref started); return Task.FromResult(ct); });

        Assert.Equal(0, started);
        gate.SetResult(5);
        Assert.Equal(fromTask.CancellationTokenSource.Token, await fromTask);
        Assert.Equal(fromPipe.CancellationTokenSource.Token, await fromPipe);
        Assert.Equal(2, started);
    }
}
