using System.Reflection;
using System.Runtime.CompilerServices;
using PipeEx.ConditionalExpressions;

namespace Consumer.Tests;

// The functions throw if they get a score that belongs to another branch, the asynchronous ones before they return a task. So these tests
// also check that only the right functions run.
public class IfExpressionsTests
{
    private static bool IsA(int score) => score >= 90;
    private static bool IsB(int score) => !IsA(score) ? score >= 80 : throw new InvalidOperationException("The first branch has already matched.");

    private static string A(int score) => score >= 90 ? "A" : throw new InvalidOperationException("The wrong branch runs.");
    private static string B(int score) => score is >= 80 and < 90 ? "B" : throw new InvalidOperationException("The wrong branch runs.");
    private static string F(int score) => score < 80 ? "F" : throw new InvalidOperationException("The wrong branch runs.");

    private static Task<string> AAsync(int score) => Later(A(score));
    private static Task<string> BAsync(int score) => Later(B(score));
    private static Task<string> FAsync(int score) => Later(F(score));
    private static async Task<string> Later(string grade) { await Task.Yield(); return grade; }

    private static ValueTask<string> AValueAsync(int score) => new(AAsync(score));
    private static ValueTask<string> BValueAsync(int score) => new(BAsync(score));
    private static ValueTask<string> FValueAsync(int score) => new(FAsync(score));

    [Fact]
    public Task If_WithTwoBranches_RunsTheRightOne()
    {
        static bool IsF(int score) => score < 80;
        Case<Func<int, Task<string>>>[] forms =
        [
            new(score => Task.FromResult(score.If(IsF, F, A))),
            new(score => score.If(IsF, FAsync, AAsync)),
            new(score => score.If(IsF, FAsync, A)),
            new(score => score.If(IsF, F, AAsync)),
            new(score => Task.FromResult(score.If(IsF, "F", "A"))),
            new(score => Task.FromResult(score).If(IsF, F, A)),
            new(score => Task.FromResult(score).If(IsF, FAsync, AAsync)),
            new(score => Task.FromResult(score).If(IsF, FAsync, A)),
            new(score => Task.FromResult(score).If(IsF, F, AAsync)),
            new(score => Task.FromResult(score).If(IsF, FValueAsync, AValueAsync)),
            new(score => Task.FromResult(score).If(IsF, async score => await FAsync(score), async score => await AAsync(score))),
            new(score => Task.FromResult(score).If(IsF, "F", "A")),
        ];
        return Assert.AllAsync(forms, async form =>
        {
            Assert.Equal("F", await form.Value(42));
            Assert.Equal("A", await form.Value(95));
        });
    }

    [Fact]
    public Task IfChain_RunsTheFirstBranchThatMatches()
    {
        // Every overload of If, ElseIf and Else.
        Case<Func<int, Task<string>>>[] chains =
        [
            new(score => Task.FromResult(score.If(IsA, "A").ElseIf(IsB, "B").Else("F"))),
            new(score => Task.FromResult(score.If(IsA, A).ElseIf(IsB, B).Else(F))),
            new(score => score.If(IsA, A).ElseIf(IsB, B).Else(FAsync)),
            new(score => score.If(IsA, A).ElseIf(IsB, BAsync).Else(F)),
            new(score => score.If(IsA, AAsync).ElseIf(IsB, B).Else(FAsync)),
            new(score => Task.FromResult(score).If(IsA, "A").ElseIf(IsB, "B").Else("F")),
            new(score => Task.FromResult(score).If(IsA, A).ElseIf(IsB, B).Else(F)),
            new(score => Task.FromResult(score).If(IsA, AAsync).ElseIf(IsB, BAsync).Else(FAsync)),
            new(score => Task.FromResult(score).If(IsA, AValueAsync).ElseIf(IsB, BValueAsync).Else(FValueAsync)),
            new(score => Task.FromResult(score).If(IsA, async score => await AAsync(score)).ElseIf(IsB, async score => await BAsync(score)).Else(async score => await FAsync(score))),
        ];
        return Assert.AllAsync(chains, async chain =>
        {
            Assert.Equal("A", await chain.Value(95));
            Assert.Equal("B", await chain.Value(85));
            Assert.Equal("F", await chain.Value(42));
        });
    }

