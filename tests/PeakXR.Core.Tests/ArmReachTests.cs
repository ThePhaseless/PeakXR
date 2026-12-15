namespace PeakXR.Core.Tests;

public class ArmReachTests
{
    // The scout: upper arm 0.394 m, forearm 0.211 m (vr.45 run 28).
    const float Avatar = 0.605f;
    static float Bent => Avatar * ArmReach.BentReach;

    [Fact]
    public void WithinTheKnee_HandStaysOnTheController()
    {
        foreach (float player in new[] { 0f, 0.7f, 0.9f, 2f })
        foreach (float d in new[] { 0f, 0.1f, 0.2f, 0.3f })
            TestUtil.Near(d, ArmReach.Map(d, Avatar, player));
    }

    [Fact]
    public void NeverPastTheBentReach()
    {
        foreach (float player in new[] { 0f, 0.7f, 0.86f, 1.2f, 5f })
            for (float d = 0f; d < 2f; d += 0.01f)
                Assert.True(
                    ArmReach.Map(d, Avatar, player) <= Bent + 1e-5f,
                    $"d {d} player {player}"
                );
    }

    [Fact]
    public void PlayersFullReach_IsTheAvatarsFullReach()
    {
        // Run 28: the leaned shoulders sat 0.86 m from the controllers.
        TestUtil.Near(Bent, ArmReach.Map(0.86f, Avatar, 0.86f), 1e-4f);
        TestUtil.Near(Bent, ArmReach.Map(1.5f, Avatar, 0.86f), 1e-4f);
    }

    [Fact]
    public void Monotone_AndSmooth()
    {
        foreach (float player in new[] { 0f, 0.65f, 0.8f, 0.86f, 1.0f, 1.15f, 3f })
        {
            float last = 0f;
            float lastSlope = 1f;
            const float step = 0.001f;
            for (float d = step; d < 1.6f; d += step)
            {
                float m = ArmReach.Map(d, Avatar, player);
                float slope = (m - last) / step;
                Assert.True(slope >= -1e-3f, $"falls at d {d} player {player}");
                Assert.True(
                    slope <= 1.001f,
                    $"steeper than the controller at d {d} player {player}"
                );
                // C1: no visible jerk where the compression starts or ends.
                Assert.True(MathF.Abs(slope - lastSlope) < 0.05f, $"kink at d {d} player {player}");
                last = m;
                lastSlope = slope;
            }
        }
    }

    [Fact]
    public void Target_LiesOnTheShoulderControllerLine()
    {
        var shoulder = new Vector3(0.2f, 1.1f, 0f);
        var controller = shoulder + new Vector3(0.1f, -0.2f, 0.8f);
        var t = ArmReach.Target(shoulder, controller, Avatar, 0.9f);
        float d = Vector3.Distance(shoulder, controller);
        TestUtil.Near(ArmReach.Map(d, Avatar, 0.9f), Vector3.Distance(shoulder, t));
        TestUtil.Near(
            Vector3.Normalize(controller - shoulder),
            Vector3.Normalize(t - shoulder),
            1e-4f
        );
    }

    [Fact]
    public void PlayerReach_IsWhereTheMapReachesTheBentArm()
    {
        foreach (float player in new[] { 0f, 0.72f, 0.86f, 5f })
        {
            float p = ArmReach.PlayerReach(Avatar, player);
            TestUtil.Near(Bent, ArmReach.Map(p, Avatar, player), 1e-4f);
            Assert.True(ArmReach.Map(p - 0.02f, Avatar, player) < Bent, $"player {player}");
        }
        TestUtil.Near(Bent * ArmReach.MinPlayer, ArmReach.PlayerReach(Avatar, 0f));
        TestUtil.Near(0.72f, ArmReach.PlayerReach(Avatar, 0.72f));
        TestUtil.Near(Bent * ArmReach.MaxPlayer, ArmReach.PlayerReach(Avatar, 5f));
    }

    [Fact]
    public void GhostReach_MappedHandReachesThePlayersReach_HeldHandTheArm()
    {
        // Run 17 (rig x1.095): a resting empty hand 0.72 m from the shoulder, past the bare arm, within the player's.
        TestUtil.Near(0.72f, ArmReach.GhostReach(Avatar, 0.72f, 1f));
        TestUtil.Near(Avatar, ArmReach.GhostReach(Avatar, 0.72f, 0f));
        TestUtil.Near((Avatar + 0.72f) * 0.5f, ArmReach.GhostReach(Avatar, 0.72f, 0.5f));
        TestUtil.Near(Avatar, ArmReach.GhostReach(Avatar, 0.72f, float.NaN));
    }

