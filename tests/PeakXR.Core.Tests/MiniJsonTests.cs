using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class MiniJsonTests
{
    [Fact]
    public void Parse_ReadsNestedObjectsAndArrays()
    {
        var root =
            (Dictionary<string, object>)
                MiniJson.Parse(
                    """ { "a": [1, {"b": true}, null, false], "c": {"d": "e"}, "f": [] } """
                );
        var a = (List<object>)root["a"];
        Assert.Equal(4, a.Count);
        Assert.Equal(1.0, a[0]);
        Assert.True((bool)((Dictionary<string, object>)a[1])["b"]);
        Assert.Null(a[2]);
        Assert.False((bool)a[3]);
        Assert.Equal("e", ((Dictionary<string, object>)root["c"])["d"]);
        Assert.Empty((List<object>)root["f"]);
    }

    [Fact]
    public void Parse_DecodesEscapes()
    {
        var s = (string)MiniJson.Parse(""" "q\"b\\s\/n\nt\tr\rb\bf\fu\u00e9é" """);
        Assert.Equal("q\"b\\s/n\nt\tr\rb\bf\fuéé", s);
    }

    [Theory]
    [InlineData("0", 0.0)]
    [InlineData("-12", -12.0)]
    [InlineData("3.25", 3.25)]
    [InlineData("1e3", 1000.0)]
    [InlineData("-2.5E-2", -0.025)]
    [InlineData("4e+1", 40.0)]
    public void Parse_ReadsNumbers(string json, double expected)
    {
        Assert.Equal(expected, (double)MiniJson.Parse(json), 12);
    }

    [Fact]
    public void Parse_KeysAreOrdinal()
    {
        var root = (Dictionary<string, object>)MiniJson.Parse("""{"Name": 1, "name": 2}""");
        Assert.Equal(2, root.Count);
        Assert.Equal(2.0, root["name"]);
    }

    [Fact]
    public void Parse_DepthLimit()
    {
        MiniJson.Parse(new string('[', 64) + new string(']', 64));
        Assert.Throws<FormatException>(() =>
            MiniJson.Parse(new string('[', 65) + new string(']', 65))
        );
    }

    [Theory]
    [InlineData("{} x")]
    [InlineData("[1, 2] ]")]
    [InlineData("")]
    [InlineData("{\"a\" 1}")]
    [InlineData("[1,]")]
    [InlineData("\"open")]
    [InlineData("\"\\u12\"")]
    [InlineData("\"\\x\"")]
    [InlineData("tru")]
    [InlineData("-")]
    [InlineData("1e999")]
    [InlineData("{1: 2}")]
    public void Parse_BadInputThrowsFormatException(string json)
    {
        Assert.Throws<FormatException>(() => MiniJson.Parse(json));
    }
}