    // Here C# could also take the task for the result.
    [Fact]
    public async Task IfChain_OfObjects_AwaitsAsyncFunctions()
    {
        object a = "A";
        static async Task<object> LoadAsync(int score) { await Task.Yield(); return "F"; }

        Assert.Equal("F", await 42.If(IsA, a).Else(LoadAsync));
        Assert.Equal("F", await 42.If(IsA, a).ElseIf(score => score < 80, LoadAsync).Else(a));
        Assert.Equal("F", await Task.FromResult(42).If(IsA, a).Else(LoadAsync));
        Assert.Equal("F", await Task.FromResult(42).If(IsA, a).ElseIf(score => score < 80, LoadAsync).Else(a));
    }
}

// The functions here return a Task or ValueTask without a result.
public class IfExpressionsPlainTaskTests
{
    private static readonly Func<Func<Task>, Task>[] Forms = [.. FormsWith(run => run()), .. FormsWith(AwaitableOnce)];

    private static Func<Func<Task>, Task>[] FormsWith<T>(Func<Func<Task>, T> start)
    {
        var source = Task.FromResult(1);
        return
        [
            run => source.If(x => x <= 2, _ => start(run)),
            run => source.If(x => x <= 2, _ => start(run), NotExpected<T>),
            run => source.If(x => x > 2, NotExpected<T>, _ => start(run)),
            run => source.If(x => x > 2, NotExpected<T>).ElseIf(x => x <= 2, _ => start(run)),
            run => source.If(x => x > 2, NotExpected<T>).Else(_ => start(run)),
            run => source.If(x => x <= 2, _ => start(run)).ElseIf(x => x <= 2, NotExpected<T>).Else(NotExpected<T>),
        ];
    }

    private static T NotExpected<T>(int x) => throw new InvalidOperationException("The wrong branch runs.");

    // The ValueTasks of sockets and channels can only be awaited once, and so can this one.
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private static async ValueTask AwaitableOnce(Func<Task> run) => await run();

    [Fact]
    public Task Test_If_TaskSource_WaitsForPlainTask() => Assert.AllAsync(Forms, async form =>
    {
        var finished = false;
        await form(async () => { await Task.Delay(20); finished = true; });
        Assert.True(finished);
    });

    [Fact]
    public Task Test_If_TaskSource_ReportsFailureOfPlainTask() => Assert.AllAsync(Forms, form =>
        Assert.ThrowsAsync<TimeoutException>(() => form(async () => { await Task.Yield(); throw new TimeoutException(); })));

    [Fact]
    public async Task Test_If_TaskSource_ValueTaskCanBeAwaitedAgain() =>
        await await Task.FromResult(1).If(x => x <= 2, _ => AwaitableOnce(() => Task.Delay(1)), NotExpected<ValueTask>);
}

// C# can also treat a function as a value. The function would then never run. The calls that an overload rejects are compile errors, except
// in code that is itself obsolete.
[Obsolete("Only to call the overloads of If that reject a function.")]
public class IfExpressionsRejectedFunctionTests
{
    private static void Log(int x) { }
    private static void LogAll() { }
    private static Task SaveAllAsync() => Task.CompletedTask;
    private static Task SaveAsync(int x, CancellationToken ct = default) => Task.CompletedTask;

    private static void AssertRejected(string reason, params Action[] calls) =>
        Assert.All(calls, call => Assert.Contains(reason, Assert.Throws<NotSupportedException>(call).Message));