    [Fact]
    public void Target_CloseHandUnchanged()
    {
        var shoulder = new Vector3(0.2f, 1.1f, 0f);
        var controller = shoulder + new Vector3(0f, -0.1f, 0.3f);
        TestUtil.Near(controller, ArmReach.Target(shoulder, controller, Avatar, 0.9f));
    }

    const float Tick = 1f / 50f;

    static void Hold(ReachLearner l, float d, float seconds, float rise = 0f, bool valid = true)
    {
        for (float t = 0f; t < seconds; t += Tick)
            l.Sample(d, rise, Avatar, valid, Tick);
    }

    [Fact]
    public void Learner_KeepsTheLongestHeldReach()
    {
        var l = new ReachLearner();
        Hold(l, 0.7f, 0.5f);
        Hold(l, 0.5f, 0.5f);
        TestUtil.Near(0.7f, l.Reach);
        Hold(l, 0.86f, 0.5f);
        TestUtil.Near(0.86f, l.Reach);
    }

    [Fact]
    public void Learner_Rescale_KeepsTheReachInNewUnits()
    {
        var l = new ReachLearner();
        Hold(l, 0.7f, 0.5f);
        l.Rescale(1.1f);
        TestUtil.Near(0.77f, l.Reach);
        l.Rescale(0f);
        Assert.Equal(0f, l.Reach);
    }

    [Fact]
    public void Learner_IgnoresAOneFrameSpike()
    {
        // A warp, respawn or tracking pop: one frame under the cap, at rest (hip velocity 0).
        var l = new ReachLearner();
        Hold(l, 0.7f, 0.5f);
        l.Sample(1.05f, 0f, Avatar, true, Tick);
        Hold(l, 0.7f, 0.5f);
        TestUtil.Near(0.7f, l.Reach);
    }

    [Fact]
    public void Learner_SkipsInvalidSpans()
    {
        // The eye guard armed after a warp or takeover: a long held distance does not count.
        var l = new ReachLearner();
        Hold(l, 1.0f, 2f, valid: false);
        Assert.Equal(0f, l.Reach);
        // Nor does a run that an invalid frame interrupts before it is held.
        Hold(l, 0.9f, 0.15f);
        l.Sample(0.9f, 0f, Avatar, false, Tick);
        Hold(l, 0.9f, 0.15f);
        Assert.Equal(0f, l.Reach);
    }

    [Fact]
    public void Learner_RejectsNonFinite()
    {
        var l = new ReachLearner();
        Hold(l, 0.7f, 0.5f);
        Hold(l, float.NaN, 0.5f);
        Hold(l, float.PositiveInfinity, 0.5f);
        Hold(l, 0.8f, 0.5f, rise: float.NaN);
        for (int i = 0; i < 30; i++)
            l.Sample(0.8f, 0f, Avatar, true, float.NaN);
        TestUtil.Near(0.7f, l.Reach);
        Assert.True(float.IsFinite(ArmReach.Map(0.8f, Avatar, float.NaN)));
    }

    [Fact]
    public void Learner_IgnoresOverheadReach()
    {
        // The scout's shoulder sits 0.47 m under the eyes: a hand overhead is ~1 m from it.
        var l = new ReachLearner();
        Hold(l, 0.95f, 1f, rise: 0.8f);
        Assert.Equal(0f, l.Reach);
        Hold(l, 0.8f, 0.5f, rise: 0.2f);
        TestUtil.Near(0.8f, l.Reach);
    }

    [Fact]
    public void BeforeLearning_CloseHandsExactAndFarOnesWithinReach()
    {
        Assert.Equal(0f, new ReachLearner().Reach);
        TestUtil.Near(0.3f, ArmReach.Map(0.3f, Avatar, 0f));
        Assert.True(ArmReach.Map(0.86f, Avatar, 0f) <= Bent + 1e-5f);
    }

    [Fact]
    public void Weight_DropsAtOnceOnGrab()
    {
        // The item is welded to the controller pose the tick it is grabbed: the hand must already be there.
        Assert.Equal(0f, ArmReach.StepWeight(1f, holding: true, upright: true, Tick));
    }

