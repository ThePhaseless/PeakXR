namespace PeakXR.Core.Tests;

public class LeftHoldTests
{
    static readonly Vector3 GripPos = new(0.193f, 0.191f, -0.086f); // the flag's Hand_R
    static readonly Quaternion GripRot = UnityQuat.Euler(-20f, 75f, 40f);
    static readonly Vector3 BonePos = new(0.01f, 0.07f, 0.02f);
    static readonly Quaternion BoneRot = UnityQuat.Euler(90f, 0f, 10f);
    static readonly Vector3 Centre = new(0.46f, 0.23f, 0.08f);

    static Vector3 Apply(Vector3 p, Quaternion r, Vector3 q) => p + UnityQuat.Rotate(r, q);

    /// <summary>The left-primary pose: the plain mirror of the right hold, then the plane's correction.</summary>
    static void LeftPose(LeftPlane plane, Vector3 shift, out Vector3 pos, out Quaternion rot)
    {
        GripMath.ItemInHand(GripPos, GripRot, BonePos, BoneRot, out pos, out rot);
        GripMath.MirrorX(ref pos, ref rot);
        LeftHold.Correction(plane, Centre, shift, out var cp, out var cr);
        pos = Apply(pos, rot, cp);
        rot = UnityQuat.Mul(rot, cr);
    }