    [Fact]
    public void Test_If_FunctionWithoutResult_IsRejected() =>
        AssertRejected("has no result",
            () => 1.If(x => x <= 2, Log),
            () => 1.If(x => x <= 2, x => Log(x)),
            () => Task.FromResult(1).If(x => x <= 2, Log));

    [Fact]
    public void Test_IfElse_FunctionsWithoutCommonResult_AreRejected() =>
        AssertRejected("same type of result",
            () => 1.If(x => x <= 2, Log, Log),
            () => 1.If(x => x <= 2, x => int.Abs(x), x => x.ToString()),
            () => Task.FromResult(1).If(x => x <= 2, Log, Log));

    [Fact]
    public void Test_If_FunctionWithOtherParameters_IsRejected()
    {
        EventHandler handler = (_, _) => { };
        AssertRejected("only parameter",
            () => 1.If(x => x <= 2, LogAll),
            () => 1.If(x => x <= 2, () => SaveAllAsync()),
            () => 1.If(x => x <= 2, SaveAllAsync, SaveAllAsync),
            () => 1.If(x => x <= 2, SaveAsync),
            () => 1.If(x => x <= 2, SaveAsync, SaveAsync),
            () => 1.If(x => x <= 2, (string text) => text.Length),
            () => 1.If(x => x <= 2, handler),
            () => Task.FromResult(1).If(x => x <= 2, SaveAsync),
            () => Task.FromResult(1).If(x => x <= 2, SaveAsync, SaveAsync),
            () => Task.FromResult(1).If(_ => true, SaveAsync),
            () => Task.FromResult(1).If(_ => true, SaveAsync, SaveAsync));
    }

    [Fact]
    public void Test_If_RejectedFunctions_AreCompileErrors() =>
        Assert.All(typeof(IfExpressions).GetMethods().Where(method => method.ReturnType == typeof(void)),
            method => Assert.True(method.GetCustomAttribute<ObsoleteAttribute>()?.IsError));

    // The first call shows the mistake, whichever branch it takes.
    [Fact]
    public void AFunctionThatCSharpTakesAsAnObject_IsRejected()
    {
        object value = "a";
        Case<Action<Func<int, bool>>>[] calls =
        [
            new(condition => 1.If<int, object>(condition, () => "b")),
            new(condition => 1.If(condition, () => "b", value)),
            new(condition => 1.If(condition, value, () => "b")),
            new(condition => 1.If(condition, value).ElseIf(_ => true, () => "b")),
            new(condition => 1.If(_ => false, value).ElseIf(condition, () => "b")),
            new(condition => 1.If(condition, value).Else(() => "b")),
        ];
        Assert.All(calls, call =>
        {
            Assert.Throws<ArgumentException>(() => call.Value(_ => true));
            Assert.Throws<ArgumentException>(() => call.Value(_ => false));
        });
    }

    [Fact]
    public void AFunctionIsAValue_IfItIsTheResultOfTheChain()
    {
        Func<string> first = () => "a", second = () => "b";
        Assert.Same(second, 1.If(x => x > 2, _ => first).Else(second));
        Assert.Same(second, 1.If(x => x > 2, _ => first).ElseIf(x => x <= 2, second).Else(first));
    }
}