    [Fact]
    public void Weight_FadesBackInOnRelease()
    {
        float w = ArmReach.StepWeight(1f, true, true, Tick);
        float last = w;
        for (int i = 0; i < 40; i++)
        {
            w = ArmReach.StepWeight(w, false, true, Tick);
            Assert.True(w - last <= Tick / ArmReach.FadeSeconds + 1e-6f, "release snapped");
            last = w;
        }
        Assert.Equal(1f, w);
    }

    [Fact]
    public void Weight_FadesOutWhenNotUpright()
    {
        float w = ArmReach.StepWeight(1f, false, false, Tick);
        TestUtil.Near(1f - Tick / ArmReach.FadeSeconds, w);
    }

    [Fact]
    public void ShiftWeight_FadesOutOverAGrab()
    {
        // #199: a grab behind the back dropped the shift 0.32-0.35 m in one tick; it fades with the item riding the hand.
        TestUtil.Near(
            1f - Tick / ArmReach.FadeSeconds,
            ArmReach.StepShiftWeight(1f, holding: true, upright: true, Tick)
        );
        float w = 1f;
        int ticks = 0;
        while (w > 0f && ticks < 100)
        {
            w = ArmReach.StepShiftWeight(w, true, true, Tick);
            ticks++;
        }
        Assert.InRange(ticks, ArmReach.FadeSeconds / Tick - 1f, ArmReach.FadeSeconds / Tick + 1f);
    }

    [Fact]
    public void ShiftWeight_FadesBackInOnRelease_AndOutWhenNotUpright()
    {
        TestUtil.Near(Tick / ArmReach.FadeSeconds, ArmReach.StepShiftWeight(0f, false, true, Tick));
        TestUtil.Near(
            1f - Tick / ArmReach.FadeSeconds,
            ArmReach.StepShiftWeight(1f, false, false, Tick)
        );
    }

    [Fact]
    public void Learner_ResetForgetsTheReach()
    {
        // A world-scale change: the reach was learned in the old world units.
        var l = new ReachLearner();
        Hold(l, 0.7f, 0.5f);
        l.Reset();
        Assert.Equal(0f, l.Reach);
        Hold(l, 0.6f, 0.5f);
        TestUtil.Near(0.6f, l.Reach);
    }

    // The drawn arm (DrawnHands) stretches about its shoulder so the drawn hand meets the controller in normal reach.
    // Run log 2026-10-28: a held hand's controller 0.70 m from the scout's shoulder, its arm 0.60 m (ghost 0.13 m).

    [Fact]
    public void DrawnStretch_NoneWhileTheHandIsOnTheController()
    {
        Assert.Equal(1f, ArmReach.DrawnStretch(0.4f, 0.4f, Avatar, 1f));
        // A controller nearer the shoulder than the hand never shrinks the arm.
        Assert.Equal(1f, ArmReach.DrawnStretch(0.5f, 0.3f, Avatar, 1f));
    }

    [Fact]
    public void DrawnStretch_PutsTheDrawnHandOnTheController()
    {
        // The reach map holds the hand at the bent reach while the controller is 0.77 m out (hands at eye level).
        float k = ArmReach.DrawnStretch(Bent, 0.77f, Avatar, 1f);
        TestUtil.Near(0.77f, Bent * k, 1e-4f);
        // The held hand's arm locked straight at 0.60 m, its controller at 0.70 m.
        TestUtil.Near(0.70f, 0.60f * ArmReach.DrawnStretch(0.60f, 0.70f, Avatar, 1f), 1e-4f);
    }

    [Fact]
    public void DrawnStretch_StopsAtTheDrawnReach()
    {
        float reach = ArmReach.DrawnReach(Avatar);
        TestUtil.Near(Avatar * ArmReach.MaxDrawnStretch, reach);
        TestUtil.Near(reach, Avatar * ArmReach.DrawnStretch(Avatar, 1.4f, Avatar, 1f), 1e-4f);
        // A hand that lags close to the shoulder is not blown up past the stretch limit.
        Assert.Equal(ArmReach.MaxDrawnStretch, ArmReach.DrawnStretch(0.1f, 0.8f, Avatar, 1f));
    }

