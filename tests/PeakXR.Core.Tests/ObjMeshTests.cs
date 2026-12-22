using System.Globalization;

namespace PeakXR.Core.Tests;

public class ObjMeshTests
{
    const string Quad = """
        # a comment
        o quad
        v 0 0 0
        v 1 0 0
        v 1 1 0
        v 0 1 0
        vt 0 0
        vn 0 0 1
        s off
        usemtl none
        f 1/1/1 2/1/1 3/1/1 4/1/1
        """;

    [Fact]
    public void Read_FansAPolygonAndSharesItsCorners()
    {
        var m = ObjMesh.Read(Quad);
        Assert.Equal(
            new Vector3[] { new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0) },
            m.Positions
        );
        Assert.Equal(new[] { 0, 1, 2, 0, 2, 3 }, m.Indices);
        Assert.All(m.Normals, n => Assert.Equal(Vector3.UnitZ, n));
        Assert.Equal(4, m.Normals.Length);
    }

    [Fact]
    public void Read_SharesACornerOnlyWithTheSameNormal()
    {
        var m = ObjMesh.Read(
            "v 0 0 0\nv 1 0 0\nv 0 1 0\nv 1 1 0\nvn 0 0 1\nvn 0 1 0\n"
                + "f 1/9/1 2/9/1 3/9/1\nf 2//1 4//2 3/8/1\n"
        );
        Assert.Equal(new[] { 0, 1, 2, 1, 3, 2 }, m.Indices);
        Assert.Equal(Vector3.UnitY, m.Normals[3]);

        m = ObjMesh.Read(
            "v 0 0 0\nv 1 0 0\nv 0 1 0\nvn 0 0 1\nvn 0 1 0\nf 1//1 2//1 3//1\nf 1//2 2//2 3//2"
        );
        Assert.Equal(6, m.Positions.Length);
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData(" \t\n\n")]
    public void Read_AnyLineEnd(string end)
    {
        var m = ObjMesh.Read(Quad.ReplaceLineEndings("\n").Replace("\n", end));
        Assert.Equal(4, m.Positions.Length);
        Assert.Equal(6, m.Indices.Length);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pl-PL")]
    public void Read_NumbersAreInvariantAndMayHaveExponents(string culture)
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            var m = ObjMesh.Read(
                "v 1.5e-2 -0.25 +2E1\nv\t1  0\t0\nv 0 1 0 0.5 0.5 0.5\nvn 0 0 1\nf 1//1 2//1 3//1"
            );
            Assert.Equal(new Vector3(0.015f, -0.25f, 20f), m.Positions[0]);
            Assert.Equal(new Vector3(0f, 1f, 0f), m.Positions[2]);
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }

    [Theory]
    [InlineData("v 0 zero 0", 5)]
    [InlineData("v 0 0", 5)]
    [InlineData("v 0 0,5 0", 5)]
    [InlineData("v NaN 0 0", 5)]
    [InlineData("vn 0 0 1e99", 5)]
    [InlineData("f 1//1 2//1 4//1", 5)]
    [InlineData("f 1//1 2//1 3//2", 5)]
    [InlineData("f 0//1 2//1 3//1", 5)]
    [InlineData("f -1//1 2//1 3//1", 5)]
    [InlineData("f 1//1 2//1 x//1", 5)]
    [InlineData("f 1 2 3", 5)]
    [InlineData("f 1/1 2/1 3/1", 5)]
    [InlineData("f 1//1 2//1", 5)]
    [InlineData("f 1//1/1 2//1 3//1", 5)]
    public void Read_NamesTheBadLine(string bad, int line)
    {
        const string Good = "v 0 0 0\r\nv 1 0 0\r\nv 0 1 0\r\nvn 0 0 1\r\n";
        var e = Assert.Throws<FormatException>(() =>
            ObjMesh.Read(Good + bad + "\r\nf 1//1 2//1 3//1")
        );
        Assert.StartsWith("OBJ: ", e.Message, StringComparison.Ordinal);
        Assert.EndsWith("line " + line, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("v 0 0 0\nvn 0 0 1")]
    public void Read_NoFacesThrows(string text) =>
        Assert.Throws<FormatException>(() => ObjMesh.Read(text));
}
