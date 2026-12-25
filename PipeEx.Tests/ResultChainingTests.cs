using PipeEx.ResultChaining;

namespace Consumer.Tests;

public class ResultChainingTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static Result<int, string> Success(int value) => Result<int, string>.Success(value);
    private static Result<int, string> Failure(string failure) => Result<int, string>.Failure(failure);
    private static Task<Result<int, string>> Async(Result<int, string> result) => Task.FromResult(result);
    private static Task<Result<int, string>> Never() => new TaskCompletionSource<Result<int, string>>().Task;

    private static T NotExpected<T>() => throw new InvalidOperationException("This function must not run.");

    [Fact]
    public async Task Result_IsEitherASuccessOrAFailure()
    {
        Result<int, string> success = 5, failure = "boom";

        Assert.Equal((true, false, 5, "Success(5)"), (success.IsSuccess, success.IsFailure, success.SuccessValue, success.ToString()));
        Assert.Contains("Success(5)", Assert.Throws<InvalidOperationException>(() => success.FailureValue).Message);
        Assert.Equal((false, true, "boom", "Failure(boom)"), (failure.IsSuccess, failure.IsFailure, failure.FailureValue, failure.ToString()));
        Assert.Contains("Failure(boom)", Assert.Throws<InvalidOperationException>(() => failure.SuccessValue).Message);
        Assert.Equal(success, 5.ToSuccess<int, string>());
        Assert.Equal(success, await Task.FromResult(5).ToSuccess<int, string>());
        Assert.Equal(failure, "boom".ToFailure<int, string>());
        Assert.True(default(Result<int, string>).IsFailure);
    }

    [Fact]
    public async Task MatchAndSwitch_RunTheFunctionForTheState()
    {
        Assert.Equal("S5", Success(5).Match(s => $"S{s}", _ => NotExpected<string>()));
        Assert.Equal("Fboom", Failure("boom").Match(_ => NotExpected<string>(), f => $"F{f}"));
        Assert.Equal("S5", await Async(5).Match(s => $"S{s}", _ => NotExpected<string>()));
        Assert.Equal("Fboom", await Async("boom").Match(_ => NotExpected<Task<string>>(), f => Task.FromResult($"F{f}")));

        var log = new List<string>();
        Success(5).Switch(s => log.Add($"S{s}"), f => log.Add($"F{f}"));
        Failure("boom").Switch(s => log.Add($"S{s}"), f => log.Add($"F{f}"));
        Assert.Equal(["S5", "Fboom"], log);

        // A function that returns a plain task has no result, but Match still waits for it.
        var saved = new TaskCompletionSource();
        var end = Async(5).Match(_ => saved.Task, _ => NotExpected<Task>());
        Assert.False(end.IsCompleted);
        saved.SetResult();
        await end;
    }

    // Every overload that runs a job and passes on its result. The jobs do not use the token.
    private delegate Task<Result<int, string>> Link(Result<int, string> source, Func<int, Result<int, string>> job);

    private static readonly Case<Link>[] SynchronousLinks =
    [
        new((source, job) => Async(source.Then(job))),
        new((source, job) => Async(source.Then(job, (_, f) => Failure(f)))),
        new((source, job) => Async(source.IfThen(_ => true, job))),
        new((source, job) => Async(source.ThenForEach(_ => new[] { "item" }, (v, _) => job(v)))),
    ];

    private static readonly Case<Link>[] AsynchronousLinks =
    [
        new((source, job) => source.Then(v => Async(job(v)))),
        new((source, job) => source.Then(v => Async(job(v)), (_, f) => Async(f))),
        new((source, job) => source.Then((v, _) => Async(job(v)), default)),
        new((source, job) => source.Then((v, _) => Async(job(v)), (_, f, _) => Async(f), default)),
        new((source, job) => source.IfThen(_ => true, v => Async(job(v)))),
        new((source, job) => source.IfThen((_, _) => true, (v, _) => Async(job(v)), default)),
        new((source, job) => source.ThenForEach(_ => new[] { "item" }, (v, _) => Async(job(v)))),
        new((source, job) => source.ThenForEach(_ => new[] { "item" }, (v, _, _) => Async(job(v)), default)),
        new((source, job) => source.ThenWaitForAll((_, results) => results.Single(), v => Async(job(v)))),
        new((source, job) => source.ThenWaitForAll((_, _, results) => results.Single(), default, true, (v, _) => Async(job(v)))),
        new((source, job) => source.ThenWaitForFirst(v => Async(job(v)))),
        new((source, job) => source.ThenWaitForFirst(default, true, (v, _) => Async(job(v)))),

        new((source, job) => Async(source).Then(job)),
        new((source, job) => Async(source).Then(job, (_, f) => Failure(f))),
        new((source, job) => Async(source).Then(v => Async(job(v)))),
        new((source, job) => Async(source).Then(v => Async(job(v)), (_, f) => Async(f))),
        new((source, job) => Async(source).Then((v, _) => Async(job(v)), default)),
        new((source, job) => Async(source).Then((v, _) => Async(job(v)), (_, f, _) => Async(f), default)),
        new((source, job) => Async(source).IfThen(_ => true, job)),
        new((source, job) => Async(source).IfThen(_ => true, v => Async(job(v)))),
        new((source, job) => Async(source).IfThen((_, _) => true, (v, _) => Async(job(v)), default)),
        new((source, job) => Async(source).ThenForEach(_ => new[] { "item" }, (v, _) => job(v))),
        new((source, job) => Async(source).ThenForEach(_ => new[] { "item" }, (v, _) => Async(job(v)))),
        new((source, job) => Async(source).ThenForEach(_ => new[] { "item" }, (v, _, _) => Async(job(v)), default)),
        new((source, job) => Async(source).ThenWaitForAll((_, results) => results.Single(), v => Async(job(v)))),
        new((source, job) => Async(source).ThenWaitForAll((_, _, results) => results.Single(), default, true, (v, _) => Async(job(v)))),
        new((source, job) => Async(source).ThenWaitForFirst(v => Async(job(v)))),
        new((source, job) => Async(source).ThenWaitForFirst(default, true, (v, _) => Async(job(v)))),
    ];

    private static readonly Case<Link>[] Links = [.. SynchronousLinks, .. AsynchronousLinks];

    [Fact]
    public Task AJob_GetsTheValueAndPassesOnItsResult() => Assert.AllAsync(Links, async link =>
    {
        Assert.Equal(Success(20), await link.Value(Success(2), v => v * 10));
        Assert.Equal(Failure("2!"), await link.Value(Success(2), v => $"{v}!"));
    });

    [Fact]
    public async Task AFailure_SkipsTheRestOfTheChain()
    {
        await Assert.AllAsync(Links, async link =>
            Assert.Equal(Failure("boom"), await link.Value(Failure("boom"), _ => NotExpected<Result<int, string>>())));
        await Assert.AllAsync(ParallelLinks, async link =>
            Assert.Equal(Failure("boom"), await link.Value(Failure("boom"), _ => NotExpected<Task<Result<int, string>>>())));
    }

    [Fact]
    public Task AnExceptionOfAJob_EndsUpInTheTask() => Assert.AllAsync(AsynchronousLinks, async link =>
    {
        var chain = link.Value(Success(1), _ => throw new ArithmeticException());
        await Assert.ThrowsAsync<ArithmeticException>(() => chain);
    });

    [Fact]
    public Task Then_CanGoOnWithAnotherType()
    {
        static Result<decimal, string> Half(int value) => value % 2 == 0 ? value / 2m : "odd";
        static string Explain(int value, string failure) => $"{value} is {failure}";

        return Assert.AllAsync<Case<Func<Result<int, string>, Task<Result<decimal, string>>>>>(
        [
            new(source => Task.FromResult(source.Then(Half, Explain))),
            new(source => source.Then(v => Task.FromResult(Half(v)), (v, f) => Task.FromResult(Explain(v, f)))),
            new(source => Async(source).Then(Half, Explain)),
            new(source => Async(source).Then(v => Task.FromResult(Half(v)), (v, f) => Task.FromResult(Explain(v, f)))),
        ], async then =>
        {
            Assert.Equal(2m, (await then.Value(Success(4))).SuccessValue);
            Assert.Equal("5 is odd", (await then.Value(Success(5))).FailureValue);
            Assert.Equal("boom", (await then.Value(Failure("boom"))).FailureValue);
        });
    }

    // The onFailure is an "in" parameter, so it refers to the variable of the caller.
    [Fact]
    public void Then_KeepsItsOnFailureIfTheJobChangesTheVariable()
    {
        Func<int, string, string> onFailure = (_, failure) => failure;
        var result = Success(1).Then(_ => { onFailure = (_, _) => NotExpected<string>(); return Result<decimal, string>.Failure("boom"); }, onFailure);
        Assert.Equal("boom", result.FailureValue);
    }

    [Fact]
    public Task ToResult_ConvertsTheValueAndWaitsForIt() => Assert.AllAsync<Case<Func<Result<int, string>, Func<int, char>, Task<Result<char, string>>>>>(
    [
        new((source, convert) => Task.FromResult(source.ToResult(convert))),
        new((source, convert) => source.ToResult(v => Task.FromResult(convert(v)))),
        new((source, convert) => Async(source).ToResult(convert)),
        new((source, convert) => Async(source).ToResult(v => Task.FromResult(convert(v)))),
        new((source, convert) => Async(source).ToResult(convert, default)),
        new((source, convert) => Async(source).ToResult(v => Task.FromResult(convert(v)), default)),
    ], async toResult =>
    {
        Assert.Equal('A', (await toResult.Value(Success(65), v => (char)v)).SuccessValue);
        Assert.Equal("boom", (await toResult.Value(Failure("boom"), _ => NotExpected<char>())).FailureValue);
    });

    // Every overload with an onFailure, on the value 1.
    private static readonly Case<Func<Func<int, Result<int, string>>, Func<int, string, Result<int, string>>, Task<Result<int, string>>>>[] LinksWithOnFailure =
    [
        new((job, onFailure) => Async(Success(1).Then(job, onFailure))),
        new((job, onFailure) => Success(1).Then(v => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Success(1).Then((v, _) => Async(job(v)), (s, f, _) => Async(onFailure(s, f)), default)),
        new((job, onFailure) => Async(Success(1).IfThen(_ => true, job, onFailure))),
        new((job, onFailure) => Success(1).IfThen(_ => true, v => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Success(1).IfThen((_, _) => true, (v, _) => Async(job(v)), default, onFailure: (s, f, _) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(Success(1).ThenForEach(_ => new[] { "item" }, (v, _) => job(v), onFailure))),
        new((job, onFailure) => Success(1).ThenForEach(_ => new[] { "item" }, (v, _) => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Success(1).ThenForEach(_ => new[] { "item" }, (v, _, _) => Async(job(v)), default, onFailure: (s, f, _) => Async(onFailure(s, f)))),

        new((job, onFailure) => Async(1).Then(job, onFailure)),
        new((job, onFailure) => Async(1).Then(v => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(1).Then((v, _) => Async(job(v)), (s, f, _) => Async(onFailure(s, f)), default)),
        new((job, onFailure) => Async(1).IfThen(_ => true, job, onFailure)),
        new((job, onFailure) => Async(1).IfThen(_ => true, v => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(1).IfThen((_, _) => true, (v, _) => Async(job(v)), default, onFailure: (s, f, _) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(1).ThenForEach(_ => new[] { "item" }, (v, _) => job(v), onFailure)),
        new((job, onFailure) => Async(1).ThenForEach(_ => new[] { "item" }, (v, _) => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(1).ThenForEach(_ => new[] { "item" }, (v, _, _) => Async(job(v)), default, onFailure: (s, f, _) => Async(onFailure(s, f)))),
    ];

    [Fact]
    public Task OnFailure_CanChangeTheFailureButNotTurnItIntoASuccess() => Assert.AllAsync(LinksWithOnFailure, async link =>
    {
        Assert.Equal(Failure("boom after 1"), await link.Value(_ => "boom", (value, failure) => $"{failure} after {value}"));
        Assert.Equal(Failure("boom"), await link.Value(_ => "boom", (_, _) => 99));
        Assert.Equal(Success(2), await link.Value(v => v + 1, (_, _) => NotExpected<Result<int, string>>()));
        // An exception is not a failure.
        await Assert.ThrowsAsync<ArithmeticException>(() => link.Value(_ => throw new ArithmeticException(), (_, _) => NotExpected<Result<int, string>>()));
    });

    [Fact]
    public async Task IfThen_PassesOnTheValueIfTheConditionIsFalse()
    {
        Assert.Equal(Success(3), Success(3).IfThen(v => v != 3, _ => NotExpected<Result<int, string>>()));
        Assert.Equal(Success(3), await Success(3).IfThen(v => v != 3, _ => NotExpected<Task<Result<int, string>>>()));
        Assert.Equal(Success(3), await Success(3).IfThen((v, _) => v != 3, (_, _) => NotExpected<Task<Result<int, string>>>(), default));
        Assert.Equal(Success(3), await Async(3).IfThen(v => v != 3, _ => NotExpected<Result<int, string>>()));
        Assert.Equal(Success(3), await Async(3).IfThen(v => v != 3, _ => NotExpected<Task<Result<int, string>>>()));
        Assert.Equal(Success(3), await Async(3).IfThen((v, _) => v != 3, (_, _) => NotExpected<Task<Result<int, string>>>(), default));
    }

    private delegate Task<Result<int, string>> ForEachLink(
        Func<int, IEnumerable<int>> items, Func<int, int, Result<int, string>> job, Func<int, string, Result<int, string>> onFailure);

    [Fact]
    public Task ThenForEach_PassesEachResultToTheNextItemUntilOneFails() => Assert.AllAsync<Case<ForEachLink>>(
    [
        new((items, job, onFailure) => Async(Success(0).ThenForEach(items, job, onFailure))),
        new((items, job, onFailure) => Success(0).ThenForEach(items, (v, item) => Async(job(v, item)), (s, f) => Async(onFailure(s, f)))),
        new((items, job, onFailure) => Success(0).ThenForEach(items, (v, item, _) => Async(job(v, item)), default, onFailure: (s, f, _) => Async(onFailure(s, f)))),
        new((items, job, onFailure) => Async(0).ThenForEach(items, job, onFailure)),
        new((items, job, onFailure) => Async(0).ThenForEach(items, (v, item) => Async(job(v, item)), (s, f) => Async(onFailure(s, f)))),
        new((items, job, onFailure) => Async(0).ThenForEach(items, (v, item, _) => Async(job(v, item)), default, onFailure: (s, f, _) => Async(onFailure(s, f)))),
    ], async link =>
    {
        Assert.Equal(Success(123), await link.Value(_ => [1, 2, 3], (v, item) => v * 10 + item, (_, _) => NotExpected<Result<int, string>>()));

        // After the failure, it does not even ask for another item.
        static IEnumerable<int> Items(int _) { yield return 1; yield return 2; yield return NotExpected<int>(); }
        var log = new List<string>();
        var result = await link.Value(
            Items,
            (v, item) => { log.Add($"{v}+{item}"); return item == 2 ? "boom" : v + item; },
            (original, failure) => $"{failure} after {original}");
        Assert.Equal(["0+1", "1+2"], log);
        Assert.Equal(Failure("boom after 0"), result);
    });

    private interface IError;
    private sealed record NotFound(int Value) : IError;

    // None of these calls compiles without the "in" parameters of the library.
    [Fact]
    public async Task CallsThatFitTwoOverloads_AreNotAmbiguous()
    {
        // A function that only throws fits a synchronous job as well as an asynchronous one.
        Assert.Throws<ArithmeticException>(() => Success(1).IfThen(_ => true, _ => throw new ArithmeticException()));
        Assert.Throws<ArithmeticException>(() => Success(1).ThenForEach(_ => new[] { 1 }, (_, _) => throw new ArithmeticException()));
        Assert.Throws<ArithmeticException>(() => Success(1).ToResult<char, int, string>(_ => throw new ArithmeticException()));
        await Assert.ThrowsAsync<ArithmeticException>(() => Async(1).IfThen(_ => true, _ => throw new ArithmeticException()));
        await Assert.ThrowsAsync<ArithmeticException>(() => Async(1).ThenForEach(_ => new[] { 1 }, (_, _) => throw new ArithmeticException()));
        await Assert.ThrowsAsync<ArithmeticException>(() => Async(1).ToResult<char, int, string>(_ => throw new ArithmeticException()));
        await Assert.ThrowsAsync<ArithmeticException>(() => Async(1).ToResult<char, int, string>(_ => throw new ArithmeticException(), default));

        // A NotFound is an IError as well as a result with this failure, so it fits two kinds of onFailure.
        Result<int, IError> one = 1;
        static Result<int, IError> Fail(int _) => new NotFound(0);
        static Task<Result<int, IError>> FailAsync(int _) => Task.FromResult(Fail(0));
        Assert.Equal(new NotFound(1), one.Then(Fail, (v, _) => new NotFound(v)).FailureValue);
        Assert.Equal(new NotFound(1), (await one.Then(FailAsync, async (v, _) => new NotFound(v))).FailureValue);
        Assert.Equal(new NotFound(1), (await Task.FromResult(one).Then(Fail, (v, _) => new NotFound(v))).FailureValue);
        Assert.Equal(new NotFound(1), (await Task.FromResult(one).Then(FailAsync, async (v, _) => new NotFound(v))).FailureValue);
    }

    // Every overload that runs jobs at the same time. The jobs do not use the token.
    private delegate Task<Result<int, string>> ParallelLink(Result<int, string> source, params Func<int, Task<Result<int, string>>>[] jobs);

    private static Func<int, CancellationToken, Task<Result<int, string>>>[] WithToken(Func<int, Task<Result<int, string>>>[] jobs) =>
        Array.ConvertAll(jobs, job => new Func<int, CancellationToken, Task<Result<int, string>>>((v, _) => job(v)));

    private static readonly Case<ParallelLink>[] LinksForAll =
    [
        new((source, jobs) => source.ThenWaitForAll(jobs)),
        new((source, jobs) => source.ThenWaitForAll(default, true, WithToken(jobs))),
        new((source, jobs) => Async(source).ThenWaitForAll(jobs)),
        new((source, jobs) => Async(source).ThenWaitForAll(default, true, WithToken(jobs))),
    ];

    private static Result<int, string> Merge(int value, List<Result<int, string>> results) => $"{value}: {string.Join(", ", results)}";

    private static readonly Case<ParallelLink>[] LinksForAllThatMerge =
    [
        new((source, jobs) => source.ThenWaitForAll(Merge, jobs)),
        new((source, jobs) => source.ThenWaitForAll((v, _, results) => Merge(v, results), default, true, WithToken(jobs))),
        new((source, jobs) => Async(source).ThenWaitForAll(Merge, jobs)),
        new((source, jobs) => Async(source).ThenWaitForAll((v, _, results) => Merge(v, results), default, true, WithToken(jobs))),
    ];

    private static readonly Case<ParallelLink>[] LinksForFirst =
    [
        new((source, jobs) => source.ThenWaitForFirst(jobs)),
        new((source, jobs) => source.ThenWaitForFirst(default, true, WithToken(jobs))),
        new((source, jobs) => Async(source).ThenWaitForFirst(jobs)),
        new((source, jobs) => Async(source).ThenWaitForFirst(default, true, WithToken(jobs))),
    ];

    private static readonly Case<ParallelLink>[] ParallelLinks = [.. LinksForAll, .. LinksForAllThatMerge, .. LinksForFirst];

    [Fact]
    public Task ThenWaitForAll_WithoutAStrategy_ReturnsTheFirstFailureOrTheOriginalValue() => Assert.AllAsync(LinksForAll, async link =>
    {
        Assert.Equal(Success(1), await link.Value(Success(1), _ => Async(2), _ => Async(3)));
        Assert.Equal(Failure("a"), await link.Value(Success(1), _ => Async(2), _ => Async("a"), _ => Async("b")));
    });

    [Fact]
    public Task ThenWaitForAll_GivesTheStrategyTheValueAndTheResultsInTheOrderOfTheJobs() => Assert.AllAsync(LinksForAllThatMerge, async link =>
    {
        var first = new TaskCompletionSource<Result<int, string>>();
        var chain = link.Value(Success(1), _ => first.Task, v => Async($"a{v}"));
        first.SetResult(2);
        Assert.Equal(Failure("1: Success(2), Failure(a1)"), await chain);
    });

    [Fact]
    public Task ThenWaitForAll_WaitsForTheOtherJobsIfOneThrowsRightAway() => Assert.AllAsync([.. LinksForAll, .. LinksForAllThatMerge], async link =>
    {
        TaskCompletionSource<Result<int, string>> before = new(), after = new();
        var chain = link.Value(Success(1), _ => before.Task, _ => throw new ArithmeticException(), _ => after.Task);

        before.SetResult(1);
        Assert.False(chain.IsCompleted);
        after.SetResult(1);
        await Assert.ThrowsAsync<ArithmeticException>(() => chain);
    });

    [Fact]
    public Task ParallelJobs_RunAtTheSameTime() => Assert.AllAsync(ParallelLinks, async link =>
    {
        // The first job only ends after the second one has started.
        var started = new TaskCompletionSource();
        await link.Value(Success(1), async v => { await started.Task; return v; }, v => { started.SetResult(); return Async(v); }).WaitAsync(Timeout);
    });

    [Fact]
    public Task ParallelJobs_CanBeNone() => Assert.AllAsync(ParallelLinks, async link => Assert.Equal(Success(1), await link.Value(Success(1))));

    // Every overload with a token, and how many functions get it. A job that fails lets onFailure run, too.
    private delegate Task<Result<int, string>> LinkWithToken(Result<int, string> source, Action<CancellationToken> seen, CancellationToken ct, bool throws);

    private static readonly (int Functions, Case<LinkWithToken> Link)[] LinksWithToken =
    [
        (1, new((source, seen, ct, throws) => source.Then(Job(seen), ct, throws))),
        (2, new((source, seen, ct, throws) => source.Then(FailingJob(seen), OnFailure(seen), ct, throws))),
        (2, new((source, seen, ct, throws) => source.IfThen(Condition(seen), Job(seen), ct, throws))),
        (3, new((source, seen, ct, throws) => source.IfThen(Condition(seen), FailingJob(seen), ct, throws, OnFailure(seen)))),
        (1, new((source, seen, ct, throws) => source.ThenForEach(_ => new[] { "item" }, ForEachItem(Job(seen)), ct, throws))),
        (2, new((source, seen, ct, throws) => source.ThenForEach(_ => new[] { "item" }, ForEachItem(FailingJob(seen)), ct, throws, OnFailure(seen)))),
        (2, new((source, seen, ct, throws) => source.ThenWaitForAll(ct, throws, Job(seen), Job(seen)))),
        (3, new((source, seen, ct, throws) => source.ThenWaitForAll((v, token, _) => { seen(token); return v; }, ct, throws, Job(seen), Job(seen)))),
        (2, new((source, seen, ct, throws) => source.ThenWaitForFirst(ct, throws, Job(seen), Job(seen)))),

        (1, new((source, seen, ct, throws) => Async(source).Then(Job(seen), ct, throws))),
        (2, new((source, seen, ct, throws) => Async(source).Then(FailingJob(seen), OnFailure(seen), ct, throws))),
        (2, new((source, seen, ct, throws) => Async(source).IfThen(Condition(seen), Job(seen), ct, throws))),
        (3, new((source, seen, ct, throws) => Async(source).IfThen(Condition(seen), FailingJob(seen), ct, throws, OnFailure(seen)))),
        (1, new((source, seen, ct, throws) => Async(source).ThenForEach(_ => new[] { "item" }, ForEachItem(Job(seen)), ct, throws))),
        (2, new((source, seen, ct, throws) => Async(source).ThenForEach(_ => new[] { "item" }, ForEachItem(FailingJob(seen)), ct, throws, OnFailure(seen)))),
        (0, new((source, seen, ct, throws) => Async(source).ToResult(v => v, ct, throws))),
        (0, new((source, seen, ct, throws) => Async(source).ToResult(v => Task.FromResult(v), ct, throws))),
        (2, new((source, seen, ct, throws) => Async(source).ThenWaitForAll(ct, throws, Job(seen), Job(seen)))),
        (3, new((source, seen, ct, throws) => Async(source).ThenWaitForAll((v, token, _) => { seen(token); return v; }, ct, throws, Job(seen), Job(seen)))),
        (2, new((source, seen, ct, throws) => Async(source).ThenWaitForFirst(ct, throws, Job(seen), Job(seen)))),
    ];

    private static Func<int, CancellationToken, bool> Condition(Action<CancellationToken> seen) =>
        (_, token) => { seen(token); return true; };
    private static Func<int, CancellationToken, Task<Result<int, string>>> Job(Action<CancellationToken> seen) =>
        (v, token) => { seen(token); return Async(v); };
    private static Func<int, CancellationToken, Task<Result<int, string>>> FailingJob(Action<CancellationToken> seen) =>
        (_, token) => { seen(token); return Async("boom"); };
    private static Func<int, string, CancellationToken, Task<Result<int, string>>> ForEachItem(Func<int, CancellationToken, Task<Result<int, string>>> job) =>
        (v, _, token) => job(v, token);
    private static Func<int, string, CancellationToken, Task<Result<int, string>>> OnFailure(Action<CancellationToken> seen) =>
        (_, failure, token) => { seen(token); return Async(failure); };

    [Fact]
    public Task CancelledToken_SkipsTheRestOfTheChain() => Assert.AllAsync(LinksWithToken, async test =>
    {
        var cancelled = new CancellationToken(true);
        static void NotExpected(CancellationToken _) => NotExpected<int>();

        await Assert.ThrowsAsync<OperationCanceledException>(() => test.Link.Value(Success(1), NotExpected, cancelled, true));
        // A failure before is more important.
        Assert.Equal(Failure("boom"), await test.Link.Value(Failure("boom"), NotExpected, cancelled, true));
    });

    [Fact]
    public async Task CancelledToken_IsNoticedAfterTheJobThatWasRunning()
    {
        using var cts = new CancellationTokenSource();
        var job = new TaskCompletionSource<Result<int, string>>();
        var chain = Async(1).Then((_, _) => job.Task, cts.Token).Then((_, _) => NotExpected<Task<Result<int, string>>>(), cts.Token);
        cts.Cancel();
        job.SetResult(1);
        await Assert.ThrowsAsync<OperationCanceledException>(() => chain);
    }

    // The token is checked before a link, not between its functions or after them. What it has done is not lost.
    [Fact]
    public Task CancelledToken_DoesNotInterruptALink() => Assert.AllAsync(LinksWithToken, async test =>
    {
        using var cts = new CancellationTokenSource();
        var functions = 0;
        await test.Link.Value(Success(1), _ => { functions++; cts.Cancel(); }, cts.Token, true);
        Assert.Equal(test.Functions, functions);
    });

    [Fact]
    public Task CancelledToken_WithoutThrowing_IsLeftToTheFunctions() => Assert.AllAsync(LinksWithToken, async test =>
    {
        var seen = new List<CancellationToken>();
        await test.Link.Value(Success(1), seen.Add, new CancellationToken(true), false);
        Assert.Equal(test.Functions, seen.Count(token => token.IsCancellationRequested));
    });

    [Fact]
    public async Task ThenForEach_ChecksTheTokenBeforeTheItemsAndBeforeEachOfThem()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() => Async(0).ThenForEach(
            _ => NotExpected<int[]>(), (v, _, _) => Async(v), new CancellationToken(true)));

        using var cts = new CancellationTokenSource();
        var items = new List<int>();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Async(0).ThenForEach(
            _ => new[] { 1, 2 }, (v, item, _) => { items.Add(item); cts.Cancel(); return Async(v); }, cts.Token));
        Assert.Equal([1], items);
    }

    [Fact]
    public Task ThenWaitForFirst_ReturnsWhatEndsFirst() => Assert.AllAsync(LinksForFirst, async link =>
    {
        Assert.Equal(Success(2), await link.Value(Success(1), _ => Never(), v => Async(v + 1)).WaitAsync(Timeout));
        Assert.Equal(Failure("a"), await link.Value(Success(1), _ => Never(), _ => Async("a")).WaitAsync(Timeout));

        // A job that throws right away ends like any other one, too: first or too late.
        await Assert.ThrowsAsync<ArithmeticException>(() => link.Value(Success(1), _ => Never(), _ => throw new ArithmeticException()).WaitAsync(Timeout));
        Assert.Equal(Success(2), await link.Value(Success(1), v => Async(v + 1), _ => throw new ArithmeticException()));
    });

    [Fact]
    public Task ThenWaitForFirst_CancelsTheOtherJobs() => Assert.AllAsync<Case<Func<Task<Result<int, string>>>>>(
        [new(() => Async(1)), new(() => Async("a")), new(() => throw new ArithmeticException())], async first =>
    {
        var cancelled = new TaskCompletionSource();
        async Task<Result<int, string>> UntilCancelled(int v, CancellationToken token)
        {
            try { await Task.Delay(System.Threading.Timeout.Infinite, token); }
            finally { _ = token.WaitHandle; cancelled.SetResult(); }   // Throws if the source of the token has already been disposed.
            return v;
        }

        await Record.ExceptionAsync(() => Async(1).ThenWaitForFirst(default, true, UntilCancelled, (_, _) => first.Value()));
        await cancelled.Task.WaitAsync(Timeout);
    });

    [Fact]
    public async Task ThenWaitForFirst_PassesOnACancellationToTheJobs()
    {
        using var cts = new CancellationTokenSource();
        var result = Async(1).ThenWaitForFirst(cts.Token, true, async (v, token) => { await Task.Delay(System.Threading.Timeout.Infinite, token); return v; });

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.WaitAsync(Timeout));
    }

    // Usual for an older API: token.Register(server.Stop), where Stop returns after the server has ended.
    [Fact]
    public async Task ThenWaitForFirst_ACallbackOfTheTokenCanWaitForItsJob()
    {
        using var cts = new CancellationTokenSource();
        var result = Async(1).ThenWaitForFirst(cts.Token, true, (v, token) =>
        {
            var stop = new ManualResetEventSlim();
            var ended = new TaskCompletionSource<Result<int, string>>();
            var server = new Thread(() => { stop.Wait(); ended.SetResult(v); }) { IsBackground = true };
            server.Start();
            token.Register(() => { stop.Set(); server.Join(); });
            return ended.Task;
        });

        await Task.Run(cts.Cancel).WaitAsync(Timeout);
        Assert.Equal(Success(1), await result.WaitAsync(Timeout));
    }

    [Fact]
    public async Task ThenWaitForFirst_DoesNotWaitForTheCallbacksOfTheToken()
    {
        using var returned = new ManualResetEventSlim();
        var callback = new TaskCompletionSource<bool>();
        await Async(1).ThenWaitForFirst(default, true, (v, token) =>
        {
            token.Register(() => callback.SetResult(returned.Wait(Timeout)));
            return Async(v);
        });
        returned.Set();

        Assert.True(await callback.Task.WaitAsync(Timeout));
    }

    [Fact]
    public async Task ThenWaitForFirst_LeavesNothingAtTheTokenOfTheCaller()
    {
        using var cts = new CancellationTokenSource();
        var handle = await Run(cts.Token);

        for (var start = DateTime.UtcNow; handle.IsAlive && DateTime.UtcNow - start < Timeout; await Task.Yield())
            GC.Collect();
        Assert.False(handle.IsAlive);

        // The handle lives as long as the source of the token that the jobs get.
        static async Task<WeakReference> Run(CancellationToken ct)
        {
            WeakReference? handle = null;
            await Async(1).ThenWaitForFirst(ct, true, (_, token) => { handle = new(token.WaitHandle); return Never(); }, (v, _) => Async(v)).WaitAsync(Timeout);
            return handle!;
        }
    }

    [Fact]
    public async Task ThenWaitForFirst_ObservesTheExceptionsOfTheOtherJobsAndOfTheCallbacks()
    {
        // The first job fails, too, and another one never ends. That must not keep the others from being observed.
        await AssertObserved((exception, later) => Assert.ThrowsAsync<ArithmeticException>(() => Async(1).ThenWaitForFirst(
            _ => throw new ArithmeticException(), _ => Never(), _ => FailLater(exception, later)).WaitAsync(Timeout)));
        await AssertObserved((exception, later) => Assert.ThrowsAsync<ArithmeticException>(() => Async(1).ThenWaitForFirst(default, true,
            (_, _) => throw new ArithmeticException(), (_, _) => Never(), (_, _) => FailLater(exception, later)).WaitAsync(Timeout)));

        // The exception of a callback does not replace the result, not even if it belongs to the job that ended first.
        await AssertObserved(async (exception, _) =>
        {
            var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.Equal(Success(1), await Async(1).ThenWaitForFirst(default, true,
                (v, token) => { token.Register(() => { called.SetResult(); throw exception; }); return Async(v); }));
            await called.Task.WaitAsync(Timeout);
        });

        static async Task<Result<int, string>> FailLater(Exception exception, Task later) { await later; throw exception; }

        static async Task AssertObserved(Func<Exception, Task, Task> chain)
        {
            // Filtered by its message, because the event also reports the tasks of other tests.
            var message = Guid.NewGuid().ToString();
            var unobserved = 0;
            void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
            {
                if (e.Exception.ToString().Contains(message)) Interlocked.Increment(ref unobserved);
            }

            TaskScheduler.UnobservedTaskException += OnUnobserved;
            try
            {
                // Several times, because a callback of the last chain may still be running when the garbage is collected.
                for (var i = 0; i < 10; i++)
                    await Run(chain, message);

                GC.Collect();
                GC.WaitForPendingFinalizers();
                Assert.Equal(0, unobserved);
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= OnUnobserved;
            }
        }

        // Separate, so that nothing keeps the failed task alive.
        static async Task Run(Func<Exception, Task, Task> chain, string message)
        {
            var gate = new TaskCompletionSource();
            await chain(new InvalidOperationException(message), gate.Task);
            gate.SetResult();   // Runs the rest of the job right here.
        }
    }
}
