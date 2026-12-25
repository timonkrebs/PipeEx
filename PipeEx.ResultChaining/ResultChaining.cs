namespace PipeEx.ResultChaining;

/// <summary>
/// Chains jobs: functions that return a <see cref="Result{TSuccess, TFailure}"/> or a task of it. Each job gets the success value of the one before.
/// After a failure, the rest of the chain is skipped, and it ends with that failure.
/// </summary>
/// <remarks>An exception is not a failure. It ends the chain as usual, and no <c>onFailure</c> function runs for it.</remarks>
/// <example><code><![CDATA[
/// return await LoadOrderAsync(id).ToSuccess<Order, Failure>()
///     .Then(Check)
///     .IfThen(order => order.IsUrgent, BookCourierAsync)
///     .Then(SaveAsync, onFailure: CancelCourierAsync)
///     .Match(order => $"Order {order.Id} is on its way.", failure => failure.Reason);
/// ]]></code></example>
public static class ResultChaining
{
    /// <summary>Makes the value a success, for example to start a chain.</summary>
    public static Result<TSuccess, TFailure> ToSuccess<TSuccess, TFailure>(this TSuccess source) => Result<TSuccess, TFailure>.Success(source);

    /// <summary>Waits for the value and makes it a success, for example to start a chain with an asynchronous function.</summary>
    public static async Task<Result<TSuccess, TFailure>> ToSuccess<TSuccess, TFailure>(this Task<TSuccess> source) => await source;

    /// <summary>Makes the value a failure.</summary>
    public static Result<TSuccess, TFailure> ToFailure<TSuccess, TFailure>(this TFailure source) => Result<TSuccess, TFailure>.Failure(source);

    // All links end up in this method or in ThenAsync. They contain the rules for failures.
    //
    // Each "in" in this library is only there for the choice of an overload: if two fit a call equally well, C# prefers the one without an "in".
    // Otherwise, the call would be ambiguous. For example, a function that only throws fits a synchronous job as well as an asynchronous one.
    // And if the failure is an interface, an onFailure that returns a new NotFound() fits where a failure is wanted as well as where a result is.

    /// <summary>
    /// Runs <paramref name="nextJob"/> with the success value. Its success can have another type. After a failure, the failure is passed on.
    /// If the job fails, <paramref name="onFailure"/> can tidy up. It gets the success value and the failure, and returns the failure to pass on.
    /// </summary>
    public static Result<TNext, TFailure> Then<TSuccess, TNext, TFailure>(
        this Result<TSuccess, TFailure> source,
        Func<TSuccess, Result<TNext, TFailure>> nextJob, in Func<TSuccess, TFailure, TFailure>? onFailure = null)
    {
        if (source.IsFailure)
            return source.FailureValue;

        var tidyUp = onFailure;   // The job can change the variable behind an "in" parameter.
        var result = nextJob(source.SuccessValue);
        return result.IsSuccess || tidyUp is null ? result : tidyUp(source.SuccessValue, result.FailureValue);
    }

    // Not an overload of Then, because an async method cannot have an "in" parameter.
    private static async Task<Result<TNext, TFailure>> ThenAsync<TSuccess, TNext, TFailure>(
        this Task<Result<TSuccess, TFailure>> source,
        Func<TSuccess, Task<Result<TNext, TFailure>>> nextJob, Func<TSuccess, TFailure, Task<TFailure>>? onFailure)
    {
        var current = await source;
        if (current.IsFailure)
            return current.FailureValue;

        var result = await nextJob(current.SuccessValue);
        return result.IsSuccess || onFailure is null ? result : await onFailure(current.SuccessValue, result.FailureValue);
    }

    /// <inheritdoc cref="Then{S, N, F}(Result{S, F}, Func{S, Result{N, F}}, in Func{S, F, F})"/>
    public static Task<Result<TNext, TFailure>> Then<TSuccess, TNext, TFailure>(
        this Task<Result<TSuccess, TFailure>> source,
        Func<TSuccess, Task<Result<TNext, TFailure>>> nextJob, in Func<TSuccess, TFailure, Task<TFailure>>? onFailure = null) =>
        source.ThenAsync(nextJob, onFailure);

    /// <inheritdoc cref="Then{S, N, F}(Result{S, F}, Func{S, Result{N, F}}, in Func{S, F, F})"/>
    public static Task<Result<TNext, TFailure>> Then<TSuccess, TNext, TFailure>(
        this Result<TSuccess, TFailure> source,
        Func<TSuccess, Task<Result<TNext, TFailure>>> nextJob, in Func<TSuccess, TFailure, Task<TFailure>>? onFailure = null) =>
        Task.FromResult(source).ThenAsync(nextJob, onFailure);

