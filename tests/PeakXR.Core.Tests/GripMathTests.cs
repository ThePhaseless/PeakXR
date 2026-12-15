namespace PeakXR.Core.Tests;

public class GripMathTests
{
    [Fact]
    public void ItemInHand_PutsGripOnTheHand()
    {
        // Grip child of the item, and the hand bone's offset from the controller.
        var gripPos = new Vector3(0.1f, -0.05f, 0.2f);
        var gripRot = UnityQuat.Euler(10, 40, -20);
        var bonePos = new Vector3(0, 0, -0.07f);
        var boneRot = UnityQuat.Euler(0, 90, 0);

        GripMath.ItemInHand(gripPos, gripRot, bonePos, boneRot, out var itemPos, out var itemRot);

        // Item placed in the controller frame; the grip, seen from the controller, must match the bone offset.
        var gripInCtrlPos = itemPos + UnityQuat.Rotate(itemRot, gripPos);
        var gripInCtrlRot = UnityQuat.Mul(itemRot, gripRot);
        TestUtil.Near(bonePos, gripInCtrlPos);
        TestUtil.SameRotation(boneRot, gripInCtrlRot, 0.05f);
    }

    [Fact]
    public void OntoHand_PutsTheGripOnTheHandAndCarriesTheItemRigidly()
    {
        // An item at some pose, a hand bone's grip on it 0.3 m and 145 degrees away from the hand body (#230).
        var itemPos = new Vector3(0.2f, 1.1f, 0.4f);
        var itemRot = UnityQuat.Euler(15, -70, 5);
        var gripPos = new Vector3(-0.1f, 1.2f, 0.55f);
        var gripRot = UnityQuat.Euler(-30, 100, 40);
        var handPos = new Vector3(-0.25f, 1.05f, 0.3f);
        var handRot = UnityQuat.Euler(10, -45, -95);

        GripMath.OntoHand(
            itemPos,
            itemRot,
            gripPos,
            gripRot,
            handPos,
            handRot,
            out var pos,
            out var rot
        );

        // The grip, read from the moved item as from the old one, is the hand body's pose.
        GripMath.Inverse(itemPos, itemRot, out var ip, out var ir);
        GripMath.Compose(ip, ir, gripPos, gripRot, out var gripInItemPos, out var gripInItemRot);
        GripMath.Compose(
            pos,
            rot,
            gripInItemPos,
            gripInItemRot,
            out var movedGripPos,
            out var movedGripRot
        );
        TestUtil.Near(handPos, movedGripPos);
        TestUtil.SameRotation(handRot, movedGripRot, 0.05f);
    }

    [Fact]
    public void OntoHand_LeavesAnItemWhoseGripIsOnTheHand()
    {
        var itemPos = new Vector3(0.2f, 1.1f, 0.4f);
        var itemRot = UnityQuat.Euler(15, -70, 5);
        var gripPos = new Vector3(-0.1f, 1.2f, 0.55f);
        var gripRot = UnityQuat.Euler(-30, 100, 40);

        GripMath.OntoHand(
            itemPos,
            itemRot,
            gripPos,
            gripRot,
            gripPos,
            gripRot,
            out var pos,
            out var rot
        );

        TestUtil.Near(itemPos, pos);
        TestUtil.SameRotation(itemRot, rot, 0.05f);
    }

    [Fact]
    public void WeldWatch_SkipsTheTickBeforeTheSolverAndEndsAfterTheWatch()
    {
        // #393 review: the weld zeroes the item's velocity and leaves the hand's, so the first tick after it reads the hand
        // as slip; only ticks after a physics step count.
        const float dt = 1f / 60f;
        const float at = 10f;
        Assert.False(GripMath.InWeldWatch(at, at, dt, 0.25f));
        Assert.False(GripMath.InWeldWatch(at + dt, at, dt, 0.25f));
        Assert.True(GripMath.InWeldWatch(at + 2f * dt, at, dt, 0.25f));
        Assert.True(GripMath.InWeldWatch(at + 0.25f, at, dt, 0.25f));
        Assert.False(GripMath.InWeldWatch(at + 0.25f + dt, at, dt, 0.25f));
        Assert.False(GripMath.InWeldWatch(at, float.NegativeInfinity, dt, 0.25f));
    }