    [Fact]
    public void DrawnStretch_FadesWithTheArmWeight_AndIgnoresBadInput()
    {
        TestUtil.Near(1f, ArmReach.DrawnStretch(0.5f, 0.7f, Avatar, 0f));
        TestUtil.Near(1.2f, ArmReach.DrawnStretch(0.5f, 0.7f, Avatar, 0.5f), 1e-4f);
        Assert.Equal(1f, ArmReach.DrawnStretch(0f, 0.7f, Avatar, 1f));
        Assert.Equal(1f, ArmReach.DrawnStretch(float.NaN, 0.7f, Avatar, 1f));
        Assert.Equal(1f, ArmReach.DrawnStretch(0.5f, float.NaN, Avatar, 1f));
    }

    /// <summary>The elbow's bend on the scout's bones drawn <paramref name="longer"/>, degrees (0 straight).</summary>
    static float Bend(float chord, float longer)
    {
        const float Upper = 0.394f;
        const float Fore = Avatar - Upper;
        float d = chord / longer * Avatar;
        float cos = (d * d - Upper * Upper - Fore * Fore) / (2f * Upper * Fore);
        return MathF.Acos(Math.Clamp(cos, -1f, 1f)) * 180f / MathF.PI;
    }

    [Fact]
    public void HeldBones_KeepAnEmptyHandsBend_OnAnArmTooShortForItsItem()
    {
        // vr.501 at the self-test's home scale: the item 0.621-0.655 m off the shoulder, the arm 0.605 m.
        foreach (float stretch in new[] { 1f, 0.621f / Avatar, 0.655f / Avatar })
        {
            Assert.InRange(Bend(1f, ArmReach.HeldBones(1f, stretch)), 25f, 35f);
            // The longer bones are 3 percent: 1.2 cm on the upper arm, 0.6 cm on the forearm.
            Assert.InRange(ArmReach.HeldBones(1f, stretch), 1f, 1.032f);
        }
    }

    [Fact]
    public void HeldBones_AreTheGamesOwn_OnABentArmAndAtFullStretch()
    {
        foreach (float chord in new[] { 0f, 0.5f, ArmReach.HeldKnee, float.NaN })
            TestUtil.Near(1f, ArmReach.HeldBones(chord, 1f));
        TestUtil.Near(1f, ArmReach.HeldBones(1f, ArmReach.MaxDrawnStretch));
    }

    /// <summary>No jump of the elbow: the bend opens steadily as the hand goes out, and over the far reach too.</summary>
    [Fact]
    public void HeldBones_OpenTheElbowSteadily()
    {
        float last = Bend(0.9f, 1f);
        for (float chord = 0.9f; chord <= 1f; chord += 0.001f)
        {
            float bend = Bend(chord, ArmReach.HeldBones(chord, 1f));
            Assert.InRange(bend, last - 1f, last + 0.01f);
            last = bend;
        }
        float bones = ArmReach.HeldBones(1f, 1f);
        for (float stretch = 1f; stretch <= ArmReach.MaxDrawnStretch; stretch += 0.005f)
        {
            float next = ArmReach.HeldBones(1f, stretch);
            Assert.InRange(next, bones - 0.001f, bones);
            bones = next;
        }
    }

    [Fact]
    public void GhostReach_NeverInsideTheDrawnReach()
    {
        // The ghost shows only where the drawn hand cannot follow, mapped or held.
        float drawn = ArmReach.DrawnReach(Avatar);
        TestUtil.Near(drawn, ArmReach.DrawnGhostReach(Avatar, 0.72f, 0f));
        TestUtil.Near(drawn, ArmReach.DrawnGhostReach(Avatar, 0.72f, 1f));
        // A learned reach past the drawn one keeps the old, later ghost.
        TestUtil.Near(1.0f, ArmReach.DrawnGhostReach(Avatar, 1.0f, 1f));
    }

    [Fact]
    public void HeldShift_PutsTheItemOnAControllerTheArmCannotReach()
    {
        // #23: a controller 0.72 m out from the shoulder, the arm 0.605 m: the item rides 0.115 m past the hand, on
        // the shoulder-to-controller line.
        var shoulder = new Vector3(0f, 1.4f, 0f);
        var bone = shoulder + new Vector3(0f, 0f, 0.72f);
        TestUtil.Near(
            new Vector3(0f, 0f, 0.72f - Avatar),
            ArmReach.HeldShift(shoulder, bone, Avatar),
            1e-5f
        );
    }