    [Theory]
    [InlineData(LeftPlane.Origin)]
    [InlineData(LeftPlane.CentreX)]
    [InlineData(LeftPlane.CentreZ)]
    public void EveryPoint_IsTheMirrorImage_OfItsReflectionInTheRightHold(LeftPlane plane)
    {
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
            var right = Apply(rp, rr, LeftHold.Reflect(q, plane, Centre));
            var left = Apply(lp, lr, q);
            TestUtil.Near(new Vector3(-right.X, right.Y, right.Z), left, 1e-4f);
        }
    }

    [Theory]
    [InlineData(LeftPlane.Origin)]
    [InlineData(LeftPlane.CentreX)]
    [InlineData(LeftPlane.CentreZ)]
    public void TheLeftHand_HoldsTheReflectedGrip_PlusTheShift(LeftPlane plane)
    {
        var shift = new Vector3(0.03f, -0.05f, 0.02f);
        LeftPose(plane, shift, out var lp, out var lr);
        // The left bone is the mirror of the right bone in the controller frame.
        var bone = new Vector3(-BonePos.X, BonePos.Y, BonePos.Z);
        var onItem = UnityQuat.Rotate(Quaternion.Inverse(lr), bone - lp);
        TestUtil.Near(LeftHold.Reflect(GripPos, plane, Centre) + shift, onItem, 1e-4f);
    }

    [Fact]
    public void Reflect_IsAcrossThePlane()
    {
        var p = new Vector3(0.2f, 0.3f, 0.4f);
        Assert.Equal(new Vector3(-0.2f, 0.3f, 0.4f), LeftHold.Reflect(p, LeftPlane.Origin, Centre));
        TestUtil.Near(
            new Vector3(0.72f, 0.3f, 0.4f),
            LeftHold.Reflect(p, LeftPlane.CentreX, Centre)
        );
        TestUtil.Near(
            new Vector3(0.2f, 0.3f, -0.24f),
            LeftHold.Reflect(p, LeftPlane.CentreZ, Centre)
        );
    }

    [Fact]
    public void Shift_BringsAPalmOffTheItemBackToTheRightHandsGap()
    {
        var palm = new Vector3(0.3f, 0f, 0f);
        var closest = new Vector3(0.1f, 0f, 0f); // 0.2 m off; the right palm was 0.05 m off
        var shift = LeftHold.Shift(0.05f, palm, closest);
        TestUtil.Near(new Vector3(-0.15f, 0f, 0f), shift, 1e-5f);
        // Within the tolerance of the right hold's gap, or nearer: no shift.
        Assert.Equal(Vector3.Zero, LeftHold.Shift(0.05f, palm, new Vector3(0.245f, 0f, 0f)));
        Assert.Equal(Vector3.Zero, LeftHold.Shift(0.05f, palm, palm));
    }

    [Fact]
    public void Choose_KeepsThePlainMirror_WhileThePalmStaysOnTheItem()
    {
        Assert.Equal(LeftPlane.Origin, LeftHold.Choose(0.05f, 0.055f, 0.4f, 0.1f, 0.0f, false));
    }

    [Fact]
    public void Choose_TakesTheSymmetryPlane_ThePalmFallsOff()
    {
        // A flag: lopsided across x, flat across z.
        Assert.Equal(LeftPlane.CentreZ, LeftHold.Choose(0.05f, 0.25f, 0.3f, 0.2f, 0.01f, false));
        // Off-centre but even across its own middle (a shell): the centre plane in x.
        Assert.Equal(LeftPlane.CentreX, LeftHold.Choose(0.05f, 0.25f, 0.3f, 0.02f, 0.03f, false));
        // Nearly as even about the plain mirror: it wins, being the game's own x.
        Assert.Equal(LeftPlane.Origin, LeftHold.Choose(0.05f, 0.25f, 0.025f, 0.02f, 0.01f, false));
    }

    [Fact]
    public void Choose_LeavesThePlainMirror_WhenThePalmSinksIntoTheItem()
    {
        // The CactusBall (vr.244): drawn 0.1 m off its pivot in x, so the plain mirror put the left palm inside the
        // ball (0 m: Collider.ClosestPoint of a point inside) while the right one is 0.12 m out. Even across its middle.
        Assert.Equal(LeftPlane.CentreX, LeftHold.Choose(0.12f, 0f, 0.3f, 0.01f, 0.2f, false));
        // A little deeper than the right palm is still the same hold.
        Assert.Equal(LeftPlane.Origin, LeftHold.Choose(0.12f, 0.105f, 0.3f, 0.01f, 0.2f, false));
    }

    [Fact]
    public void Choose_LeavesThePlainMirror_WhenTheFistSitsClearlyNearer()
    {
        // The Torch (vr.504, #254): the plain mirror put the left fist 0.007 m off it, the right one sits 0.045 off.
        // Nearer is not the mirror image either: the plane it is even about.
        Assert.Equal(LeftPlane.CentreX, LeftHold.Choose(0.045f, 0.007f, 0.05f, 0.01f, 0.2f, false));
        // Its asymmetries as the run measured them (0.029 at x = 0, 0.018 at its even x, 0.022 across z): a plain
        // mirror that sat too near keeps no tie preference, since no shift moves a fist back out.
        Assert.Equal(
            LeftPlane.CentreX,
            LeftHold.Choose(0.045f, 0.007f, 0.029f, 0.018f, 0.022f, false)
        );
    }

    [Fact]
    public void Choose_NeverTurnsALaunchersBarrelBack()
    {
        Assert.Equal(LeftPlane.CentreX, LeftHold.Choose(0.05f, 0.25f, 0.3f, 0.2f, 0.01f, true));
    }

    [Fact]
    public void Choose_RejectsAPlaneThatTurnsTheFarEndRound()
    {
        // The checkpoint flag in the headset (vr.244): the colliders read it nearly as even across x as across z, and
        // the x plane put its pole's far end on the other side of the fist.
        Assert.Equal(
            LeftPlane.CentreZ,
            LeftHold.Choose(
                0.22f,
                0.33f,
                0.4f,
                0.04f,
                0.031f,
                false,
                xTurns: true,
                originTurns: true
            )
        );
        // Even across the plane, turning it round shows the same item: allowed.
        Assert.Equal(
            LeftPlane.CentreX,
            LeftHold.Choose(
                0.05f,
                0.25f,
                0.3f,
                0.01f,
                0.03f,
                false,
                xTurns: true,
                originTurns: true
            )
        );
        // Every plane turns it and none is even: the plain mirror, as before.
        Assert.Equal(
            LeftPlane.Origin,
            LeftHold.Choose(0.05f, 0.25f, 0.3f, 0.2f, 0.1f, false, true, true, true)
        );
    }

    [Fact]
    public void Choose_LeavesThePlainMirror_WhenItTurnsAnUnevenItemRound()
    {
        // The palm stays on, but the item lies the other way round: the z plane keeps it.
        Assert.Equal(
            LeftPlane.CentreZ,
            LeftHold.Choose(0.05f, 0.05f, 0.3f, 0.2f, 0.01f, false, originTurns: true, xTurns: true)
        );
        // Even across x = 0 (a ball): turning it round shows the same thing.
        Assert.Equal(
            LeftPlane.Origin,
            LeftHold.Choose(0.05f, 0.05f, 0.01f, 0.2f, 0.3f, false, originTurns: true)
        );
    }

    [Fact]
    public void Choose_KeepsThePlainMirror_WhileItsForearmIsWithinTheGuardsLimit()
    {
        // The Torch: right forearm -0.043 deep, guard limit 0.01, left plain mirror -0.018.
        var plane = LeftHold.Choose(
            0.05f,
            0.055f,
            0.4f,
            0.1f,
            0f,
            false,
            false,
            false,
            false,
            0.01f,
            -0.018f,
            0f,
            0f,
            out bool planesOut
        );
        Assert.Equal(LeftPlane.Origin, plane);
        Assert.False(planesOut);
    }

    [Fact]
    public void Choose_LeavesThePlainMirror_WhenItsForearmIsPastTheGuardsLimit()
    {
        // A Berrynana: the fist stays on, but the left forearm sits 0.033 into the body against a 0.01 limit.
        var plane = LeftHold.Choose(
            0.05f,
            0.055f,
            0.4f,
            0.1f,
            0.2f,
            false,
            false,
            false,
            false,
            0.01f,
            0.033f,
            0f,
            0f,
            out bool planesOut
        );
        Assert.Equal(LeftPlane.CentreX, plane);
        Assert.False(planesOut);
        // The symmetry pick skips a deep plane too: CentreZ is most even but deep, so CentreX.
        Assert.Equal(
            LeftPlane.CentreX,
            LeftHold.Choose(
                0.05f,
                0.25f,
                0.3f,
                0.2f,
                0.01f,
                false,
                false,
                false,
                false,
                0.01f,
                0f,
                0f,
                0.02f,
                out planesOut
            )
        );
        Assert.False(planesOut);
    }

    [Fact]
    public void Choose_KeepsTheLeastDeepAllowedPlane_AndFlagsIt_WhenEveryPlaneIsPastTheLimit()
    {
        Assert.Equal(
            LeftPlane.Origin,
            LeftHold.Choose(
                0.05f,
                0.055f,
                0.4f,
                0.1f,
                0f,
                false,
                false,
                false,
                false,
                0.01f,
                0.03f,
                0.04f,
                0.05f,
                out bool planesOut
            )
        );
        Assert.True(planesOut);
        // The symmetry pick (CentreZ here) no longer stands: the least deep plane does (a Berrynana kept CentreZ at
        // 0.035 m deep with Origin 0.011 against a 0.010 limit, vr.504).
        Assert.Equal(
            LeftPlane.Origin,
            LeftHold.Choose(
                0.05f,
                0.25f,
                0.3f,
                0.2f,
                0.01f,
                false,
                false,
                false,
                false,
                0.01f,
                0.03f,
                0.04f,
                0.05f,
                out planesOut
            )
        );
        Assert.True(planesOut);
        Assert.Equal(
            LeftPlane.CentreX,
            LeftHold.Choose(
                0.05f,
                0.055f,
                0.4f,
                0.1f,
                0f,
                false,
                false,
                false,
                false,
                0.01f,
                0.05f,
                0.02f,
                0.03f,
                out planesOut
            )
        );
        Assert.True(planesOut);
        // A plane the old rules already ruled out does not count: the launcher's z plane is shallow but barred.
        Assert.Equal(
            LeftPlane.CentreX,
            LeftHold.Choose(
                0.05f,
                0.25f,
                0.3f,
                0.2f,
                0.01f,
                true,
                false,
                false,
                false,
                0.01f,
                0.05f,
                0.04f,
                0f,
                out planesOut
            )
        );
        Assert.True(planesOut);
        // No plane allowed at all: the plain-mirror fallback stands, flagged only while it is deep itself.
        Assert.Equal(
            LeftPlane.Origin,
            LeftHold.Choose(
                0.05f,
                0.25f,
                0.3f,
                0.2f,
                0.1f,
                false,
                true,
                true,
                true,
                0.01f,
                0.03f,
                0f,
                0f,
                out planesOut
            )
        );
        Assert.True(planesOut);
        Assert.Equal(
            LeftPlane.Origin,
            LeftHold.Choose(
                0.05f,
                0.25f,
                0.3f,
                0.2f,
                0.1f,
                false,
                true,
                true,
                true,
                0.01f,
                0f,
                0.03f,
                0.03f,
                out planesOut
            )
        );
        Assert.False(planesOut);
    }

    [Theory]
    [InlineData(0.05f, 0.055f, 0.4f, 0.1f, 0f, false, false, false, false)]
    [InlineData(0.05f, 0.25f, 0.3f, 0.2f, 0.01f, false, false, false, false)]
    [InlineData(0.05f, 0.25f, 0.3f, 0.02f, 0.03f, false, false, false, false)]
    [InlineData(0.05f, 0.25f, 0.025f, 0.02f, 0.01f, false, false, false, false)]
    [InlineData(0.12f, 0f, 0.3f, 0.01f, 0.2f, false, false, false, false)]
    [InlineData(0.12f, 0.08f, 0.3f, 0.01f, 0.2f, false, false, false, false)]
    [InlineData(0.05f, 0.25f, 0.3f, 0.2f, 0.01f, true, false, false, false)]
    [InlineData(0.05f, 0.25f, 0.3f, 0.2f, 0.1f, false, true, true, true)]
    [InlineData(0.05f, 0.05f, 0.3f, 0.2f, 0.01f, false, true, true, false)]
    [InlineData(0.05f, 0.05f, 0.01f, 0.2f, 0.3f, false, true, false, false)]
    public void Choose_WithNaNDepths_MatchesTheGapRules(
        float rightGap,
        float plainGap,
        float asymOrigin,
        float asymX,
        float asymZ,
        bool keepForward,
        bool originTurns,
        bool xTurns,
        bool zTurns
    )
    {
        var old = LeftHold.Choose(
            rightGap,
            plainGap,
            asymOrigin,
            asymX,
            asymZ,
            keepForward,
            originTurns,
            xTurns,
            zTurns
        );
        // A NaN limit, or NaN plane depths under a real one, rules no plane out.
        Assert.Equal(
            old,
            LeftHold.Choose(
                rightGap,
                plainGap,
                asymOrigin,
                asymX,
                asymZ,
                keepForward,
                originTurns,
                xTurns,
                zTurns,
                float.NaN,
                1f,
                1f,
                1f,
                out bool outA
            )
        );
        Assert.Equal(
            old,
            LeftHold.Choose(
                rightGap,
                plainGap,
                asymOrigin,
                asymX,
                asymZ,
                keepForward,
                originTurns,
                xTurns,
                zTurns,
                0.01f,
                float.NaN,
                float.NaN,
                float.NaN,
                out bool outB
            )
        );
        Assert.False(outA);
        Assert.False(outB);
    }

    [Fact]
    public void TurnsEnd_WhenTheReflectedFarEndCrossesTheGrip()
    {
        // The flag: pole along x, grip near one end, far end at the other.
        var centre = new Vector3(0.46f, 0.23f, 0.08f);
        var grip = new Vector3(0.19f, 0.19f, -0.09f);
        var end = new Vector3(1.15f, 0.23f, 0.08f);
        Assert.True(LeftHold.TurnsEnd(LeftPlane.CentreX, centre, grip, end));
        Assert.True(LeftHold.TurnsEnd(LeftPlane.Origin, centre, grip, end));
        Assert.False(LeftHold.TurnsEnd(LeftPlane.CentreZ, centre, grip, end));
    }

    [Fact]
    public void Asymmetry_IsZeroForAMirrorPair_AndScalesWithSize()
    {
        var d = new[] { 0.1f, 0.2f, 0.3f };
        Assert.Equal(0f, LeftHold.Asymmetry(d, d, 1f));
        Assert.Equal(0.05f, LeftHold.Asymmetry(d, new[] { 0.2f, 0.1f, 0.3f }, 4f / 3f), 4);
    }

    [Fact]
    public void ClearLimit_MatchesTheRightForearm_BelowTheGuard() =>
        Assert.Equal(-0.042f, LeftHold.ClearLimit(0.05f, -0.057f), 4); // Bandages x1: right -0.057

    [Fact]
    public void ClearLimit_KeepsTheGuard_WhenTheRightHoldIsDeeper() =>
        Assert.Equal(0.02f, LeftHold.ClearLimit(0.02f, 0.03f));

    [Fact]
    public void ClearLimit_KeepsTheGuard_WhenEitherIsUnmeasured()
    {
        Assert.Equal(0.02f, LeftHold.ClearLimit(0.02f, float.NaN));
        Assert.True(float.IsNaN(LeftHold.ClearLimit(float.NaN, -0.05f)));
    }

    [Fact]
    public void Clear_MovesALeftHoldNearerTheForearmThanTheRight_OffIt()
    {
        // Bandages-like: left -0.028, right -0.057; depth falls 0.9 m per m moved, the fist gap grows 0.5 m per m.
        var v = LeftHold.Clear(
            Vector3.Zero,
            Vector3.UnitX,
            s => -0.028f - 0.9f * s.X,
            s => 0.075f + 0.5f * s.X,
            0.083f,
            LeftHold.ClearLimit(0.05f, -0.057f),
            out bool met
        );
        Assert.True(met);
        Assert.InRange(v.X, 0.015f, 0.0201f);
    }

    [Fact]
    public void Probes_RingTheGrownBox_WithoutItsCentre()
    {
        var probes = new Vector3[LeftHold.ProbeCount];
        LeftHold.Probes(new Vector3(-1f, -1f, -1f), new Vector3(1f, 1f, 1f), probes);
        Assert.DoesNotContain(Vector3.Zero, probes);
        Assert.Contains(new Vector3(1.2f, 1.2f, 1.2f), probes);
        Assert.Equal(26, probes.Length);
    }
}
