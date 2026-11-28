namespace PeakXR.Core.Tests;

public class MirrorPlaneTests
{
    static readonly Vector3 GripPos = new(0.15f, 0.227f, -0.037f); // the ritual dagger's animated Hand_R
    static readonly Quaternion GripRot = UnityQuat.Euler(-20f, 75f, 40f);
    static readonly Vector3 BonePos = new(0.01f, 0.07f, 0.02f);
    static readonly Quaternion BoneRot = UnityQuat.Euler(90f, 0f, 10f);
    static readonly Vector3 Centre = new(-0.03f, 0.37f, -0.09f);

    /// <summary>The dagger's best plane from the run-3 scan: the x axis turned 30 degrees about y.</summary>
    static MirrorPlane Tilted() =>
        MirrorPlane.Through(UnityQuat.Rotate(UnityQuat.Euler(0f, 30f, 0f), Vector3.UnitX), Centre);

    static Vector3 Apply(Vector3 p, Quaternion r, Vector3 q) => p + UnityQuat.Rotate(r, q);

    static void LeftPose(MirrorPlane plane, Vector3 shift, out Vector3 pos, out Quaternion rot)
    {
        GripMath.ItemInHand(GripPos, GripRot, BonePos, BoneRot, out pos, out rot);
        GripMath.MirrorX(ref pos, ref rot);
        LeftHold.Correction(plane, shift, out var cp, out var cr);
        pos = Apply(pos, rot, cp);
        rot = UnityQuat.Mul(rot, cr);
    }

    public static TheoryData<int> Planes => new() { 0, 1, 2, 3 };

    static MirrorPlane Plane(int i) =>
        i switch
        {
            0 => MirrorPlane.Of(LeftPlane.Origin, Centre),
            1 => MirrorPlane.Of(LeftPlane.CentreX, Centre),
            2 => MirrorPlane.Of(LeftPlane.CentreZ, Centre),
            _ => Tilted(),
        };

    [Theory]
    [MemberData(nameof(Planes))]
    public void EveryPoint_IsTheMirrorImage_OfItsReflectionInTheRightHold(int i)
    {
        var plane = Plane(i);
        GripMath.ItemInHand(GripPos, GripRot, BonePos, BoneRot, out var rp, out var rr);
        LeftPose(plane, Vector3.Zero, out var lp, out var lr);
        foreach (
            var q in new[]
            {
                Vector3.Zero,
                new Vector3(0.3f, -0.1f, 0.5f),
                new Vector3(-0.4f, 0.6f, 0.1f),
            }
        )
        {
            var right = Apply(rp, rr, LeftHold.Reflect(q, plane));
            var left = Apply(lp, lr, q);
            TestUtil.Near(new Vector3(-right.X, right.Y, right.Z), left, 1e-4f);
        }
    }

    [Theory]
    [MemberData(nameof(Planes))]
    public void TheLeftHand_HoldsTheReflectedGrip_PlusTheShift(int i)
    {
        var plane = Plane(i);
        var shift = new Vector3(0.03f, -0.05f, 0.02f);
        LeftPose(plane, shift, out var lp, out var lr);
        var bone = new Vector3(-BonePos.X, BonePos.Y, BonePos.Z);
        var onItem = UnityQuat.Rotate(Quaternion.Inverse(lr), bone - lp);
        TestUtil.Near(LeftHold.Reflect(GripPos, plane) + shift, onItem, 1e-4f);
    }

    [Theory]
    [InlineData(LeftPlane.Origin)]
    [InlineData(LeftPlane.CentreX)]
    [InlineData(LeftPlane.CentreZ)]
    public void TheThreeAxisPlanes_AreUnchanged(LeftPlane axis)
    {
        var plane = MirrorPlane.Of(axis, Centre);
        var p = new Vector3(0.2f, -0.3f, 0.4f);
        TestUtil.Near(LeftHold.Reflect(p, axis, Centre), LeftHold.Reflect(p, plane), 1e-5f);
        var shift = new Vector3(0.01f, 0.02f, -0.03f);
        LeftHold.Correction(axis, Centre, shift, out var oldPos, out var oldRot);
        LeftHold.Correction(plane, shift, out var newPos, out var newRot);
        TestUtil.Near(oldPos, newPos, 1e-5f);
        var v = new Vector3(0.3f, 0.5f, -0.7f);
        TestUtil.Near(UnityQuat.Rotate(oldRot, v), UnityQuat.Rotate(newRot, v), 1e-5f);
    }