    [Fact]
    public void HeldShift_NoneWithinReach_AndNoFurtherThanTheDrawnArm()
    {
        var shoulder = Vector3.Zero;
        Assert.Equal(
            Vector3.Zero,
            ArmReach.HeldShift(shoulder, new Vector3(0.3f, 0.2f, 0f), Avatar)
        );
        var far = ArmReach.HeldShift(shoulder, new Vector3(2f, 0f, 0f), Avatar);
        TestUtil.Near(ArmReach.DrawnReach(Avatar) - Avatar, far.Length(), 1e-5f);
        Assert.Equal(Vector3.Zero, ArmReach.HeldShift(shoulder, shoulder, Avatar));
    }

    [Fact]
    public void AnchorMoved_OnlyPastTwoMillimetres()
    {
        // #23: each anchor write may rebuild the joint's frame, so a hand held still writes nothing.
        Assert.False(ArmReach.AnchorMoved(Vector3.Zero, new Vector3(0.0015f, 0f, 0f)));
        Assert.True(ArmReach.AnchorMoved(Vector3.Zero, new Vector3(0f, 0.0025f, 0f)));
    }

    [Fact]
    public void HeldShiftWeight_EasesAcrossATwoHandHold()
    {
        // Joined: the shift fades out as the two-hand pose fades in, not in one tick.
        Assert.Equal(1f, ArmReach.HeldShiftWeight(true, 0f, true, 1f));
        Assert.Equal(0.75f, ArmReach.HeldShiftWeight(true, 0.25f, true, 1f));
        Assert.Equal(0f, ArmReach.HeldShiftWeight(true, 1f, true, 1f));
        // Let go: it comes back with the handoff ease.
        Assert.Equal(0.4f, ArmReach.HeldShiftWeight(false, 0f, false, 0.4f));
        // Two hands held but not joined (an aimed launcher): none, as before.
        Assert.Equal(0f, ArmReach.HeldShiftWeight(false, 0f, true, 1f));
    }

    [Fact]
    public void HeldShiftWeight_EasesOutWhileTheItemHandHoldsTheWorld()
    {
        // The item hand anchored on a handle, rope or vine is drawn on its ragdoll hand: the item comes back onto it.
        Assert.Equal(1f, ArmReach.HeldShiftWeight(false, 0f, false, 1f, 0f));
        Assert.Equal(0.75f, ArmReach.HeldShiftWeight(false, 0f, false, 1f, 0.25f));
        Assert.Equal(0f, ArmReach.HeldShiftWeight(false, 0f, false, 1f, 1f));
        Assert.Equal(0f, ArmReach.HeldShiftWeight(true, 0f, true, 1f, 1f));
    }

    [Theory]
    // Empty hand, no grip: drawn at its controller.
    [InlineData(false, false, false, true, false, false)]
    // The world holds it (a wall, rope, vine, handle, piton, a carried friend).
    [InlineData(false, false, false, true, true, true)]
    // Both hands on the item.
    [InlineData(true, true, true, true, false, true)]
    // The item alone in our frame: it stretches to the item's grip.
    [InlineData(true, false, true, true, false, false)]
    // Avatar.ItemsFollowHand off (the game's frame): the game's two-hand weld holds both hands on the item.
    [InlineData(true, false, false, true, false, true)]
    // ... but not the left hand of a right-hand-only item, which the game leaves free.
    [InlineData(true, false, false, false, false, false)]
    public void DrawnOnRagdoll_StaysWhereTheHoldPutsTheHand(
        bool item,
        bool twoHand,
        bool ourFrame,
        bool gameWelds,
        bool world,
        bool expected
    ) => Assert.Equal(expected, ArmReach.DrawnOnRagdoll(item, twoHand, ourFrame, gameWelds, world));

    // The stretch keeps the ragdoll arm's direction; a free carry's arm can point away from the item it holds (#23).

    [Fact]
    public void DrawnNudge_PutsANearHandOnItsTarget()
    {
        var hand = new Vector3(0.1f, 1f, 0.5f);
        var target = hand + new Vector3(0.03f, -0.02f, 0f);
        TestUtil.Near(target - hand, ArmReach.DrawnNudge(hand, target, 1f, out float miss));
        TestUtil.Near(0f, miss);
    }

