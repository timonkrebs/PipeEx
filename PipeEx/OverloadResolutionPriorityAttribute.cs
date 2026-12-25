namespace System.Runtime.CompilerServices;

// .NET has this attribute since version 9. The compiler only looks at its name, also in the code that uses the package.
[AttributeUsage(AttributeTargets.Method)]
internal sealed class OverloadResolutionPriorityAttribute(int priority) : Attribute
{
    public int Priority => priority;
}
