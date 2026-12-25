namespace PipeEx.ResultChaining;

/// <summary>The links of <see cref="ResultChaining"/> for functions that take a <see cref="CancellationToken"/>.</summary>
/// <remarks>
/// A link checks the token before it runs its first function, and <c>ThenForEach</c> also before each item. If it has been cancelled, the chain
/// ends with an <see cref="OperationCanceledException"/>. With <c>throwOnCancellation: false</c>, the functions have to look at the token themselves.
/// </remarks>
/// <example><code><![CDATA[
/// return LoadOrderAsync(id, ct).ToSuccess<Order, Failure>()
///     .Then(CheckStockAsync, ct)
///     .ThenWaitForFirst(ct, true, BookCourierAsync, BookPostAsync);
/// ]]></code></example>
public static class ResultChainingWithCancellation
{
    /// <inheritdoc cref="ResultChaining.Then{S, F}(Result{S, F}, Func{S, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>> nextJob,
        CancellationToken ct, bool throwOnCancellation = true) =>
        source.Check(ct, throwOnCancellation).Then(value => nextJob(value, ct));

    /// <inheritdoc cref="ResultChaining.Then{S, F}(Result{S, F}, Func{S, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>> nextJob,
        CancellationToken ct, bool throwOnCancellation = true) =>
        Task.FromResult(source).Then(nextJob, ct, throwOnCancellation);

    /// <inheritdoc cref="ResultChaining.Then{S, F}(Result{S, F}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>> nextJob,
        Func<TSuccess, TFailure, CancellationToken, Task<Result<TSuccess, TFailure>>> onFailure,
        CancellationToken ct, bool throwOnCancellation = true) =>
        source.Check(ct, throwOnCancellation).Then(value => nextJob(value, ct), (value, failure) => onFailure(value, failure, ct));

    /// <inheritdoc cref="ResultChaining.Then{S, F}(Result{S, F}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>> nextJob,
        Func<TSuccess, TFailure, CancellationToken, Task<Result<TSuccess, TFailure>>> onFailure,
        CancellationToken ct, bool throwOnCancellation = true) =>
        Task.FromResult(source).Then(nextJob, onFailure, ct, throwOnCancellation);

    /// <inheritdoc cref="ResultChaining.IfThen{S, F}(Result{S, F}, Func{S, bool}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> IfThen<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, CancellationToken, bool> condition,
        Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>> nextJob,
        CancellationToken ct, bool throwOnCancellation = true,
        Func<TSuccess, TFailure, CancellationToken, Task<Result<TSuccess, TFailure>>>? onFailure = null) =>
        source.Check(ct, throwOnCancellation).IfThen(
            value => condition(value, ct), value => nextJob(value, ct),
            onFailure is null ? null : (value, failure) => onFailure(value, failure, ct));

    /// <inheritdoc cref="ResultChaining.IfThen{S, F}(Result{S, F}, Func{S, bool}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> IfThen<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, CancellationToken, bool> condition,
        Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>> nextJob,
        CancellationToken ct, bool throwOnCancellation = true,
        Func<TSuccess, TFailure, CancellationToken, Task<Result<TSuccess, TFailure>>>? onFailure = null) =>
        Task.FromResult(source).IfThen(condition, nextJob, ct, throwOnCancellation, onFailure);

    /// <inheritdoc cref="ResultChaining.ThenForEach{S, F, I}(Result{S, F}, Func{S, IEnumerable{I}}, Func{S, I, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> ThenForEach<TSuccess, TFailure, TItem>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, IEnumerable<TItem>> itemsToIterateOver,
        Func<TSuccess, TItem, CancellationToken, Task<Result<TSuccess, TFailure>>> taskForEachItem,
        CancellationToken ct, bool throwOnCancellation = true,
        Func<TSuccess, TFailure, CancellationToken, Task<Result<TSuccess, TFailure>>>? onFailure = null) =>
        source.Check(ct, throwOnCancellation).ThenForEach(
            itemsToIterateOver,
            (value, item) =>
            {
                if (throwOnCancellation)
                    ct.ThrowIfCancellationRequested();

                return taskForEachItem(value, item, ct);
            },
            onFailure is null ? null : (value, failure) => onFailure(value, failure, ct));

    /// <inheritdoc cref="ResultChaining.ThenForEach{S, F, I}(Result{S, F}, Func{S, IEnumerable{I}}, Func{S, I, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> ThenForEach<TSuccess, TFailure, TItem>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, IEnumerable<TItem>> itemsToIterateOver,
        Func<TSuccess, TItem, CancellationToken, Task<Result<TSuccess, TFailure>>> taskForEachItem,
        CancellationToken ct, bool throwOnCancellation = true,
        Func<TSuccess, TFailure, CancellationToken, Task<Result<TSuccess, TFailure>>>? onFailure = null) =>
        Task.FromResult(source).ThenForEach(itemsToIterateOver, taskForEachItem, ct, throwOnCancellation, onFailure);

    /// <inheritdoc cref="ResultChaining.ToResult{R, S, F}(Result{S, F}, Func{S, R})"/>
    public static Task<Result<TResult, TFailure>> ToResult<TResult, TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, TResult> convertToResult,
        CancellationToken ct, bool throwOnCancellation = true) =>
        source.Check(ct, throwOnCancellation).ToResult(convertToResult);

    /// <inheritdoc cref="ResultChaining.ToResult{R, S, F}(Result{S, F}, Func{S, R})"/>
    public static Task<Result<TResult, TFailure>> ToResult<TResult, TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, in Func<TSuccess, Task<TResult>> convertToResult,
        CancellationToken ct, bool throwOnCancellation = true) =>
        source.Check(ct, throwOnCancellation).ToResult(convertToResult);

    /// <inheritdoc cref="ResultChaining.ThenWaitForAll{S, F}(Task{Result{S, F}}, Func{S, List{Result{S, F}}, Result{S, F}}, Func{S, Task{Result{S, F}}}[])"/>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForAll<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source,
        Func<TSuccess, CancellationToken, List<Result<TSuccess, TFailure>>, Result<TSuccess, TFailure>> resultMergingStrategy,
        CancellationToken ct, bool throwOnCancellation = true,
        params Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        source.Check(ct, throwOnCancellation).ThenWaitForAll((value, results) => resultMergingStrategy(value, ct, results), With(ct, tasks));

    /// <inheritdoc cref="ResultChaining.ThenWaitForAll{S, F}(Task{Result{S, F}}, Func{S, List{Result{S, F}}, Result{S, F}}, Func{S, Task{Result{S, F}}}[])"/>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForAll<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source,
        Func<TSuccess, CancellationToken, List<Result<TSuccess, TFailure>>, Result<TSuccess, TFailure>> resultMergingStrategy,
        CancellationToken ct, bool throwOnCancellation = true,
        params Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        Task.FromResult(source).ThenWaitForAll(resultMergingStrategy, ct, throwOnCancellation, tasks);

    /// <inheritdoc cref="ResultChaining.ThenWaitForAll{S, F}(Task{Result{S, F}}, Func{S, Task{Result{S, F}}}[])"/>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForAll<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, CancellationToken ct, bool throwOnCancellation = true,
        params Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        source.Check(ct, throwOnCancellation).ThenWaitForAll(With(ct, tasks));

    /// <inheritdoc cref="ResultChaining.ThenWaitForAll{S, F}(Task{Result{S, F}}, Func{S, Task{Result{S, F}}}[])"/>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForAll<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, CancellationToken ct, bool throwOnCancellation = true,
        params Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        Task.FromResult(source).ThenWaitForAll(ct, throwOnCancellation, tasks);

    /// <summary>
    /// Runs all jobs at the same time, all with the same success value, and passes on the result of the one that ends first, also if it is
    /// a failure. The others are cancelled through the token that they get, and what comes out of them is ignored.
    /// After a failure, no job runs, and the failure is passed on.
    /// </summary>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForFirst<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, CancellationToken ct, bool throwOnCancellation = true,
        params Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        source.Check(ct, throwOnCancellation).Then(async value =>
        {
            if (tasks.Length == 0)
                return value;

            // Not a linked source: disposing that waits for a callback of ct that is running, and the callback may wait for a job.
            // This one is not disposed, because the other jobs may still use its token.
            var cancellation = new CancellationTokenSource();
            var link = ct.Register(cancellation.Cancel);

            // The async lambda makes a job that throws right away fail like any other one.
            var jobs = tasks.Select(async task => await task(value, cancellation.Token)).ToList();
            var first = await Task.WhenAny(jobs);
            link.Unregister();

            // CancelAsync does not wait for the callbacks of the jobs. Reading the exceptions keeps them from being reported as unobserved.
            foreach (var ignored in jobs.Append<Task>(cancellation.CancelAsync()))
                _ = ignored.ContinueWith(ended => ended.Exception, TaskScheduler.Default);

            return await first;
        });

    /// <inheritdoc cref="ThenWaitForFirst{S, F}(Task{Result{S, F}}, CancellationToken, bool, Func{S, CancellationToken, Task{Result{S, F}}}[])"/>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForFirst<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, CancellationToken ct, bool throwOnCancellation = true,
        params Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        Task.FromResult(source).ThenWaitForFirst(ct, throwOnCancellation, tasks);

    // After a failure, nothing runs anyway, so the token does not matter.
    private static async Task<Result<TSuccess, TFailure>> Check<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, CancellationToken ct, bool throwOnCancellation)
    {
        var result = await source;
        if (result.IsSuccess && throwOnCancellation)
            ct.ThrowIfCancellationRequested();

        return result;
    }

    private static Func<TSuccess, Task<TResult>>[] With<TSuccess, TResult>(
        CancellationToken ct, Func<TSuccess, CancellationToken, Task<TResult>>[] tasks) =>
        Array.ConvertAll(tasks, task => new Func<TSuccess, Task<TResult>>(value => task(value, ct)));
}