    [Fact]
    public void DrawnNudge_MovesAtMostItsLimitAndReportsTheRest()
    {
        var hand = new Vector3(0f, 1f, 0f);
        var target = hand + new Vector3(0f, 0f, 0.2f);
        var nudge = ArmReach.DrawnNudge(hand, target, 1f, out float miss);
        TestUtil.Near(new Vector3(0f, 0f, ArmReach.MaxDrawnNudge), nudge);
        TestUtil.Near(0.2f - ArmReach.MaxDrawnNudge, miss);
    }

    [Fact]
    public void DrawnNudge_EasesInWithTheArms()
    {
        var hand = Vector3.Zero;
        var target = new Vector3(0.04f, 0f, 0f);
        TestUtil.Near(
            new Vector3(0.02f, 0f, 0f),
            ArmReach.DrawnNudge(hand, target, 0.5f, out float miss)
        );
        TestUtil.Near(0.02f, miss);
        TestUtil.Near(Vector3.Zero, ArmReach.DrawnNudge(hand, target, 0f, out _));
        TestUtil.Near(Vector3.Zero, ArmReach.DrawnNudge(hand, hand, 1f, out float none));
        TestUtil.Near(0f, none);
    }

    // AnchorRideOut: the anchor is in the hand body's frame, 0.33 world metres a local unit, 60 Hz physics.
    const float RideScale = 0.33f;
    const float PhysicsTick = 1f / 60f;
    static readonly Vector3 Out = new(0.79f, 0f, 0f);

    static float WorldStep(Vector3 from, Vector3 to) => Vector3.Distance(from, to) * RideScale;

    [Fact]
    public void AnchorRideOut_HeldBack_RidesNoFartherOut_ButComesBackIn()
    {
        var ride = new AnchorRideOut();
        var current = new Vector3(0.3f, 0f, 0f);
        TestUtil.Near(
            current,
            ride.Next(current, new Vector3(0.9f, 0f, 0f), true, RideScale, PhysicsTick)
        );
        Assert.True(ride.Easing);
        // Back in along the way it went, one skin of world a tick: in one step, the anchor closed a 0.24 m gap
        // between hand and item through the joint and threw the body (#393).
        var shorter = new Vector3(0.1f, 0.1f, 0f);
        int ticks = 0;
        while (
            Vector3.Distance(current, new Vector3(MathF.Sqrt(0.02f), 0f, 0f)) > 1e-5f && ticks < 100
        )
        {
            var next = ride.Next(current, shorter, true, RideScale, PhysicsTick);
            Assert.True(WorldStep(current, next) <= AnchorRideOut.Step + 1e-6f, $"tick {ticks}");
            Assert.Equal(0f, next.Y);
            current = next;
            ticks++;
        }
        TestUtil.Near(new Vector3(MathF.Sqrt(0.02f), 0f, 0f), current);
        Assert.Equal(
            (int)MathF.Ceiling((0.3f - MathF.Sqrt(0.02f)) * RideScale / AnchorRideOut.Step),
            ticks
        );
        Assert.True(ride.Easing);
        TestUtil.Near(
            Vector3.Zero,
            ride.Next(Vector3.Zero, new Vector3(0.9f, 0f, 0f), true, RideScale, PhysicsTick)
        );
        Assert.True(ride.Easing);
    }

    [Fact]
    public void AnchorRideOut_AfterAHeldBackClamp_StepsOutOneSkinOfWorldPerTick()
    {
        // #295 b34 d1 case 4: held back at the weld, then the whole 0.26 m shift reads clear on one tick.
        var ride = new AnchorRideOut();
        var current = ride.Next(Vector3.Zero, Out, true, RideScale, PhysicsTick);
        TestUtil.Near(Vector3.Zero, current);
        int ticks = 0;
        while (current != Out && ticks < 100)
        {
            var next = ride.Next(current, Out, false, RideScale, PhysicsTick);
            ticks++;
            Assert.True(WorldStep(current, next) <= AnchorRideOut.Step + 1e-6f, $"tick {ticks}");
            bool arrived = next == Out;
            Assert.Equal(!(arrived && ticks * PhysicsTick >= AnchorRideOut.Quiet), ride.Easing);
            current = next;
        }
        int expected = (int)MathF.Ceiling(Out.X * RideScale / AnchorRideOut.Step);
        Assert.InRange(ticks, expected - 1, expected + 1);
        Assert.False(ride.Easing);
    }

