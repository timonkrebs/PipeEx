using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PipeEx.ConditionalExpressions;

/// <summary>
/// If / else if / else as an expression. <c>If</c> with two branches returns the result. With one branch it starts a chain, which
/// <c>ElseIf</c> continues and <c>Else</c> ends. The first branch whose condition holds wins, and nothing after it runs.
/// </summary>
/// <remarks>
/// If the source is a <see cref="Task{TResult}"/>, or if a function returns a task, the result is a task that ends after all of them.
/// With C# 12, add <c>.AsTask()</c> to a <see cref="ValueTask{TResult}"/> that a function returns after a task. Otherwise nobody waits for it.
/// </remarks>
/// <example><code>score.If(s => s >= 90, "A").ElseIf(s => s >= 80, "B").Else(s => $"F ({s})")</code></example>
public static partial class IfExpressions
{
    // Some functions fit several overloads: after a task, _ => true and x => x is null fit the task as well as its result, and C# can also
    // treat a function as a value. The priorities decide: first functions, then the overloads at the end that reject functions, then
    // values, and each time the result of a task before the task itself. When and Guard do the same with a task and the result of a guard.
    // C# 12 ignores the priorities and reports such calls as ambiguous.

    /// <summary>Applies <paramref name="transform"/> if <paramref name="predicate"/> holds for the source, otherwise <paramref name="elseTransform"/>.</summary>
    public static TResult If<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, Func<TSource, TResult> transform, Func<TSource, TResult> elseTransform)
        => predicate(source) ? transform(source) : elseTransform(source);

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult}, Func{TSource, TResult})"/>
    public static async Task<TResult> If<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, Func<TSource, Task<TResult>> transform, Func<TSource, Task<TResult>> elseTransform)
        => await (predicate(source) ? transform(source) : elseTransform(source));

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult}, Func{TSource, TResult})"/>
    public static async Task<TResult> If<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, Func<TSource, Task<TResult>> transform, Func<TSource, TResult> elseTransform)
        => predicate(source) ? await transform(source) : elseTransform(source);

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult}, Func{TSource, TResult})"/>
    public static async Task<TResult> If<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, Func<TSource, TResult> transform, Func<TSource, Task<TResult>> elseTransform)
        => predicate(source) ? transform(source) : await elseTransform(source);

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<TResult> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, TResult> transform, Func<TSource, TResult> elseTransform)
        => await Finished((await source).If(predicate, transform, elseTransform));

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(2)]
    public static async Task<TResult> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, Task<TResult>> transform, Func<TSource, Task<TResult>> elseTransform)
        => await (await source).If(predicate, transform, elseTransform);

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<TResult> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, Task<TResult>> transform, Func<TSource, TResult> elseTransform)
        => await (await source).If(predicate, transform, elseTransform);

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<TResult> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, TResult> transform, Func<TSource, Task<TResult>> elseTransform)
        => await (await source).If(predicate, transform, elseTransform);

    /// <summary>Returns <paramref name="thenValue"/> if <paramref name="predicate"/> holds for the source, otherwise <paramref name="elseValue"/>.</summary>
    [OverloadResolutionPriority(-4)]
    public static TResult If<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, TResult thenValue, TResult elseValue)
    {
        ThrowIfFunction(thenValue);
        ThrowIfFunction(elseValue);
        return predicate(source) ? thenValue : elseValue;
    }

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, TResult, TResult)"/>
    [OverloadResolutionPriority(-3)]
    public static async Task<TResult> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, TResult thenValue, TResult elseValue)
        => (await source).If(predicate, thenValue, elseValue);

    /// <summary>Starts a chain with a branch that applies <paramref name="transform"/> if <paramref name="predicate"/> holds for the source.</summary>
    public static IfExpression<TSource, TResult> If<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, Func<TSource, TResult> transform)
        => predicate(source) ? new(source, transform(source)) : new(source);

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult})"/>
    public static async Task<IfExpression<TSource, TResult>> If<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, Func<TSource, Task<TResult>> transform)
        => predicate(source) ? new(source, await transform(source)) : new(source);

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<IfExpression<TSource, TResult>> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, TResult> transform)
        => await Finished((await source).If(predicate, transform));

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(2)]
    public static async Task<IfExpression<TSource, TResult>> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, Task<TResult>> transform)
        => await (await source).If(predicate, transform);

    /// <summary>Starts a chain with a branch that returns <paramref name="value"/> if <paramref name="predicate"/> holds for the source.</summary>
    [OverloadResolutionPriority(-4)]
    public static IfExpression<TSource, TResult> If<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, TResult value)
    {
        ThrowIfFunction(value);
        return predicate(source) ? new(source, value) : new(source);
    }

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, TResult)"/>
    [OverloadResolutionPriority(-3)]
    public static async Task<IfExpression<TSource, TResult>> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, TResult value)
        => (await source).If(predicate, value);

    /// <summary>Adds a branch for the case that <paramref name="predicate"/> holds for the source, but no condition before it.</summary>
    public static IfExpression<TSource, TResult> ElseIf<TSource, TResult>(this IfExpression<TSource, TResult> source, Func<TSource, bool> predicate, Func<TSource, TResult> transform)
        => source.IsMatched || !predicate(source.Source) ? source : new(source.Source, transform(source.Source));

    /// <inheritdoc cref="ElseIf{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, bool}, Func{TSource, TResult})"/>
    public static async Task<IfExpression<TSource, TResult>> ElseIf<TSource, TResult>(this IfExpression<TSource, TResult> source, Func<TSource, bool> predicate, Func<TSource, Task<TResult>> transform)
        => source.IsMatched || !predicate(source.Source) ? source : new(source.Source, await transform(source.Source));

    /// <inheritdoc cref="ElseIf{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, bool}, Func{TSource, TResult})"/>
    public static IfExpression<TSource, TResult> ElseIf<TSource, TResult>(this IfExpression<TSource, TResult> source, Func<TSource, bool> predicate, TResult value)
    {
        ThrowIfFunction(value);
        return source.IsMatched || !predicate(source.Source) ? source : new(source.Source, value);
    }

    /// <inheritdoc cref="ElseIf{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, bool}, Func{TSource, TResult})"/>
    public static async Task<IfExpression<TSource, TResult>> ElseIf<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, Func<TSource, bool> predicate, Func<TSource, TResult> transform)
        => await Finished((await source).ElseIf(predicate, transform));

    /// <inheritdoc cref="ElseIf{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, bool}, Func{TSource, TResult})"/>
    public static async Task<IfExpression<TSource, TResult>> ElseIf<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, Func<TSource, bool> predicate, Func<TSource, Task<TResult>> transform)
        => await (await source).ElseIf(predicate, transform);

    /// <inheritdoc cref="ElseIf{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, bool}, Func{TSource, TResult})"/>
    public static async Task<IfExpression<TSource, TResult>> ElseIf<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, Func<TSource, bool> predicate, TResult value)
        => (await source).ElseIf(predicate, value);

    /// <summary>Ends the chain. Returns the result of the branch that has matched or, if none has, applies <paramref name="elseTransform"/>.</summary>
    public static TResult Else<TSource, TResult>(this IfExpression<TSource, TResult> source, Func<TSource, TResult> elseTransform)
        => source.IsMatched ? source.Result! : elseTransform(source.Source);

    /// <inheritdoc cref="Else{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, TResult})"/>
    public static async Task<TResult> Else<TSource, TResult>(this IfExpression<TSource, TResult> source, Func<TSource, Task<TResult>> elseTransform)
        => source.IsMatched ? source.Result! : await elseTransform(source.Source);

    /// <summary>Ends the chain. Returns the result of the branch that has matched or, if none has, <paramref name="value"/>.</summary>
    public static TResult Else<TSource, TResult>(this IfExpression<TSource, TResult> source, TResult value)
    {
        ThrowIfFunction(value);
        return source.IsMatched ? source.Result! : value;
    }

    /// <inheritdoc cref="Else{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, TResult})"/>
    public static async Task<TResult> Else<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, Func<TSource, TResult> elseTransform)
        => await Finished((await source).Else(elseTransform));

    /// <inheritdoc cref="Else{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, TResult})"/>
    public static async Task<TResult> Else<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, Func<TSource, Task<TResult>> elseTransform)
        => await (await source).Else(elseTransform);

    /// <inheritdoc cref="Else{TSource, TResult}(IfExpression{TSource, TResult}, TResult)"/>
    public static async Task<TResult> Else<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, TResult value)
        => (await source).Else(value);

    // After a task, the caller awaits the whole expression, but not a plain Task or ValueTask that a function has returned. So wait for it here.
    private static async ValueTask<TResult> Finished<TResult>(TResult result)
    {
        if (result is Task task)
            await task;
        else if (result is ValueTask valueTask)
        {
            // It can only be awaited once, so what follows gets another one that has already ended.
            await valueTask;
            return (TResult)(object)default(ValueTask);
        }
        return result;
    }

    private static async ValueTask<IfExpression<TSource, TResult>> Finished<TSource, TResult>(IfExpression<TSource, TResult> expression)
    {
        expression.Result = await Finished(expression.Result);
        return expression;
    }

    /// <inheritdoc cref="ElseIf{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, bool}, Func{TSource, TResult})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IfExpression<TSource, TResult> ElseIf<TSource, TResult>(this IfExpression<TSource, TResult> source, Func<TSource, bool> predicate, Throws<TSource, TResult> transform)
        => source.IsMatched || !predicate(source.Source) ? source : new(source.Source, transform(source.Source));

    /// <inheritdoc cref="ElseIf{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, bool}, Func{TSource, TResult})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static async Task<IfExpression<TSource, TResult>> ElseIf<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, Func<TSource, bool> predicate, Throws<TSource, TResult> transform)
        => (await source).ElseIf(predicate, transform);

    /// <inheritdoc cref="Else{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, TResult})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TResult Else<TSource, TResult>(this IfExpression<TSource, TResult> source, Throws<TSource, TResult> elseTransform)
        => source.IsMatched ? source.Result! : elseTransform(source.Source);

    /// <inheritdoc cref="Else{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, TResult})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static async Task<TResult> Else<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, Throws<TSource, TResult> elseTransform)
        => (await source).Else(elseTransform);

    // C# would take a function that does not fit the overloads above as a value: the call would compile, but the function would never run.
    // The overloads below turn such calls into errors. They cannot see a function that C# takes as an object. ThrowIfFunction finds it at run
    // time, in all values of a call and not only in the one that is needed, so that the first call shows the mistake.
    private const string NoResult = "If would never run this function, because it has no result. Use When instead, or Guard if an Else follows.";
    private const string NoCommonResult = "If needs two functions with the same type of result. To run functions without a result, use Guard(...).Else(...).";
    private const string NeverRuns = "If would never run this function. A branch takes the value as its only parameter and returns a result: x => ... "
        + "Two branches need two functions or two values.";

    private static void ThrowIfFunction<TResult>(TResult value)
    {
        if (value is Delegate && !typeof(TResult).IsAssignableTo(typeof(Delegate)))
            throw new ArgumentException(NeverRuns);
    }

    /// <summary>Rejects a function without a result.</summary>
    [OverloadResolutionPriority(-2), Obsolete(NoResult, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TSource>(this TSource source, Func<TSource, bool> predicate, Action<TSource> value)
        => throw new NotSupportedException(NoResult);

    /// <summary>Rejects a function without a result.</summary>
    [OverloadResolutionPriority(-1), Obsolete(NoResult, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TSource>(this Task<TSource> source, Func<TSource, bool> predicate, Action<TSource> value)
        => throw new NotSupportedException(NoResult);

    /// <summary>Rejects functions without a common type of result.</summary>
    [OverloadResolutionPriority(-2), Obsolete(NoCommonResult, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TSource>(this TSource source, Func<TSource, bool> predicate, Action<TSource> thenValue, Action<TSource> elseValue)
        => throw new NotSupportedException(NoCommonResult);

    /// <summary>Rejects functions without a common type of result.</summary>
    [OverloadResolutionPriority(-1), Obsolete(NoCommonResult, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TSource>(this Task<TSource> source, Func<TSource, bool> predicate, Action<TSource> thenValue, Action<TSource> elseValue)
        => throw new NotSupportedException(NoCommonResult);

    // C# does not tell methods apart by their constraints, so the type parameters are in the other order. C# 12 reports these calls as
    // ambiguous, but its message contains the name TNeverRuns.

    /// <summary>Rejects every other function.</summary>
    [OverloadResolutionPriority(-2), Obsolete(NeverRuns, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TNeverRuns, TSource>(this TSource source, Func<TSource, bool> predicate, TNeverRuns value) where TNeverRuns : Delegate
        => throw new NotSupportedException(NeverRuns);

    /// <summary>Rejects every other function.</summary>
    [OverloadResolutionPriority(-1), Obsolete(NeverRuns, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TNeverRuns, TSource>(this Task<TSource> source, Func<TSource, bool> predicate, TNeverRuns value) where TNeverRuns : Delegate
        => throw new NotSupportedException(NeverRuns);

    /// <summary>Rejects all other functions.</summary>
    [OverloadResolutionPriority(-2), Obsolete(NeverRuns, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TNeverRuns, TSource>(this TSource source, Func<TSource, bool> predicate, TNeverRuns thenValue, TNeverRuns elseValue) where TNeverRuns : Delegate
        => throw new NotSupportedException(NeverRuns);

    /// <summary>Rejects all other functions.</summary>
    [OverloadResolutionPriority(-1), Obsolete(NeverRuns, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TNeverRuns, TSource>(this Task<TSource> source, Func<TSource, bool> predicate, TNeverRuns thenValue, TNeverRuns elseValue) where TNeverRuns : Delegate
        => throw new NotSupportedException(NeverRuns);
}

/// <summary>A chain of branches that <c>If</c> has started. <c>Else</c> ends it and returns the result.</summary>
public sealed class IfExpression<TSource, TResult>
{
    internal IfExpression(TSource source) => Source = source;
    internal IfExpression(TSource source, TResult result) => (Source, Result, IsMatched) = (source, result, true);

    internal TSource Source { get; }
    internal TResult? Result { get; set; }
    internal bool IsMatched { get; }
}
