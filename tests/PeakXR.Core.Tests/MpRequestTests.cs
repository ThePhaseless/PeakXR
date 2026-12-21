namespace PeakXR.Core.Tests;

public class MpRequestTests
{
    [Fact]
    public void RequestLine_RoundTrips()
    {
        var line = MpRequest.Line(3, MpRequest.PassOut, 100.5);
        Assert.True(MpRequest.TryRead(line, out int id, out string what, out double t));
        Assert.Equal(3, id);
        Assert.Equal(MpRequest.PassOut, what);
        Assert.Equal(100.5, t);
    }

    [Fact]
    public void RequestLine_CarriesALevelDirection()
    {
        var line = MpRequest.Line(5, MpRequest.StandAt, 9.0, 0.6, -0.8);
        Assert.True(MpRequest.TryRead(line, out _, out string what, out _));
        Assert.Equal(MpRequest.StandAt, what);
        Assert.True(MpRequest.TryReadDirection(line, out double x, out double z));
        Assert.Equal(0.6, x, 6);
        Assert.Equal(-0.8, z, 6);
        Assert.False(
            MpRequest.TryReadDirection(MpRequest.Line(6, MpRequest.StandAt, 9.0), out _, out _)
        );
    }

    [Fact]
    public void WarpRemote_IsKnownAndCarriesItsPoint()
    {
        // #95: B, the master, warps A's character to the spot behind the lip, where A cannot walk.
        var line = MpRequest.Line(7, MpRequest.WarpRemote, 9.0, 0.0, 1.0, 12.5, 4.6, -380.25);
        Assert.True(MpRequest.TryRead(line, out _, out var what, out _));
        Assert.True(MpRequest.Known(what));
        Assert.True(MpRequest.TryReadPoint(line, out double px, out double py, out double pz));
        Assert.Equal(12.5, px, 6);
        Assert.Equal(4.6, py, 6);
        Assert.Equal(-380.25, pz, 6);
    }

    [Fact]
    public void StandAt_IsKnownAndCarriesItsPoint()
    {
        // #119: B, the master, moves its own character onto open ground.
        var line = MpRequest.Line(8, MpRequest.StandAt, 9.0, 0.0, 0.0, 17.5, 2.6, -377.25);
        Assert.True(MpRequest.TryRead(line, out _, out var what, out _));
        Assert.True(MpRequest.Known(what));
        Assert.True(MpRequest.TryReadPoint(line, out double px, out double py, out double pz));
        Assert.Equal(17.5, px, 6);
        Assert.Equal(2.6, py, 6);
        Assert.Equal(-377.25, pz, 6);
    }

    [Fact]
    public void ArmEdge_IsKnown() => Assert.True(MpRequest.Known(MpRequest.ArmEdge));

    [Fact]
    public void HangRope_IsKnown() =>
        Assert.True(MpRequest.Known(MpRequest.HangRope) && MpRequest.Known(MpRequest.HangRopeOff));

    [Fact]
    public void RequestLine_CarriesALipPoint()
    {
        var line = MpRequest.Line(5, MpRequest.StandAt, 9.0, 0.0, -1.0, 12.5, 3.25, -370.75);
        Assert.True(MpRequest.TryReadDirection(line, out double x, out double z));
        Assert.Equal(0.0, x, 6);
        Assert.Equal(-1.0, z, 6);
        Assert.True(MpRequest.TryReadPoint(line, out double px, out double py, out double pz));
        Assert.Equal(12.5, px, 6);
        Assert.Equal(3.25, py, 6);
        Assert.Equal(-370.75, pz, 6);
        Assert.False(
            MpRequest.TryReadPoint(
                MpRequest.Line(6, MpRequest.StandAt, 9.0, 0.6, -0.8),
                out _,
                out _,
                out _
            )
        );
    }

