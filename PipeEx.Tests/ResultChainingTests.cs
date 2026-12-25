using PipeEx.ResultChaining;

namespace Consumer.Tests;

public class ResultChainingTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static Result<int, string> Success(int value) => Result<int, string>.Success(value);
    private static Result<int, string> Failure(string failure) => Result<int, string>.Failure(failure);
    private static Task<Result<int, string>> Async(Result<int, string> result) => Task.FromResult(result);

    private static T NotExpected<T>() => throw new InvalidOperationException("This function must not run.");

    [Fact]
    public void Result_IsEitherASuccessOrAFailure()
    {
        Result<int, string> success = 5, failure = "boom";

        Assert.Equal((true, false, 5), (success.IsSuccess, success.IsFailure, success.SuccessValue));
        Assert.Throws<InvalidOperationException>(() => success.FailureValue);
        Assert.Equal((false, true, "boom"), (failure.IsSuccess, failure.IsFailure, failure.FailureValue));
        Assert.Throws<InvalidOperationException>(() => failure.SuccessValue);
        Assert.Equal(success, 5.ToSuccess<int, string>());
        Assert.Equal(failure, "boom".ToFailure<int, string>());
    }

    [Fact]
    public void MatchAndSwitch_RunTheFunctionForTheState()
    {
        Assert.Equal("S5", Success(5).Match(s => $"S{s}", _ => NotExpected<string>()));
        Assert.Equal("Fboom", Failure("boom").Match(_ => NotExpected<string>(), f => $"F{f}"));

        var log = new List<string>();
        Success(5).Switch(s => log.Add($"S{s}"), f => log.Add($"F{f}"));
        Failure("boom").Switch(s => log.Add($"S{s}"), f => log.Add($"F{f}"));
        Assert.Equal(["S5", "Fboom"], log);
    }

    // Every overload that runs a job and passes on its result. The jobs do not use the token.
    private static readonly Case<Func<Result<int, string>, Func<int, Result<int, string>>, Task<Result<int, string>>>>[] Links =
    [
        new((source, job) => Async(source.Then(job))),
        new((source, job) => Async(source.Then(job, (_, f) => f))),
        new((source, job) => source.Then(v => Async(job(v)))),
        new((source, job) => source.Then(v => Async(job(v)), (_, f) => Async(f))),
        new((source, job) => Async(source).Then(job)),
        new((source, job) => Async(source).Then(job, (_, f) => f)),
        new((source, job) => Async(source).Then(v => Async(job(v)))),
        new((source, job) => Async(source).Then(v => Async(job(v)), (_, f) => Async(f))),
        new((source, job) => Async(source).Then((v, _) => Async(job(v)), default)),
        new((source, job) => Async(source).Then((v, _) => Async(job(v)), (_, f, _) => Async(f), default)),
        new((source, job) => Async(source.IfThen(_ => true, job))),
        new((source, job) => Async(source).IfThen(_ => true, v => Async(job(v)))),
        new((source, job) => Async(source).IfThen((_, _) => true, (v, _) => Async(job(v)), default)),
        new((source, job) => Async(source).ThenForEach(_ => new[] { "item" }, (v, _) => Async(job(v)))),
        new((source, job) => Async(source).ThenForEach(_ => new[] { "item" }, (v, _, _) => Async(job(v)), default)),
        new((source, job) => Async(source).ThenWaitForAll((_, results) => results.Single(), v => Async(job(v)))),
        new((source, job) => Async(source).ThenWaitForAll((_, _, results) => results.Single(), default, true, (v, _) => Async(job(v)))),
        new((source, job) => Async(source).ThenWaitForFirst(v => Async(job(v)))),
        new((source, job) => Async(source).ThenWaitForFirst(default, true, (v, _) => Async(job(v)))),
    ];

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

        var boom = Failure("boom");
        Assert.Equal(boom, await Async(boom).ThenWaitForAll(_ => NotExpected<Task<Result<int, string>>>()));
        Assert.Equal(boom, await Async(boom).ThenWaitForAll(default, true, (_, _) => NotExpected<Task<Result<int, string>>>()));
        Assert.Equal(boom, boom.ToResult(_ => NotExpected<int>()));
        Assert.Equal(boom, await Async(boom).ToResult(_ => NotExpected<int>()));
        Assert.Equal(boom, await Async(boom).ToResult(_ => NotExpected<int>(), default));
    }

    [Fact]
    public async Task ToResult_ConvertsTheValue()
    {
        var converted = Result<string, string>.Success("value 1");
        Assert.Equal(converted, Success(1).ToResult(v => $"value {v}"));
        Assert.Equal(converted, await Async(Success(1)).ToResult(v => $"value {v}"));
        Assert.Equal(converted, await Async(Success(1)).ToResult(v => $"value {v}", default));
    }

    // Every overload with an onFailure, on the value 1.
    private static readonly Case<Func<Func<int, Result<int, string>>, Func<int, string, Result<int, string>>, Task<Result<int, string>>>>[] LinksWithOnFailure =
    [
        new((job, onFailure) => Async(Success(1).Then(job, onFailure))),
        new((job, onFailure) => Success(1).Then(v => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(Success(1)).Then(job, onFailure)),
        new((job, onFailure) => Async(Success(1)).Then(v => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(Success(1)).Then((v, _) => Async(job(v)), (s, f, _) => Async(onFailure(s, f)), default)),
        new((job, onFailure) => Async(Success(1).IfThen(_ => true, job, onFailure))),
        new((job, onFailure) => Async(Success(1)).IfThen(_ => true, v => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(Success(1)).IfThen((_, _) => true, (v, _) => Async(job(v)), default, onFailure: (s, f, _) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(Success(1)).ThenForEach(_ => new[] { "item" }, (v, _) => Async(job(v)), (s, f) => Async(onFailure(s, f)))),
        new((job, onFailure) => Async(Success(1)).ThenForEach(_ => new[] { "item" }, (v, _, _) => Async(job(v)), default, onFailure: (s, f, _) => Async(onFailure(s, f)))),
    ];

    [Fact]
    public Task OnFailure_CanChangeTheFailureButNotTurnItIntoASuccess() => Assert.AllAsync(LinksWithOnFailure, async link =>
    {
        Assert.Equal(Failure("boom after 1"), await link.Value(_ => "boom", (value, failure) => $"{failure} after {value}"));
        Assert.Equal(Failure("boom"), await link.Value(_ => "boom", (_, _) => 99));
        Assert.Equal(Success(2), await link.Value(v => v + 1, (_, _) => NotExpected<Result<int, string>>()));
    });

    [Fact]
    public async Task IfThen_PassesOnTheValueIfTheConditionIsFalse()
    {
        Assert.Equal(Success(3), Success(3).IfThen(v => v != 3, _ => NotExpected<Result<int, string>>()));
        Assert.Equal(Success(3), await Async(Success(3)).IfThen(v => v != 3, _ => NotExpected<Task<Result<int, string>>>()));
        Assert.Equal(Success(3), await Async(Success(3)).IfThen((v, _) => v != 3, (_, _) => NotExpected<Task<Result<int, string>>>(), default));
    }

    [Fact]
    public async Task ThenForEach_PassesEachResultToTheNextItemUntilOneFails()
    {
        Assert.Equal(Success(123), await Async(Success(0)).ThenForEach(_ => new[] { 1, 2, 3 }, (v, item) => Async(v * 10 + item)));

        var log = new List<string>();
        var result = await Async(Success(0)).ThenForEach(
            _ => new[] { 1, 2, 3 },
            (v, item) => { log.Add($"{v}+{item}"); return Async(item == 2 ? "boom" : v + item); },
            (original, failure) => Async($"{failure} after {original}"));
        Assert.Equal(["0+1", "1+2"], log);
        Assert.Equal(Failure("boom after 0"), result);
    }

    [Fact]
    public async Task ThenWaitForAll_WithoutAStrategy_ReturnsTheFirstFailureOrTheOriginalValue()
    {
        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForAll(_ => Async(2), _ => Async(3)));
        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForAll(default, true, (_, _) => Async(2), (_, _) => Async(3)));
        Assert.Equal(Failure("a"), await Async(Success(1)).ThenWaitForAll(_ => Async(2), _ => Async("a"), _ => Async("b")));
        Assert.Equal(Failure("a"), await Async(Success(1)).ThenWaitForAll(default, true, (_, _) => Async(2), (_, _) => Async("a"), (_, _) => Async("b")));
    }

    [Fact]
    public async Task ThenWaitForAll_GivesTheStrategyTheValueAndAllResults() =>
        Assert.Equal(Failure("1: 2, 3"), await Async(Success(1)).ThenWaitForAll(
            (value, results) => $"{value}: {string.Join(", ", results.Select(r => r.SuccessValue))}",
            v => Async(v + 1), v => Async(v + 2)));

    [Fact]
    public async Task ParallelJobs_RunAtTheSameTime()
    {
        // The first job only ends after the second one has started.
        static Func<int, Task<Result<int, string>>>[] NewJobs()
        {
            var started = new TaskCompletionSource();
            return [async v => { await started.Task; return v; }, v => { started.SetResult(); return Async(v); }];
        }

        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForAll(NewJobs()).WaitAsync(Timeout));
        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForFirst(NewJobs()).WaitAsync(Timeout));
    }

    [Fact]
    public async Task ParallelJobs_CanBeNone()
    {
        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForAll());
        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForAll((_, _) => NotExpected<Result<int, string>>()));
        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForAll(CancellationToken.None));
        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForFirst());
        Assert.Equal(Success(1), await Async(Success(1)).ThenWaitForFirst(CancellationToken.None));
    }

    // Every overload with a token, and how many functions get it. A job that fails lets onFailure run, too.
    private delegate Task<Result<int, string>> LinkWithToken(Task<Result<int, string>> source, Action<CancellationToken> seen, CancellationToken ct, bool throws);

    private static readonly (int Functions, Case<LinkWithToken> Link)[] LinksWithToken =
    [
        (1, new((source, seen, ct, throws) => source.Then(Job(seen), ct, throws))),
        (2, new((source, seen, ct, throws) => source.Then(FailingJob(seen), OnFailure(seen), ct, throws))),
        (2, new((source, seen, ct, throws) => source.IfThen((_, token) => { seen(token); return true; }, Job(seen), ct, throws))),
        (2, new((source, seen, ct, throws) => source.IfThen((_, _) => true, FailingJob(seen), ct, throws, OnFailure(seen)))),
        (3, new((source, seen, ct, throws) => source.ThenForEach(_ => new[] { 1, 2, 3 }, (v, _, token) => Job(seen)(v, token), ct, throws))),
        (2, new((source, seen, ct, throws) => source.ThenForEach(_ => new[] { 1, 2, 3 }, (v, _, token) => FailingJob(seen)(v, token), ct, throws, OnFailure(seen)))),
        (0, new((source, seen, ct, throws) => source.ToResult(v => v, ct, throws))),
        (2, new((source, seen, ct, throws) => source.ThenWaitForAll(ct, throws, Job(seen), Job(seen)))),
        (3, new((source, seen, ct, throws) => source.ThenWaitForAll((v, token, _) => { seen(token); return v; }, ct, throws, Job(seen), Job(seen)))),
        (2, new((source, seen, ct, throws) => source.ThenWaitForFirst(ct, throws, Job(seen), Job(seen)))),
    ];

    private static Func<int, CancellationToken, Task<Result<int, string>>> Job(Action<CancellationToken> seen) =>
        (v, token) => { seen(token); return Async(v); };
    private static Func<int, CancellationToken, Task<Result<int, string>>> FailingJob(Action<CancellationToken> seen) =>
        (_, token) => { seen(token); return Async("boom"); };
    private static Func<int, string, CancellationToken, Task<Result<int, string>>> OnFailure(Action<CancellationToken> seen) =>
        (_, failure, token) => { seen(token); return Async(failure); };

    [Fact]
    public Task CancelledToken_SkipsTheRestOfTheChain() => Assert.AllAsync(LinksWithToken, async test =>
    {
        var cancelled = new CancellationToken(true);
        static void NotExpected(CancellationToken _) => NotExpected<int>();

        await Assert.ThrowsAsync<OperationCanceledException>(() => test.Link.Value(Async(1), NotExpected, cancelled, true));
        // A failure before is more important.
        Assert.Equal(Failure("boom"), await test.Link.Value(Async("boom"), NotExpected, cancelled, true));
    });

    [Fact]
    public Task CancelledToken_WithoutThrowing_IsLeftToTheFunctions() => Assert.AllAsync(LinksWithToken, async test =>
    {
        var seen = new List<CancellationToken>();
        await test.Link.Value(Async(1), seen.Add, new CancellationToken(true), false);
        Assert.Equal(test.Functions, seen.Count(token => token.IsCancellationRequested));
    });

    [Fact]
    public async Task ThenForEach_StopsBetweenTwoItemsWhenCancelled()
    {
        using var cts = new CancellationTokenSource();
        var items = new List<int>();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Async(0).ThenForEach(
            _ => new[] { 1, 2, 3 }, (v, item, _) => { items.Add(item); cts.Cancel(); return Async(v); }, cts.Token));
        Assert.Equal([1], items);
    }

    [Fact]
    public async Task ThenWaitForFirst_ReturnsTheFirstResultAndCancelsTheOtherJobs()
    {
        var cancelled = new TaskCompletionSource();
        async Task<Result<int, string>> UntilCancelled(int v, CancellationToken token)
        {
            try { await Task.Delay(System.Threading.Timeout.Infinite, token); }
            finally { _ = token.WaitHandle; cancelled.SetResult(); }   // Throws if the source of the token has already been disposed.
            return v;
        }

        Assert.Equal(Success(2), await Async(1).ThenWaitForFirst(default, true, UntilCancelled, (v, _) => Async(v + 1)).WaitAsync(Timeout));
        await cancelled.Task.WaitAsync(Timeout);

        // Without a token, the others just go on.
        Assert.Equal(Success(2), await Async(1).ThenWaitForFirst(_ => new TaskCompletionSource<Result<int, string>>().Task, v => Async(v + 1)).WaitAsync(Timeout));
    }

    [Fact]
    public async Task ThenWaitForFirst_PassesOnACancellationToTheJobs()
    {
        using var cts = new CancellationTokenSource();
        var result = Async(1).ThenWaitForFirst(cts.Token, true, async (v, token) => { await Task.Delay(System.Threading.Timeout.Infinite, token); return v; });

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.WaitAsync(Timeout));
    }

    [Fact]
    public async Task ThenWaitForFirst_AJobThatDoesNotStart_CancelsTheOnesBeforeIt()
    {
        CancellationToken seen = default;
        await Assert.ThrowsAsync<TimeoutException>(() => Async(1).ThenWaitForFirst(default, true,
            (v, token) => { seen = token; return new TaskCompletionSource<Result<int, string>>().Task; },
            (_, _) => throw new TimeoutException()));
        Assert.True(seen.IsCancellationRequested);
    }

    [Fact]
    public async Task ThenWaitForFirst_ObservesTheFailuresOfTheOtherJobs()
    {
        // The first job fails, too. That must not keep the others from being observed.
        await AssertObserved(fail => Async(1).ThenWaitForFirst(_ => Fail("first"), _ => fail()));
        await AssertObserved(fail => Async(1).ThenWaitForFirst(default, true, (_, _) => Fail("first"), (_, _) => fail()));
        await AssertObserved(fail => Async(1).ThenWaitForFirst(default, true, (_, _) => fail(), (_, _) => throw new TimeoutException()));

        static Task<Result<int, string>> Fail(string message) => Task.FromException<Result<int, string>>(new InvalidOperationException(message));

        static async Task AssertObserved(Func<Func<Task<Result<int, string>>>, Task> chain)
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
        static async Task Run(Func<Func<Task<Result<int, string>>>, Task> chain, string message)
        {
            var gate = new TaskCompletionSource();
            async Task<Result<int, string>> FailLater() { await gate.Task; throw new InvalidOperationException(message); }

            await Assert.ThrowsAnyAsync<Exception>(() => chain(FailLater));
            gate.SetResult();   // Runs the rest of the job, and what observes it, right here.
        }
    }
}
