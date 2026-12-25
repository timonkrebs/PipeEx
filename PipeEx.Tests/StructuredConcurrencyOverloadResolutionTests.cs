using System.Reflection;
using PipeEx;
using PipeEx.ConditionalExpressions;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// Many functions fit several overloads. If nothing ranked them, these calls would not compile (CS0121), so this file guards most
// of the behaviour just by compiling. The asserts check which overload ran.
public class StructuredConcurrencyOverloadResolutionTests : StructuredConcurrencyTestBase
{
    // Each job exists with and without a token, like most asynchronous .NET APIs.
    private static Task<string> Load(int v) => Task.FromResult($"{v}");
    private static Task<string> Load(int v, CancellationToken ct) => Task.FromResult($"{v} with token");

    private static Task<string> PairJob(int a, int b) => Task.FromResult($"{a}, {b}");
    private static Task<string> PairJob(int a, int b, CancellationToken ct) => Task.FromResult($"{a}, {b} with token");
    private static Task<string> PairJob((int, int) pair, CancellationToken ct) => Task.FromResult($"{pair} with token");

    private static Task<string> TripleJob(int a, int b, int c) => Task.FromResult($"{a}, {b}, {c}");
    private static Task<string> TripleJob(int a, int b, int c, CancellationToken ct) => Task.FromResult($"{a}, {b}, {c} with token");

    // These take a pair, or its elements.
    private static Task<string> PairOrElements((int, int) pair) => Task.FromResult($"{pair}");
    private static Task<string> PairOrElements(int a, int b) => Task.FromResult($"{a}, {b}");
    private static Task<string> PairOrElementsWithToken((int, int) pair, CancellationToken ct) => Task.FromResult($"{pair} with token");
    private static Task<string> PairOrElementsWithToken(int a, int b, CancellationToken ct) => Task.FromResult($"{a}, {b} with token");

    // Accepts anything, so it does not tell the compiler what type its argument should have.
    private static Task<string> Describe(object value) => Task.FromResult($"{value}");
    private static Task<string> DescribeWithToken(object value, CancellationToken ct) => Task.FromResult($"{value} with token");

    [Fact]
    public async Task AsyncLambda_FitsEverySource()
    {
        // It can return a Task, a ValueTask or a pipe, so it fits all of these overloads.
        static async Task<int> Add(int v) { await Task.Yield(); return v + 1; }

        StructuredTask<int>[] pipes =
        [
            1.I(async v => await Add(v)),
            (1, 0).I(async (v, _) => await Add(v)),
            1.Let(async v => await Add(v)).I((_, value) => value),
            Task.FromResult(1).I(async v => await Add(v)),
            Task.FromResult((1, 0)).I(async (v, _) => await Add(v)),
            Task.FromResult(1).Let(async v => await Add(v)).I((_, value) => value),
            new ValueTask<int>(1).I(async v => await Add(v)),
            new ValueTask<(int, int)>((1, 0)).I(async (v, _) => await Add(v)),
            new ValueTask<int>(1).Let(async v => await Add(v)).I((_, value) => value),
            Task.CompletedTask.I(async _ => await Add(1)),
            default(ValueTask).I(async _ => await Add(1)),
            Pipe(Task.FromResult(1)).I(async v => await Add(v)),
            Pipe(Task.FromResult((1, 0))).I(async (v, _) => await Add(v)),
            Pipe(Task.FromResult(1)).Let(async v => await Add(v)).I((_, value) => value),
            1.Let(() => Job()).I(async (v, _) => await Add(v)),
            1.Let(() => Job()).Let(async v => await Add(v)).I((_, _, value) => value),
            1.Let(() => Job()).Let(() => Job()).I(async (v, _, _) => await Add(v)),
        ];
        Assert.All(await Task.WhenAll(pipes.Select(pipe => pipe.AsTask())), result => Assert.Equal(2, result));
    }

    [Fact]
    public async Task FunctionThatTakesAnything_GetsTheResultAndNotTheTask()
    {
        Assert.Equal("5", await Task.FromResult(5).I(v => Describe(v)));
        Assert.Equal("5", await new ValueTask<int>(5).I(v => Describe(v)));
        Assert.Equal("5", await Pipe(Task.FromResult(5)).I(v => Describe(v)));
        Assert.Equal("5", await 5.Let(() => Job()).I(v => Describe(v)));
    }