    [Fact]
    public void AckLine_CarriesTheResult()
    {
        var line = MpRequest.Ack(4, MpRequest.Web, false, "airport", 7.0);
        Assert.True(MpRequest.TryReadAck(line, out int id, out bool ok));
        Assert.Equal(4, id);
        Assert.False(ok);
        Assert.Equal("airport", JsonLine.ReadString(line, "note"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"id\":1}")]
    [InlineData("{\"do\":\"passout\"}")]
    public void Incomplete_IsNotARequest(string line) =>
        Assert.False(MpRequest.TryRead(line, out _, out _, out _));

    [Fact]
    public void UnknownKind_IsReadButNotKnown()
    {
        Assert.True(MpRequest.TryRead(MpRequest.Line(1, "dance", 1), out _, out var what, out _));
        Assert.False(MpRequest.Known(what));
        Assert.True(MpRequest.Known(MpRequest.Wake));
        Assert.True(MpRequest.Known(MpRequest.StandAt));
        Assert.True(MpRequest.Known(MpRequest.StartClimb));
        Assert.True(MpRequest.Known(MpRequest.WearPack));
        Assert.True(MpRequest.Known(MpRequest.SpawnItem));
        Assert.True(MpRequest.Known(MpRequest.Ping));
        Assert.True(MpRequest.Known(MpRequest.WalkInto));
        Assert.True(MpRequest.Known(MpRequest.CopyWindow));
        Assert.True(MpRequest.Known(MpRequest.TestProp));
        Assert.True(MpRequest.Known(MpRequest.TestPropOff));
    }

    [Fact]
    public void TestPropLine_CarriesTheBoxCentreAndFacing()
    {
        var line = MpRequest.Line(14, MpRequest.TestProp, 60.5, 0.6, -0.8, 12.25, 3.5, -370.125);
        Assert.True(MpRequest.TryRead(line, out int id, out string what, out double t));
        Assert.Equal(14, id);
        Assert.Equal(MpRequest.TestProp, what);
        Assert.Equal(60.5, t);
        Assert.True(MpRequest.TryReadDirection(line, out double x, out double z));
        Assert.Equal(0.6, x, 6);
        Assert.Equal(-0.8, z, 6);
        Assert.True(MpRequest.TryReadPoint(line, out double px, out double py, out double pz));
        Assert.Equal(12.25, px, 6);
        Assert.Equal(3.5, py, 6);
        Assert.Equal(-370.125, pz, 6);
        Assert.True(
            MpRequest.TryRead(
                MpRequest.Line(15, MpRequest.TestPropOff, 61),
                out _,
                out string off,
                out _
            )
        );
        Assert.Equal(MpRequest.TestPropOff, off);
    }

    [Fact]
    public void WalkInto_IsAPlainRequest()
    {
        var line = MpRequest.Line(11, MpRequest.WalkInto, 42.25);
        Assert.True(MpRequest.TryRead(line, out int id, out string what, out double t));
        Assert.Equal(11, id);
        Assert.Equal(MpRequest.WalkInto, what);
        Assert.Equal(42.25, t);
        Assert.False(MpRequest.TryReadDirection(line, out _, out _));
    }

    [Fact]
    public void WindowLine_NamesTheStepAndWindow_AndAnEmptyWindowCloses()
    {
        var open = MpRequest.WindowLine(12, 50.5, "vr.316-peer-stance", "held-turn");
        Assert.True(MpRequest.TryRead(open, out int id, out string what, out double t));
        Assert.Equal(12, id);
        Assert.Equal(MpRequest.CopyWindow, what);
        Assert.Equal(50.5, t);
        Assert.Equal("vr.316-peer-stance", MpRequest.ReadStep(open));
        Assert.Equal("held-turn", MpRequest.ReadTag(open));
        Assert.Null(MpRequest.ReadTag(MpRequest.WindowLine(13, 51, "vr.316-peer-stance", null)));
    }

    [Fact]
    public void SpawnLine_CarriesTheItemAndDirection()
    {
        var line = MpRequest.Line(7, MpRequest.SpawnItem, 9.0, 0.6, -0.8, "TrailMix");
        Assert.True(MpRequest.TryRead(line, out _, out string what, out _));
        Assert.Equal(MpRequest.SpawnItem, what);
        Assert.Equal("TrailMix", MpRequest.ReadItem(line));
        Assert.True(MpRequest.TryReadDirection(line, out double x, out _));
        Assert.Equal(0.6, x, 6);
        Assert.Null(MpRequest.ReadItem(MpRequest.Line(8, MpRequest.Wake, 9.0)));
    }

    [Fact]
    public void ObserverWaits_WhileCheckpointsKeepComing()
    {
        // Joined at 100 s: the base limit, unless a checkpoint came late enough to push it out.
        Assert.Equal(100 + MpRunLimit.RunMinutes * 60, MpRunLimit.End(100, -1));
        Assert.Equal(100 + MpRunLimit.RunMinutes * 60, MpRunLimit.End(100, 200));
        float late = 100 + MpRunLimit.RunMinutes * 60 - 10;
        Assert.Equal(late + MpRunLimit.IdleMinutes * 60, MpRunLimit.End(100, late));
    }

    [Fact]
    public void ShotLine_RoundTrips()
    {
        var line = MpRequest.ShotLine(9, 12.5, "feed", "food \"at\" mouth", 41);
        Assert.True(MpRequest.TryRead(line, out int id, out string what, out double t));
        Assert.Equal(9, id);
        Assert.Equal(MpRequest.Shot, what);
        Assert.Equal(12.5, t);
        Assert.Equal("feed", MpRequest.ReadStep(line));
        Assert.Equal("food \"at\" mouth", MpRequest.ReadTag(line));
        Assert.True(MpRequest.TryReadIndex(line, out int index));
        Assert.Equal(41, index);
        Assert.False(MpRequest.TryReadIndex(MpRequest.Line(1, MpRequest.Wake, 1), out _));
        Assert.True(MpRequest.Known(MpRequest.Shot));
    }
}
