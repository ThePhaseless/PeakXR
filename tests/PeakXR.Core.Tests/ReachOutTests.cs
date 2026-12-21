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

    [Theory]
    [InlineData(0f, 0.75f)]
    [InlineData(float.NaN, 0.75f)]
    [InlineData(float.PositiveInfinity, 0.75f)]
    [InlineData(0.4f, 0.75f)]
    [InlineData(1.0f, 0.8f)]
    [InlineData(0.7f, 0.75f)]
    [InlineData(0.78f, 0.78f)]
    public void Arm_IsAtLeastItsFloor_ThenClamped(float learned, float expect) =>
        TestUtil.Near(expect, ReachOut.Arm(learned));

    static readonly Vector3 Sh = new(0.18f, 1.35f, 0f);

    [Fact]
    public void Aims_AStraightArmAtTheFriend()
    {
        var friend = Sh + new Vector3(0f, 0f, 3f);
        var hand = Sh + new Vector3(0f, 0f, 0.65f);
        Assert.True(ReachOut.Aims(Sh, hand, friend, 0.65f, 0.75f, 15f));
    }

    [Fact]
    public void Aims_NotAHalfBentArm()
    {
        var friend = Sh + new Vector3(0f, 0f, 3f);
        var hand = Sh + new Vector3(0f, 0f, 0.33f);
        Assert.False(ReachOut.Aims(Sh, hand, friend, 0.65f, 0.75f, 15f));
    }

    [Fact]
    public void Aims_NotAFullStretch40DegreesOff()
    {
        var friend = Sh + new Vector3(0f, 0f, 3f);
        float a = 40f * MathF.PI / 180f;
        var hand = Sh + new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)) * 0.65f;
        Assert.False(ReachOut.Aims(Sh, hand, friend, 0.65f, 0.75f, 15f));
    }

    [Fact]
    public void Aims_NotAHangingArmWithTheFriendLevelAhead()
    {
        var friend = Sh + new Vector3(0f, 0f, 3f);
        var hand = Sh + new Vector3(0f, -0.65f, 0f);
        Assert.False(ReachOut.Aims(Sh, hand, friend, 0.65f, 0.75f, 15f));
    }

    [Fact]
    public void Aims_NotAZeroLengthLeg()
    {
        Assert.False(ReachOut.Aims(Sh, Sh, Sh + Vector3.UnitZ, 0.65f, 0f, 15f));
        Assert.False(ReachOut.Aims(Sh, Sh + Vector3.UnitZ, Sh, 0.65f, 0f, 15f));
        TestUtil.Near(180f, ReachOut.AimDegrees(Sh, Sh, Sh + Vector3.UnitZ));
    }

    [Fact]
    public void Aims_TheIssueCase_LookingDownAtAFriendBelowTheLedge()
    {
        var head = new Vector3(0f, 1.7f, 0f);
        var rot = UnityQuat.Euler(60f, 0f, 0f);
        var shoulder = ReachOut.Shoulder(
            HeadNeck.Point(head, rot, BodySlotLayout.NeckFromHead, 1f),
            0f,
            false
        );
        var friend = head + new Vector3(0f, -2.5f, 0.8f);
        float arm = ReachOut.Arm(0.75f);
        var hand = shoulder + Vector3.Normalize(friend - shoulder) * (0.75f * arm);
        Assert.True(ReachOut.Aims(shoulder, hand, friend, arm, 0.75f, ReachOut.AcquireDegrees));
    }

    [Fact]
    public void Learns_OnlyAlongTheBodyYaw()
    {
        float a = 30f * MathF.PI / 180f;
        Assert.True(ReachOut.Learns(Sh, Sh + new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)), 0f));
        a = 60f * MathF.PI / 180f;
        Assert.False(ReachOut.Learns(Sh, Sh + new Vector3(MathF.Sin(a), 0f, MathF.Cos(a)), 0f));
        Assert.False(ReachOut.Learns(Sh, Sh + new Vector3(0f, -0.6f, 0f), 0f));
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
        var t = new ReachOutTracker();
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
        var t = new ReachOutTracker();
        Frame(t, 0f, 0.8f, true, (7, 20f, true));
        Assert.Equal(-1, t.Friend);
    }

    [Fact]
    public void Tracker_StretchHysteresis()
    {
        var t = new ReachOutTracker();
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
        var t = new ReachOutTracker();
        Frame(t, 0f, 0.8f, false, (7, 5f, true));
        Assert.Equal(-1, t.Friend);
        Frame(t, 0.1f, 0.8f, true, (7, 5f, true));
        Assert.Equal(7, t.Friend);
        for (float now = 0.2f; now <= 2.1f; now += 0.1f)
            Frame(t, now, 0.8f, false, (7, 5f, true));
        Assert.Equal(7, t.Friend);
        Assert.Equal(7, t.ArmedFriend);
        // The squeeze still reaches (#79): only the lost pick's grace stops counting.
        Assert.True(t.ArmedNow);
    }

    [Fact]
    public void Tracker_ArmsAfterTheDwell()
    {
        var t = new ReachOutTracker();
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
        var t = new ReachOutTracker();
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
        // #79: a grip in the grace reaches no one, since no ring shows then.
        var t = new ReachOutTracker();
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
        // The arm moved on to 8, still dwelling, while 7's grace runs: ArmedFriend is 7, the pick 8, no ring (#79).
        var t = new ReachOutTracker();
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
        var t = new ReachOutTracker();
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
        var t = new ReachOutTracker();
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
        var t = new ReachOutTracker();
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
        var t = new ReachOutTracker();
        Frame(t, 0f, 0.8f, true, (1, 2f, false), (2, 14f, true));
        Assert.Equal(2, t.Friend);

        t = new ReachOutTracker();
        Frame(t, 0f, 0.8f, true, (1, 5f, false));
        Assert.Equal(1, t.Friend);
        Frame(t, 0.1f, 0.8f, true, (1, 5f, false), (2, 20f, true));
        Assert.Equal(1, t.Friend);
        Frame(t, 0.2f, 0.8f, true, (1, 5f, false), (2, 12f, true));
        Assert.Equal(2, t.Friend);

        t = new ReachOutTracker();
        Frame(t, 0f, 0.8f, true, (2, 10f, true));
        Frame(t, 0.1f, 0.8f, true, (2, 10f, true), (3, 1f, true), (1, 0f, false));
        Assert.Equal(2, t.Friend);
    }

    /// <summary>Holds friend <paramref name="f"/> from <paramref name="from"/> to <paramref name="to"/>, every 0.05 s;
    /// true when any frame reported Acquired.</summary>
    static bool Hold(ReachOutTracker t, int f, float from, float to)
    {
        bool any = false;
        for (float now = from; now <= to + 1e-4f; now += 0.05f)
        {
            Frame(t, now, 0.8f, true, (f, 5f, true));
            any |= t.Acquired;
        }
        return any;
    }

    [Fact]
    public void Tracker_AcquiredFiresOncePerFriend_OnArming()
    {
        var t = new ReachOutTracker();
        Frame(t, 0f, 0.8f, true, (7, 5f, true));
        // The tick waits for the ring: only once the pick is armed.
        Assert.False(t.Acquired);
        Assert.True(Hold(t, 7, 0.05f, 0.3f));
        Assert.False(Hold(t, 7, 0.35f, 0.5f));
        // Lost for 0.5 s (past Grace, so the dwell restarts), then re-picked: no second tick.
        Frame(t, 1f, 0.8f, true);
        Assert.False(Hold(t, 7, 1.5f, 1.8f));
        Assert.Equal(7, t.ArmedFriend);
        // Lost for 1.1 s: a new tick.
        Frame(t, 1.85f, 0.8f, true);
        Assert.True(Hold(t, 7, 2.95f, 3.3f));
        // A different friend ticks as soon as it arms.
        Assert.True(Hold(t, 8, 3.35f, 3.6f));
    }

    [Fact]
    public void Tracker_ResetForgetsEverything()
    {
        var t = new ReachOutTracker();
        Assert.True(Hold(t, 7, 0f, 0.3f));
        t.Reset();
        Assert.Equal(-1, t.Friend);
        Assert.Equal(-1, t.ArmedFriend);
        Assert.True(Hold(t, 7, 0.35f, 0.7f));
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

    // ---------------------------------------------------------------- #451: a reach in the player's terms

    /// <summary>The rig run that reproduced #451 (repro-b-451): world metres at rig scale 0.911, the head pitched
    /// 60 degrees at a friend's hand 84 degrees under the eye, the arm taught to its clamp.</summary>
    const float Rig451 = 0.911f;

    static readonly Vector3 Eye451 = new(0f, 1.6f, 0f);

    static Vector3 Down451(float downDeg)
    {
        float a = downDeg * MathF.PI / 180f;
        return new Vector3(0f, -MathF.Sin(a), MathF.Cos(a));
    }

    /// <summary>An open hand held 0.4 s at one pose, from no pick, fed to the tracker as SocialHands feeds it.</summary>
    static bool Arms451(
        Vector3 shoulder,
        Vector3 eye,
        Vector3 hand,
        Vector3 target,
        float learnedArm
    )
    {
        float angle = ReachOut.AimDegrees(shoulder, eye, hand, target);
        float stretch = ReachOut.Stretch(shoulder, hand, ReachOut.Arm(learnedArm));
        var t = new ReachOutTracker();
        for (float now = 0f; now <= 0.4f; now += 1f / 72f)
        {
            t.Begin();
            if (angle <= ReachOut.HoldDegrees)
                t.Offer(7, angle, true);
            t.Step(stretch, ReachOut.DefaultStretch, true, now);
        }
        return t.ArmedNow;
    }

    /// <summary>The eye where the rig had it, the head pitched down by <paramref name="headPitchDeg"/>.</summary>
    static bool Arms451(float headPitchDeg, Vector3 hand, Vector3 target, float learnedArm)
    {
        var neck = HeadNeck.Point(
            Eye451,
            UnityQuat.Euler(headPitchDeg, 0f, 0f),
            BodySlotLayout.NeckFromHead,
            1f
        );
        return Arms451(ReachOut.Shoulder(neck, 0f, false), Eye451, hand, target, learnedArm);
    }

    [Theory]
    [InlineData(0.55f, 0f)]
    [InlineData(0.55f, 10f)]
    [InlineData(0.60f, 0f)]
    [InlineData(0.60f, 10f)]
    [InlineData(0.65f, 0f)]
    [InlineData(0.65f, 10f)]
    public void SessionPose_OverTheLip_Arms(float dWorld, float yawDeg)
    {
        var target = Eye451 + Down451(84f) * (2.5f / Rig451);
        var dir = Vector3.Transform(
            Down451(84f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawDeg * MathF.PI / 180f)
        );
        Assert.True(Arms451(60f, Eye451 + dir * (dWorld / Rig451), target, 0.82f));
    }

    [Theory]
    // On the line of sight at the session's real eye-to-hand range, a friend 20, 50 and 65 degrees down.
    [InlineData(20f, 0.64f)]
    [InlineData(50f, 0.78f)]
    [InlineData(65f, 0.64f)]
    public void HandOnTheLineOfSight_Arms(float downDeg, float eyeHand)
    {
        var target = Eye451 + Down451(downDeg) * 3f;
        float pitch = MathF.Max(0f, MathF.Min(60f, downDeg - 15f));
        var hand = Eye451 + Down451(downDeg) * eyeHand;
        Assert.True(Arms451(pitch, hand, target, 0.82f));
        Assert.True(Arms451(pitch, hand, target, 0f));
    }

    [Theory]
    // Head pitch, the friend from the eye, the hand from the eye, the learned arm (0: none yet).
    [InlineData(60f, 0f, -2.729f, 0.287f, 0.3f, -0.6f, -0.1f, 0.82f)] // carried back, friend straight below
    [InlineData(0f, 0f, -0.5f, 3f, 0.25f, -0.75f, 0f, 0.82f)] // hanging arm, friend level ahead
    [InlineData(0f, 0f, -0.5f, 3f, 0.2f, -0.45f, 0.25f, 0.82f)] // hands at the belly
    [InlineData(0f, 0f, -0.5f, 3f, 0.2f, -0.45f, 0.25f, 0f)]
    [InlineData(0f, 0f, -0.5f, 3f, 0.2f, -0.35f, 0.35f, 0.82f)] // forearm forward, a full-length arm
    [InlineData(0f, 0f, -0.5f, 3f, 0.1f, -0.35f, 0.2f, 0f)] // hand at the chest
    [InlineData(0f, 0f, -0.5f, 3f, 0f, -0.043f, 0.256f, 0f)] // hand at the face, on the line of sight
    public void AHandNotReaching_DoesNotArm(
        float headPitch,
        float tx,
        float ty,
        float tz,
        float hx,
        float hy,
        float hz,
        float learned
    ) =>
        Assert.False(
            Arms451(
                headPitch,
                Eye451 + new Vector3(hx, hy, hz),
                Eye451 + new Vector3(tx, ty, tz),
                learned
            )
        );

    [Theory]
    // Hands that stay on the body while the head pitches about the neck to look at a friend below: head pitch, how
    // far down the friend is, the hand from the level eye. No arm learned yet, the loosest gate.
    [InlineData(45f, 45f, 0.2f, -0.45f, 0.25f)] // belly, to the side
    [InlineData(60f, 45f, 0.2f, -0.45f, 0.25f)]
    [InlineData(45f, 65f, 0.05f, -0.45f, 0.25f)] // belly, centred under the eyes
    [InlineData(45f, 45f, 0.1f, -0.55f, 0.2f)] // belt
    [InlineData(60f, 65f, 0.1f, -0.55f, 0.2f)]
    [InlineData(60f, 45f, 0.1f, -0.35f, 0.2f)] // chest
    [InlineData(60f, 65f, 0.05f, -0.3f, 0.2f)]
    public void HandsOnTheBody_LookingDownAtAFriend_DoNotArm(
        float headPitch,
        float friendDown,
        float hx,
        float hy,
        float hz
    )
    {
        var rot = UnityQuat.Euler(headPitch, 0f, 0f);
        var neck = Eye451 + BodySlotLayout.NeckFromHead;
        var eye = neck - UnityQuat.Rotate(rot, BodySlotLayout.NeckFromHead);
        Assert.False(
            Arms451(
                ReachOut.Shoulder(neck, 0f, false),
                eye,
                Eye451 + new Vector3(hx, hy, hz),
                eye + Down451(friendDown) * 3f,
                0f
            )
        );
    }

    [Theory]
    // Kept on purpose (#451, the owner's decision): an open hand hanging at the side points at a friend climbing
    // almost straight below, since a straight arm down to them is a hanging arm, and a squeeze helps them up. Head
    // pitch, how far down the friend is, the hand from the level eye, the learned arm (0: none yet).
    [InlineData(45f, 84f, 0.25f, -0.75f, 0f, 0f)]
    [InlineData(60f, 84f, 0.25f, -0.75f, 0f, 0.82f)]
    [InlineData(45f, 65f, 0.22f, -0.72f, 0.1f, 0f)]
    [InlineData(60f, 65f, 0.22f, -0.72f, 0.1f, 0.82f)]
    public void AHandHangingOverAFriendBelow_Arms(
        float headPitch,
        float friendDown,
        float hx,
        float hy,
        float hz,
        float learned
    )
    {
        var rot = UnityQuat.Euler(headPitch, 0f, 0f);
        var neck = Eye451 + BodySlotLayout.NeckFromHead;
        var eye = neck - UnityQuat.Rotate(rot, BodySlotLayout.NeckFromHead);
        Assert.True(
            Arms451(
                ReachOut.Shoulder(neck, 0f, false),
                eye,
                Eye451 + new Vector3(hx, hy, hz),
                eye + Down451(friendDown) * 3f,
                learned
            )
        );
    }

    [Fact]
    public void TheLipStepsRest_AtTheSideArms_AtTheChestDoesNot()
    {
        // dummy.vr.451 at the lip: the head pitched 60 degrees, the dummy's hand 84 degrees under the eye, the arm
        // taught to its clamp. A rest at the side arms there, so every pose after it was a kept pick; the step rests
        // at the chest (SelfTestRunner.RealArmRest: 0.1 m right, 0.3 m under, 0.15 m ahead of the eye).
        var target = Eye451 + Down451(84f) * (2.5f / Rig451);
        Assert.True(Arms451(60f, Eye451 + new Vector3(0.25f, -0.75f, 0f), target, 0.82f));
        Assert.False(Arms451(60f, Eye451 + new Vector3(0.1f, -0.3f, 0.15f), target, 0.82f));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.82f)]
    public void TheStepsPoses_KeepTheirVerdicts(float learned)
    {
        // The self-test steps pose on the gate's own shoulder line (SelfTestRunner.MpReachOut.ReachOutPose).
        var target = Eye451 + new Vector3(0f, -0.5f, 3f);
        var shoulder = ReachOut.Shoulder(Eye451 + BodySlotLayout.NeckFromHead, 0f, false);
        var to = Vector3.Normalize(target - shoulder);
        float arm = ReachOut.Arm(learned);
        Assert.True(Arms451(shoulder, Eye451, shoulder + to * (0.95f * arm), target, learned));
        float halfBent = ReachOut.DefaultStretch - ReachOut.StretchExit;
        Assert.False(Arms451(shoulder, Eye451, shoulder + to * (halfBent * arm), target, learned));
        var off = Vector3.Transform(
            to,
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4f)
        );
        Assert.False(Arms451(shoulder, Eye451, shoulder + off * (0.95f * arm), target, learned));
    }

    [Fact]
    public void AimDegrees_TheEyeLineNeedsTheHandOutFromTheFace()
    {
        var target = Eye451 + new Vector3(0f, -0.5f, 3f);
        var to = Vector3.Normalize(target - Eye451);
        var shoulder = ReachOut.Shoulder(Eye451 + BodySlotLayout.NeckFromHead, 0f, false);
        Assert.True(ReachOut.AimDegrees(shoulder, Eye451, Eye451 + to * 0.6f, target) < 1f);
        var atFace = Eye451 + to * (ReachOut.EyeLineMin - 0.05f);
        TestUtil.Near(
            ReachOut.AimDegrees(shoulder, atFace, target),
            ReachOut.AimDegrees(shoulder, Eye451, atFace, target)
        );
    }
}
