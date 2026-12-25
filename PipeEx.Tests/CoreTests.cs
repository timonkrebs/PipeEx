using PipeEx;

namespace Consumer.Tests;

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
    public void I_TakesTuplesWithTwoToThirteenElements()
    {
        AssertArities(typeof(TupleDestructuring));
        AssertArities(typeof(PipeEx.StructuredConcurrency.StructuredConcurrency));

        // The generator writes the same overloads for every number of elements.
        static void AssertArities(Type extensions)
        {
            var overloads = extensions.GetMethods().Where(method => method.Name == "I").ToLookup(method => method.GetGenericArguments().Length - 1);
            Assert.All(Enumerable.Range(2, 12), elements => Assert.Equal(overloads[2].Count(), overloads[elements].Count()));
            Assert.Empty(overloads[14]);
        }
    }
}