    [Fact]
    public void AnchorRideOut_AfterAClamp_ATurnedShiftMovesOneSkinATick()
    {
        var ride = new AnchorRideOut();
        var current = ride.Next(
            new Vector3(0.6f, 0f, 0f),
            new Vector3(0.9f, 0f, 0f),
            true,
            RideScale,
            PhysicsTick
        );
        var want = new Vector3(0f, 0.6f, 0f);
        int ticks = 0;
        while (current != want && ticks < 100)
        {
            var next = ride.Next(current, want, false, RideScale, PhysicsTick);
            ticks++;
            Assert.True(WorldStep(current, next) <= AnchorRideOut.Step + 1e-6f, $"tick {ticks}");
            current = next;
        }
        Assert.Equal(want, current);
        Assert.True(ticks > 1);
    }

    [Fact]
    public void AnchorRideOut_AfterBegin_AClearWeldStepsOutOneSkinATick()
    {
        var ride = new AnchorRideOut();
        ride.Begin();
        var next = ride.Next(Vector3.Zero, Out, false, RideScale, PhysicsTick);
        TestUtil.Near(new Vector3(AnchorRideOut.Step / RideScale, 0f, 0f), next, 1e-5f);
    }

    [Fact]
    public void AnchorRideOut_AfterBegin_AShiftThatShowsATickLateIsStillEased()
    {
        // #295 b34 e2: a weld's shift reads 0 on its first tick and 0.27 m on the next.
        var ride = new AnchorRideOut();
        ride.Begin();
        TestUtil.Near(
            Vector3.Zero,
            ride.Next(Vector3.Zero, Vector3.Zero, false, RideScale, PhysicsTick)
        );
        Assert.True(ride.Easing);
        var next = ride.Next(
            Vector3.Zero,
            new Vector3(0.824f, 0f, 0f),
            false,
            RideScale,
            PhysicsTick
        );
        TestUtil.Near(AnchorRideOut.Step / RideScale, next.Length(), 1e-5f);
    }

    [Fact]
    public void AnchorRideOut_WhileEasing_ComesInOneSkinATickToo()
    {
        var ride = new AnchorRideOut();
        ride.Begin();
        TestUtil.Near(
            new Vector3(0.5f - AnchorRideOut.Step / RideScale, 0f, 0f),
            ride.Next(new Vector3(0.5f, 0f, 0f), Vector3.Zero, false, RideScale, PhysicsTick),
            1e-5f
        );
    }

    [Fact]
    public void AnchorRideOut_WithoutAnEase_GoesStraightToTheShift()
    {
        var ride = new AnchorRideOut();
        Assert.Equal(Out, ride.Next(Vector3.Zero, Out, false, RideScale, PhysicsTick));
    }

    [Fact]
    public void AnchorRideOut_OnceArrivedAndQuiet_ALaterJumpIsNotEased()
    {
        var ride = new AnchorRideOut();
        ride.Begin();
        int ticks = 0;
        while (ride.Easing && ticks < 100)
        {
            Assert.Equal(Out, ride.Next(Out, Out, false, RideScale, PhysicsTick));
            ticks++;
        }
        int expected = (int)MathF.Ceiling(AnchorRideOut.Quiet / PhysicsTick);
        Assert.InRange(ticks, expected - 1, expected + 1);
        Assert.Equal(2f * Out, ride.Next(Out, 2f * Out, false, RideScale, PhysicsTick));
    }

    [Fact]
    public void AnchorRideOut_ACatchUpRejoinAtItsPlace_GoesStraightToTheShift_UntilHeldBack()
    {
        // #295 b34 e2: eased, a catch-up rejoin pulled a lit torch 0.27 m off the fuse.
        var ride = new AnchorRideOut();
        ride.Begin();
        ride.Rejoined(heldBack: false, itemGap: 0.002f, rejoin: 0.1f);
        Assert.False(ride.Easing);
        var want = new Vector3(0.824f, 0f, 0f);
        Assert.Equal(want, ride.Next(Vector3.Zero, want, false, RideScale, PhysicsTick));

        var current = new Vector3(0.3f, 0f, 0f);
        var far = new Vector3(0.9f, 0f, 0f);
        TestUtil.Near(current, ride.Next(current, far, true, RideScale, PhysicsTick));
        Assert.True(ride.Easing);
        var next = ride.Next(current, far, false, RideScale, PhysicsTick);
        TestUtil.Near(AnchorRideOut.Step / RideScale, Vector3.Distance(current, next), 1e-5f);
    }