    [Fact]
    public void WeldWatch_AWeldMadeBeforeItsStepCountsTheNextTick()
    {
        // #393 review: an owed turn's weld is made in a tick before that tick's physics step, so the next tick already
        // reads the solved joint; skipping 1.5 ticks lost it.
        const float dt = 1f / 60f;
        const float at = 10f;
        Assert.False(GripMath.InWeldWatch(at, at, dt, 0.25f, 0.5f));
        Assert.True(GripMath.InWeldWatch(at + dt, at, dt, 0.25f, 0.5f));
    }

    [Fact]
    public void WeldSlip_IsZeroForAnItemCarriedRigidlyByItsHand()
    {
        // A hand swinging round at 10 m/s with its item (#393 review: a catch-up after a hand change reads fast but
        // slips nothing).
        var handPos = new Vector3(0.2f, 1.2f, 0.3f);
        var handVel = new Vector3(3f, -1f, 9f);
        var handSpin = new Vector3(0f, 12f, -4f);
        var itemPos = new Vector3(0.5f, 1.1f, 0.7f);
        var itemVel = handVel + Vector3.Cross(handSpin, itemPos - handPos);
        Assert.Equal(0f, GripMath.WeldSlip(itemVel, itemPos, handVel, handSpin, handPos), 4);
    }

    [Fact]
    public void WeldSlip_IsTheItemsSpeedAgainstTheHand()
    {
        // The RopeShooter spun about a still hand at 145 m/s while its joint closed a 145 degree gap (#230).
        var handPos = new Vector3(0f, 1f, 0f);
        var itemPos = new Vector3(0.3f, 1f, 0f);
        Assert.Equal(
            145f,
            GripMath.WeldSlip(
                new Vector3(0f, 0f, 145f),
                itemPos,
                Vector3.Zero,
                Vector3.Zero,
                handPos
            ),
            3
        );
        // The same slip with the hand moving under it.
        var handVel = new Vector3(1f, 2f, 3f);
        Assert.Equal(
            145f,
            GripMath.WeldSlip(
                handVel + new Vector3(0f, 0f, 145f),
                itemPos,
                handVel,
                Vector3.Zero,
                handPos
            ),
            3
        );
    }

    [Fact]
    public void Compose_AppliesParentThenChild()
    {
        GripMath.Compose(
            new Vector3(1, 0, 0),
            UnityQuat.Euler(0, 90, 0),
            new Vector3(0, 0, 1),
            Quaternion.Identity,
            out var p,
            out var r
        );
        TestUtil.Near(new Vector3(2, 0, 0), p);
        TestUtil.SameRotation(UnityQuat.Euler(0, 90, 0), r);
    }

    [Fact]
    public void MirrorX_FlipsSideAndKeepsUpForward()
    {
        var p = new Vector3(0.1f, 0.2f, 0.3f);
        var q = UnityQuat.Euler(0, 30, 0);
        GripMath.MirrorX(ref p, ref q);
        TestUtil.Near(new Vector3(-0.1f, 0.2f, 0.3f), p);
        // A yaw to the right becomes a yaw to the left.
        TestUtil.SameRotation(UnityQuat.Euler(0, -30, 0), q, 0.05f);
    }

    [Fact]
    public void MirrorX_Twice_IsIdentity()
    {
        var p = new Vector3(0.1f, -0.2f, 0.3f);
        var q = UnityQuat.Euler(20, 30, 40);
        var p0 = p;
        var q0 = q;
        GripMath.MirrorX(ref p, ref q);
        GripMath.MirrorX(ref p, ref q);
        TestUtil.Near(p0, p);
        TestUtil.SameRotation(q0, q);
    }