public class WhenAndGuardTests
{
    // Every overload that runs one action. The value is always 3.
    private static Case<Func<Func<int, bool>, Func<int, Task>, Task<int>>>[] AsyncForms { get; } =
    [
        new((condition, action) => 3.When(condition, async value => await action(value))),
        new((condition, action) => Task.FromResult(3).When(condition, async value => await action(value))),
        new(async (condition, action) => (await 3.Guard(condition, async value => await action(value))).Value),
        new(async (condition, action) => (await Task.FromResult(3).Guard(condition, async value => await action(value))).Value),
        new(async (condition, action) => (await 3.Guard(value => value > 0, _ => { }).Guard(condition, async value => await action(value))).Value),
        new(async (condition, action) => (await Task.FromResult(3).Guard(value => value > 0, _ => { }).Guard(condition, async value => await action(value))).Value),
        new((condition, action) => 3.Guard(value => !condition(value), _ => { }).Else(async value => await action(value))),
        new((condition, action) => Task.FromResult(3).Guard(value => !condition(value), _ => { }).Else(async value => await action(value))),
        new((condition, action) => 3.When(condition, value => Once(action(value)))),
        new((condition, action) => Task.FromResult(3).When(condition, value => Once(action(value)))),
        new(async (condition, action) => (await 3.Guard(condition, value => Once(action(value)))).Value),
        new(async (condition, action) => (await Task.FromResult(3).Guard(condition, value => Once(action(value)))).Value),
        new(async (condition, action) => (await 3.Guard(value => value > 0, _ => { }).Guard(condition, value => Once(action(value)))).Value),
        new(async (condition, action) => (await Task.FromResult(3).Guard(value => value > 0, _ => { }).Guard(condition, value => Once(action(value)))).Value),
        new((condition, action) => 3.Guard(value => !condition(value), _ => { }).Else(value => Once(action(value)))),
        new((condition, action) => Task.FromResult(3).Guard(value => !condition(value), _ => { }).Else(value => Once(action(value)))),
        new((condition, action) => 3.When(condition, value => OnceWithResult(action(value)))),
        new((condition, action) => Task.FromResult(3).When(condition, value => OnceWithResult(action(value)))),
        new(async (condition, action) => (await 3.Guard(condition, value => OnceWithResult(action(value)))).Value),
        new(async (condition, action) => (await Task.FromResult(3).Guard(condition, value => OnceWithResult(action(value)))).Value),
        new(async (condition, action) => (await 3.Guard(value => value > 0, _ => { }).Guard(condition, value => OnceWithResult(action(value)))).Value),
        new(async (condition, action) => (await Task.FromResult(3).Guard(value => value > 0, _ => { }).Guard(condition, value => OnceWithResult(action(value)))).Value),
        new((condition, action) => 3.Guard(value => !condition(value), _ => { }).Else(value => OnceWithResult(action(value)))),
        new((condition, action) => Task.FromResult(3).Guard(value => !condition(value), _ => { }).Else(value => OnceWithResult(action(value)))),

        // Calls without the syntax of extension methods only see the overloads of one class.
        new((condition, action) => WhenExpressions.When(Task.FromResult(3), condition, value => Once(action(value)))),
        new(async (condition, action) => (await GuardExpressions.Guard(Task.FromResult(3), condition, value => Once(action(value)))).Value),
        new((condition, action) => GuardExpressions.Else(Task.FromResult(3).Guard(value => !condition(value), _ => { }), value => Once(action(value)))),
    ];

    // The ValueTasks of sockets and channels can only be awaited once, and so can these.
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private static async ValueTask Once(Task task) => await task;

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    private static async ValueTask<string> OnceWithResult(Task task) { await task; return ""; }

    private static Case<Func<Func<int, bool>, Action<int>, Task<int>>>[] SyncForms { get; } =
    [
        new((condition, action) => Task.FromResult(3.When(condition, value => Run(action, value)))),
        new((condition, action) => Task.FromResult(3).When(condition, value => Run(action, value))),
        new((condition, action) => Task.FromResult(3.Guard(condition, value => Run(action, value)).Value)),
        new(async (condition, action) => (await Task.FromResult(3).Guard(condition, value => Run(action, value))).Value),
        new((condition, action) => Task.FromResult(3.Guard(value => value > 0, _ => { }).Guard(condition, value => Run(action, value)).Value)),
        new(async (condition, action) => (await Task.FromResult(3).Guard(value => value > 0, _ => { }).Guard(condition, value => Run(action, value))).Value),
        new((condition, action) => Task.FromResult(3.Guard(value => !condition(value), _ => { }).Else(value => Run(action, value)))),
        new((condition, action) => Task.FromResult(3).Guard(value => !condition(value), _ => { }).Else(value => Run(action, value))),
    ];