    /// <inheritdoc cref="Then{S, N, F}(Result{S, F}, Func{S, Result{N, F}}, in Func{S, F, F})"/>
    public static Task<Result<TNext, TFailure>> Then<TSuccess, TNext, TFailure>(
        this Task<Result<TSuccess, TFailure>> source,
        Func<TSuccess, Result<TNext, TFailure>> nextJob, in Func<TSuccess, TFailure, TFailure>? onFailure = null) =>
        source.ThenAsync(value => Task.FromResult(nextJob(value)), Async(onFailure));

    /// <summary>Runs <paramref name="nextJob"/> with the success value. After a failure, the failure is passed on.</summary>
    public static Result<TSuccess, TFailure> Then<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, Result<TSuccess, TFailure>> nextJob) =>
        source.Then<TSuccess, TSuccess, TFailure>(nextJob);

    /// <inheritdoc cref="Then{S, F}(Result{S, F}, Func{S, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, Task<Result<TSuccess, TFailure>>> nextJob) =>
        source.Then<TSuccess, TSuccess, TFailure>(nextJob);

    /// <inheritdoc cref="Then{S, F}(Result{S, F}, Func{S, Result{S, F}})"/>
    public static async Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, Result<TSuccess, TFailure>> nextJob) =>
        (await source).Then(nextJob);

    /// <inheritdoc cref="Then{S, F}(Result{S, F}, Func{S, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, Task<Result<TSuccess, TFailure>>> nextJob) =>
        source.Then<TSuccess, TSuccess, TFailure>(nextJob);

    /// <summary>
    /// Runs <paramref name="nextJob"/> with the success value. After a failure, the failure is passed on.
    /// If the job fails, <paramref name="onFailure"/> can tidy up. It gets the success value and the failure, and returns the failure to pass on.
    /// If it returns a success, the failure stays as it is.
    /// </summary>
    public static Result<TSuccess, TFailure> Then<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source,
        Func<TSuccess, Result<TSuccess, TFailure>> nextJob, Func<TSuccess, TFailure, Result<TSuccess, TFailure>>? onFailure) =>
        source.Then<TSuccess, TSuccess, TFailure>(
            nextJob, onFailure is null ? null : (value, failure) => onFailure(value, failure).Match(_ => failure, changed => changed));

    /// <inheritdoc cref="Then{S, F}(Result{S, F}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source,
        Func<TSuccess, Task<Result<TSuccess, TFailure>>> nextJob, Func<TSuccess, TFailure, Task<Result<TSuccess, TFailure>>>? onFailure) =>
        source.Then<TSuccess, TSuccess, TFailure>(
            nextJob, onFailure is null ? null : async (value, failure) => (await onFailure(value, failure)).Match(_ => failure, changed => changed));

    /// <inheritdoc cref="Then{S, F}(Result{S, F}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source,
        Func<TSuccess, Task<Result<TSuccess, TFailure>>> nextJob, Func<TSuccess, TFailure, Task<Result<TSuccess, TFailure>>>? onFailure) =>
        Task.FromResult(source).Then(nextJob, onFailure);

    /// <inheritdoc cref="Then{S, F}(Result{S, F}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static async Task<Result<TSuccess, TFailure>> Then<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source,
        Func<TSuccess, Result<TSuccess, TFailure>> nextJob, Func<TSuccess, TFailure, Result<TSuccess, TFailure>>? onFailure) =>
        (await source).Then(nextJob, onFailure);

    /// <summary>
    /// Runs <paramref name="nextJob"/> if <paramref name="condition"/> is true for the success value. Otherwise, that value is passed on.
    /// If the job fails, <paramref name="onFailure"/> can tidy up, as with <c>Then</c>.
    /// </summary>
    public static Result<TSuccess, TFailure> IfThen<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, bool> condition,
        Func<TSuccess, Result<TSuccess, TFailure>> nextJob, Func<TSuccess, TFailure, Result<TSuccess, TFailure>>? onFailure = null) =>
        source.Then(value => condition(value) ? nextJob(value) : value, onFailure);

    /// <inheritdoc cref="IfThen{S, F}(Result{S, F}, Func{S, bool}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> IfThen<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, bool> condition,
        Func<TSuccess, Task<Result<TSuccess, TFailure>>> nextJob, Func<TSuccess, TFailure, Task<Result<TSuccess, TFailure>>>? onFailure = null) =>
        source.Then(value => condition(value) ? nextJob(value) : Task.FromResult<Result<TSuccess, TFailure>>(value), onFailure);

    /// <inheritdoc cref="IfThen{S, F}(Result{S, F}, Func{S, bool}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> IfThen<TSuccess, TFailure>(
        this in Result<TSuccess, TFailure> source, Func<TSuccess, bool> condition,
        Func<TSuccess, Task<Result<TSuccess, TFailure>>> nextJob, Func<TSuccess, TFailure, Task<Result<TSuccess, TFailure>>>? onFailure = null) =>
        Task.FromResult(source).IfThen(condition, nextJob, onFailure);

    /// <inheritdoc cref="IfThen{S, F}(Result{S, F}, Func{S, bool}, Func{S, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> IfThen<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, in Func<TSuccess, bool> condition,
        Func<TSuccess, Result<TSuccess, TFailure>> nextJob, Func<TSuccess, TFailure, Result<TSuccess, TFailure>>? onFailure = null) =>
        source.IfThen(condition, value => Task.FromResult(nextJob(value)), Async(onFailure));

    /// <summary>
    /// Runs <paramref name="taskForEachItem"/> for one item after the other, until it fails. For the first item, it gets the success value,
    /// for each further one the value that it has returned before. If it fails, <paramref name="onFailure"/> can tidy up, as with <c>Then</c>.
    /// It gets the value from before the first item.
    /// </summary>
    public static Result<TSuccess, TFailure> ThenForEach<TSuccess, TFailure, TItem>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, IEnumerable<TItem>> itemsToIterateOver,
        Func<TSuccess, TItem, Result<TSuccess, TFailure>> taskForEachItem, Func<TSuccess, TFailure, Result<TSuccess, TFailure>>? onFailure = null) =>
        source.Then(value =>
        {
            foreach (var item in itemsToIterateOver(value))
            {
                var result = taskForEachItem(value, item);
                if (result.IsFailure)
                    return result;

                value = result.SuccessValue;
            }

            return value;
        }, onFailure);

    /// <inheritdoc cref="ThenForEach{S, F, I}(Result{S, F}, Func{S, IEnumerable{I}}, Func{S, I, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> ThenForEach<TSuccess, TFailure, TItem>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, IEnumerable<TItem>> itemsToIterateOver,
        Func<TSuccess, TItem, Task<Result<TSuccess, TFailure>>> taskForEachItem,
        Func<TSuccess, TFailure, Task<Result<TSuccess, TFailure>>>? onFailure = null) =>
        source.Then(async value =>
        {
            foreach (var item in itemsToIterateOver(value))
            {
                var result = await taskForEachItem(value, item);
                if (result.IsFailure)
                    return result;

                value = result.SuccessValue;
            }

            return value;
        }, onFailure);

    /// <inheritdoc cref="ThenForEach{S, F, I}(Result{S, F}, Func{S, IEnumerable{I}}, Func{S, I, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> ThenForEach<TSuccess, TFailure, TItem>(
        this in Result<TSuccess, TFailure> source, Func<TSuccess, IEnumerable<TItem>> itemsToIterateOver,
        Func<TSuccess, TItem, Task<Result<TSuccess, TFailure>>> taskForEachItem,
        Func<TSuccess, TFailure, Task<Result<TSuccess, TFailure>>>? onFailure = null) =>
        Task.FromResult(source).ThenForEach(itemsToIterateOver, taskForEachItem, onFailure);

    /// <inheritdoc cref="ThenForEach{S, F, I}(Result{S, F}, Func{S, IEnumerable{I}}, Func{S, I, Result{S, F}}, Func{S, F, Result{S, F}})"/>
    public static Task<Result<TSuccess, TFailure>> ThenForEach<TSuccess, TFailure, TItem>(
        this Task<Result<TSuccess, TFailure>> source, in Func<TSuccess, IEnumerable<TItem>> itemsToIterateOver,
        Func<TSuccess, TItem, Result<TSuccess, TFailure>> taskForEachItem, Func<TSuccess, TFailure, Result<TSuccess, TFailure>>? onFailure = null) =>
        source.ThenForEach(itemsToIterateOver, (value, item) => Task.FromResult(taskForEachItem(value, item)), Async(onFailure));

    /// <summary>
    /// Converts the success value to another type. An asynchronous conversion is awaited. A failure is passed on.
    /// If the conversion itself can fail, use <c>Then</c>.
    /// </summary>
    public static Result<TResult, TFailure> ToResult<TResult, TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, Func<TSuccess, TResult> convertToResult) =>
        source.Then<TSuccess, TResult, TFailure>(value => convertToResult(value));

    /// <inheritdoc cref="ToResult{R, S, F}(Result{S, F}, Func{S, R})"/>
    public static async Task<Result<TResult, TFailure>> ToResult<TResult, TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, TResult> convertToResult) =>
        (await source).ToResult(convertToResult);

    /// <inheritdoc cref="ToResult{R, S, F}(Result{S, F}, Func{S, R})"/>
    public static Task<Result<TResult, TFailure>> ToResult<TResult, TSuccess, TFailure>(
        this in Result<TSuccess, TFailure> source, Func<TSuccess, Task<TResult>> convertToResult) =>
        Task.FromResult(source).ToResult(convertToResult);

    /// <inheritdoc cref="ToResult{R, S, F}(Result{S, F}, Func{S, R})"/>
    public static Task<Result<TResult, TFailure>> ToResult<TResult, TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, in Func<TSuccess, Task<TResult>> convertToResult)
    {
        var convert = convertToResult;   // A lambda cannot use an "in" parameter.
        return source.Then<TSuccess, TResult, TFailure>(async value => await convert(value));
    }

    /// <summary>
    /// Runs all jobs at the same time, all with the same success value, and waits until all of them have ended.
    /// <paramref name="resultMergingStrategy"/> gets this value and the results in the order of the jobs, and returns the result to pass on.
    /// After a failure, no job runs, and the failure is passed on.
    /// </summary>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForAll<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source,
        Func<TSuccess, List<Result<TSuccess, TFailure>>, Result<TSuccess, TFailure>> resultMergingStrategy,
        params Func<TSuccess, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        source.Then(async value =>
        {
            if (tasks.Length == 0)
                return value;

            // The async lambda makes a job that throws right away fail like any other one. Otherwise, nobody would wait for the jobs before it.
            var results = await Task.WhenAll(tasks.Select(async task => await task(value)));
            return resultMergingStrategy(value, [.. results]);
        });

    /// <inheritdoc cref="ThenWaitForAll{S, F}(Task{Result{S, F}}, Func{S, List{Result{S, F}}, Result{S, F}}, Func{S, Task{Result{S, F}}}[])"/>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForAll<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source,
        Func<TSuccess, List<Result<TSuccess, TFailure>>, Result<TSuccess, TFailure>> resultMergingStrategy,
        params Func<TSuccess, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        Task.FromResult(source).ThenWaitForAll(resultMergingStrategy, tasks);

    /// <summary>
    /// Runs all jobs at the same time, all with the same success value, and waits until all of them have ended.
    /// Passes on the first failure in the order of the jobs. If all succeed, it passes on the value from before them, and theirs are lost.
    /// To use theirs, pass a function that merges the results as the first argument. After a failure, no job runs, and the failure is passed on.
    /// </summary>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForAll<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, params Func<TSuccess, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        source.ThenWaitForAll((value, results) => results.FirstOrDefault(result => result.IsFailure, value), tasks);

    /// <inheritdoc cref="ThenWaitForAll{S, F}(Task{Result{S, F}}, Func{S, Task{Result{S, F}}}[])"/>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForAll<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, params Func<TSuccess, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        Task.FromResult(source).ThenWaitForAll(tasks);

    /// <summary>
    /// Runs all jobs at the same time, all with the same success value, and passes on the result of the one that ends first, also if it is
    /// a failure. The others keep running, but what comes out of them is ignored. To cancel them, use the overload with a token.
    /// After a failure, no job runs, and the failure is passed on.
    /// </summary>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForFirst<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, params Func<TSuccess, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        source.ThenWaitForFirst(CancellationToken.None, true, Array.ConvertAll(
            tasks, task => new Func<TSuccess, CancellationToken, Task<Result<TSuccess, TFailure>>>((value, _) => task(value))));

    /// <inheritdoc cref="ThenWaitForFirst{S, F}(Task{Result{S, F}}, Func{S, Task{Result{S, F}}}[])"/>
    public static Task<Result<TSuccess, TFailure>> ThenWaitForFirst<TSuccess, TFailure>(
        this Result<TSuccess, TFailure> source, params Func<TSuccess, Task<Result<TSuccess, TFailure>>>[] tasks) =>
        Task.FromResult(source).ThenWaitForFirst(tasks);

    /// <summary>Ends a chain: calls the function that fits with the value, waits for it if it is asynchronous, and returns its result.</summary>
    public static async Task<TResult> Match<TSuccess, TFailure, TResult>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, TResult> onSuccess, Func<TFailure, TResult> onFailure) =>
        (await source).Match(onSuccess, onFailure);

    /// <inheritdoc cref="Match{S, F, R}(Task{Result{S, F}}, Func{S, R}, Func{F, R})"/>
    public static async Task<TResult> Match<TSuccess, TFailure, TResult>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, Task<TResult>> onSuccess, Func<TFailure, Task<TResult>> onFailure) =>
        await (await source).Match(onSuccess, onFailure);

    /// <summary>Ends a chain: calls the function that fits with the value, and waits for it.</summary>
    public static async Task Match<TSuccess, TFailure>(
        this Task<Result<TSuccess, TFailure>> source, Func<TSuccess, Task> onSuccess, Func<TFailure, Task> onFailure) =>
        await (await source).Match(onSuccess, onFailure);

    private static Func<TSuccess, TFailure, Task<TResult>>? Async<TSuccess, TFailure, TResult>(Func<TSuccess, TFailure, TResult>? onFailure) =>
        onFailure is null ? null : (value, failure) => Task.FromResult(onFailure(value, failure));
}
