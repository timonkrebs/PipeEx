using System.Runtime.CompilerServices;

// Not PipeEx.Tests: in there, C# finds the I of the PipeEx package first and never looks at the ones of
// PipeEx.StructuredConcurrency. The code that uses the packages is outside of PipeEx, too.
namespace Consumer.Tests;

/// <summary>One of many calls that a test checks in the same way. If it fails, the message shows the code of the call.</summary>
public sealed record Case<T>(T Value, [CallerArgumentExpression(nameof(Case<T>.Value))] string Code = "")
{
    public Case<TResult> Select<TResult>(Func<T, TResult> func) => new(func(Value), Code);
    public override string ToString() => Code;
}
