using System.Text;
using Microsoft.CodeAnalysis;

namespace PipeEx.SourceGenerators;

/// <summary>
/// Writes the <c>I</c> overloads that take a tuple with 2 to 13 elements apart. <c>PipeEx</c> gets the ones that call a function
/// right away, and <c>PipeEx.StructuredConcurrency</c> the ones that start or continue a pipe.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class TupleDestructuringGenerator : IIncrementalGenerator
{
    /// <inheritdoc/>
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var assemblyName = context.CompilationProvider.Select(static (compilation, _) => compilation.AssemblyName);
        context.RegisterSourceOutput(assemblyName, static (output, name) =>
        {
            if (name == "PipeEx")
                output.AddSource("TupleDestructuring.g.cs", ForPipeEx());
            else if (name == "PipeEx.StructuredConcurrency")
                output.AddSource("StructuredConcurrency.TupleDestructuring.g.cs", ForStructuredConcurrency());
        });
    }

    private static string ForPipeEx()
    {
        var code = new StringBuilder("""
            namespace PipeEx;

            /// <summary>Passes the elements of a tuple on to a function as separate arguments.</summary>
            public static class TupleDestructuring
            {

            """);
        foreach (var count in Enumerable.Range(2, 12))
        {
            var types = List("TSource", count);
            code.Append($$"""
                    /// <summary>Applies <paramref name="transform"/> to the elements of <paramref name="source"/> and returns its result.</summary>
                    public static TResult I<{{types}}, TResult>(this ({{types}}) source, Func<{{types}}, TResult> transform)
                        => transform({{List("source.Item", count)}});


                """);
        }
        return code.Append("}\n").ToString();
    }

    private static string ForStructuredConcurrency()
    {
        var code = new StringBuilder("""
            namespace PipeEx.StructuredConcurrency;

            public static partial class StructuredConcurrency
            {

            """);
        foreach (var count in Enumerable.Range(2, 12))
        {
            // # stands for the value: the tuple, or its elements as the parameters of func.
            var (types, items) = (List("TSource", count), List("t.Item", count));
            foreach (var source in new[] { "#", "Task<#>", "ValueTask<#>", "StructuredTask<#>" })
            {
                // A task becomes a pipe first. After that, only the tuple has to be taken apart. The I for a single value does the rest.
                var pipe = source switch { "Task<#>" => $"new StructuredTask<({types})>(source)", "ValueTask<#>" => "source.AsTask()", _ => null };
                // One level below the I for a single value: a method that takes the tuple as well as its elements gets the tuple.
                var level = source == "#" ? -1 : 0;
                // For a plain tuple, the PipeEx package has these two.
                if (source != "#")
                {
                    Add("Func<#, TResult>", $"t => func({items})", level);
                    Add("Func<#, ValueTask<TResult>>", $"t => func({items})", level + 1);
                }
                Add("Func<#, Task<TResult>>", $"t => func({items})", level);
                Add("Func<#, StructuredTask<TResult>>", $"t => func({items})", level);
                Add("Func<#, CancellationToken, Task<TResult>>", $"(t, ct) => func({items}, ct)", level - 2);

                // The remarks come first, because an IDE only shows the first ones, and the inherited ones can be about a task.
                void Add(string func, string stage, int priority)
                {
                    var single = $"{source}, {func}".Replace("#", "TSource").Replace('<', '{').Replace('>', '}');
                    code.Append($$"""
                            /// <remarks><paramref name="func"/> gets the elements of the tuple as separate arguments.</remarks>
                            /// <inheritdoc cref="I{TSource, TResult}({{single}})"/>
                            [System.Runtime.CompilerServices.OverloadResolutionPriority({{priority}})]
                            public static StructuredTask<TResult> I<{{types}}, TResult>(
                                this {{source.Replace("#", $"({types})")}} source, {{func.Replace("#", types)}} func)
                                => {{(pipe is null ? $"I(source, {stage})" : $"I({pipe}, func)")}};


                        """);
                }
            }
        }
        return code.Append("}\n").ToString();
    }

    // "TSource1, TSource2, ..."
    private static string List(string name, int count) => string.Join(", ", Enumerable.Range(1, count).Select(i => $"{name}{i}"));
}