    // A result that is not a task does not matter, like the bool of HashSet.Add.
    private static bool Run(Action<int> action, int value) { action(value); return true; }

    [Fact]
    public async Task Action_RunsOnlyIfTheConditionHolds()
    {
        await Assert.AllAsync(SyncForms, form => AssertRuns(form.Value));
        await Assert.AllAsync(AsyncForms, form => AssertRuns((condition, action) => form.Value(condition, value => { action(value); return Task.CompletedTask; })));

        static async Task AssertRuns(Func<Func<int, bool>, Action<int>, Task<int>> run)
        {
            var values = new List<int>();
            Assert.Equal(3, await run(value => value > 3, values.Add));
            Assert.Empty(values);
            Assert.Equal(3, await run(value => value == 3, values.Add));
            Assert.Equal([3], values);
        }
    }

    [Fact]
    public Task AsyncAction_IsAwaited() => Assert.AllAsync(AsyncForms, async form =>
    {
        var action = new TaskCompletionSource();
        var result = form.Value(_ => true, _ => action.Task);
        Assert.False(result.IsCompleted);
        action.SetException(new TimeoutException());
        await Assert.ThrowsAsync<TimeoutException>(() => result);
    });

    // Every overload of Guard that can follow another one. A condition that ignores the value also fits the result of the first one.
    [Fact]
    public Task GuardChain_StopsAtTheFirstConditionThatDoesNotHold_AndThenRunsElse()
    {
        static bool First(int value) => value > 1;
        static bool Second(int value) => value != 2;   // holds for 1, too, but then the first one has not
        static async Task LogAsync(List<string> log, string text) { await Task.Yield(); log.Add(text); }

        Case<Func<int, List<string>, Task<int>>>[] chains =
        [
            new((x, log) => Task.FromResult(x.Guard(First, _ => log.Add("1")).Guard(_ => Second(x), _ => log.Add("2")).Else(_ => log.Add("else")))),
            new((x, log) => x.Guard(First, _ => log.Add("1")).Guard(_ => Second(x), _ => LogAsync(log, "2")).Else(_ => log.Add("else"))),
            new((x, log) => x.Guard(First, _ => log.Add("1")).Guard(_ => Second(x), _ => Once(LogAsync(log, "2"))).Else(_ => log.Add("else"))),
            new((x, log) => x.Guard(First, _ => log.Add("1")).Guard(_ => Second(x), _ => OnceWithResult(LogAsync(log, "2"))).Else(_ => log.Add("else"))),
            new((x, log) => x.Guard(First, _ => LogAsync(log, "1")).Guard(_ => Second(x), _ => log.Add("2")).Else(_ => log.Add("else"))),
            new((x, log) => x.Guard(First, _ => LogAsync(log, "1")).Guard(_ => Second(x), _ => LogAsync(log, "2")).Else(_ => log.Add("else"))),
            new((x, log) => x.Guard(First, _ => LogAsync(log, "1")).Guard(_ => Second(x), _ => Once(LogAsync(log, "2"))).Else(_ => log.Add("else"))),
            new((x, log) => x.Guard(First, _ => LogAsync(log, "1")).Guard(_ => Second(x), _ => OnceWithResult(LogAsync(log, "2"))).Else(_ => log.Add("else"))),
        ];
        return Assert.AllAsync(chains, async chain =>
        {
            foreach (var (value, expected) in new[] { (3, "1, 2"), (2, "1, else"), (1, "else") })
            {
                var log = new List<string>();
                Assert.Equal(value, await chain.Value(value, log));
                Assert.Equal(expected, string.Join(", ", log));
            }
        });
    }

    [Fact]
    public void Guard_TellsWhetherItsConditionDidNotHold()
    {
        Assert.False(3.Guard(value => value == 3, _ => { }).Skip);
        Assert.True(3.Guard(value => value != 3, _ => { }).Skip);
    }

