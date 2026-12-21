using System;
using System.Collections;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Rig;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// The reach-out MP steps (#70): an open hand stretched toward the webbed or climbing host 2.5-3.5 m away, past
/// touch range (<see cref="SocialConfig.Reach"/>) and the hand glow, arms the game's own reach
/// (<see cref="SocialHands"/> UpdateReachOut). Bots never enter <c>Character.AllCharacters</c> (Character.cs:316-324),
/// so only the two-client test can show it.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The host is helpable (CharacterGrabbing.TargetCanBeHelped, :293): asked to get webbed when not, as
    /// <see cref="MpReach"/> does. A request that fails or has no effect fails the step.</summary>
    IEnumerator ReachOutWebbed()
    {
        var c = Character.localCharacter;
        var host = Host();
        if (host != null && !CharacterGrabbing.TargetCanBeHelped(host, c))
        {
            yield return Ask(MpRequest.Web);
            if (AskFailed)
                yield break;
            yield return WaitFor(() => CharacterGrabbing.TargetCanBeHelped(host, c), 3f);
        }
        if (host == null || !CharacterGrabbing.TargetCanBeHelped(host, c))
            Fail("setup failed: the host needs no help (web request had no effect)");
    }

    /// <summary>
    /// Walks back out to about 3 m from the host and faces them: past touch range and the glow, so only the reach-out
    /// can take a grip. <c>WalkTo</c> only closes in on its goal, so the goal is a point 3 m from the host on A's side.
    /// SKIP when A ends outside 2.5-3.5 m (centre to centre).
    /// </summary>
    IEnumerator ReachOutStandOff(bool freeHands = true)
    {
        if (freeHands)
        {
            yield return FreeHands();
            if (!stepOk)
                yield break;
        }
        var c = Character.localCharacter;
        var host = Host();
        if (host == null)
        {
            SetupSkip("no host");
            yield break;
        }
        var away = c.Center - host.Center;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-4f)
            away = -host.data.lookDirection_Flat;
        away.y = 0f;
        // Up to three walks, the next turned 40 degrees either way when one ends outside the band (MP run 15b: one walk
        // stopped at 2.45 m and vr.424 skipped).
        float d = 0f;
        for (int i = 0; i < ReachOutTurns.Length; i++)
        {
            var goal =
                host.Center + Quaternion.Euler(0f, ReachOutTurns[i], 0f) * away.normalized * 3f;
            yield return MpWalkBounded(() => goal, 0.2f, 8f);
            // Judged facing them: the turn swings the body round behind the eye, up to 0.6 m farther out (b62, r2: a walk
            // that ended in the band stood 3.88 m off after it, and the step skipped).
            Face(host.Head);
            yield return Wait(0.3f);
            d = FlatDistance(c.Center, host.Center);
            if (d >= ReachOutNear && d <= ReachOutFar)
                break;
        }
        if (d < ReachOutNear || d > ReachOutFar)
            SetupSkip(
                F(
                    $"A stood {d:0.00} m from the host after the walk out, not {ReachOutNear:0.0}-{ReachOutFar:0.0} m"
                )
            );
    }

    /// <summary>The walk-out band (m, level, centre to centre): past touch range and the glow, inside the reach-out.</summary>
    const float ReachOutNear = 2.4f;

    const float ReachOutFar = 3.6f;

    static readonly float[] ReachOutTurns = { 0f, 40f, -40f };

    /// <summary>The <paramref name="left"/> hand on the reach-out's arm line toward <paramref name="world"/>, at
    /// <paramref name="stretch"/> of the arm it judges by, turned <paramref name="yawOff"/> degrees about up.</summary>
    void ReachOutPose(bool left, Vector3 world, float stretch, float yawOff = 0f)
    {
        var social = SocialHands.Instance;
        var shoulder = social.ReachOutShoulder(left);
        var to = VRRig.Instance.Origin.InverseTransformPoint(world) - shoulder;
        var dir = Quaternion.AngleAxis(yawOff, Vector3.up) * to.normalized;
        SetHand(left, shoulder + dir * (stretch * social.ReachOutArm));
    }

    /// <summary>Holds <see cref="ReachOutPose"/> for <paramref name="seconds"/>, re-read every frame, the grip open;
    /// fails when the reach-out picks anyone while <paramref name="mustNotPick"/>.</summary>
    IEnumerator ReachOutHold(
        bool left,
        Func<Vector3> world,
        float stretch,
        float seconds,
        float yawOff = 0f,
        bool mustNotPick = false
    )
    {
        Script(left).Grip = 0f;
        for (float end = Now + seconds; Now < end; )
        {
            ReachOutPose(left, world(), stretch, yawOff);
            yield return null;
            if (mustNotPick && SocialHands.Instance.ReachOutFriend(left) != null)
            {
                Fail(
                    F(
                        $"the reach-out picked the host at {stretch:0.00} stretch, {yawOff:0} deg off"
                    )
                );
                yield break;
            }
        }
    }

    /// <summary>A pick only counts for a grip after the dwell (<see cref="ReachOut.Dwell"/>): hold the pose past it.</summary>
    IEnumerator ReachOutArmed(bool left, Func<Vector3> world) =>
        ReachOutHold(left, world, 0.95f, ReachOut.Dwell + 0.1f);

    /// <summary>After a grip that must not reach: no Extension claim, no reach for 0.5 s, no catch. With
    /// <paramref name="claimed"/> the reach-out claimed the press on purpose and refused it itself (HandsFull), so only
    /// the no-reach part counts.</summary>
    IEnumerator ReachOutNoCatch(bool left, string what, bool claimed = false)
    {
        var c = Character.localCharacter;
        if (!claimed && PhysicalInteraction.HandAction(left) == GripPressAction.Extension)
        {
            Fail($"{what}: an extension took the grip");
            yield break;
        }
        for (float end = Now + 0.5f; Now < end; )
        {
            if (c.data.isReaching || c.data.sinceGrabFriend < 0.3f)
            {
                Fail($"{what}: a reach started (caught {c.data.sinceGrabFriend < 0.3f})");
                yield break;
            }
            yield return null;
        }
    }

    /// <summary>The grip opens, back to rest.</summary>
    IEnumerator ReachOutOpen(bool left)
    {
        yield return GripTo(left, 0f, 0.1f);
        yield return Wait(0.3f);
    }

    static string ReachOutState(bool left)
    {
        var social = SocialHands.Instance;
        var c = Character.localCharacter;
        var host = Host();
        bool busy = PhysicalInteraction.HandBusy(c, left, out var probe);
        string aim = "?";
        if (host != null)
        {
            var shoulder = social.ReachOutShoulder(left);
            var hand = VRInput.Hand(left).Position;
            var target = VRRig.Instance.Origin.InverseTransformPoint(host.Center);
            aim = F(
                $"{ReachOut.AimDegrees(shoulder.N(), VRInput.HeadPosition.N(), hand.N(), target.N()):0} deg off the centre, stretch {ReachOut.Stretch(shoulder.N(), hand.N(), social.ReachOutArm):0.00} of {social.ReachOutArm:0.00} m"
            );
        }
        return $"busy {busy} (probe {probe}), why {social.ReachOutWhy(left)}, picked {social.ReachOutFriend(left) != null}, {aim}";
    }

    /// <summary>vr.421-reach-out-cone: A turns 100 degrees away with the arm still on the webbed host. The pick is
    /// refused WrongAngle; a grip still starts the reach (turning back would catch), and UpdateReachLook cues
    /// WrongAngle with no catch.</summary>
    IEnumerator MpReachOutCone()
    {
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ReachOutStandOff();
        if (stepSkip != null || !stepOk)
            yield break;
        var c = Character.localCharacter;
        var host = Host();
        VRRig.Instance.RotateYaw(-100f);
        yield return Wait(0.5f);
        float off = Vector3.Angle(c.data.lookDirection, host.Center - c.Center);
        if (off <= SocialIntent.ReachConeDegrees + 5f)
        {
            SetupSkip(
                F($"the turn left the look {off:0} deg off the host, inside the cone's margin")
            );
            VRRig.Instance.RotateYaw(100f);
            yield break;
        }
        bool picked = false;
        for (float end = Now + 1f; Now < end && !picked; )
        {
            yield return ReachOutHold(false, () => host.Center, 0.95f, 0.1f);
            picked =
                SocialHands.Instance.ReachOutFriend(false) == host
                && SocialHands.Instance.ReachOutWhy(false) == DenyReason.WrongAngle;
        }
        if (!picked)
        {
            Fail("no WrongAngle pick on the host within 1 s: " + ReachOutState(false));
            VRRig.Instance.RotateYaw(100f);
            yield break;
        }
        yield return ReachOutArmed(false, () => host.Center);
        yield return GripTo(false, 1f, 0.1f);
        // After the press's own contact tick and the pre-press hover, so only UpdateReachLook's refusal counts.
        yield return Wait(0.2f);
        float mark = CueMark();
        if (PhysicalInteraction.HandAction(false) != GripPressAction.Extension)
            Fail($"the grip was not the reach-out's: {PhysicalInteraction.HandAction(false)}");
        // Polled every frame: a catch early in the wait would age past 0.3 s by its end.
        bool caught = false;
        while (
            stepOk
            && !CueLog.Capture.Fired(false, DenyReason.WrongAngle, mark, false, out _)
            && CueLog.Now < mark + 2f
        )
        {
            caught |= c.data.sinceGrabFriend < 0.3f;
            yield return null;
        }
        if (stepOk)
            yield return ExpectCue(false, DenyReason.WrongAngle, mark, false, 2f);
        if (stepOk && (caught || c.data.sinceGrabFriend < 0.3f))
            Fail("the reach caught the host while A looked away");
        var cue = cueNote;
        yield return ReachOutOpen(false);
        VRRig.Instance.RotateYaw(100f);
        if (stepOk)
            stepNote = F($"look {off:0} deg off: picked, WrongAngle; gripped: {cue}");
    }

    /// <summary>vr.422-reach-out-idle: B webbed in the look cone, but a half-bent arm, a full stretch 45 degrees off
    /// B, and a full gesture gripped before the dwell neither pick nor reach.</summary>
    IEnumerator MpReachOutIdle()
    {
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ReachOutStandOff();
        if (stepSkip != null || !stepOk)
            yield break;
        var host = Host();
        LookAtPoint(host.Center);
        // From no pick: on a short learned arm (0.63 m) the hand at rest already reads as stretched at the host, and the
        // lost pick's grace carried that pick into the half-bent hold below (armed on its first frame, ds3 dummy run).
        yield return MoveTrack(false, CarriedBack(false), 0.3f);
        yield return WaitFor(() => SocialHands.Instance.ReachOutFriend(false) == null, 2f);
        if (SocialHands.Instance.ReachOutFriend(false) != null)
        {
            SetupFailed(
                "the host stayed picked with the hand down at the side: " + ReachOutState(false)
            );
            yield break;
        }
        // The scripted thumb stays off the buttons on purpose: a neutral reach reads as a lifted thumb, and a fist
        // stopped there, at any stretch, must not be the thumbs-up every peer sees (#146; mp-check fails on any).
        try
        {
            // Short of the stretch gate by its hold margin (0.5 of the arm at the default), whatever the setting.
            yield return ReachOutHold(
                false,
                () => host.Center,
                SocialConfig.Instance.ReachOutStretch - ReachOut.StretchExit,
                0.5f,
                0f,
                true
            );
            if (!stepOk)
                yield break;
            yield return GripTo(false, 1f, 0.1f);
            yield return ReachOutNoCatch(false, "half-bent arm");
            if (!stepOk)
                yield break;
            yield return ReachOutOpen(false);

            yield return ReachOutHold(false, () => host.Center, 0.95f, 0.5f, 45f, true);
            if (!stepOk)
                yield break;
            yield return GripTo(false, 1f, 0.1f);
            yield return ReachOutNoCatch(false, "arm 45 deg off");
            if (!stepOk)
                yield break;
            yield return ReachOutOpen(false);

            // Snapped onto B and closed within 0.05 s: shorter than the dwell.
            Script(false).Grip = 0f;
            ReachOutPose(false, host.Center, 0.95f);
            yield return GripTo(false, 1f, 0.05f);
            yield return ReachOutNoCatch(false, "snap grip");
            if (!stepOk)
                yield break;
            yield return ReachOutOpen(false);
            stepNote = "half-bent, 45 deg off and a snap grip: no pick, no reach";
        }
        finally
        {
            EndGlance();
        }
    }

    /// <summary>vr.423-reach-out-hands-full: holding an item, the free hand's reach-out at the webbed host is
    /// refused HandsFull (the game's CanGrab, CharacterGrabbing.cs:319-321; ring only), and nothing catches.</summary>
    IEnumerator MpReachOutHandsFull()
    {
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // Any plain item at hand, passing over one the walk cannot reach (MP run 15b: the walk to the nearest stuck 1.1 m
        // short). An armed reach beats a one-hand item's second grip now (GripIntent.OnPress, #149), so only a
        // needs-both-hands item would still join.
        var info = new ItemHoldInfo();
        yield return GrabReachable(
            i =>
                i.name.StartsWith(MpPlainItem, StringComparison.Ordinal)
                || (
                    info.Bind(i)
                    && !ItemHoldTable.AcceptsSecondHand(info.Profile.Handedness, !i.rightHandOnly)
                ),
            null,
            NearItems,
            3,
            nextOnMiss: true,
            spawn: MpPlainItem
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var c = Character.localCharacter;
        if (c.data.currentItem == null)
        {
            SetupSkip("no item to hold");
            yield break;
        }
        yield return ReachOutStandOff(freeHands: false);
        if (stepSkip != null || !stepOk || c.data.currentItem == null)
        {
            stepSkip ??=
                c.data.currentItem == null
                    ? SelfTestReport.CouldNotSetUp("the item left the hand on the walk")
                    : null;
            yield return FreeHands();
            yield break;
        }
        bool free = !LocalHold.ItemInLeftHand;
        var host = Host();
        LookAtPoint(host.Center);
        // The holding hand low on its own side, clear of the arm, so this asks about a hand with nothing beside it; the
        // passing case is GripIntentTests.ReachingOutPastAOneHandItem (#149: controllers 0.46 m apart with the Compass
        // drawn between them).
        yield return CarryFoodBack(!free);
        bool refused = false;
        for (float end = Now + 1f; Now < end && !refused; )
        {
            yield return ReachOutHold(free, () => host.Center, 0.95f, 0.1f);
            refused = SocialHands.Instance.ReachOutWhy(free) == DenyReason.HandsFull;
        }
        if (!refused)
            Fail("the free hand's reach-out never read HandsFull: " + ReachOutState(free));
        if (stepOk)
        {
            yield return ReachOutArmed(free, () => host.Center);
            float mark = CueMark();
            yield return GripTo(free, 1f, 0.1f);
            yield return ExpectCue(free, DenyReason.HandsFull, mark);
            for (float end = Now + 0.5f; stepOk && Now < end; )
            {
                if (c.data.isReaching || c.data.sinceGrabFriend < 0.3f)
                    Fail("a reach started while holding an item");
                yield return null;
            }
            if (stepOk)
                stepNote = "free hand refused HandsFull: " + cueNote;
        }
        if (stepOk)
        {
            yield return ReachOutOpen(free);
            yield return ReachOutCompassInPath(free, host);
        }
        EndGlance();
        yield return ReachOutOpen(free);
        yield return FreeHands();
    }

    /// <summary>
    /// vr.423's #149 phase: the held Compass brought into the reaching arm's path, its second grip inside
    /// <see cref="TwoHandPose.SecondGripReach"/> of the reaching hand but outside the tight grab radius. The armed
    /// reach-out must stay armed and take the press (Extension, refused HandsFull) instead of the second grip.
    /// Mutant: drop <c>&amp;&amp; !reachWins</c> at src/PeakXR.Core/GripIntent.cs:222 and the press reads SecondHand,
    /// or the preview's second grip makes the hand busy and drops the armed pick (SocialHands.cs:775-780).
    /// </summary>
    IEnumerator ReachOutCompassInPath(bool free, Character host)
    {
        var c = Character.localCharacter;
        var item = c.data.currentItem;
        var info = new ItemHoldInfo();
        if (
            item == null
            || !item.name.StartsWith(MpPlainItem, StringComparison.Ordinal)
            || !info.Bind(item)
            || !ItemHoldTable.AcceptsSecondHand(info.Profile.Handedness, !item.rightHandOnly)
            || !info.SecondLineWorld(!free, out _, out _)
        )
        {
            Fail(
                "staging: #149 phase needs a held Compass with a second grip, held "
                    + (item != null ? item.name : "nothing")
            );
            yield break;
        }
        var rig = VRRig.Instance;
        float grab = InteractConfig.Instance.GrabRadius;
        bool touch = Script(free).TriggerTouch;
        bool thumb = Script(free).ThumbrestTouch;
        // A finger on the trigger and a thumb on the rest: not pointing, so aimsElsewhere cannot hide the second grip
        // from the mutant (GripIntent.cs:201).
        Script(free).TriggerTouch = true;
        Script(free).ThumbrestTouch = true;
        try
        {
            yield return ReachOutArmed(free, () => host.Center);
            float near = grab + 0.02f;
            float far = TwoHandPose.SecondGripReach - 0.02f;
            float d = 0f;
            // Steered by the item itself until it has rested there: it lags its controller by up to half a metre while
            // the body turns under the arms (b60: 0.12 to 0.42 m from the hand after a fixed 0.5 s).
            float restedFor = 0f;
            var social = SocialHands.Instance;
            for (float end = Now + 6f; Now < end && restedFor < 0.3f; )
            {
                ReachOutPose(free, host.Center, 0.95f);
                var pf = rig.Hand(free).position;
                info.SecondLineWorld(!free, out var a, out var b);
                var q = NearestOnSegment(pf, a, b);
                // Beside the arm line on the holding hand's side, where the Compass would swing in, and a little back
                // from the hand, so the holding arm is not at its full stretch.
                var ahead = Flat(host.Center - pf);
                var side = (
                    Vector3.Cross(Vector3.up, ahead) * (free ? 1f : -1f) - ahead * 0.5f
                ).normalized;
                var move = HandScript
                    .Steer((pf + side * 0.18f - q).N(), Time.unscaledDeltaTime)
                    .U();
                var shoulder = social.ReachOutShoulder(!free);
                Script(!free).Position =
                    shoulder
                    + Vector3.ClampMagnitude(
                        Script(!free).Position + rig.Origin.InverseTransformVector(move) - shoulder,
                        social.ReachOutArm * 0.95f
                    );
                yield return null;
                d = SecondGripFromHand();
                restedFor =
                    d > near + 0.01f && d < far - 0.01f ? restedFor + Time.unscaledDeltaTime : 0f;
            }
            if (d <= near || d >= far)
            {
                var driver = AvatarPoseDriver.Of(c);
                Fail(
                    F(
                        $"staging: Compass second grip {d:0.00} m from the reaching hand, want {near:0.00}-{far:0.00}, after 6 s of steering: the Compass {(driver != null ? driver.HeldItemGap : -1f):0.00} m from its place, the holding hand {(driver != null && driver.ReachGap(!free, out float handShort) ? handShort : -1f):0.00} m short of its controller, the view {RigDriver.HeadOffBodyDebt:0.00} m off the body"
                    )
                );
                yield break;
            }
            if (GripIntent.IsPointing(LocalAvatar.ControllerCurls(free)))
            {
                Fail("staging: the reaching hand reads as pointing");
                yield break;
            }
            if (!SocialHands.Instance.ReachOutArmed(free))
            {
                Fail(
                    "#149: the Compass in the path dropped the armed reach ("
                        + PhysicalInteraction.PreviewNote(free)
                        + ")"
                );
                yield break;
            }
            float mark = CueMark();
            yield return GripTo(free, 1f, 0.1f);
            // The hand reads the ramp's last value in the next frame (GroundGrip, #354).
            yield return WaitFor(
                () => PhysicalInteraction.HandAction(free) != GripPressAction.None,
                0.5f
            );
            var action = PhysicalInteraction.HandAction(free);
            if (action != GripPressAction.Extension)
            {
                Fail($"#149: the press read {action}, not the reach-out");
                yield break;
            }
            if (LocalHold.TwoHand)
            {
                Fail("#149: the reaching hand joined the Compass two-handed");
                yield break;
            }
            yield return ExpectCue(free, DenyReason.HandsFull, mark);
            if (!stepOk)
                yield break;
            yield return ReachOutNoCatch(free, "#149 Compass in the path", claimed: true);
            if (stepOk)
                stepNote += F(
                    $"; #149: Compass second grip {d:0.00} m from the reaching hand, Extension, HandsFull"
                );
        }
        finally
        {
            Script(free).TriggerTouch = touch;
            Script(free).ThumbrestTouch = thumb;
        }

        float SecondGripFromHand()
        {
            var pf = rig.Hand(free).position;
            info.SecondLineWorld(!free, out var a, out var b);
            return Vector3.Distance(pf, NearestOnSegment(pf, a, b));
        }
    }

    /// <summary>vr.424-reach-out-far: the full gesture at the webbed host 3 m away, then a slow squeeze (0.45 s from
    /// open to the press, longer than the grace): the game's reach holds and catches them, and lets go on
    /// release.</summary>
    IEnumerator MpReachOutFar()
    {
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ReachOutStandOff();
        if (stepSkip != null || !stepOk)
            yield break;
        var c = Character.localCharacter;
        var host = Host();
        LookAtPoint(host.Center);
        try
        {
            yield return ReachOutHold(false, () => host.Center, 0.95f, 0.3f);
            if (SocialHands.Instance.ReachOutFriend(false) != host)
            {
                Fail("the gesture did not pick the host: " + ReachOutState(false));
                yield break;
            }
            // GripTo(false, 1f, 1.5f), with the arm held on the line: 0.3 to 0.6 takes 0.45 s.
            float start = Now;
            float pressAt = -1f;
            float reachAt = -1f;
            // The catch lands during the squeeze: Reach resets sinceGrabFriend only while the host is helpable
            // (CharacterGrabbing.cs:252-268), and its first tick clears the web, so by t = 1 it has grown past 0.3 s.
            float caughtAt = -1f;
            while (true)
            {
                float t = Mathf.Clamp01((Now - start) / 1.5f);
                Script(false).Grip = t;
                ReachOutPose(false, host.Center, 0.95f);
                if (pressAt < 0f && t >= 0.6f)
                    pressAt = Now;
                if (reachAt < 0f && c.data.isReaching)
                    reachAt = Now;
                if (caughtAt < 0f && reachAt >= 0f && c.data.sinceGrabFriend < 0.3f)
                    caughtAt = Now;
                if (t >= 1f && (reachAt >= 0f || Now - pressAt > 0.5f))
                    break;
                yield return null;
            }
            if (reachAt < 0f || reachAt - pressAt > 0.5f)
            {
                Fail(
                    F(
                        $"no reach within 0.5 s of the press (grip {PhysicalInteraction.HandAction(false)}): {ReachOutState(false)}"
                    )
                );
                yield break;
            }
            if (caughtAt < 0f)
            {
                yield return Until(
                    () => c.data.sinceGrabFriend < 0.3f,
                    3f,
                    F(
                        $"the reach-out never caught the host (look {Vector3.Angle(c.data.lookDirection, host.Center - c.Center):0} deg off)"
                    )
                );
                if (!stepOk)
                    yield break;
                caughtAt = Now;
            }
            yield return WaitFor(
                () => !host.refs.afflictions.isStruggling,
                Mathf.Max(0f, caughtAt + 3f - Now)
            );
            if (host.refs.afflictions.isStruggling)
            {
                Fail("the reach-out caught the host, but the host was still webbed 3 s later");
                yield break;
            }
            float freedIn = Now - caughtAt;
            yield return GripTo(false, 0f, 0.1f);
            yield return WaitFor(() => !c.data.isReaching, 0.5f);
            if (c.data.isReaching)
                Fail("the reach went on 0.5 s after the grip opened");
            else
                stepNote = F(
                    $"slow squeeze from {Vector3.Distance(c.Center, host.Center):0.0} m: reached {reachAt - pressAt:0.00} s after the press, caught, free {freedIn:0.0} s later"
                );
        }
        finally
        {
            EndGlance();
        }
    }

    /// <summary>
    /// vr.425-reach-out-grace-fist (#79): the armed arm drops 0.10 under the pick's exit (0.40 stretch at the
    /// default), and the grip closes inside the 0.25 s grace (<see cref="ReachOut.Grace"/>) while no ring shows. The
    /// user sees nothing, so the press must not reach. <c>ReachOutGrip.ClaimPress</c> claimed on
    /// <c>ArmedFriend &gt;= 0</c> alone and caught B; it now needs <see cref="ReachOutTracker.ArmedNow"/>, the ring's
    /// own test. The grip opens again whatever the verdict, so the checkpoint and vr.424 after it start from a
    /// released reach.
    /// </summary>
    IEnumerator MpReachOutGraceFist()
    {
        // The ring is the only thing that tells the grace from a live pick, and it draws only with hints on
        // (SocialHands.cs:915-920).
        if (!Affordance.Hints)
        {
            stepSkip = SelfTestReport.CouldNotSetUp(
                "hints off: the grace cannot be told from a live pick"
            );
            yield break;
        }
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ReachOutStandOff();
        if (stepSkip != null || !stepOk)
            yield break;
        var c = Character.localCharacter;
        var host = Host();
        LookAtPoint(host.Center);
        try
        {
            yield return ReachOutArmed(false, () => host.Center);
            // 0.10 below enter - StretchExit (Social.ReachOutStretch less ReachOut.StretchExit): the pick is lost, the
            // grace starts, the hand still on the arm line.
            ReachOutPose(
                false,
                host.Center,
                SocialConfig.Instance.ReachOutStretch - ReachOut.StretchExit - 0.1f
            );
            float t0 = Now;
            yield return null;
            // Read on the last open-grip frame: HandBusy turns true once the press acts (PhysicalInteraction.cs:3180).
            var social = SocialHands.Instance;
            if (!social.ReachOutArmed(false) || social.ReachOutShown(false))
            {
                Fail("staging: not in the reach-out grace (" + ReachOutState(false) + ")");
                yield break;
            }
            if (PhysicalInteraction.HandBusy(c, false, out _))
            {
                Fail("staging: hand busy (" + ReachOutState(false) + ")");
                yield break;
            }
            // The same press as vr.424, with no thumbs-up pose: mp-check fails any emote outside the emote step.
            yield return GripTo(false, 1f, 0.05f);
            // The grip is full the frame the ramp ends and the press is read the frame after (#347: "no press" in three
            // of b60's five runs with the press in the log). Timed when it shows, so a late one is not taken for a grace fist.
            yield return WaitFor(
                () => PhysicalInteraction.HandAction(false) != GripPressAction.None,
                ReachOut.Grace
            );
            float pressed = Now - t0;
            var action = PhysicalInteraction.HandAction(false);
            // No yield break from here on: the grip opens below whatever the verdict.
            if (action == GripPressAction.None)
                Fail("staging: no press");
            else if (pressed > ReachOut.Grace)
                Fail(
                    F(
                        $"staging: pressed {pressed:0.00} s after the jump, past the {ReachOut.Grace:0.00} s grace"
                    )
                );
            else
                yield return ReachOutNoCatch(false, "grace fist");
            bool ok = stepOk;
            yield return ReachOutOpen(false);
            yield return WaitFor(() => !c.data.isReaching, 0.5f);
            if (c.data.isReaching)
                Fail("grace fist: the reach went on after the grip opened");
            else if (ok)
                stepNote = F(
                    $"grip closed {pressed:0.00} s after the jump into the grace: {action}, no reach"
                );
        }
        finally
        {
            EndGlance();
        }
    }

    /// <summary>
    /// vr.420-reach-out-ledge (the issue's pose): A stands at a lip over a 2.3-4 m steep drop, the host warped
    /// onto the face below (<see cref="HostTo"/>, so with either side hosting) and climbing (<see cref="MpRequest.StartClimb"/>), so
    /// helpable (TargetCanBeHelped: climbing below, CharacterGrabbing.cs:304). A looks down at them and reaches; the
    /// grip holds the game's reach, which catches and drags them up (CharacterGrabbing.Reach, :269-275).
    /// </summary>
    IEnumerator MpReachOutLedge() => MpReachOutLedge(LedgeReach);

    /// <summary><see cref="MpReachOutLedge()"/> with another <paramref name="reach"/> from the lip, the host climbing
    /// below (dummy.vr.451's pose matrix, #451). A reach sets <see cref="ledgeHostLeft"/> when the host left the
    /// face before its grip.</summary>
    IEnumerator MpReachOutLedge(Func<Character, Character, IEnumerator> reach)
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        warpHome = c.Center;
        yield return LedgeSpot(c);
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        // The host can leave the face between the setup and the grip, and the reach-out then refuses a host who is not in
        // trouble (b66 c1, c2b, r2f: the same lip, no BeginReachOut, an Alert buzz at the grip): staged once more.
        for (int stage = 0; stage < 2; stage++)
        {
            // Onto the face the lip search itself met. B used to look for it again, 1.5 m down, and met none under a lip that
            // overhangs (b66: 14 casts), and as a guest the game refused its warp (#347).
            // Twice: B finds no face while the warp A sent is still on its way to it, or once it has slid down past it.
            for (int go = 0; go < 2; go++)
            {
                // Never aimed higher: that is into the lip over it. This near, B is at the face already.
                yield return HostTo(
                    ledgeHang,
                    optional: false,
                    near: SelfTestChecks.WarpIgnoredWithin
                );
                if (AskFailed)
                    yield break;
                // The game's warp lets the body fall for its last 0.5 s (Character.cs:1991-2012) and Ask waits that out: off
                // the Wings.001 face the dummy dropped 0.9 m under its hang point and hung 4.1-4.2 m under A, past the
                // game's 4 m reach (dummy runs). The dummy grabs the face the moment the warp has carried it there.
                if (DummyFriend.Active)
                    yield return WaitFor(
                        () => Vector3.Distance(host.Center, ledgeHang) < 0.25f,
                        2f
                    );
                else
                    yield return Wait(0.3f + 0.3f * go);
                // The dummy casts for the face along the lip's own inward heading: toward A it cast at where A stood
                // while A was still warping onto the lip, and met no face (dummy runs at 1.10). B's observer ignores it.
                yield return Ask(
                    MpRequest.StartClimb,
                    dir: -ledgeOutward,
                    refusalSkips: go == 1,
                    optional: go == 0,
                    afterWarp: !DummyFriend.Active
                );
                if (!AskFailed)
                    break;
            }
            if (AskFailed)
            {
                yield return BringHostBack(c, host);
                yield break;
            }
            yield return WaitFor(() => host.data.isClimbing, 2f);
            if (!host.data.isClimbing || !CharacterGrabbing.TargetCanBeHelped(host, c))
            {
                SetupSkip(
                    F(
                        $"the host is not climbing below (climbing {host.data.isClimbing}, {c.Center.y - host.Center.y:0.0} m below)"
                    )
                );
                yield return BringHostBack(c, host);
                yield break;
            }
            ledgeHostLeft = null;
            yield return reach(c, host);
            if (ledgeHostLeft == null)
                break;
        }
        if (ledgeHostLeft != null)
            SetupSkip("the host left the face before the grip twice: " + ledgeHostLeft);
        yield return BringHostBack(c, host);
    }

    /// <summary>Set by <see cref="LedgeReach"/> when the host no longer climbs below at the grip: how they stood.</summary>
    string ledgeHostLeft;

    /// <summary>The host below the lip as the reach-out reads them: climbing, helpable and how far down.</summary>
    static string LedgeHostState(Character c, Character host) =>
        F(
            $"the host climbing {host.data.isClimbing}, helpable {CharacterGrabbing.TargetCanBeHelped(host, c)}, {c.Center.y - host.Center.y:0.0} m below"
        );

    /// <summary>
    /// The lip <see cref="MpReachOutLedge()"/> reaches over, A warped onto the level ground <see cref="LedgeBack"/> m behind
    /// it and facing out. A warp, not a walk: from the beach every walk stalled in the plane wreck south-west of the
    /// start, and lips it found by a straight walkable line were the wreck's roof (#95). The game's warp RPC counts only
    /// from the master (Character.cs:1867-1876), and a warp A makes locally leaves B's copy of A behind
    /// (CharacterSyncer.cs:166-187 snaps only past a 33 m gap), so with B hosting B sends it
    /// (<see cref="MpRequest.WarpRemote"/>). SKIP by name with no lip, a refused warp, or A not on the lip after it.
    /// Without <paramref name="search"/>, the lip <see cref="FindLedge"/> last found.
    /// </summary>
    IEnumerator LedgeSpot(
        Character c,
        float minDrop = LedgeDropMin,
        float maxDrop = LedgeDropMax,
        float floorOut = 0f,
        float radius = LedgeRadius,
        bool search = true
    )
    {
        if (search)
            yield return FindLedge(c, minDrop, maxDrop, floorOut, radius);
        if (!ledgeFound)
        {
            SetupSkip(
                F(
                    $"no lip over a {minDrop:0.0}-{maxDrop:0.0} m steep drop within {radius:0} m (1 m grid)"
                )
            );
            yield break;
        }
        var stand = ledgeStand;
        var outward = ledgeOutward;
        var behind = stand - outward * LedgeBack;
        var from = c.Center;
        // The collider rides in every verdict's note: is the lip the plane wreck's roof (#95)?
        string lip = F(
            $"lip at ({stand.x:0.00}, {stand.y:0.00}, {stand.z:0.00}) on {ledgeGround}, {FlatDistance(from, stand):0.0} m from A: {LipNote(stand, outward)}"
        );
        Note(lip);
        // Turned before the warp, not after: the body turns about the eyes, 0.25 m ahead of its mass centre, so a turn at
        // the lip carried A 0.4 m off the spot the warp had put it on (b62, 113 degrees, 0.42 m: pivot-drift). vr.420b's
        // turn from the beach spawn happened to be small.
        Face(VRRig.Instance.Head.position + outward * 3f);
        yield return Wait(0.5f);
        yield return WaitStanceQuiet();
        var target = CentreOver(c, behind + Vector3.up * 0.1f);
        yield return MpWarp(c, target, "the " + lip);
        if (!stepOk || stepSkip != null)
            yield break;
        float atLip = FlatDistance(c.Center, behind);
        // On the lip's own ground too: the torso stands about 1 m over the feet, so well above that is A on something
        // higher next to it, under it A at the face's foot.
        if (atLip > LedgeStandBy || !SelfTestChecks.OnLip(c.Center.y - stand.y))
        {
            SetupSkip(
                F(
                    $"after the warp A stands {atLip:0.00} m from the spot {LedgeBack:0.0} m behind the lip ({c.Center.y - stand.y:0.00} m over the lip's ground; {lip})"
                )
            );
            yield break;
        }
        stepNote = F(
            $"warped {FlatDistance(from, c.Center):0.0} m to {LedgeBack:0.0} m behind the {lip}, {atLip:0.00} m off the spot"
        );
    }

    /// <summary>A warped to <paramref name="target"/> (its centre): by its own RPC as master, else by asking B
    /// (<see cref="MpRequest.WarpRemote"/>). SKIP when B refuses, FAIL when the view stays off the body.</summary>
    /// <param name="near">How near (m, level) A counts as there already (<see cref="PastWarpLimit"/>).</param>
    IEnumerator MpWarp(Character c, Vector3 target, string place, float near = MpWarpNear)
    {
        var from = c.Center;
        target = PastWarpLimit(c, target, near);
        if (PhotonNetwork.IsMasterClient)
            SandboxActions.Warp(c, target);
        else
        {
            yield return Ask(MpRequest.WarpRemote, from: target, refusalSkips: true);
            if (AskFailed)
                yield break;
        }
        // B's ack comes by file and can beat its RPC here: wait for the warp to start (or A to have moved) first.
        yield return WaitFor(() => c.warping || FlatDistance(c.Center, from) > 1f, 3f);
        yield return WaitFor(() => !c.warping, 3f);
        yield return Wait(1.5f);
        // The face ray and the reach read the eye, so the view must be back on the body (as the kiosk warp, #246).
        yield return WaitFor(() => RigDriver.ViewOnBody, 5f);
        if (!RigDriver.ViewOnBody)
            Fail("the view stayed off the body after the warp to " + place);
    }

    /// <summary>After a step that warped A off (<see cref="MpReachOutLedge()"/>'s lip, up to 60 m;
    /// <see cref="CampfireFar"/>'s fire, some 550 m), A warped back to where it began (the same master or
    /// <see cref="MpRequest.WarpRemote"/> split). Never touches the verdict: only logs when the warp is refused.</summary>
    IEnumerator WarpHome()
    {
        if (warpHome is not { } home)
            yield break;
        warpHome = null;
        var c = Character.localCharacter;
        if (c == null || FlatDistance(c.Center, home) < 2f)
            yield break;
        var to = home + Vector3.up * 0.1f;
        if (PhotonNetwork.IsMasterClient)
            SandboxActions.Warp(c, to);
        else
        {
            yield return Ask(MpRequest.WarpRemote, from: to, optional: true);
            if (AskFailed)
                yield break;
        }
        yield return WaitFor(() => c.warping || FlatDistance(c.Center, home) < 2f, 3f);
        yield return WaitFor(() => !c.warping, 3f);
        yield return WaitFor(() => RigDriver.ViewOnBody, 5f);
        yield return Wait(1f);
    }

    /// <summary>Where A stood before a step's warp, for <see cref="WarpHome"/>; null when no warp home is owed.</summary>
    Vector3? warpHome;

    /// <summary>vr.420b (#95): <see cref="LedgeSpot"/> on one client, from the beach spawn. Offline A is the master, so
    /// the local warp is the one <see cref="MpReachOutLedge()"/> makes when A hosts; with B hosting that step asks B
    /// (<see cref="MpRequest.WarpRemote"/>), which this step cannot show.</summary>
    IEnumerator LedgeSpotStep()
    {
        var c = Character.localCharacter;
        if (c == null)
        {
            stepSkip = "no local character";
            yield break;
        }
        warpedForProp = true;
        yield return LedgeSpot(c);
    }

    /// <summary><see cref="MpReachOutLedge()"/> from the lip, the host climbing below.</summary>
    IEnumerator LedgeReach(Character c, Character host)
    {
        LookAtPoint(host.Center);
        try
        {
            bool picked = false;
            for (float end = Now + 1f; Now < end && !picked; )
            {
                yield return ReachOutHold(false, () => NearestPart(host, false), 0.95f, 0.1f);
                picked = SocialHands.Instance.ReachOutFriend(false) == host;
            }
            if (!picked)
            {
                Fail("the reach down over the lip did not pick the host: " + ReachOutState(false));
                yield break;
            }
            yield return ReachOutArmed(false, () => NearestPart(host, false));
            if (!host.data.isClimbing || !CharacterGrabbing.TargetCanBeHelped(host, c))
            {
                ledgeHostLeft = LedgeHostState(c, host);
                yield break;
            }
            float y = host.Center.y;
            yield return GripTo(false, 1f, 0.1f);
            yield return WaitFor(() => c.data.isReaching, 0.5f);
            if (!c.data.isReaching)
            {
                Fail(
                    $"no reach 0.5 s after the grip ({PhysicalInteraction.HandAction(false)}): {ReachOutState(false)}; {LedgeHostState(c, host)}"
                );
                yield break;
            }
            yield return Until(
                () => c.data.sinceGrabFriend < 0.3f,
                3f,
                F(
                    $"the reach never caught the climbing host (look {Vector3.Angle(c.data.lookDirection, host.Center - c.Center):0} deg off)"
                )
            );
            if (!stepOk)
                yield break;
            yield return WaitFor(() => host.Center.y - y >= 0.3f || !host.data.isClimbing, 3f);
            float rise = host.Center.y - y;
            if (rise < 0.3f && host.data.isClimbing)
            {
                Fail(F($"caught, but the host rose only {rise:0.00} m and still climbs"));
                yield break;
            }
            yield return GripTo(false, 0f, 0.1f);
            yield return WaitFor(() => !c.data.isReaching, 0.5f);
            if (c.data.isReaching)
                Fail("the reach went on 0.5 s after the grip opened");
            else
                stepNote = F(
                    $"{stepNote}; reached down {c.Center.y - y:0.0} m over the lip: caught, host rose {rise:0.00} m (climbing {host.data.isClimbing})"
                );
        }
        finally
        {
            EndGlance();
            Script(false).Grip = 0f;
        }
    }

    /// <summary>A host left on the face or below the lip is warped back onto A (<see cref="HostOntoA"/>) for the next
    /// steps. It slides off A's head, so the checkpoint waits for it to stand: its pictures and B's own place are read
    /// 0.15 s apart (b66, #339: the host still moving, beside the line to A's face in one and not in the other). Not for
    /// long: mp-check wants B caught at most 5 s before, and leaves out a picture with B still moving.</summary>
    IEnumerator BringHostBack(Character c, Character host)
    {
        if (host == null)
            yield break;
        if (host.data.isClimbing || c.Center.y - host.Center.y > 1f)
            yield return HostOntoA(optional: true);
        float still = 0f;
        yield return WaitFor(
            () =>
            {
                still =
                    host != null && !host.warping && host.data.avarageVelocity.magnitude < 0.2f
                        ? still + Time.unscaledDeltaTime
                        : 0f;
                return still >= 0.5f;
            },
            2.5f
        );
    }

    /// <summary>The host's hand nearest this hand's shoulder by distance (the centre without a ragdoll): a target the
    /// arm line can stretch to.</summary>
    static Vector3 NearestPart(Character host, bool left)
    {
        var shoulder = SocialHands.Instance.ReachOutShoulder(left);
        var origin = VRRig.Instance.Origin;
        var best = host.Center;
        float bestSq = float.MaxValue;
        foreach (var type in new[] { BodypartType.Hand_L, BodypartType.Hand_R })
        {
            var p = HostPart(host, type);
            float sq = (origin.InverseTransformPoint(p) - shoulder).sqrMagnitude;
            if (sq < bestSq)
            {
                bestSq = sq;
                best = p;
            }
        }
        return best;
    }

    /// <summary>The nearest walkable spot within <see cref="LedgeRadius"/> with a lip in one of 8 headings over a steep drop:
    /// down casts on a 1 m grid, in the style of <see cref="FindWall"/>, one grid row per frame. Sets
    /// <see cref="ledgeFound"/>, <see cref="ledgeStand"/>, <see cref="ledgeOutward"/>, <see cref="ledgeHang"/> and
    /// <see cref="ledgeGround"/>. Passes over the lips within <see cref="LedgeAvoid"/> of <paramref name="avoid"/>, a lip
    /// already tried.</summary>
    IEnumerator FindLedge(
        Character c,
        float minDrop = LedgeDropMin,
        float maxDrop = LedgeDropMax,
        float floorOut = 0f,
        float radius = LedgeRadius,
        Vector3? avoid = null
    )
    {
        ledgeFound = false;
        ledgeStand = ledgeOutward = ledgeHang = default;
        ledgeGround = null;
        var home = c.Center;
        int mask = HelperFunctions.terrainMapMask;
        float best = float.MaxValue;
        for (float x = -radius; x <= radius; x += 1f)
        {
            for (float z = -radius; z <= radius; z += 1f)
            {
                float sq = x * x + z * z;
                if (sq > radius * radius || sq >= best)
                    continue;
                if (
                    !Physics.Raycast(
                        home + new Vector3(x, 30f, z),
                        Vector3.down,
                        out var ground,
                        60f,
                        mask,
                        QueryTriggerInteraction.Ignore
                    )
                    || ground.normal.y < 0.8f
                    || (avoid is { } tried && FlatDistance(ground.point, tried) < LedgeAvoid)
                )
                    continue;
                for (int o = 0; o < 8; o++)
                {
                    var dir = Quaternion.Euler(0f, o * 45f, 0f) * Vector3.forward;
                    if (!Lip(ground.point, dir, mask, out var hang, minDrop, maxDrop, floorOut))
                        continue;
                    best = sq;
                    ledgeStand = ground.point;
                    ledgeOutward = dir;
                    ledgeHang = hang;
                    ledgeGround = ground.collider.name;
                    ledgeFound = true;
                    break;
                }
            }
            yield return null;
        }
    }

    /// <summary>How far from A the lip search looks (m), on a 1 m grid: a lip is within 0.7 m of a grid point, so the
    /// 2 m grid of MP run 12 stepped over most edges and found none within 40 m of the beach spawn.</summary>
    const float LedgeRadius = 60f;

    /// <summary>How far (m, level) from a lip already tried the next one is.</summary>
    const float LedgeAvoid = 1f;

    /// <summary>The drop under the lip (m): B is warped onto the face half way down it (<see cref="ledgeHang"/>), so a
    /// shallower drop leaves B standing; at the deepest B hangs 3 m under A's centre, inside the game's 4 m reach
    /// (CharacterGrabbing.cs:252), and the drop is still found by the 4.5 m cast in <see cref="Lip"/>.</summary>
    const float LedgeDropMin = 2.3f;

    const float LedgeDropMax = 4f;

    /// <summary>How near (m, level) A stands to its spot behind the lip when B is asked to hang below it.</summary>
    const float LedgeStandBy = 0.5f;

    /// <summary>How far (m) behind the lip's ground point A stands: on the level ground <see cref="Lip"/> checked 0.6 m
    /// back, so a walk that overshoots its stop still ends on top. The edge is 0.3-1.0 m ahead, the 2.3-4 m drop well
    /// inside the game's 4 m reach.</summary>
    const float LedgeBack = 0.3f;

    bool ledgeFound;
    Vector3 ledgeStand;
    Vector3 ledgeOutward;

    /// <summary>B's centre on the face below the lip.</summary>
    Vector3 ledgeHang;

    /// <summary>The collider under <see cref="ledgeStand"/>, for the step's note (#95: is the lip the wreck's roof?).</summary>
    string ledgeGround;

    /// <summary>What <see cref="Lip"/> measured at <paramref name="ground"/>: the drop 0.7 m out along
    /// <paramref name="dir"/>, for the step's note.</summary>
    static string LipNote(Vector3 ground, Vector3 dir)
    {
        var past = ground + dir * 0.7f;
        return Physics.Raycast(
            past + Vector3.up * 0.5f,
            Vector3.down,
            out var low,
            5f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        )
            ? F($"{ground.y - low.point.y:0.0} m drop 0.7 m out along ({dir.x:0.00}, {dir.z:0.00})")
            : "no ground 0.7 m out";
    }

    /// <summary>Walkable ground behind <paramref name="ground"/>, and 0.7 m out along <paramref name="dir"/> a drop of
    /// <see cref="LedgeDropMin"/>-<see cref="LedgeDropMax"/> m whose middle is a steep face;
    /// <paramref name="hang"/> is a body's centre against it. With <paramref name="floorOut"/> over 0 the foot is level
    /// floor that far further out, so a body laid there stays.</summary>
    static bool Lip(
        Vector3 ground,
        Vector3 dir,
        int mask,
        out Vector3 hang,
        float minDrop = LedgeDropMin,
        float maxDrop = LedgeDropMax,
        float floorOut = 0f
    )
    {
        hang = default;
        const QueryTriggerInteraction ignore = QueryTriggerInteraction.Ignore;
        if (
            !Physics.Raycast(
                ground - dir * 0.6f + Vector3.up,
                Vector3.down,
                out var back,
                2f,
                mask,
                ignore
            )
            || back.normal.y < 0.8f
            || Mathf.Abs(back.point.y - ground.y) > 0.3f
        )
            return false;
        var past = ground + dir * 0.7f;
        if (!Physics.Raycast(past + Vector3.up * 0.5f, Vector3.down, out var low, 5f, mask, ignore))
            return false;
        float drop = ground.y - low.point.y;
        if (drop < minDrop || drop > maxDrop)
            return false;
        if (
            floorOut > 0f
            && (
                low.normal.y < 0.9f
                || !Physics.Raycast(
                    low.point + dir * floorOut + Vector3.up * 0.5f,
                    Vector3.down,
                    out var further,
                    1f,
                    mask,
                    ignore
                )
                || further.normal.y < 0.9f
                || Mathf.Abs(further.point.y - low.point.y) > 0.15f
            )
        )
            return false;
        var mid = past + Vector3.down * (drop * 0.5f);
        if (
            !Physics.Raycast(mid, -dir, out var face, 1f, mask, ignore)
            || Mathf.Abs(face.normal.y) >= 0.5f
        )
            return false;
        hang = face.point + face.normal * 0.3f;
        return true;
    }

    /// <summary>
    /// <c>vr.363-peer-arm-edge</c> (#363): A stands 3 m from B and holds its off hand straight up, 0.2 to 0.3 m past the
    /// top of the box the game culls a scout's body by. B turns its look until the hand is in its view and that box is
    /// not (<see cref="MpRequest.ArmEdge"/>), and mp-check wants the mesh drawn in every such frame. Straight up, since
    /// Unity culls by an upright box: ahead, the same box grows with the body's heading and hides the fault.
    /// </summary>
    IEnumerator MpPeerArmEdge()
    {
        yield return ReachOutStandOff();
        if (!stepOk || stepSkip != null)
            yield break;
        bool left = !DomLeft;
        var rest = Script(left).Position;
        var social = SocialHands.Instance;
        var up = social.ReachOutShoulder(left) + Vector3.up * (PeerArmStretch * social.ReachOutArm);
        yield return MoveTrack(left, up, 0.7f);
        // The pose reaches B, and its copy's arm comes up after it.
        yield return Wait(0.7f);
        yield return Ask(MpRequest.ArmEdge, seconds: 8f, refusalSkips: true);
        var c = Character.localCharacter;
        float over =
            HostPart(c, left ? BodypartType.Hand_L : BodypartType.Hand_R).y
            - HostPart(c, BodypartType.Hip).y;
        yield return MoveTrack(left, rest, 0.5f);
        if (!AskFailed)
            stepNote = F($"the {Side(left)} hand held {over:0.00} m over the hip for B to look at");
    }

    /// <summary>The share of the arm's reach the hand goes up: straight, but short of a stretch.</summary>
    const float PeerArmStretch = 0.97f;
}
