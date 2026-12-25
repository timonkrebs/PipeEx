using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PipeEx.StructuredConcurrency;

/// <summary>
/// Extension methods for asynchronous pipes: <c>I</c> adds a stage, and <c>Let</c> runs a function alongside the stages. The
/// next stage can take its result.
/// </summary>
// Many functions fit several overloads. C# compares the priorities first, and the types only after that:
//    2: func gets the result of a task or a pipe, and returns a ValueTask<T>. An async lambda fits every kind of task, so one
//       of them has to win, and this one costs the least.
//    1: func gets the result of a task or a pipe. If it ignores that, like _ => NotifyAsync(), it also fits the task itself.
//       It would then start before the task has ended, and a failure of the task would get lost.
//    0: func gets the value that a pipe starts with, or nothing.
//   -1: func gets a task without a result. If it returns a task or a pipe that has one, an overload with 0 passes that on.
//   -1 and -2: The same as 1 and 0, but func also takes the token. If it fits without the token too, it does not mean it: a
//       method that exists with and without a token, or (a, b) => ... after a pair.
// Priorities only count within a class. That is why the generated overloads for tuples are a part of this one.
public static partial class StructuredConcurrency
{
    /// <summary>Starts a pipe: applies <paramref name="func"/> to <paramref name="source"/> and waits for what it returns.</summary>
    /// <remarks>If <paramref name="source"/> is a task without a result, the pipe waits for it first.</remarks>
    public static StructuredTask<TResult> I<TSource, TResult>(this TSource source, Func<TSource, Task<TResult>> func)
        => I(Start(source), func);

    /// <inheritdoc cref="I{TSource, TResult}(TSource, Func{TSource, Task{TResult}})"/>
    public static StructuredTask<TResult> I<TSource, TResult>(this TSource source, Func<TSource, StructuredTask<TResult>> func)
        => I(Start(source), func);