    [Fact]
    public void KeepsFront_OnlyWhenThePlaneLeavesPlusZFacingTheSameWay()
    {
        Assert.True(MirrorPlane.Of(LeftPlane.CentreX, Centre).KeepsFront);
        Assert.False(MirrorPlane.Of(LeftPlane.CentreZ, Centre).KeepsFront);
        Assert.True(Tilted().KeepsFront);
    }
}

public class MirrorPlaneSearchTests
{
    static readonly Vector3 Min = new(-0.22f, -0.35f, -0.31f);
    static readonly Vector3 Max = new(0.16f, 1.09f, 0.13f);

    /// <summary>How far a plane is from <paramref name="target"/>: the gap between their reflections of the box's
    /// corners, as a collider probe set would read an item even only about the target.</summary>
    static float Unlike(MirrorPlane plane, MirrorPlane target)
    {
        float sum = 0f;
        for (int i = 0; i < 8; i++)
        {
            var c = new Vector3(
                (i & 1) == 0 ? Min.X : Max.X,
                (i & 2) == 0 ? Min.Y : Max.Y,
                (i & 4) == 0 ? Min.Z : Max.Z
            );
            sum += Vector3.Distance(plane.Reflect(c), target.Reflect(c));
        }
        return sum / 8f;
    }

    [Fact]
    public void FindsATiltedPlane_TheItemIsEvenAbout()
    {
        // The ritual dagger: even about the x axis turned 30 degrees about y, through x = -0.03 (run 3).
        var target = MirrorPlane.Through(
            UnityQuat.Rotate(UnityQuat.Euler(0f, 30f, 0f), Vector3.UnitX),
            new Vector3(-0.03f, 0.37f, -0.09f)
        );
        var found = LeftHold.BestPlane(Min, Max, p => Unlike(p, target), _ => true, out float asym);
        Assert.True(asym < 0.01f, $"asym {asym}");
        Assert.True(MathF.Abs(Vector3.Dot(found.Normal, target.Normal)) > 0.995f);
    }

    [Fact]
    public void FindsAPlaneAlongY_ForAnItemEvenOnlyAcrossItsUpAxis()
    {
        var target = MirrorPlane.Through(Vector3.UnitY, new Vector3(0f, 0.2f, 0f));
        var found = LeftHold.BestPlane(Min, Max, p => Unlike(p, target), _ => true, out float asym);
        Assert.True(asym < 0.01f, $"asym {asym}");
        Assert.True(MathF.Abs(found.Normal.Y) > 0.995f);
    }

    [Fact]
    public void KeepsToTheAllowedPlanes()
    {
        var target = MirrorPlane.Through(Vector3.UnitZ, Vector3.Zero);
        var found = LeftHold.BestPlane(Min, Max, p => Unlike(p, target), p => p.KeepsFront, out _);
        Assert.True(found.KeepsFront);
    }
}

public class LeftHoldClearTests
{
    [Fact]
    public void Clear_MovesTheHoldOffTheForearm_TheLeastThatReachesTheLimit()
    {
        // A knight 0.062 m into the left forearm against a limit of 0.038 (#254): depth falls 1:1 as the hold moves
        // away from the forearm, the fist's gap grows half as fast.
        var away = Vector3.UnitX;
        var shift = LeftHold.Clear(
            Vector3.Zero,
            away,
            v => 0.062f - Vector3.Dot(v, away),
            v => 0.03f + 0.5f * Vector3.Dot(v, away),
            0.03f,
            0.038f,
            out bool met
        );
        Assert.True(met);
        Assert.InRange(Vector3.Dot(shift, away), 0.024f, 0.031f);
    }

    [Fact]
    public void Clear_NeverTakesTheFistFurtherOffThanTheMirrorAllows()
    {
        var away = Vector3.UnitX;
        LeftHold.Clear(
            Vector3.Zero,
            away,
            v => 0.062f - Vector3.Dot(v, away),
            v => 0.03f + 2f * Vector3.Dot(v, away),
            0.03f,
            0.038f,
            out bool met
        );
        Assert.False(met);
    }
}
