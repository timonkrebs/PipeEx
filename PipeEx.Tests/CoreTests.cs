using System.Reflection;
using PipeEx;

namespace Consumer.Tests;

// Only PipeEx is imported here.
public class CoreTests
{
    [Fact]
    public void I_PassesTheValueToTheFunction()
    {
        Assert.Equal("HELLO world", "hello".I(text => text.ToUpper()).I(text => $"{text} world"));
        Assert.Null("hello".I(_ => (string?)null));
        Assert.Equal(1, ((string?)null).I(text => text is null ? 1 : 2));
    }

    [Fact]
    public void I_OnATuple_PassesItsElements()
    {
        Assert.Equal("1, 2", (1, 2).I((a, b) => $"{a}, {b}"));
        Assert.Equal(1 + 13, (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13).I((a, b, c, d, e, f, g, h, i, j, k, l, m) => a + m));
        Assert.Equal((1, 2), (1, 2).I(pair => pair));
    }

    [Fact]
    public async Task I_OnATask_PassesItOnToAFunctionMadeForIt()
    {
        Assert.Equal(1, await Task.FromResult(1).I(task => task.WaitAsync(TimeSpan.FromSeconds(10))));
        Assert.Equal(2, await Task.FromResult(1).I(async task => await task + 1));
        Assert.Equal(1, await new ValueTask<int>(1).I(task => task.AsTask()));
        await Task.CompletedTask.I(task => task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    // These functions fit the result of the task, so they are not meant for the task itself. The calls are compile errors,
    // except in code that is itself obsolete.
    [Fact]
    [Obsolete("Only to call the overloads that reject a function.")]
    public void I_OnATask_RejectsAFunctionMadeForItsResult()
    {
        Action[] calls =
        [
            () => Task.FromResult(1).I(value => value + 1),
            () => Task.FromResult(1).I(_ => Task.CompletedTask),
            () => new ValueTask<int>(1).I(value => value + 1),
            () => new ValueTask<int>(1).I(_ => Task.CompletedTask),
        ];
        Assert.All(calls, call => Assert.Throws<NotSupportedException>(call));
        var attributes = typeof(Core).GetMethods().Select(method => method.GetCustomAttribute<ObsoleteAttribute>()).OfType<ObsoleteAttribute>();
        Assert.All(attributes, attribute => Assert.True(attribute.IsError));
    }

    [Fact]
    public void I_TakesTuplesWithTwoToThirteenElements()
    {
        AssertSizes(typeof(TupleDestructuring));
        AssertSizes(typeof(PipeEx.StructuredConcurrency.StructuredConcurrency));

        // The generator writes the same overloads for every number of elements.
        static void AssertSizes(Type extensions)
        {
            var overloads = extensions.GetMethods().Where(method => $"{method}".Contains("ValueTuple"))
                .ToLookup(method => method.GetGenericArguments().Length - 1);
            Assert.All(Enumerable.Range(2, 12), size => Assert.Equal(overloads[2].Count(), overloads[size].Count()));
            Assert.Empty(overloads[14]);
        }
    }
}