    [Fact]
    public async Task FunctionForTheTaskItself_GetsItWithoutWaiting()
    {
        // For example to add a timeout. The source never finishes, so waiting for it first would hang.
        var never = new TaskCompletionSource<int>().Task;
        var fallback = Task.FromResult(-1);

        Task<Task<int>>[] stages =
        [
            never.I(t => Task.WhenAny(t, fallback)),
            never.I(t => Pipe(Task.WhenAny(t, fallback))),
            never.I((t, ct) => Task.WhenAny(t, fallback)),
            new ValueTask<int>(never).I(t => Task.WhenAny(t.AsTask(), fallback)),
            Pipe(never).I(p => Task.WhenAny(p, fallback)),
        ];
        foreach (var stage in stages)
            Assert.Same(fallback, await stage.WaitAsync(Timeout));

        var started = 0;
        _ = never.Let((Task<int> _) => { started++; return Job(); });
        _ = never.Let((Task<int> _) => { started++; return Pipe(Job()); });
        _ = never.Let((Task<int> _, CancellationToken ct) => { started++; return Job(); });
        Assert.Equal(3, started);

        // The next stage after a Let gets the result of the task or pipe, so it still has to wait for it.
        static StructuredDeferredTask<T, int> LetAlongside<T>(T source) => source.Let(() => Job());
        static StructuredDeferredTask<T, int> LetPipeAlongside<T>(T source) => source.Let(() => Pipe(Job()));
        Task[] chains =
        [
            FailAsync().Let((Task<int> _) => Job()).I((_, a) => a),
            FailAsync().Let((Task<int> _) => Pipe(Job())).I((_, a) => a),
            FailAsync().Let((Task<int> _, CancellationToken ct) => Job()).I((_, a) => a),
            LetAlongside(FailAsync()).I((_, a) => a),
            LetAlongside(Pipe(FailAsync())).I((_, a) => a),
            LetPipeAlongside(FailAsync()).I((_, a) => a),
        ];
        await AssertAllEnd(chains, TaskStatus.Faulted);
    }

    [Fact]
    public async Task FunctionReturningAPipeWithAnOpenLetValue_PassesOnThatPipe()
    {
        // So the next stage can still take the value.
        StructuredTask<StructuredDeferredTask<int, int>>[] pipes =
        [
            Task.FromResult(1).I(v => v.Let(() => Task.FromResult(2))),
            new ValueTask<int>(1).I(v => v.Let(() => Task.FromResult(2))),
            Pipe(Task.FromResult(1)).I(v => v.Let(() => Task.FromResult(2))),
        ];
        foreach (var pipe in pipes)
            Assert.Equal(3, await pipe.I(chain => chain.I((v, value) => v + value)));

        // The value of a Let is the result alone.
        Assert.Equal(1, await 0.Let(_ => 1.Let(() => Task.FromResult(2))).I((_, value) => value));
        Assert.Equal(1, await Job().Let(_ => 1.Let(() => Task.FromResult(2))).I((_, value) => value));
    }

    [Fact]
    public async Task JobWithTokenOverload_RunsTheTokenFreeOne()
    {
        Assert.Equal("5", await 5.I(Load));
        Assert.Equal("5", await Task.FromResult(5).I(Load));
        Assert.Equal("5", await new ValueTask<int>(5).I(Load));
        Assert.Equal("5", await Pipe(Task.FromResult(5)).I(Load));

        Assert.Equal("5", await 5.Let(Load).I((_, d) => d));
        Assert.Equal("5", await Task.FromResult(5).Let(Load).I((_, d) => d));
        Assert.Equal("5", await new ValueTask<int>(5).Let(Load).I((_, d) => d));
        Assert.Equal("5", await Pipe(Task.FromResult(5)).Let(Load).I((_, d) => d));
        Assert.Equal("5 and 5", await 5.Let(Load).Let(Load).I((_, d1, d2) => $"{d1} and {d2}"));
    }

