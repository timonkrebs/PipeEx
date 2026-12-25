using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PipeEx;

/// <summary>Chains functions: <c>I</c> passes a value on to the next one.</summary>
public static class Core
{
    /// <summary>Applies <paramref name="transform"/> to <paramref name="source"/> and returns its result.</summary>
    public static TResult I<TSource, TResult>(this TSource source, Func<TSource, TResult> transform) => transform(source);

    // Many functions fit a task as well as its result, for example o => o.Id or _ => NotifyAsync(). The I above would pass
    // the task itself to them, without waiting for it. The two below rank higher, so they take these calls and reject them.
    // The I of PipeEx.StructuredConcurrency waits for the task. If it is imported, it wins over them, because they have a
    // further parameter. A function that only fits the task itself still gets it from the I above.
    private const string NotAwaited = "This would pass on the task itself, without waiting for it. " +
        "To continue with its result, import PipeEx.StructuredConcurrency next to PipeEx.";

    /// <summary>Not supported: <paramref name="transform"/> would get the task instead of its result.</summary>
    [OverloadResolutionPriority(1)]
    [Obsolete(NotAwaited, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static TResult I<TSource, TResult>(this Task<TSource> source, Func<TSource, TResult> transform, int _ = 0)
        => throw new NotSupportedException();

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult}, int)"/>
    [OverloadResolutionPriority(1)]
    [Obsolete(NotAwaited, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static TResult I<TSource, TResult>(this ValueTask<TSource> source, Func<TSource, TResult> transform, int _ = 0)
        => throw new NotSupportedException();
}