    // Only the runtime knows what a dynamic function returns. C# must not take it for one that only throws.
    [Fact]
    public Task ActionWithADynamicResult_IsAwaited()
    {
        Case<Func<dynamic, Task>>[] calls =
        [
            new(run => 3.When(value => value == 3, _ => run())),
            new(run => 3.Guard(value => value == 3, _ => run())),
            new(run => 3.Guard(value => value == 3, _ => { }).Guard(value => value == 3, _ => run())),
            new(run => 3.Guard(value => value != 3, _ => { }).Else(_ => run())),
        ];
        return Assert.AllAsync(calls, async call =>
        {
            var finished = false;
            Func<Task> run = async () => { await Task.Yield(); finished = true; };
            await call.Value(run);
            Assert.True(finished);
        });
    }
}

// C# can also take a function that only throws for an asynchronous one. The exception would then be lost in a task.
public class ThrowingFunctionTests
{
    [Fact]
    public void AFunctionThatOnlyThrows_ThrowsRightAway()
    {
        Case<Action>[] calls =
        [
            new(() => 3.When(value => value == 3, _ => throw new TimeoutException())),
            new(() => 3.Guard(value => value == 3, _ => throw new TimeoutException())),
            new(() => 3.Guard(value => value == 3, _ => { }).Guard(_ => true, _ => throw new TimeoutException())),
            new(() => 3.Guard(value => value != 3, _ => { }).Else(_ => throw new TimeoutException())),
            new(() => 3.If(value => value != 3, "a").ElseIf(value => value == 3, _ => throw new TimeoutException())),
            new(() => 3.If(value => value != 3, "a").Else(_ => throw new TimeoutException())),
        ];
        Assert.All(calls, call => Assert.Throws<TimeoutException>(call.Value));
    }

    [Fact]
    public Task AfterATask_TheExceptionIsInTheTask()
    {
        var source = Task.FromResult(3);
        Case<Func<Task>>[] calls =
        [
            new(() => source.When(_ => true, _ => throw new TimeoutException())),
            new(() => source.Guard(_ => true, _ => throw new TimeoutException())),
            new(() => source.Guard(_ => true, _ => { }).Guard(_ => true, _ => throw new TimeoutException())),
            new(() => source.Guard(_ => false, _ => { }).Else(_ => throw new TimeoutException())),
            new(() => source.If(_ => false, "a").ElseIf(_ => true, _ => throw new TimeoutException())),
            new(() => source.If(_ => false, "a").Else(_ => throw new TimeoutException())),
        ];
        return Assert.AllAsync(calls, call => Assert.ThrowsAsync<TimeoutException>(call.Value));
    }

    // Otherwise, a loop that starts many calls would end at the first one that fails, and nobody would await the others.
    [Fact]
    public Task AConditionThatThrows_FailsTheTaskOfTheCall()
    {
        static bool Fails(int value) => throw new TimeoutException();
        Case<Func<Task>>[] calls =
        [
            new(() => 3.If(Fails, _ => Task.FromResult("a"), _ => Task.FromResult("b"))),
            new(() => 3.If(Fails, _ => Task.FromResult("a"), _ => "b")),
            new(() => 3.If(Fails, _ => "a", _ => Task.FromResult("b"))),
            new(() => 3.If(Fails, _ => Task.FromResult("a"))),
            new(() => 3.If(_ => false, "a").ElseIf(Fails, _ => Task.FromResult("b"))),
            new(() => 3.When(Fails, _ => Task.CompletedTask)),
            new(() => 3.Guard(Fails, _ => Task.CompletedTask)),
        ];
        return Assert.AllAsync(calls, async call =>
        {
            var task = call.Value();
            await Assert.ThrowsAsync<TimeoutException>(() => task);
        });
    }