    [Fact]
    public async Task TupleJobWithTokenOverload_RunsTheTokenFreeOne()
    {
        Assert.Equal("1, 2", await (1, 2).I(PairJob));
        Assert.Equal("1, 2", await Task.FromResult((1, 2)).I(PairJob));
        Assert.Equal("1, 2", await new ValueTask<(int, int)>((1, 2)).I(PairJob));
        Assert.Equal("1, 2", await Pipe(Task.FromResult((1, 2))).I(PairJob));

        Assert.Equal("1, 2, 3", await (1, 2, 3).I(TripleJob));
        Assert.Equal("1, 2, 3", await Task.FromResult((1, 2, 3)).I(TripleJob));
        Assert.Equal("1, 2, 3", await new ValueTask<(int, int, int)>((1, 2, 3)).I(TripleJob));
        Assert.Equal("1, 2, 3", await Pipe(Task.FromResult((1, 2, 3))).I(TripleJob));
    }

    [Fact]
    public async Task JobForATupleOrItsElements_GetsTheTuple()
    {
        Assert.Equal("(1, 2)", await Task.FromResult((1, 2)).I(PairOrElements));
        Assert.Equal("(1, 2)", await new ValueTask<(int, int)>((1, 2)).I(PairOrElements));
        Assert.Equal("(1, 2)", await Pipe(Task.FromResult((1, 2))).I(PairOrElements));
        // With PipeEx imported too, only a call that names the class is not ambiguous.
        Assert.Equal("(1, 2)", await StructuredConcurrency.I((1, 2), PairOrElements));

        Assert.Equal("(1, 2) with token", await (1, 2).I(PairOrElementsWithToken));
        Assert.Equal("(1, 2) with token", await Task.FromResult((1, 2)).I(PairOrElementsWithToken));
        Assert.Equal("(1, 2) with token", await new ValueTask<(int, int)>((1, 2)).I(PairOrElementsWithToken));
        Assert.Equal("(1, 2) with token", await Pipe(Task.FromResult((1, 2))).I(PairOrElementsWithToken));
    }

    [Fact]
    public async Task TwoParameterLambdaOnAPair_DestructuresIt()
    {
        // (a, b) could also be read as the whole pair and a token, which would describe "(1, 2)".
        Assert.Equal("1", await (1, 2).I((a, b) => Describe(a)));
        Assert.Equal("1", await Task.FromResult((1, 2)).I((a, b) => Describe(a)));
        Assert.Equal("1", await new ValueTask<(int, int)>((1, 2)).I((a, b) => Describe(a)));
        Assert.Equal("1", await Pipe(Task.FromResult((1, 2))).I((a, b) => Describe(a)));
    }

    [Fact]
    public async Task TwoParameterLambdaOnAPair_UsingTheTokenGetsPairAndToken()
    {
        Assert.Equal("(1, 2) with token", await (1, 2).I((pair, ct) => DescribeWithToken(pair, ct)));
        Assert.Equal("(1, 2) with token", await Task.FromResult((1, 2)).I((pair, ct) => DescribeWithToken(pair, ct)));
        Assert.Equal("(1, 2) with token", await new ValueTask<(int, int)>((1, 2)).I((pair, ct) => DescribeWithToken(pair, ct)));
        Assert.Equal("(1, 2) with token", await Pipe(Task.FromResult((1, 2))).I((pair, ct) => DescribeWithToken(pair, ct)));
    }

    [Fact]
    public async Task StageRightAfterLet_GetsItsValues()
    {
        var one = 1.Let(() => Task.FromResult(2));
        Assert.Equal("1, 2", await one.I(PairJob));
        Assert.Equal("2", await one.I((v, value) => Describe(value)));   // and not the token
        Assert.Equal("1 with token", await one.I((v, ct) => DescribeWithToken(v, ct)));
        Assert.Equal("2 with token", await one.I((v, value, ct) => DescribeWithToken(value, ct)));

        // On a pair, (v, value) could also be its two elements.
        var pair = (1, 2).Let(() => Task.FromResult(3));
        Assert.Equal("(1, 2)", await pair.I((v, value) => Describe(v)));
        Assert.Equal("3", await pair.I((v, value) => Describe(value)));

        var two = 1.Let(() => Task.FromResult(2)).Let(() => Task.FromResult(3));
        Assert.Equal("1, 2, 3", await two.I(TripleJob));
        Assert.Equal("3", await two.I((v, a, b) => Describe(b)));
        Assert.Equal("1 with token", await two.I((v, ct) => DescribeWithToken(v, ct)));
        Assert.Equal("3 with token", await two.I((v, a, b, ct) => DescribeWithToken(b, ct)));
    }

