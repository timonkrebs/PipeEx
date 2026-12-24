using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace PipeEx.SourceGenerators;

/// <summary>
/// Emits the tuple-arity <c>I</c> overloads that were previously produced by the committed
/// <c>*.TupleDestructuring.g.cs</c> files and their generating shell scripts. The same generator is
/// referenced by both the <c>PipeEx</c> and <c>PipeEx.StructuredConcurrency</c> projects; it keys off the
/// compilation's assembly name so each assembly receives only the overloads that belong to it:
/// <list type="bullet">
/// <item><c>PipeEx</c> gets the synchronous tuple-destructuring <c>I</c> overloads.</item>
/// <item><c>PipeEx.StructuredConcurrency</c> gets the eleven StructuredTask <c>I</c> overloads per arity
/// (eight token-free and three cancellation-aware). They are part of its <c>StructuredConcurrency</c>
/// class, because C# only ranks overloads of the same class against each other.</item>
/// </list>
/// Tuples carry 2..13 elements, matching the original scripts (<c>seq 1 12</c>, arity = item + 1).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class TupleDestructuringGenerator : IIncrementalGenerator
{
    private const int MinArity = 2;
    private const int MaxArity = 13;

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assemblyName = context.CompilationProvider.Select(static (compilation, _) => compilation.AssemblyName);

        context.RegisterSourceOutput(assemblyName, static (spc, name) =>
        {
            switch (name)
            {
                case "PipeEx":
                    spc.AddSource("TupleDestructuring.g.cs", SourceText.From(BuildPipeEx(), Encoding.UTF8));
                    break;
                case "PipeEx.StructuredConcurrency":
                    spc.AddSource("StructuredConcurrency.TupleDestructuring.g.cs", SourceText.From(BuildStructuredConcurrency(), Encoding.UTF8));
                    break;
            }
        });
    }

    private static string BuildPipeEx()
    {
        var sb = new StringBuilder();
        sb.AppendLine("namespace PipeEx;");
        sb.AppendLine();
        sb.AppendLine("public static class TupleDestructuring");
        sb.AppendLine("{");

        for (var arity = MinArity; arity <= MaxArity; arity++)
        {
            var ty = TypeParams(arity);
            var tv = Items(arity, "source");

            sb.AppendLine();
            sb.AppendLine("    /// <summary>Destructures the source tuple and applies <paramref name=\"transform\"/> to its elements.</summary>");
            sb.AppendLine($"    public static TResult I<{ty}, TResult>(this ({ty}) source, Func<{ty}, TResult> transform)");
            sb.AppendLine("    {");
            sb.AppendLine($"        return transform({tv});");
            sb.AppendLine("    }");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static string BuildStructuredConcurrency()
    {
        var sb = new StringBuilder();
        sb.AppendLine("namespace PipeEx.StructuredConcurrency;");
        sb.AppendLine();
        sb.AppendLine("public static partial class StructuredConcurrency");
        sb.AppendLine("{");

        for (var arity = MinArity; arity <= MaxArity; arity++)
        {
            var ty = TypeParams(arity);
            var items = Items(arity, "t");

            // # stands for the value: the tuple, or its elements as the parameters of func.
            foreach (var source in new[] { "#", "Task<#>", "StructuredTask<#>" })
            {
                // For a plain tuple, the PipeEx package has this one.
                if (source != "#")
                    AppendOverload("Func<#, TResult>", $"t => func({items})");
                AppendOverload("Func<#, Task<TResult>>", $"t => func({items})");
                AppendOverload("Func<#, StructuredTask<TResult>>", $"t => func({items})");

                // The negative priority lets an overload without the token win whenever both fit (see the token
                // I overloads in StructuredConcurrency.cs).
                AppendOverload("Func<#, CancellationToken, Task<TResult>>", $"(t, ct) => func({items}, ct)", priority: -1);

                // Only takes the tuple apart. The I for a single value with the same kind of source does the rest,
                // so its description applies here, too.
                void AppendOverload(string func, string stage, int priority = 0)
                {
                    var single = $"I<TSource, TResult>({source}, {func})".Replace("#", "TSource").Replace('<', '{').Replace('>', '}');
                    sb.AppendLine();
                    sb.AppendLine($"    /// <inheritdoc cref=\"{single}\"/>");
                    sb.AppendLine("    /// <remarks><paramref name=\"func\"/> gets the elements of the tuple as separate arguments.</remarks>");
                    if (priority != 0)
                        sb.AppendLine($"    [System.Runtime.CompilerServices.OverloadResolutionPriority({priority})]");
                    sb.AppendLine($"    public static StructuredTask<TResult> I<{ty}, TResult>(this {source.Replace("#", $"({ty})")} source, {func.Replace("#", ty)} func)");
                    sb.AppendLine($"        => I(source, {stage});");
                }
            }
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    // "TSource1, TSource2, ..., TSource{arity}"
    private static string TypeParams(int arity)
    {
        var sb = new StringBuilder("TSource1");
        for (var i = 2; i <= arity; i++)
            sb.Append($", TSource{i}");
        return sb.ToString();
    }

    // "{prefix}.Item1, {prefix}.Item2, ..., {prefix}.Item{arity}"
    private static string Items(int arity, string prefix)
    {
        var sb = new StringBuilder($"{prefix}.Item1");
        for (var i = 2; i <= arity; i++)
            sb.Append($", {prefix}.Item{i}");
        return sb.ToString();
    }
}
