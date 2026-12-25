using System.Reflection;
using System.Runtime.CompilerServices;
using PipeEx.ConditionalExpressions;

namespace Consumer.Tests;

// The functions throw if they get a score that belongs to another branch. So these tests also check that only the
// right functions run.
public class IfExpressionsTests
{
    private static bool IsA(int score) => score >= 90;
    private static bool IsB(int score) => !IsA(score) ? score >= 80 : throw new InvalidOperationException("The first branch has already matched.");

    private static string A(int score) => score >= 90 ? "A" : throw new InvalidOperationException("The wrong branch runs.");
    private static string B(int score) => score is >= 80 and < 90 ? "B" : throw new InvalidOperationException("The wrong branch runs.");
    private static string F(int score) => score < 80 ? "F" : throw new InvalidOperationException("The wrong branch runs.");

    private static async Task<string> AAsync(int score) { await Task.Yield(); return A(score); }
    private static async Task<string> BAsync(int score) { await Task.Yield(); return B(score); }
    private static async Task<string> FAsync(int score) { await Task.Yield(); return F(score); }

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
        ];
        return Assert.AllAsync(chains, async chain =>
        {
            Assert.Equal("A", await chain.Value(95));
            Assert.Equal("B", await chain.Value(85));
            Assert.Equal("F", await chain.Value(42));
        });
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

// These calls are compile errors, except in code that is itself obsolete.
[Obsolete("Only to call the overloads of If that reject a function.")]
public class IfExpressionsRejectedFunctionTests
{
    private static void Log(int x) { }
    private static void LogAll() { }
    private static Task SaveAllAsync() => Task.CompletedTask;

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
    public void Test_If_FunctionWithoutParameter_IsRejected() =>
        AssertRejected("takes no parameter",
            () => 1.If(x => x <= 2, LogAll),
            () => 1.If(x => x <= 2, LogAll, LogAll),
            () => 1.If(x => x <= 2, SaveAllAsync),
            () => 1.If(x => x <= 2, () => SaveAllAsync()),
            () => 1.If(x => x <= 2, SaveAllAsync, SaveAllAsync),
            () => Task.FromResult(1).If(x => x <= 2, LogAll),
            () => Task.FromResult(1).If(x => x <= 2, LogAll, LogAll),
            () => Task.FromResult(1).If(x => x <= 2, SaveAllAsync),
            () => Task.FromResult(1).If(x => x <= 2, SaveAllAsync, SaveAllAsync));

    [Fact]
    public void Test_If_RejectedFunctions_AreCompileErrors() =>
        Assert.All(typeof(IfExpressions).GetMethods().Where(method => method.ReturnType == typeof(void)),
            method => Assert.True(method.GetCustomAttribute<ObsoleteAttribute>()?.IsError));
}

public class WhenAndGuardTests
{
    // Every overload that runs one action. The value is always 3.
    private static Case<Func<Func<int, bool>, Func<int, Task>, Task<int>>>[] AsyncForms { get; } =
    [
        new((condition, action) => 3.When(condition, action)),
        new((condition, action) => Task.FromResult(3).When(condition, action)),
        new(async (condition, action) => (await 3.Guard(condition, action)).Value),
        new(async (condition, action) => (await Task.FromResult(3).Guard(condition, action)).Value),
        new(async (condition, action) => (await 3.Guard(value => value > 0, _ => { }).Guard(condition, action)).Value),
        new(async (condition, action) => (await Task.FromResult(3).Guard(value => value > 0, _ => { }).Guard(condition, action)).Value),
        new((condition, action) => 3.Guard(value => !condition(value), _ => { }).Else(action)),
        new((condition, action) => Task.FromResult(3).Guard(value => !condition(value), _ => { }).Else(action)),
    ];

    private static Case<Func<Func<int, bool>, Action<int>, Task<int>>>[] SyncForms { get; } =
    [
        new((condition, action) => Task.FromResult(3.When(condition, action))),
        new((condition, action) => Task.FromResult(3).When(condition, action)),
        new((condition, action) => Task.FromResult(3.Guard(condition, action).Value)),
        new(async (condition, action) => (await Task.FromResult(3).Guard(condition, action)).Value),
        new((condition, action) => Task.FromResult(3.Guard(value => value > 0, _ => { }).Guard(condition, action).Value)),
        new(async (condition, action) => (await Task.FromResult(3).Guard(value => value > 0, _ => { }).Guard(condition, action)).Value),
        new((condition, action) => Task.FromResult(3.Guard(value => !condition(value), _ => { }).Else(action))),
        new((condition, action) => Task.FromResult(3).Guard(value => !condition(value), _ => { }).Else(action)),
    ];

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

    // Every overload of Guard that can follow another one.
    [Fact]
    public Task GuardChain_StopsAtTheFirstConditionThatDoesNotHold_AndThenRunsElse()
    {
        static bool First(int value) => value > 1;
        static bool Second(int value) => value != 2;   // holds for 1, too, but then the first one has not
        static async Task LogAsync(List<string> log, string text) { await Task.Yield(); log.Add(text); }

        Case<Func<int, List<string>, Task<int>>>[] chains =
        [
            new((x, log) => Task.FromResult(x.Guard(First, _ => log.Add("1")).Guard(Second, _ => log.Add("2")).Else(_ => log.Add("else")))),
            new((x, log) => x.Guard(First, _ => log.Add("1")).Guard(Second, _ => LogAsync(log, "2")).Else(_ => log.Add("else"))),
            new((x, log) => x.Guard(First, _ => LogAsync(log, "1")).Guard(Second, _ => log.Add("2")).Else(_ => log.Add("else"))),
            new((x, log) => x.Guard(First, _ => LogAsync(log, "1")).Guard(Second, _ => LogAsync(log, "2")).Else(_ => log.Add("else"))),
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
}