    [Fact]
    public async Task ConditionalExpressions_InsideOfAStage_WaitForPipesAndTasks()
    {
        var work = NewSource();
        StructuredTask<int> Run(int v) => v.I(_ => work.Task);
        Case<StructuredTask<int>>[] pipes =
        [
            new(Pipe(Job()).I(v => v.When(v => true, v => Run(v)))),
            new(Pipe(Job()).I(v => v.Guard(v => false, v => { }).Else(v => Run(v)))),
            new(Pipe(Job()).I(v => v.If(v => true, v => Run(v)).Else(v => Run(v)))),
            new(Pipe(Job()).I(v => v.If(v => false, v => Run(v), v => Run(v)))),
            new(Job().I(v => v.If(v => true, v => Run(v), v => Run(v)))),
        ];

        Assert.All(pipes, pipe => Assert.False(pipe.Value.AsTask().IsCompleted));
        work.SetException(new InvalidOperationException("boom"));
        await AssertAllEnd(pipes, TaskStatus.Faulted);
    }

    [Fact]
    public async Task IfAfterATask_TakesEveryFunctionThatDoesNotReturnAPipe()
    {
        static async Task<int> Add(int v) { await Task.Yield(); return v + 1; }

        Assert.Equal(2, await Job().If(v => v > 0, async v => await Add(v), async v => await Add(v)));
        Assert.Equal(2, await Job().If(v => v > 0, async v => await Add(v)).Else(async v => await Add(v)));
        Assert.Equal(2, await Job().If(v => v > 0, Add, Add));
        Assert.Equal(2, await Job().If(v => v > 0, Add).Else(Add));
        Assert.Equal(2, await Job().If(v => v > 0, v => v + 1, v => v));
        Assert.Equal(2, await Job().If(v => v > 0, v => v + 1).Else(v => v));
    }
}

// These calls are compile errors, except in code that is itself obsolete. Without the overloads that reject them, they would
// compile, and silently leave out a Let value, or not wait for a pipe.
[Obsolete("Only to call the overloads that reject a function.")]
public class StructuredConcurrencyRejectedCallTests : StructuredConcurrencyTestBase
{
    [Fact]
    public void ThirdLet_IsRejected()
    {
        var chain = 1.Let(() => Job()).Let(() => Job());
        AssertRejected(
            () => chain.Let(() => Job()),
            () => chain.Let(() => Pipe(Job())),
            () => chain.Let(_ => Job()),
            () => chain.Let(_ => Pipe(Job())),
            () => chain.Let(async _ => await Job()),
            () => chain.Let((_, ct) => Job()),
            () => chain.Let(Task.Delay));   // exists with and without a token
    }

    [Fact]
    public void StageThatTakesOnlyOneOfTwoLetValues_IsRejected()
    {
        var chain = 1.Let(() => Job()).Let(() => Job());
        AssertRejected(
            () => chain.I((a, b) => a + b),
            () => chain.I((a, b) => Job()),
            () => chain.I((a, b) => Pipe(Job())),
            () => chain.I((a, b, ct) => Job().WaitAsync(ct)));
    }

    // The functions ignore the value, so they fit the pipe itself, too.
    [Fact]
    public void ConditionalExpressionsDirectlyOnAPipe_AreRejected()
    {
        var pipe = Pipe(Job());
        AssertRejected(
            () => pipe.When(_ => true, _ => { }),
            () => pipe.When(_ => true, _ => 1),
            () => pipe.Guard(_ => true, _ => { }),
            () => pipe.Guard(_ => true, _ => 1),
            () => pipe.If(_ => true, _ => 1),
            () => pipe.If(_ => true, 1),
            () => pipe.If(_ => true, _ => 1, _ => Job()),
            () => pipe.If(_ => true, 1, 2));
    }

    private static void AssertRejected(params Action[] calls) =>
        Assert.All(calls, call => Assert.Throws<NotSupportedException>(call));

    [Fact]
    public void RejectedCalls_AreCompileErrors()
    {
        Type[] types = [typeof(StructuredConcurrency), typeof(StructuredTask<>), typeof(StructuredDeferredTask<,,>)];
        var methods = types.SelectMany(type => type.GetMethods());
        var attributes = methods.Select(method => method.GetCustomAttribute<ObsoleteAttribute>()).OfType<ObsoleteAttribute>();
        Assert.All(attributes, attribute => Assert.True(attribute.IsError));
    }
}