    [Fact]
    public async Task AFunctionThatOnlyThrows_DoesNotRunWithoutAReason()
    {
        // The types show that the call stays synchronous.
        int value = 3.When(value => value > 3, _ => throw new TimeoutException())
            .Guard(value => value == 3, _ => { }).Else(_ => throw new TimeoutException())
            .Guard(value => value > 3, _ => throw new TimeoutException()).Else(_ => { })
            .Guard(value => value == 3, _ => { }).Guard(value => value > 3, _ => throw new TimeoutException()).Guard(value => value == 3, _ => throw new TimeoutException()).Else(_ => { });
        string text = 3.If(value => value == 3, "a").ElseIf(value => value == 3, _ => throw new TimeoutException()).Else(_ => throw new TimeoutException());

        Assert.Equal(3, value);
        Assert.Equal("a", text);
        Assert.Equal("a", await Task.FromResult(3).If(value => value == 3, "a").ElseIf(value => value == 3, _ => throw new TimeoutException()).Else(_ => throw new TimeoutException()));
    }
}

public class FunctionsThatFitATaskTests
{
    // These functions fit the task as well as its result.
    [Fact]
    public Task FunctionsThatIgnoreTheValue_WaitForTheTask()
    {
        Case<Func<Task<string?>, Func<bool>, Task>>[] calls =
        [
            new((source, condition) => source.If(_ => condition(), _ => "a", _ => "b")),
            new((source, condition) => source.If(_ => condition(), _ => Task.FromResult("a"), _ => Task.FromResult("b"))),
            new((source, condition) => source.If(_ => condition(), _ => Task.FromResult("a"), _ => "b")),
            new((source, condition) => source.If(_ => condition(), _ => "a", _ => Task.FromResult("b"))),
            new((source, condition) => source.If(_ => condition(), "a", "b")),
            new((source, condition) => source.If(_ => condition(), _ => "a")),
            new((source, condition) => source.If(_ => condition(), _ => Task.FromResult("a"))),
            new((source, condition) => source.If(_ => condition(), "a")),
            new((source, condition) => source.When(_ => condition(), _ => { })),
            new((source, condition) => source.When(_ => condition(), _ => Task.CompletedTask)),
            new((source, condition) => source.When(_ => condition(), _ => ValueTask.CompletedTask)),
            new((source, condition) => source.When(_ => condition(), _ => ValueTask.FromResult("a"))),
            new((source, condition) => source.Guard(_ => condition(), _ => { })),
            new((source, condition) => source.Guard(_ => condition(), _ => Task.CompletedTask)),
            new((source, condition) => source.Guard(_ => condition(), _ => ValueTask.CompletedTask)),
            new((source, condition) => source.Guard(_ => condition(), _ => ValueTask.FromResult("a"))),
        ];
        return Assert.AllAsync(calls, async call =>
        {
            var source = new TaskCompletionSource<string?>();
            var runs = 0;
            var result = call.Value(source.Task, () => ++runs == 1);
            Assert.Equal(0, runs);
            source.SetResult(null);
            await result;
            Assert.Equal(1, runs);
        });
    }

    [Fact]
    public async Task ACheckForNull_IsAboutTheResult() =>
        Assert.Equal("missing", await Task.FromResult<string?>(null).If(text => text is null, "missing", "found"));

    // Such a function can, for example, add a timeout.
    [Fact]
    public async Task AFunctionThatTakesTheTask_GetsTheTask()
    {
        var source = Task.FromResult(3);
        Task<int> Same(Task<int> task) { Assert.Same(source, task); return task; }
        Func<Task<int>, Task<int>> same = Same;   // C# can also treat it as a value

        Assert.Equal(3, await source.If(_ => true, Same, Same));
        Assert.Equal(3, await source.If(_ => true, same, same));
        Assert.Equal(3, await source.If(_ => false, Same).Else(Same));
        Assert.Equal(3, await source.If(_ => false, same).Else(same));
        Assert.Equal(3, await source.When(task => task.IsCompleted, task => Assert.Same(source, task)));
    }
}
