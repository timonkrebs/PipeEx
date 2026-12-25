using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PipeEx.ConditionalExpressions;

/// <summary>
/// <c>Guard</c> runs a function only if a condition holds, like <c>When</c>, but remembers whether it did. In a chain of guards, nothing
/// after the first condition that does not hold runs, except the function of the <c>Else</c> at the end, which returns the source.
/// </summary>
/// <remarks>If the source is a <see cref="Task{TResult}"/>, or if a function returns a task, the result is a task that ends after all of them.</remarks>
/// <example><code>order.Guard(o => o.IsValid, SubmitAsync).Else(o => Reject(o))</code></example>
public static partial class GuardExpressions
{
    /// <summary>Runs <paramref name="action"/> if <paramref name="predicate"/> holds for the source and no guard before was skipped.</summary>
    public static ConditionalExecutionResult<TSource> Guard<TSource>(this TSource source, Func<TSource, bool> predicate, Action<TSource> action)
        => new ConditionalExecutionResult<TSource>(source).Guard(predicate, action);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource>(this TSource source, Func<TSource, bool> predicate, Func<TSource, Task> action)
        => new ConditionalExecutionResult<TSource>(source).Guard(predicate, action);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1)]
    public static ConditionalExecutionResult<TSource> Guard<TSource>(this ConditionalExecutionResult<TSource> sourceResult, Func<TSource, bool> predicate, Action<TSource> action)
    {
        if (sourceResult.Skip) return sourceResult;
        if (!predicate(sourceResult.Value)) return new(sourceResult.Value, skip: true);

        action(sourceResult.Value);
        return sourceResult;
    }

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<ConditionalExecutionResult<TSource>> Guard<TSource>(this ConditionalExecutionResult<TSource> sourceResult, Func<TSource, bool> predicate, Func<TSource, Task> action)
    {
        if (sourceResult.Skip) return sourceResult;
        if (!predicate(sourceResult.Value)) return new(sourceResult.Value, skip: true);

        await action(sourceResult.Value);
        return sourceResult;
    }

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<ConditionalExecutionResult<TSource>> Guard<TSource>(this Task<TSource> source, Func<TSource, bool> predicate, Action<TSource> action)
        => (await source).Guard(predicate, action);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<ConditionalExecutionResult<TSource>> Guard<TSource>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, Task> action)
        => await (await source).Guard(predicate, action);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(2)]
    public static async Task<ConditionalExecutionResult<TSource>> Guard<TSource>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Func<TSource, bool> predicate, Action<TSource> action)
        => (await sourceResult).Guard(predicate, action);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(2)]
    public static async Task<ConditionalExecutionResult<TSource>> Guard<TSource>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Func<TSource, bool> predicate, Func<TSource, Task> action)
        => await (await sourceResult).Guard(predicate, action);

    /// <summary>Runs <paramref name="action"/> if a guard before was skipped. Returns the source.</summary>
    public static TSource Else<TSource>(this ConditionalExecutionResult<TSource> sourceResult, Action<TSource> action)
    {
        if (sourceResult.Skip) action(sourceResult.Value);

        return sourceResult.Value;
    }

    /// <inheritdoc cref="Else{TSource}(ConditionalExecutionResult{TSource}, Action{TSource})"/>
    public static async Task<TSource> Else<TSource>(this ConditionalExecutionResult<TSource> sourceResult, Func<TSource, Task> action)
    {
        if (sourceResult.Skip) await action(sourceResult.Value);

        return sourceResult.Value;
    }

    /// <inheritdoc cref="Else{TSource}(ConditionalExecutionResult{TSource}, Action{TSource})"/>
    public static async Task<TSource> Else<TSource>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Action<TSource> action)
        => (await sourceResult).Else(action);

    /// <inheritdoc cref="Else{TSource}(ConditionalExecutionResult{TSource}, Action{TSource})"/>
    public static async Task<TSource> Else<TSource>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Func<TSource, Task> action)
        => await (await sourceResult).Else(action);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ConditionalExecutionResult<TSource> Guard<TSource>(this TSource source, Func<TSource, bool> predicate, Throws<TSource, TSource> action)
        => new(source.When(predicate, action), skip: true);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static ConditionalExecutionResult<TSource> Guard<TSource>(this ConditionalExecutionResult<TSource> sourceResult, Func<TSource, bool> predicate, Throws<TSource, TSource> action)
        => sourceResult.Skip ? sourceResult : sourceResult.Value.Guard(predicate, action);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static async Task<ConditionalExecutionResult<TSource>> Guard<TSource>(this Task<TSource> source, Func<TSource, bool> predicate, Throws<TSource, TSource> action)
        => (await source).Guard(predicate, action);

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(2), EditorBrowsable(EditorBrowsableState.Never)]
    public static async Task<ConditionalExecutionResult<TSource>> Guard<TSource>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Func<TSource, bool> predicate, Throws<TSource, TSource> action)
        => (await sourceResult).Guard(predicate, action);

    /// <inheritdoc cref="Else{TSource}(ConditionalExecutionResult{TSource}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TSource Else<TSource>(this ConditionalExecutionResult<TSource> sourceResult, Throws<TSource, TSource> action)
        => sourceResult.Skip ? action(sourceResult.Value) : sourceResult.Value;
}

/// <summary>The result of <c>Guard</c>.</summary>
public class ConditionalExecutionResult<TSource>(TSource value, bool skip = false)
{
    /// <summary>The source.</summary>
    public TSource Value { get; } = value;

    /// <summary>Whether a condition did not hold, so that the guards after it are skipped and <c>Else</c> runs.</summary>
    public bool Skip { get; } = skip;
}
