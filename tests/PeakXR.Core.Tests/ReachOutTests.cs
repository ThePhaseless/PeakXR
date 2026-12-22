namespace PeakXR.Core.Tests;

public class ReachOutTests
{
    static readonly Vector3 Neck = new(0f, 1.5f, 0f);

    [Fact]
    public void Shoulder_SitsToTheSideOfTheNeck()
    {
        var r = ReachOut.Shoulder(Neck, 0f, left: false);
        var l = ReachOut.Shoulder(Neck, 0f, left: true);
        TestUtil.Near(0.18f, r.X);
        TestUtil.Near(-0.18f, l.X);
        TestUtil.Near(1.35f, r.Y);
        // Facing +X (yaw 90): the right shoulder is toward -Z.
        var turned = ReachOut.Shoulder(Neck, 90f, left: false);
        TestUtil.Near(0f, turned.X, 1e-4f);
        TestUtil.Near(-0.18f, turned.Z, 1e-4f);
    }

    [Fact]
    public void Shoulder_FromTheNeck_StaysPutWhenTheHeadPitches()
    {
        // A real head pitches about the neck, so the tracked head moves with it.
        var pitched = UnityQuat.Euler(60f, 0f, 0f);
        var level = HeadNeck.Point(
            Neck - BodySlotLayout.NeckFromHead,
            Quaternion.Identity,
            BodySlotLayout.NeckFromHead,
            1f
        );
        var down = HeadNeck.Point(
            Neck - UnityQuat.Rotate(pitched, BodySlotLayout.NeckFromHead),
            pitched,
            BodySlotLayout.NeckFromHead,
            1f
        );
        float gap = Vector3.Distance(
            ReachOut.Shoulder(level, 0f, false),
            ReachOut.Shoulder(down, 0f, false)
        );
        Assert.True(gap < 0.02f, $"gap {gap}");
    }

    static readonly Vector3 Sh = new(0.18f, 1.35f, 0f);

    [Fact]
    public void AimDegrees_IsHalfATurnForAZeroLengthLeg()
    {
        TestUtil.Near(180f, ReachOut.AimDegrees(Sh, Sh, Sh + Vector3.UnitZ));
        TestUtil.Near(180f, ReachOut.AimDegrees(Sh, Sh + Vector3.UnitZ, Sh));
    }

