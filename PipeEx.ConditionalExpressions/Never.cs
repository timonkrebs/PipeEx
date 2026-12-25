using System.ComponentModel;

namespace PipeEx.ConditionalExpressions;

/// <summary>A function that only throws, such as <c>_ => throw new ArgumentException()</c>.</summary>
// Such a function fits every type of result, so C# would take the overloads for asynchronous functions. They return a task, and the
// exception would be lost if nobody awaits it. The overloads with this delegate throw right away. C# prefers them, because a Never can be
// converted to all other results. No other function fits them: none returns a ref Never. Without the ref, one with a dynamic result would.
// When and Guard have them for tasks, too, because of C# 12. It ignores the priorities, and would otherwise pass the task itself to a
// condition such as o => o.Id == 1.
[EditorBrowsable(EditorBrowsableState.Never)]
public delegate ref Never<TResult> Throws<TSource, TResult>(TSource source);

/// <summary>The result of a function that only throws. There is no value of this type.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class Never<TResult> : Task<TResult>
{
    private Never() : base(() => default!) { }

    /// <summary>Lets a function that only throws stand for one with any result.</summary>
    public static implicit operator TResult(Never<TResult> never) => default!;
}
