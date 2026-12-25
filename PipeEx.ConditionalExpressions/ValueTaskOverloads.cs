using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PipeEx.ConditionalExpressions;

// If, When and Guard for functions that return a ValueTask, with or without a result. They belong to the same classes as the other
// overloads, because a call such as WhenExpressions.When(source, ...) would otherwise take one that does not wait.
//
// With a Func<TSource, ValueTask>, C# could not decide whether an async lambda returns a Task or a ValueTask, and would report such calls
// as ambiguous. So the overloads for a ValueTask without a result take any type that can be compared to one. Only ValueTask itself can, and
// an async lambda does not fit, because C# then assumes that it returns a Task.

public static partial class IfExpressions
{
    // Only after a task. On a value, the ValueTask is the result, and the caller awaits it. The priority is higher than the one of the overloads
    // with a Func<TSource, TResult>, which would take the ValueTask itself for the result. C# 12 ignores it and takes those.
    //
    // An async lambda fits a Task as well as a ValueTask. The "in" decides: C# then prefers the overload without it, which is the one for a Task.

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(2), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TResult> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, in Func<TSource, ValueTask<TResult>> transform, in Func<TSource, ValueTask<TResult>> elseTransform)
        => source.If(predicate, transform.AsTask(), elseTransform.AsTask());

    /// <inheritdoc cref="If{TSource, TResult}(TSource, Func{TSource, bool}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(2), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<IfExpression<TSource, TResult>> If<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, in Func<TSource, ValueTask<TResult>> transform)
        => source.If(predicate, transform.AsTask());

    /// <inheritdoc cref="ElseIf{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, bool}, Func{TSource, TResult})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<IfExpression<TSource, TResult>> ElseIf<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, Func<TSource, bool> predicate, in Func<TSource, ValueTask<TResult>> transform)
        => source.ElseIf(predicate, transform.AsTask());

    /// <inheritdoc cref="Else{TSource, TResult}(IfExpression{TSource, TResult}, Func{TSource, TResult})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TResult> Else<TSource, TResult>(this Task<IfExpression<TSource, TResult>> source, in Func<TSource, ValueTask<TResult>> elseTransform)
        => source.Else(elseTransform.AsTask());
}

public static partial class WhenExpressions
{
    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TSource> When<TSource, TValueTask>(this TSource source, Func<TSource, bool> predicate, Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => source.When(predicate, action.AsTask());

    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TSource> When<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, Func<TSource, ValueTask<TResult>> action)
        => source.When(predicate, action.AsTask());

    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TSource> When<TSource, TValueTask>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => source.When(predicate, action.AsTask());

    /// <inheritdoc cref="When{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TSource> When<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, ValueTask<TResult>> action)
        => source.When(predicate, action.AsTask());
}

public static partial class GuardExpressions
{
    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource, TValueTask>(this TSource source, Func<TSource, bool> predicate, Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => source.Guard(predicate, action.AsTask());

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource, TResult>(this TSource source, Func<TSource, bool> predicate, Func<TSource, ValueTask<TResult>> action)
        => source.Guard(predicate, action.AsTask());

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource, TValueTask>(this ConditionalExecutionResult<TSource> sourceResult, Func<TSource, bool> predicate, Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => sourceResult.Guard(predicate, action.AsTask());

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource, TResult>(this ConditionalExecutionResult<TSource> sourceResult, Func<TSource, bool> predicate, Func<TSource, ValueTask<TResult>> action)
        => sourceResult.Guard(predicate, action.AsTask());

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource, TValueTask>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => source.Guard(predicate, action.AsTask());

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(1), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource, TResult>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, ValueTask<TResult>> action)
        => source.Guard(predicate, action.AsTask());

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(2), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource, TValueTask>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Func<TSource, bool> predicate, Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => sourceResult.Guard(predicate, action.AsTask());

    /// <inheritdoc cref="Guard{TSource}(TSource, Func{TSource, bool}, Action{TSource})"/>
    [OverloadResolutionPriority(2), EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<ConditionalExecutionResult<TSource>> Guard<TSource, TResult>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Func<TSource, bool> predicate, Func<TSource, ValueTask<TResult>> action)
        => sourceResult.Guard(predicate, action.AsTask());

    /// <inheritdoc cref="Else{TSource}(ConditionalExecutionResult{TSource}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TSource> Else<TSource, TValueTask>(this ConditionalExecutionResult<TSource> sourceResult, Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => sourceResult.Else(action.AsTask());

    /// <inheritdoc cref="Else{TSource}(ConditionalExecutionResult{TSource}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TSource> Else<TSource, TResult>(this ConditionalExecutionResult<TSource> sourceResult, Func<TSource, ValueTask<TResult>> action)
        => sourceResult.Else(action.AsTask());

    /// <inheritdoc cref="Else{TSource}(ConditionalExecutionResult{TSource}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TSource> Else<TSource, TValueTask>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => sourceResult.Else(action.AsTask());

    /// <inheritdoc cref="Else{TSource}(ConditionalExecutionResult{TSource}, Action{TSource})"/>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Task<TSource> Else<TSource, TResult>(this Task<ConditionalExecutionResult<TSource>> sourceResult, Func<TSource, ValueTask<TResult>> action)
        => sourceResult.Else(action.AsTask());
}

file static class ValueTaskFunctions
{
    public static Func<TSource, Task> AsTask<TSource, TValueTask>(this Func<TSource, TValueTask> action) where TValueTask : IEquatable<ValueTask>
        => source => ((ValueTask)(object)action(source)).AsTask();

    public static Func<TSource, Task<TResult>> AsTask<TSource, TResult>(this Func<TSource, ValueTask<TResult>> action)
        => source => action(source).AsTask();
}