    [Fact]
    public void Verdict_FollowsTheGamesReach()
    {
        var look = Vector3.UnitZ;
        Assert.Equal(DenyReason.HandsFull, ReachOut.Verdict(true, look, new Vector3(0f, 0f, -9f)));
        Assert.Equal(
            DenyReason.OutOfReach,
            ReachOut.Verdict(false, look, new Vector3(0f, 0f, 4.5f))
        );
        float a = 70f * MathF.PI / 180f;
        Assert.Equal(
            DenyReason.WrongAngle,
            ReachOut.Verdict(false, look, new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)) * 2f)
        );
        Assert.Equal(DenyReason.None, ReachOut.Verdict(false, look, new Vector3(0f, 0f, 2f)));
    }

    [Fact]
    public void Verdict_AFriendBelowNeedsALookDown()
    {
        var below = new Vector3(0f, -2.5f, 1f);
        Assert.Equal(DenyReason.WrongAngle, ReachOut.Verdict(false, Vector3.UnitZ, below));
        var down = Vector3.Normalize(new Vector3(0f, -1f, 1f));
        Assert.Equal(DenyReason.None, ReachOut.Verdict(false, down, below));
    }

    // ------------------------------------------------------------------ tracker

    const float Enter = 0.75f;

    static ReachOutTracker NewTracker() => new(15f, 25f, 0.15f, 0.25f);

    /// <summary>One frame: <paramref name="offers"/> as (friend, angle, in range).</summary>
    static void Frame(
        ReachOutTracker t,
        float now,
        float stretch,
        bool open,
        params (int friend, float angle, bool inRange)[] offers
    )
    {
        t.Begin();
        foreach (var o in offers)
            t.Offer(o.friend, o.angle, o.inRange);
        t.Step(stretch, Enter, open, now);
    }

    [Fact]
    public void Tracker_AcquiresInside15_HoldsTo25()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 10f, true));
        Assert.Equal(7, t.Friend);
        Frame(t, 0.1f, 0.8f, true, (7, 20f, true));
        Assert.Equal(7, t.Friend);
        Frame(t, 0.2f, 0.8f, true, (7, 26f, true));
        Assert.Equal(-1, t.Friend);
    }

    [Fact]
    public void Tracker_DoesNotAcquireAt20()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 20f, true));
        Assert.Equal(-1, t.Friend);
    }

    [Fact]
    public void Tracker_StretchHysteresis()
    {
        var t = NewTracker();
        Frame(t, 0f, Enter - 0.01f, true, (7, 5f, true));
        Assert.Equal(-1, t.Friend);
        Frame(t, 0.1f, Enter, true, (7, 5f, true));
        Assert.Equal(7, t.Friend);
        Frame(t, 0.2f, Enter - 0.05f, true, (7, 5f, true));
        Assert.Equal(7, t.Friend);
        Frame(t, 0.3f, Enter - 0.11f, true, (7, 5f, true));
        Assert.Equal(-1, t.Friend);
    }

    [Fact]
    public void Tracker_AClosedHandCannotAcquire_ButASlowSqueezeHolds()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, false, (7, 5f, true));
        Assert.Equal(-1, t.Friend);
        Frame(t, 0.1f, 0.8f, true, (7, 5f, true));
        Assert.Equal(7, t.Friend);
        for (float now = 0.2f; now <= 2.1f; now += 0.1f)
            Frame(t, now, 0.8f, false, (7, 5f, true));
        Assert.Equal(7, t.Friend);
        Assert.Equal(7, t.ArmedFriend);
        // #79: only the lost pick's grace stops counting.
        Assert.True(t.ArmedNow);
    }

    [Fact]
    public void Tracker_ArmsAfterTheDwell()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        Assert.Equal(-1, t.ArmedFriend);
        Frame(t, 0.14f, 0.8f, true, (7, 5f, true));
        Assert.Equal(-1, t.ArmedFriend);
        Frame(t, 0.15f, 0.8f, true, (7, 5f, true));
        Assert.Equal(7, t.ArmedFriend);
    }

    [Fact]
    public void Tracker_StaysArmedThroughTheGrace()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.2f, 0.8f, true, (7, 5f, true));
        Frame(t, 1f, 0.8f, true);
        Assert.Equal(-1, t.Friend);
        Assert.Equal(7, t.ArmedFriend);
        Frame(t, 1.25f, 0.8f, true);
        Assert.Equal(7, t.ArmedFriend);
        Frame(t, 1.26f, 0.8f, true);
        Assert.Equal(-1, t.ArmedFriend);
    }

    [Fact]
    public void Tracker_TheGraceIsNotArmedNow()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.2f, 0.8f, true, (7, 5f, true));
        Assert.True(t.ArmedNow);
        Frame(t, 0.3f, 0.8f, true);
        Assert.Equal(7, t.ArmedFriend);
        Assert.False(t.ArmedNow);
    }

    [Fact]
    public void Tracker_ANewPickDwellingInTheGraceIsNotArmedNow()
    {
        // The arm moved on to 8, still dwelling, while 7's grace runs: ArmedFriend is 7, the pick 8 (#79).
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.2f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.3f, 0.8f, true, (8, 5f, true));
        Assert.Equal(8, t.Friend);
        Assert.Equal(7, t.ArmedFriend);
        Assert.False(t.ArmedNow);
    }

    [Fact]
    public void Tracker_ADifferentFriendRestartsTheDwell()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.2f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.3f, 0.8f, true, (8, 5f, true));
        Assert.Equal(8, t.Friend);
        Frame(t, 0.4f, 0.8f, true, (8, 5f, true));
        Assert.NotEqual(8, t.ArmedFriend);
        Frame(t, 0.46f, 0.8f, true, (8, 5f, true));
        Assert.Equal(8, t.ArmedFriend);
    }

    [Fact]
    public void Tracker_SameFriendWithinGraceKeepsTheDwell()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.2f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.3f, 0.8f, true);
        Frame(t, 0.4f, 0.8f, true, (7, 5f, true));
        Assert.Equal(7, t.Friend);
        Assert.Equal(7, t.ArmedFriend);
    }

    [Fact]
    public void Tracker_BackToTheFirstFriendWithinGraceKeepsItsDwell()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.2f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.3f, 0.8f, true, (7, 30f, true), (8, 5f, true));
        Assert.Equal(8, t.Friend);
        Frame(t, 0.35f, 0.8f, true, (7, 5f, true), (8, 30f, true));
        Assert.Equal(7, t.Friend);
        Assert.Equal(7, t.ArmedFriend);
    }

    [Fact]
    public void Tracker_InRangeFriendsWin()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (1, 2f, false), (2, 14f, true));
        Assert.Equal(2, t.Friend);

        t = NewTracker();
        Frame(t, 0f, 0.8f, true, (1, 5f, false));
        Assert.Equal(1, t.Friend);
        Frame(t, 0.1f, 0.8f, true, (1, 5f, false), (2, 20f, true));
        Assert.Equal(1, t.Friend);
        Frame(t, 0.2f, 0.8f, true, (1, 5f, false), (2, 12f, true));
        Assert.Equal(2, t.Friend);

        t = NewTracker();
        Frame(t, 0f, 0.8f, true, (2, 10f, true));
        Frame(t, 0.1f, 0.8f, true, (2, 10f, true), (3, 1f, true), (1, 0f, false));
        Assert.Equal(2, t.Friend);
    }

    [Fact]
    public void Tracker_ResetForgetsEverything()
    {
        var t = NewTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        Frame(t, 0.2f, 0.8f, true, (7, 5f, true));
        Assert.Equal(7, t.ArmedFriend);
        t.Reset();
        Assert.Equal(-1, t.Friend);
        Assert.Equal(-1, t.ArmedFriend);
        // Within the grace, yet the dwell starts over.
        Frame(t, 0.25f, 0.8f, true, (7, 5f, true));
        Assert.Equal(-1, t.ArmedFriend);
        Frame(t, 0.41f, 0.8f, true, (7, 5f, true));
        Assert.Equal(7, t.ArmedFriend);
    }

    static ReachOutTracker PackPoint() =>
        new(PackDrop.PointAcquire, PackDrop.PointHold, PackDrop.PointDwell, ReachOut.Grace);

    [Fact]
    public void PackTracker_AcquiresInside10_HoldsTo15()
    {
        var t = PackPoint();
        Frame(t, 0f, 1f, true, (7, 11f, true));
        Assert.Equal(-1, t.Friend);
        Frame(t, 0.01f, 1f, true, (7, 9f, true));
        Assert.Equal(7, t.Friend);
        Frame(t, 0.02f, 1f, true, (7, 14f, true));
        Assert.Equal(7, t.Friend);
        Frame(t, 0.03f, 1f, true, (7, 16f, true));
        Assert.Equal(-1, t.Friend);
    }

    [Fact]
    public void PackTracker_ArmsAfterItsOwnDwell()
    {
        var t = PackPoint();
        Frame(t, 0f, 1f, true, (7, 5f, true));
        Frame(t, 0.09f, 1f, true, (7, 5f, true));
        Assert.Equal(-1, t.ArmedFriend);
        Frame(t, 0.1f, 1f, true, (7, 5f, true));
        Assert.Equal(7, t.ArmedFriend);
    }

    [Fact]
    public void PackTracker_IsNotArmedNowDuringTheGrace()
    {
        // The pack claims a pull only on a pick armed this frame: a lost pick's grace keeps ArmedFriend, not the claim.
        var t = PackPoint();
        Frame(t, 0f, 1f, true, (7, 5f, true));
        Frame(t, 0.2f, 1f, true, (7, 5f, true));
        Assert.True(t.Friend >= 0 && t.ArmedFriend == t.Friend);
        Frame(t, 0.3f, 1f, true);
        Assert.Equal(7, t.ArmedFriend);
        Assert.False(t.Friend >= 0 && t.ArmedFriend == t.Friend);
    }

    /// <summary>The point-to-open laser rule (#71) relies on this: a held pick inside its hold angle keeps the pick
    /// over a 0-degree one, so PackPanel resets the tracker and offers only the ray-hit pack, which re-dwells.</summary>
    [Fact]
    public void Tracker_HoldKeepsAHeldPick_AResetHandsItToTheRayHit()
    {
        var t = new ReachOutTracker(
            PackDrop.PointAcquire,
            PackDrop.PointHold,
            PackDrop.PointDwell,
            ReachOut.Grace
        );
        Frame(t, 0f, 1f, true, (1, 5f, true));
        Frame(t, 0.2f, 1f, true, (1, 5f, true));
        Assert.Equal(1, t.ArmedFriend);
        Frame(t, 0.3f, 1f, true, (1, 11f, true), (2, 0f, true));
        Assert.Equal(1, t.Friend);

        t.Reset();
        Frame(t, 0.4f, 1f, true, (2, 0f, true));
        Assert.Equal(2, t.Friend);
        Assert.Equal(-1, t.ArmedFriend);
        Frame(t, 0.55f, 1f, true, (2, 0f, true), (1, 11f, true));
        Assert.Equal(2, t.ArmedFriend);
    }
}