    /// <summary>
    /// Starts a pipe: applies <paramref name="func"/> to <paramref name="source"/> and waits for what it returns.
    /// <paramref name="func"/> also gets the token of the pipe, so that cancelling the pipe can interrupt it while it is running.
    /// </summary>
    /// <inheritdoc cref="I{TSource, TResult}(TSource, Func{TSource, Task{TResult}})"/>
    [OverloadResolutionPriority(-2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this TSource source, Func<TSource, CancellationToken, Task<TResult>> func)
        => I(Start(source), func);

    /// <summary>
    /// Starts a pipe with a task that has no result: applies <paramref name="func"/> once the task has ended, and waits if it
    /// returns a task or a pipe.
    /// </summary>
    [OverloadResolutionPriority(-1)]
    public static StructuredTask<TResult> I<TResult>(this Task source, Func<Task, TResult> func) => I(Start(source), func);

    /// <inheritdoc cref="I{TResult}(Task, Func{Task, TResult})"/>
    public static StructuredTask<TResult> I<TResult>(this Task source, Func<Task, ValueTask<TResult>> func) => I(Start(source), func);

    /// <inheritdoc cref="I{TResult}(Task, Func{Task, TResult})"/>
    [OverloadResolutionPriority(-1)]
    public static StructuredTask<TResult> I<TResult>(this ValueTask source, Func<ValueTask, TResult> func) => I(Start(source), func);

    /// <inheritdoc cref="I{TResult}(Task, Func{Task, TResult})"/>
    public static StructuredTask<TResult> I<TResult>(this ValueTask source, Func<ValueTask, ValueTask<TResult>> func) => I(Start(source), func);

    // The I for a value also takes a function that returns a pipe with open Let values. But the I of the PipeEx package fits its
    // type exactly, so C# would choose that one, and it does not wait for the task.

    /// <inheritdoc cref="I{TResult}(Task, Func{Task, TResult})"/>
    public static StructuredTask<TResult> I<TResult, TDeferred>(
        this Task source, Func<Task, StructuredDeferredTask<TResult, TDeferred>> func) => Start(source).I<TResult>(func);

    /// <inheritdoc cref="I{TResult}(Task, Func{Task, TResult})"/>
    public static StructuredTask<TResult> I<TResult, TDeferred1, TDeferred2>(
        this Task source, Func<Task, StructuredDeferredTask<TResult, TDeferred1, TDeferred2>> func) => Start(source).I<TResult>(func);

    /// <inheritdoc cref="I{TResult}(Task, Func{Task, TResult})"/>
    public static StructuredTask<TResult> I<TResult, TDeferred>(
        this ValueTask source, Func<ValueTask, StructuredDeferredTask<TResult, TDeferred>> func) => Start(source).I<TResult>(func);

    /// <inheritdoc cref="I{TResult}(Task, Func{Task, TResult})"/>
    public static StructuredTask<TResult> I<TResult, TDeferred1, TDeferred2>(
        this ValueTask source, Func<ValueTask, StructuredDeferredTask<TResult, TDeferred1, TDeferred2>> func) => Start(source).I<TResult>(func);

    /// <summary>
    /// Adds a stage to the pipe: applies <paramref name="func"/> to the result of the previous one, and waits if it returns a
    /// task or a pipe. Cancelling the pipe also cancels a returned one.
    /// </summary>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, TResult> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, Task<TResult>> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, StructuredTask<TResult>> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, ValueTask<TResult>> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <summary>
    /// Adds a stage to the pipe: applies <paramref name="func"/> to the result of the previous one, and waits for what it
    /// returns. <paramref name="func"/> also gets the token of the pipe, so that cancelling the pipe can interrupt it while it
    /// is running.
    /// </summary>
    [OverloadResolutionPriority(-1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, CancellationToken, Task<TResult>> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this ValueTask<TSource> source, Func<TSource, TResult> func)
        => I(source.AsTask(), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this ValueTask<TSource> source, Func<TSource, Task<TResult>> func)
        => I(source.AsTask(), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this ValueTask<TSource> source, Func<TSource, StructuredTask<TResult>> func)
        => I(source.AsTask(), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this ValueTask<TSource> source, Func<TSource, ValueTask<TResult>> func)
        => I(source.AsTask(), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, CancellationToken, Task{TResult}})"/>
    [OverloadResolutionPriority(-1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this ValueTask<TSource> source, Func<TSource, CancellationToken, Task<TResult>> func)
        => I(source.AsTask(), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, TResult> func)
        => new(source, source.Next((value, _) => Completed(func(value))));

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, Task<TResult>> func)
        => new(source, source.Next((value, _) => func(value)));

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, StructuredTask<TResult>> func)
        => new(source, source.Next((value, ct) => func(value).EndInside(ct)));

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, ValueTask<TResult>> func)
        => new(source, source.Next((value, _) => func(value).AsTask()));

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, CancellationToken, Task{TResult}})"/>
    [OverloadResolutionPriority(-1)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, CancellationToken, Task<TResult>> func)
        => new(source, source.Next(func));

    /// <summary>
    /// Starts a pipe with <paramref name="source"/> and adds a value to it: <paramref name="func"/> runs alongside the stages,
    /// and the next one can take its result as a further parameter. Cancelling the pipe also cancels a pipe that
    /// <paramref name="func"/> returns.
    /// </summary>
    /// <remarks>
    /// If no stage takes the value, the pipe waits for it at its end. If the value fails, so does the pipe.
    /// If <paramref name="source"/> is a task without a result, only a function without parameters starts right away.
    /// </remarks>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this TSource source, Func<Task<TDeferred>> func) => Let(Start(source).I(value => value), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(TSource, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this TSource source, Func<StructuredTask<TDeferred>> func) => Let(Start(source).I(value => value), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(TSource, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this TSource source, Func<TSource, Task<TDeferred>> func) => StartWithLet(source, (value, _) => func(value));

    /// <inheritdoc cref="Let{TSource, TDeferred}(TSource, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this TSource source, Func<TSource, StructuredTask<TDeferred>> func) => StartWithLet(source, (value, ct) => func(value).EndInside(ct));

    /// <summary>
    /// Starts a pipe with <paramref name="source"/> and adds a value to it: <paramref name="func"/> runs alongside the stages,
    /// and the next one can take its result as a further parameter. <paramref name="func"/> also gets the token of the pipe, so
    /// that cancelling the pipe can interrupt it while it is running.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(TSource, Func{Task{TDeferred}})"/>
    [OverloadResolutionPriority(-2)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this TSource source, Func<TSource, CancellationToken, Task<TDeferred>> func) => StartWithLet(source, func);

    /// <summary>
    /// Adds a value to the pipe: <paramref name="func"/> starts right away and runs alongside the stages. The next one can take
    /// its result as a further parameter. Cancelling the pipe also cancels a pipe that <paramref name="func"/> returns.
    /// </summary>
    /// <remarks>If no stage takes the value, the pipe waits for it at its end. If the value fails, so does the pipe.</remarks>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this Task<TSource> source, Func<Task<TDeferred>> func) => Let(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this Task<TSource> source, Func<StructuredTask<TDeferred>> func) => Let(new StructuredTask<TSource>(source), func);

    /// <summary>
    /// Adds a value to the pipe: <paramref name="func"/> starts with the result of the previous stage and runs alongside the
    /// next ones. The next one can take its result as a further parameter. Cancelling the pipe also cancels a pipe that
    /// <paramref name="func"/> returns.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this Task<TSource> source, Func<TSource, Task<TDeferred>> func) => Let(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this Task<TSource> source, Func<TSource, StructuredTask<TDeferred>> func) => Let(new StructuredTask<TSource>(source), func);

    /// <summary>
    /// Adds a value to the pipe: <paramref name="func"/> starts with the result of the previous stage and runs alongside the
    /// next ones. The next one can take its result as a further parameter. <paramref name="func"/> also gets the token of the
    /// pipe, so that cancelling the pipe can interrupt it while it is running.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    [OverloadResolutionPriority(-1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this Task<TSource> source, Func<TSource, CancellationToken, Task<TDeferred>> func) => Let(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this ValueTask<TSource> source, Func<Task<TDeferred>> func) => Let(source.AsTask(), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this ValueTask<TSource> source, Func<StructuredTask<TDeferred>> func) => Let(source.AsTask(), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this ValueTask<TSource> source, Func<TSource, Task<TDeferred>> func) => Let(source.AsTask(), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this ValueTask<TSource> source, Func<TSource, StructuredTask<TDeferred>> func) => Let(source.AsTask(), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, CancellationToken, Task{TDeferred}})"/>
    [OverloadResolutionPriority(-1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this ValueTask<TSource> source, Func<TSource, CancellationToken, Task<TDeferred>> func) => Let(source.AsTask(), func);

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this StructuredTask<TSource> source, Func<Task<TDeferred>> func) => new(source, source.Alongside(_ => func()));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this StructuredTask<TSource> source, Func<StructuredTask<TDeferred>> func) => new(source, source.Alongside(ct => func().EndInside(ct)));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this StructuredTask<TSource> source, Func<TSource, Task<TDeferred>> func) => new(source, source.Next((value, _) => func(value)));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this StructuredTask<TSource> source, Func<TSource, StructuredTask<TDeferred>> func)
        => new(source, source.Next((value, ct) => func(value).EndInside(ct)));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, CancellationToken, Task{TDeferred}})"/>
    [OverloadResolutionPriority(-1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(
        this StructuredTask<TSource> source, Func<TSource, CancellationToken, Task<TDeferred>> func) => new(source, source.Next(func));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(
        this StructuredDeferredTask<TSource, TDeferred1> source, Func<Task<TDeferred2>> func)
        => new(source, source.Alongside(_ => func()));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(
        this StructuredDeferredTask<TSource, TDeferred1> source, Func<StructuredTask<TDeferred2>> func)
        => new(source, source.Alongside(ct => func().EndInside(ct)));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(
        this StructuredDeferredTask<TSource, TDeferred1> source, Func<TSource, Task<TDeferred2>> func)
        => new(source, source.Next((value, _) => func(value)));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(
        this StructuredDeferredTask<TSource, TDeferred1> source, Func<TSource, StructuredTask<TDeferred2>> func)
        => new(source, source.Next((value, ct) => func(value).EndInside(ct)));

    /// <inheritdoc cref="Let{TSource, TDeferred}(Task{TSource}, Func{TSource, CancellationToken, Task{TDeferred}})"/>
    [OverloadResolutionPriority(-1)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(
        this StructuredDeferredTask<TSource, TDeferred1> source, Func<TSource, CancellationToken, Task<TDeferred2>> func)
        => new(source, source.Next(func));

    // After a task, If of the PipeEx.ConditionalExpressions package waits for the tasks that its functions return, but it does
    // not know pipes, so it would return them unfinished. Together with these two, such a call is ambiguous, and so an error. The
    // constraint leaves every other function alone. An async lambda would also fit a parameter that names StructuredTask<T>.
    private const string PipeInIf =
        "After a task, If does not wait for a pipe that its function returns. Use it inside of a stage: .I(v => v.If(...).Else(...)).";

    /// <summary>Not supported: after a task, <c>If</c> does not wait for a pipe that its function returns.</summary>
    [Obsolete(PipeInIf, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TSource, TPipe>(this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, TPipe> transform)
        where TPipe : StructuredTask => throw new NotSupportedException();

    /// <inheritdoc cref="If{TSource, TPipe}(Task{TSource}, Func{TSource, bool}, Func{TSource, TPipe})"/>
    [Obsolete(PipeInIf, true), EditorBrowsable(EditorBrowsableState.Never)]
    public static void If<TSource, TPipe>(
        this Task<TSource> source, Func<TSource, bool> predicate, Func<TSource, TPipe> transform, Func<TSource, TPipe> elseTransform)
        where TPipe : StructuredTask => throw new NotSupportedException();

    // A pipe that starts with a value. If that is a task without a result, the pipe waits for it. Such a task has nothing to
    // pass on, so a function after it can only mean: once the task has ended. A Task<T> is different. It only gets here if the
    // function takes the task itself, for example to add a timeout, and then nothing may wait.
    private static StructuredTask<TSource> Start<TSource>(TSource source) =>
        new(typeof(TSource) == typeof(Task) || typeof(TSource) == typeof(ValueTask) ? Completed(source) : Task.FromResult(source));

    // The value of a pipe can be a Task<T> or another pipe itself. The function of a Let gets it right away, but the next stage
    // waits for it, like for one that a function returns. That is why every Let on a value adds the stage value => value.
    private static StructuredDeferredTask<TSource, TDeferred> StartWithLet<TSource, TDeferred>(
        TSource source, Func<TSource, CancellationToken, Task<TDeferred>> func)
    {
        var pipe = Start(source);
        return new(pipe.I(value => value), pipe.Next(func));
    }

    // Waits for result if it is a task itself. A function that returns a plain Task or ValueTask has no value to pass on, so it
    // binds to the overloads for synchronous functions. What it returns still belongs to the stage, which ends, fails or is
    // cancelled with it. The same goes for a task that a pipe starts with.
    private static async Task<TResult> Completed<TResult>(TResult result)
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
}