    [Fact]
    public void AnchorRideOut_ARejoinHeldBackOrAwayFromItsPlace_StillEases()
    {
        // #295 b34 d1 t52.995: a box starting in a slab reads clear with the item 0.4 m short of its place.
        var ride = new AnchorRideOut();
        ride.Begin();
        ride.Rejoined(false, 0.403f, 0.1f);
        Assert.True(ride.Easing);
        var next = ride.Next(Vector3.Zero, Out, false, RideScale, PhysicsTick);
        TestUtil.Near(AnchorRideOut.Step / RideScale, next.Length(), 1e-5f);

        ride = new AnchorRideOut();
        ride.Begin();
        ride.Rejoined(true, 0.002f, 0.1f);
        Assert.True(ride.Easing);

        ride = new AnchorRideOut();
        ride.Begin();
        ride.Rejoined(false, 0.1f, 0.1f);
        Assert.True(ride.Easing);
    }

    [Fact]
    public void AnchorRideOut_ARejoinThatRodeItsGap_KeepsEasing()
    {
        // #393: a rejoin welds the item where it lies off the hand; going straight to the shift pulled a 0.41 m gap closed
        // in one solve. Ridden by no more than a step, it goes straight there as before.
        var ride = new AnchorRideOut();
        ride.Begin();
        ride.Rejoined(heldBack: false, itemGap: 0.002f, rejoin: 0.1f, ridden: 0.41f);
        Assert.True(ride.Easing);
        var current = new Vector3(0.41f / RideScale, 0f, 0f);
        var next = ride.Next(current, Out, false, RideScale, PhysicsTick);
        Assert.True(WorldStep(current, next) <= AnchorRideOut.Step + 1e-6f);

        ride = new AnchorRideOut();
        ride.Begin();
        ride.Rejoined(heldBack: false, itemGap: 0.002f, rejoin: 0.1f, ridden: AnchorRideOut.Step);
        Assert.False(ride.Easing);
    }

    // #289, b56: a stance step unbends the leaning spine and the ragdoll torso trails it, so the real shoulder stands
    // 0.134 m ahead of the animated one while the arm is solved. All hip-relative.
    static readonly Vector3 AnimatedShoulder = new(0.12f, 0.5f, -0.02f);
    static readonly Vector3 RealShoulder = AnimatedShoulder + new Vector3(0.019f, -0.01f, 0.134f);
    static readonly Vector3 HeldHand = new(0.05f, 0.45f, 0.35f);

    [Fact]
    public void ShoulderLag_OffTheIkTarget_TheRealArmLandsOnIt()
    {
        var lag = ArmReach.ShoulderLag(AnimatedShoulder, RealShoulder, 1f);
        // The solved arm, turned the same way on the real shoulder (the game's rotation drive).
        var arm = HeldHand - lag - AnimatedShoulder;
        TestUtil.Near(HeldHand, RealShoulder + arm, 1e-6f);
        // Unaimed, it misses by the whole lag: over vr.628's 0.12 m.
        Assert.True(
            Vector3.Distance(HeldHand, RealShoulder + (HeldHand - AnimatedShoulder)) > 0.12f
        );
        // The real arm's own reach is asked, no more.
        TestUtil.Near(Vector3.Distance(HeldHand, RealShoulder), arm.Length(), 1e-6f);
    }

    [Fact]
    public void ShoulderLag_OnTheSolvedBones_TheGamePullsTheHandToTheSameTarget()
    {
        // The position drive pulls the hand to the hip plus the solved hand's offset: it must agree with the rotations.
        var lag = ArmReach.ShoulderLag(AnimatedShoulder, RealShoulder, 1f);
        var solvedHand = AnimatedShoulder + (HeldHand - lag - AnimatedShoulder);
        TestUtil.Near(HeldHand, solvedHand + lag, 1e-6f);
    }

    [Fact]
    public void ShoulderLag_FadesWithTheHold()
    {
        Assert.Equal(Vector3.Zero, ArmReach.ShoulderLag(AnimatedShoulder, RealShoulder, 0f));
        TestUtil.Near(
            (RealShoulder - AnimatedShoulder) * 0.5f,
            ArmReach.ShoulderLag(AnimatedShoulder, RealShoulder, 0.5f),
            1e-6f
        );
    }
}
