using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class GripMoveTests
{
    static readonly Vector3 Z = Vector3.UnitZ;
    static readonly Vector3 Y = Vector3.UnitY;

    static Vector3 R(Quaternion q, Vector3 v) => UnityQuat.Rotate(q, v);

    static Vector3 MirrorX(Vector3 v) => new(-v.X, v.Y, v.Z);

    [Theory]
    [InlineData("Antidote", 0f, 0.37f, 0.24f)]
    [InlineData("Cure-All(Clone)", 0f, 0.19f, 0.18f)]
    [InlineData("Balloon", 0f, -0.40f, 0f)]
    [InlineData("BalloonBunch (Clone)", 0f, -0.30f, 0.04f)]
    [InlineData("Lantern_Faerie", 0f, 0.50f, 0f)]
    [InlineData("C_Pawn B", 0f, -0.155f, 0.015f)]
    [InlineData("C_Pawn W(Clone)", 0f, -0.155f, 0.015f)]
    [InlineData("C_Pawn_m Variant", 0f, -0.155f, 0.015f)]
    public void TryGet_FindsTheFistTarget_ByPrefabOrCloneName(
        string name,
        float x,
        float y,
        float z
    )
    {
        Assert.True(GripMove.TryGetEntry(name, out var move));
        Assert.True(move.Moves);
        TestUtil.Near(new Vector3(x, y, z), move.Fist, 1e-6f);
    }

    [Theory]
    [InlineData("Antidote", SecondGripKind.Game)]
    [InlineData("Lantern_Faerie", SecondGripKind.MirroredHandR)]
    [InlineData("RopeSpool", SecondGripKind.OppositeRim)]
    [InlineData("Anti-Rope Spool(Clone)", SecondGripKind.OppositeRim)]
    public void TryGet_CarriesTheSecondGripKind(string name, SecondGripKind kind)
    {
        Assert.True(GripMove.TryGetEntry(name, out var move));
        Assert.Equal(kind, move.Second);
    }

    [Theory]
    [InlineData("RopeSpool")]
    [InlineData("Anti-Rope Spool")]
    public void Spools_KeepTheirMainGrip(string name)
    {
        Assert.True(GripMove.TryGet(name, out var move));
        Assert.False(move.Moves);
    }

    [Theory]
    [InlineData("C_Knight")]
    [InlineData("Lantern")]
    [InlineData("Cursed Skull")]
    [InlineData("SomeFutureItem")]
    [InlineData("")]
    [InlineData(null)]
    public void TryGet_LeavesOtherItemsAlone(string name) =>
        Assert.False(GripMove.TryGet(name, out _));

    [Fact]
    public void Table_HasTheTenItems() => Assert.Equal(10, GripMove.Items.Count);

    [Fact]
    public void EveryMove_IsTheSameInBothHands()
    {
        // The left hold mirrors across x = 0: a target on that plane, and an axis the mirror maps onto itself (or onto
        // its negative where either sign is taken), are the same grip in either hand.
        foreach (var name in GripMove.Items)
        {
            Assert.True(GripMove.TryGetEntry(name, out var m));
            Assert.Equal(0f, m.Fist.X);
            Assert.Equal(0f, m.Forearm.X);
            var mirrored = new Vector3(-m.Tube.X, m.Tube.Y, m.Tube.Z);
            if (m.EitherSign)
                Assert.True(mirrored == m.Tube || mirrored == -m.Tube, name);
            else
                Assert.Equal(m.Tube, mirrored);
        }
    }

    // The move wins over close-in on the main fist; the pawns keep close-in for the second grip and for a dropped move.
    [Fact]
    public void OnlyThePawns_AreBothMovedAndCloseIn()
    {
        var both = new List<string>();
        foreach (var name in GripMove.Items)
            if (GripFit.CloseIn(name))
                both.Add(name);
        both.Sort(StringComparer.Ordinal);
        Assert.Equal(new[] { "C_Pawn B", "C_Pawn W", "C_Pawn_m Variant" }, both);
    }

    [Fact]
    public void Orient_TurnsTheTubeOntoTheAxis_ByTheSmallestTurn()
    {
        var game = UnityQuat.Euler(20f, -35f, 50f);
        var tube = Vector3.Normalize(new Vector3(0f, 1f, 0.2f));
        var q = GripMove.Orient(game, tube, Vector3.Zero);
        TestUtil.Near(tube, R(q, GripFrame.ThumbSide));
        TestUtil.Near(1f, q.Length());
        // The smallest turn is the angle between the two tubes, no more.
        var need = MathF.Acos(Vector3.Dot(R(game, Z), tube)) * UnityQuat.Rad2Deg;
        TestUtil.Near(need, TestUtil.AngleDeg(game, q), 0.05f);
    }

    [Fact]
    public void Orient_AnAlignedGrip_IsUnchanged()
    {
        var game = UnityQuat.Euler(-90f, 15f, 0f);
        TestUtil.SameRotation(game, GripMove.Orient(game, R(game, Z), Vector3.Zero));
    }

    [Theory]
    [InlineData(0f, 90f, 0f)]
    [InlineData(10f, -80f, 170f)]
    [InlineData(45f, 30f, -60f)]
    public void Orient_WithAForearmHint_TwistsTheForearmToward(float ex, float ey, float ez)
    {
        var q = GripMove.Orient(UnityQuat.Euler(ex, ey, ez), Vector3.UnitX, Y);
        TestUtil.Near(Vector3.UnitX, R(q, Z));
        TestUtil.Near(Y, R(q, GripFrame.Forearm));
    }

    [Theory]
    [InlineData(0f, 80f, 0f)]
    [InlineData(0f, -130f, 0f)]
    [InlineData(30f, 10f, -40f)]
    public void LanternFaerie_HangsBelowTheFist_LikeTheLantern(float ex, float ey, float ez)
    {
        Assert.True(GripMove.TryGet("Lantern_Faerie", out var m));
        Assert.False(m.EitherSign);
        // The bail above the thumb and the body on the little-finger side: down in a level, thumb-up hold.
        var q = m.Rotation(UnityQuat.Euler(ex, ey, ez));
        TestUtil.Near(Y, R(q, GripFrame.ThumbSide));
    }

    /// <summary>The forearm's depth into balls (centre, radius) around the fist, as HoldGuard samples the arm.</summary>
    static float BallDepth(Quaternion grip, params (Vector3 At, float R)[] balls)
    {
        var arm = new Vector3[HoldGuard.ForearmSamples];
        HoldGuard.ForearmPoints(Vector3.Zero, R(grip, GripFrame.Forearm), arm);
        float least = float.PositiveInfinity;
        foreach (var p in arm)
        {
            foreach (var (at, r) in balls)
                least = MathF.Min(least, Vector3.Distance(p, at) - r);
        }
        return HoldGuard.ForearmRadius - least;
    }

    /// <summary>The guard's limit over a game hold that stays clear of the item.</summary>
    static readonly float Limit = HoldGuard.Limit(0f);

    static readonly Quaternion TubeUp = GripMove.Orient(Quaternion.Identity, Y, Vector3.Zero);

    static Quaternion ClearMove(
        Quaternion grip,
        (Vector3, float)[] balls,
        out float deg,
        out bool met
    ) =>
        GripMove.ClearForearm(
            grip,
            g => BallDepth(g, balls),
            Limit,
            GripFrame.ThumbSide,
            GripMove.MoveKeepDegrees,
            out deg,
            out met
        );

    static float KeyAngle(Quaternion a, Quaternion b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(R(a, Z), R(b, Z)), -1f, 1f)) * UnityQuat.Rad2Deg;

    [Fact]
    public void ClearForearm_Bottle_TiltsTheLevelForearmOffTheBodyUnderTheNeck_BySmallestStep()
    {
        // The body under the neck grip: the level forearm of a tube-up fist grazes its shoulder.
        (Vector3, float)[] body = { (new Vector3(0f, -0.17f, 0f), 0.1f) };
        Assert.True(BallDepth(TubeUp, body) > Limit);

        var q = ClearMove(TubeUp, body, out float degrees, out bool met);

        Assert.True(met);
        Assert.True(BallDepth(q, body) <= Limit);
        Assert.Equal(30f, degrees, 0.01f);
        TestUtil.Near(degrees, TestUtil.AngleDeg(TubeUp, q), 0.05f);
        // The opening stays toward the thumb within the keep, and the forearm rises off the body.
        Assert.True(KeyAngle(TubeUp, q) <= GripMove.MoveKeepDegrees + 0.01f);
        Assert.True(R(q, GripFrame.Forearm).Y > 0f);
        // One step less clears nothing: the tilt is the smallest that works.
        float less = (degrees - GripMove.TiltStepDegrees) * UnityQuat.Deg2Rad;
        foreach (var axis in new[] { Vector3.UnitX, -Vector3.UnitX, Z, -Z })
        {
            var fewer = UnityQuat.Mul(TubeUp, Quaternion.CreateFromAxisAngle(axis, less));
            Assert.True(BallDepth(fewer, body) > Limit);
        }
    }

    [Fact]
    public void ClearForearm_Balloon_TiltsTheForearmDownOffTheBalloonAboveTheKnot()
    {
        // The balloon floats above the knot on the thumb side.
        (Vector3, float)[] balloon = { (new Vector3(0f, 0.17f, 0f), 0.1f) };
        Assert.True(BallDepth(TubeUp, balloon) > Limit);

        var q = ClearMove(TubeUp, balloon, out float degrees, out bool met);

        Assert.True(met);
        Assert.True(BallDepth(q, balloon) <= Limit);
        Assert.InRange(degrees, GripMove.TiltStepDegrees, GripMove.MoveKeepDegrees);
        Assert.True(KeyAngle(TubeUp, q) <= GripMove.MoveKeepDegrees + 0.01f);
        Assert.True(R(q, GripFrame.Forearm).Y < 0f);
    }

    [Fact]
    public void ClearForearm_Pawn_WhoseBodyOnlyAFlatForearmWouldMiss_DropsInsteadOfLyingDown()
    {
        // A wide base just under the neck and a head just over it: only a tilt that lays the pawn along the forearm
        // would clear, which the key axis refuses, so the move drops (vr.504 fails) instead of showing it.
        (Vector3, float)[] pawn =
        {
            (new Vector3(0f, -0.16f, 0f), 0.1f),
            (new Vector3(0f, 0.12f, 0f), 0.06f),
        };
        Assert.True(BallDepth(TubeUp, pawn) > Limit);

        var q = ClearMove(TubeUp, pawn, out float degrees, out bool met);

        Assert.False(met);
        Assert.Equal(0f, degrees);
        TestUtil.SameRotation(TubeUp, q);
    }

    [Fact]
    public void ClearForearm_TheKeepAxisRefusesATiltTheDepthAlone_WouldTake()
    {
        // This body needs a 50-degree tilt of the tube; within a 30-degree keep nothing clears.
        (Vector3, float)[] body = { (new Vector3(0f, -0.16f, 0f), 0.1f) };
        var q = ClearMove(TubeUp, body, out float degrees, out bool met);
        Assert.False(met);
        Assert.Equal(0f, degrees);
        TestUtil.SameRotation(TubeUp, q);
    }

    [Fact]
    public void ClearForearm_AClearGrip_IsUnchanged()
    {
        var q = GripMove.ClearForearm(
            TubeUp,
            _ => 0f,
            Limit,
            Z,
            30f,
            out float degrees,
            out bool met
        );
        Assert.True(met);
        Assert.Equal(0f, degrees);
        TestUtil.SameRotation(TubeUp, q);
    }

    [Fact]
    public void ClearForearm_ANaNDepth_RefusesNothing()
    {
        var q = GripMove.ClearForearm(
            TubeUp,
            _ => float.NaN,
            Limit,
            Z,
            30f,
            out float degrees,
            out bool met
        );
        Assert.True(met);
        Assert.Equal(0f, degrees);
        TestUtil.SameRotation(TubeUp, q);
    }

    [Fact]
    public void ClearForearm_NoTiltClears_KeepsTheGripAndSaysSo()
    {
        var q = GripMove.ClearForearm(
            TubeUp,
            _ => 1f,
            Limit,
            Z,
            180f,
            out float degrees,
            out bool met
        );
        Assert.False(met);
        Assert.Equal(0f, degrees);
        TestUtil.SameRotation(TubeUp, q);
    }

    [Fact]
    public void Bottle_TubeIsUp_WhicheverWayTheGameHeldIt()
    {
        Assert.True(GripMove.TryGetEntry("Antidote", out var m));
        Assert.False(m.EitherSign);
        var q = m.Rotation(UnityQuat.Euler(0f, 180f, 0f)); // the game's tube points down -z
        TestUtil.Near(Y, R(q, GripFrame.ThumbSide));
    }

    [Theory]
    [InlineData(0f, -0.196f, -0.981f)] // the Cursed Skull's front
    [InlineData(0f, 0f, -1f)]
    [InlineData(0.6f, 0.3f, 0.7f)]
    public void PalmUp_PutsThePalmOnPlusY_AndTheFingersAlongTheFront(float x, float y, float z)
    {
        var front = new Vector3(x, y, z);
        var flat = Vector3.Normalize(new Vector3(front.X, 0f, front.Z));
        var q = GripMove.PalmUp(front);
        TestUtil.Near(1f, q.Length());
        TestUtil.Near(Y, R(q, GripFrame.Palm(left: false)));
        TestUtil.Near(flat, R(q, GripFrame.Fingers));
        TestUtil.Near(Vector3.Cross(Y, flat), R(q, GripFrame.ThumbSide));
    }

    [Theory]
    [InlineData(0f, 1f, 0f)]
    [InlineData(0f, 0f, 0f)]
    public void PalmUp_AFrontWithNoLevelPart_FacesTheFingersDownMinusZ(float x, float y, float z)
    {
        var q = GripMove.PalmUp(new Vector3(x, y, z));
        TestUtil.Near(Y, R(q, GripFrame.Palm(left: false)));
        TestUtil.Near(-Z, R(q, GripFrame.Fingers));
    }

    [Fact]
    public void SkullJaw_SitsAboveTheBottom_AQuarterDepthTowardTheFront_OnTheMirrorPlane()
    {
        Assert.True(GripMove.TryGetJaw("Cursed Skull(Clone)", out var jaw));
        var min = new Vector3(-0.30f, -0.20f, -0.40f);
        var max = new Vector3(0.32f, 0.36f, 0.20f);
        // The skull's front is -z, so the jaw is a quarter of the 0.60 depth ahead of the centre z -0.10.
        TestUtil.Near(new Vector3(0f, -0.15f, -0.25f), jaw.Point(min, max), 1e-5f);
        TestUtil.SameRotation(GripMove.PalmUp(jaw.Front), jaw.Rotation);
    }

    [Fact]
    public void SkullJaw_FollowsTheFrontsSign()
    {
        var jaw = new JawGrip(Vector3.UnitZ);
        TestUtil.Near(
            new Vector3(0f, 0.05f, 0.5f), // a quarter of the depth 2
            jaw.Point(new Vector3(-1f, 0f, -1f), new Vector3(1f, 1f, 1f)),
            1e-5f
        );
    }

    [Theory]
    [InlineData("Skull")]
    [InlineData("Antidote")]
    [InlineData(null)]
    public void TryGetAlt_OnlyTheCursedSkull(string name) =>
        Assert.False(GripMove.TryGetJaw(name, out _));

    [Theory]
    [InlineData("Antidote")]
    [InlineData("Cure-All(Clone)")]
    [InlineData("Balloon")]
    [InlineData("BalloonBunch")]
    [InlineData("C_Pawn B")]
    [InlineData("C_Pawn W")]
    [InlineData("C_Pawn_m Variant(Clone)")]
    public void ParkedMoves_KeepTheGameGrips_TheirEntryKept(string name)
    {
        Assert.False(GripMove.TryGet(name, out _));
        Assert.True(GripMove.TryGetEntry(name, out var entry));
        Assert.True(entry.Moves);
    }

    [Theory]
    [InlineData("Lantern_Faerie")]
    [InlineData("RopeSpool")]
    [InlineData("Anti-Rope Spool")]
    public void UnparkedEntries_StayInUse(string name) => Assert.True(GripMove.TryGet(name, out _));

    [Fact]
    public void TheJaw_IsParked() => Assert.False(GripMove.TryGetAlt("Cursed Skull", out _));

    [Fact]
    public void MirrorAcross_PlusX_ThroughTheOrigin_EqualsMirrorX()
    {
        var pos = new Vector3(0.2f, -0.1f, 0.3f);
        var rot = UnityQuat.Euler(25f, 70f, -15f);
        Vector3 p1 = pos,
            p2 = pos;
        Quaternion r1 = rot,
            r2 = rot;
        GripMath.MirrorX(ref p1, ref r1);
        GripMove.MirrorAcross(ref p2, ref r2, Vector3.Zero, new Vector3(3f, 0f, 0f));
        TestUtil.Near(p1, p2, 1e-6f);
        TestUtil.SameRotation(r1, r2);
    }

    [Fact]
    public void MirroredHandR_EqualsMirrorX()
    {
        var pos = new Vector3(0.200f, 0f, -0.170f); // Lantern_Faerie's Hand_R
        var rot = UnityQuat.Euler(-10f, 95f, 5f);
        Vector3 p1 = pos,
            p2 = pos;
        Quaternion r1 = rot,
            r2 = rot;
        GripMath.MirrorX(ref p1, ref r1);
        GripMove.MirroredHandR(ref p2, ref r2);
        TestUtil.Near(p1, p2, 1e-6f);
        TestUtil.SameRotation(r1, r2);
    }

    [Fact]
    public void MirrorAcross_AnObliquePlane_ReflectsInTheItemFrameAndMirrorsTheBoneX()
    {
        var centre = new Vector3(0.1f, 0.2f, -0.3f);
        var n = Vector3.Normalize(new Vector3(1f, 2f, -0.5f));
        var pos = new Vector3(0.4f, -0.2f, 0.1f);
        var rot = UnityQuat.Euler(33f, -12f, 71f);
        Vector3 p = pos;
        Quaternion r = rot;
        GripMove.MirrorAcross(ref p, ref r, centre, n * 2f);

        Vector3 M(Vector3 v) => v - 2f * Vector3.Dot(v, n) * n;
        TestUtil.Near(centre + M(pos - centre), p, 1e-6f);
        TestUtil.Near(1f, r.Length(), 1e-5f);
        foreach (
            var u in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(1f, -2f, 3f) }
        )
            TestUtil.Near(M(R(rot, u)), R(r, MirrorX(u)), 1e-5f);
    }

    [Fact]
    public void MirrorAcross_Twice_IsTheIdentity()
    {
        var centre = new Vector3(0f, 0.3f, 0.1f);
        var n = new Vector3(0.3f, -1f, 0.4f);
        var pos = new Vector3(-0.2f, 0.5f, 0.7f);
        var rot = UnityQuat.Euler(-40f, 160f, 20f);
        Vector3 p = pos;
        Quaternion r = rot;
        GripMove.MirrorAcross(ref p, ref r, centre, n);
        GripMove.MirrorAcross(ref p, ref r, centre, n);
        TestUtil.Near(pos, p, 1e-5f);
        TestUtil.SameRotation(rot, r, 0.02f);
    }

    [Fact]
    public void OppositeRim_PutsTheFistAcrossTheCentre_KeepingItsThinAxisPart()
    {
        var centre = new Vector3(0f, 0.1f, 0f);
        var thin = new Vector3(2f, 0f, 0f); // the spool's thin axis, not unit on purpose
        var fist = new Vector3(0.017f, 0.4f, -0.2f);
        var rot = UnityQuat.Euler(10f, 80f, -30f);
        Assert.True(GripMove.OppositeRim(fist, rot, centre, thin, out var pos, out var r));
        TestUtil.Near(new Vector3(0.017f, -0.2f, 0.2f), pos, 1e-5f);
        TestUtil.Near(1f, r.Length(), 1e-5f);
        // The mirror plane holds the thin axis and has the fist's in-plane offset as its normal; the bone keeps the
        // skeleton's x mirror.
        var n = Vector3.Normalize(new Vector3(0f, 0.3f, -0.2f));
        Vector3 M(Vector3 v) => v - 2f * Vector3.Dot(v, n) * n;
        foreach (var u in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
            TestUtil.Near(M(R(rot, u)), R(r, MirrorX(u)), 1e-5f);
    }

    [Fact]
    public void OppositeRim_AFistOnTheAxis_HasNoOppositeRim()
    {
        var fist = new Vector3(0.3f, 0f, 0f);
        var rot = UnityQuat.Euler(0f, 30f, 0f);
        Assert.False(
            GripMove.OppositeRim(fist, rot, Vector3.Zero, Vector3.UnitX, out var pos, out var r)
        );
        Assert.Equal(fist, pos);
        Assert.Equal(rot, r);
    }
}
