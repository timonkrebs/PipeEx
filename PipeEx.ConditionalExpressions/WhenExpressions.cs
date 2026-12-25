using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PipeEx.ConditionalExpressions;

/// <summary><c>When</c> runs a function only if a condition holds, and passes the source on.</summary>
/// <remarks>If the source is a <see cref="Task{TResult}"/>, or if the function returns a task, the result is a task that ends after both.</remarks>
/// <example><code>order.When(o => o.IsRush, NotifyAsync)</code></example>
public static partial class WhenExpressions
{
    /// <summary>Runs <paramref name="action"/> if <paramref name="predicate"/> holds for the source. Returns the source.</summary>
    public static TSource When<TSource>(this TSource source, Func<TSource, bool> predicate, Action<TSource> action)
    {
        if (predicate(source)) action(source);

        return source;
    }

    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    public static async Task<TSource> When<TSource>(this TSource source, Func<TSource, bool> predicate, Func<TSource, Task> action)
    {
        if (predicate(source)) await action(source);

        return source;
    }

    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<TSource> When<TSource>(this Task<TSource> source, Func<TSource, bool> predicate, Action<TSource> action)
        => (await source).When(predicate, action);

    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1)]
    public static async Task<TSource> When<TSource>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, Task> action)
        => await (await source).When(predicate, action);

    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TSource When<TSource>(this TSource source, Func<TSource, bool> predicate, Throws<TSource, TSource> action)
        => predicate(source) ? action(source) : source;

    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static async Task<TSource> When<TSource>(this Task<TSource> source, Func<TSource, bool> predicate, Throws<TSource, TSource> action)
        => (await source).When(predicate, action);
}