    [Fact]
    public void FromTo_RotatesOneDirectionOntoAnother()
    {
        var q = GripMath.FromTo(new Vector3(0, 0, 1), new Vector3(1, 0, 0));
        TestUtil.Near(new Vector3(1, 0, 0), UnityQuat.Rotate(q, new Vector3(0, 0, 1)));
        var opposite = GripMath.FromTo(new Vector3(0, 0, 1), new Vector3(0, 0, -1));
        TestUtil.Near(new Vector3(0, 0, -1), UnityQuat.Rotate(opposite, new Vector3(0, 0, 1)));
    }

    [Fact]
    public void AlignAxis_PointsItemAxisAtSecondHand()
    {
        var r0 = UnityQuat.Euler(0, 0, 0);
        var axis = new Vector3(0, 0, 1);
        var r = GripMath.AlignAxis(r0, axis, new Vector3(0, 1, 1));
        TestUtil.Near(Vector3.Normalize(new Vector3(0, 1, 1)), UnityQuat.Rotate(r, axis));
    }

    [Fact]
    public void AlignAxis_DegenerateDirection_KeepsRotation()
    {
        var r0 = UnityQuat.Euler(10, 20, 30);
        TestUtil.SameRotation(r0, GripMath.AlignAxis(r0, new Vector3(0, 0, 1), Vector3.Zero));
    }

    [Fact]
    public void LimitAngle_ClampsLargeRotations()
    {
        var big = UnityQuat.Euler(0, 0, 100);
        var limited = GripMath.LimitAngle(big, 40f);
        Assert.InRange(TestUtil.AngleDeg(Quaternion.Identity, limited), 39.9f, 40.1f);
        var small = UnityQuat.Euler(0, 0, 10);
        TestUtil.SameRotation(small, GripMath.LimitAngle(small, 40f));
    }

    [Fact]
    public void HeadDelta_IsIdentityWhenHmdMatchesLook()
    {
        var hmd = UnityQuat.Euler(-20, 45, 0);
        var d = GripMath.HeadDelta(hmd, yawDeg: 45, pitchDeg: 20, maxDeg: 60);
        TestUtil.SameRotation(Quaternion.Identity, d, 0.05f);
    }

    [Fact]
    public void HeadDelta_CarriesRoll()
    {
        var hmd = UnityQuat.Euler(0, 0, 25);
        var d = GripMath.HeadDelta(hmd, 0, 0, 60);
        Assert.InRange(TestUtil.AngleDeg(Quaternion.Identity, d), 24.9f, 25.1f);
    }

    [Fact]
    public void HeadDelta_AgainstALevelLook_GivesTheWholePitch()
    {
        // LevelLook zeroes a copy's Look Y, so its animated head stays level on the look: the delta has to carry the
        // headset's whole 60 degrees down, where the synced pitch would leave the level head nothing.
        var hmd = UnityQuat.Euler(60f, 30f, 0f);
        var d = GripMath.HeadDelta(hmd, yawDeg: 30f, pitchDeg: 0f, maxDeg: 70f);
        Assert.InRange(TestUtil.AngleDeg(Quaternion.Identity, d), 59.9f, 60.1f);
        TestUtil.SameRotation(hmd, UnityQuat.Mul(d, UnityQuat.Euler(0f, 30f, 0f)), 0.05f);
        var synced = GripMath.HeadDelta(hmd, yawDeg: 30f, pitchDeg: -60f, maxDeg: 70f);
        TestUtil.SameRotation(Quaternion.Identity, synced, 0.05f);
    }

    [Fact]
    public void Slerp_HalfWay()
    {
        var q = GripMath.Slerp(Quaternion.Identity, UnityQuat.Euler(0, 90, 0), 0.5f);
        TestUtil.SameRotation(UnityQuat.Euler(0, 45, 0), q, 0.05f);
    }
}
