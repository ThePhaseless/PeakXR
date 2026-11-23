namespace PeakXR.Core.Tests;

public class OutlineHullTests
{
    [Fact]
    public void AVertexMovesTheDistanceAlongItsNormal()
    {
        var into = new Vector3[1];
        OutlineHull.Inflate([new Vector3(1f, 2f, 3f)], [Vector3.UnitZ], 0.5f, into);
        Assert.Equal(new Vector3(1f, 2f, 3.5f), into[0]);
    }

    [Fact]
    public void VerticesSplitAtAHardEdgeStayTogether()
    {
        // One corner stored twice with a normal per face: pushed apart, the hull would crack open there.
        var corner = new Vector3(1f, 1f, 0f);
        var into = new Vector3[3];
        OutlineHull.Inflate(
            [corner, new Vector3(5f, 0f, 0f), corner],
            [Vector3.UnitX, Vector3.UnitY, Vector3.UnitY],
            1f,
            into
        );
        Assert.Equal(into[0], into[2]);
        Assert.Equal(1f, Vector3.Distance(corner, into[0]), 4);
        Assert.Equal(into[0].X, into[0].Y, 4);
        Assert.Equal(new Vector3(5f, 1f, 0f), into[1]);
    }

    [Fact]
    public void OpposedNormalsAtOnePointLeaveItInPlace()
    {
        var into = new Vector3[2];
        OutlineHull.Inflate([Vector3.One, Vector3.One], [Vector3.UnitX, -Vector3.UnitX], 1f, into);
        Assert.Equal(Vector3.One, into[0]);
        Assert.Equal(Vector3.One, into[1]);
    }

    [Fact]
    public void TheRemainderGoesToTheRestBone()
    {
        var s = default(Skin4);
        s.Add(7, 0.6f);
        Assert.Equal(0.6f, s.Total, 4);
        s.Close(rest: 2);
        Assert.Equal((7, 2), (s.Bone0, s.Bone1));
        Assert.Equal(0.6f, s.Weight0, 4);
        Assert.Equal(0.4f, s.Weight1, 4);
        Assert.Equal(0f, s.Weight2 + s.Weight3);
    }

    [Fact]
    public void KeepsTheFourLargestInDescendingOrderSummingToOne()
    {
        var s = default(Skin4);
        s.Add(1, 0.1f);
        s.Add(2, 0.3f);
        s.Add(3, 0.05f);
        s.Add(4, 0.2f);
        s.Add(5, 0.25f);
        // 0.1 left over: it beats bone 3's 0.05 and ties bone 1's, which stays.
        s.Close(rest: 9);
        Assert.Equal((2, 5, 4), (s.Bone0, s.Bone1, s.Bone2));
        Assert.Contains(s.Bone3, new[] { 1, 9 });
        Assert.True(s.Weight0 >= s.Weight1 && s.Weight1 >= s.Weight2 && s.Weight2 >= s.Weight3);
        Assert.Equal(1f, s.Weight0 + s.Weight1 + s.Weight2 + s.Weight3, 4);
        Assert.Equal(0.3f / 0.85f, s.Weight0, 4);
    }

    [Fact]
    public void AFullyWeightedVertexGetsNoRestBone()
    {
        var s = default(Skin4);
        s.Add(3, 0.5f);
        s.Add(4, 0.5f);
        s.Close(rest: 0);
        Assert.Equal((3, 4), (s.Bone0, s.Bone1));
        Assert.Equal(0f, s.Weight2);
    }
}
