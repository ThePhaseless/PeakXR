using System;
using System.Collections;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Emotes;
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
/// The reach-out MP steps (#70, #451): an open hand held out with its palm toward the webbed or climbing host 2.5-3.5 m
/// away, past touch range (<see cref="SocialConfig.Reach"/>), is the game's own reach, no grip needed (Core
/// <see cref="PalmReach"/>). Bots never enter <c>Character.AllCharacters</c> (Character.cs:316-324), so only a second
/// client or the friend dummy can show it. While the host needs help, a hand that is not reaching is parked
/// (<see cref="ReachOutPark"/>).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Both hands at the chest, where an open hand can neither start nor hold a reach whatever way the head looks
    /// (stretch at most 0.49, PalmReachTests). The rest pose is a reach (palm 51 degrees off a friend ahead, stretch 0.67):
    /// it would free a webbed friend before the step begins, or while the friend is judged.</summary>
    IEnumerator ReachOutPark()
    {
        yield return MoveTrack(false, ReachOutParked(false), 0.2f);
        yield return MoveTrack(true, ReachOutParked(true), 0.2f);
        FreeTurn(true);
        FreeTurn(false);
    }

    // SpotTracking's z is back from the head: -0.1 is 0.1 m ahead.
    static Vector3 ReachOutParked(bool left) => SpotTracking(left, new Vector3(0.15f, 0.3f, -0.1f));

    /// <summary>Hands parked and the last reach over, then the host helpable (CharacterGrabbing.TargetCanBeHelped, :293):
    /// asked to get webbed when not. A request that fails or has no effect fails the step.</summary>
    IEnumerator ReachOutWebbed()
    {
        var c = Character.localCharacter;
        yield return ReachOutPark();
        // A reach still on would free the host the moment the web lands.
        yield return WaitFor(() => !c.data.isReaching && c.data.sinceGrabFriend >= 0.3f, 0.5f);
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
    /// Walks back out to about 3 m from the host and faces them: past touch range, so only the reach-out can help them. <c>WalkTo</c> only closes in on its goal, so the goal is a point 3 m from the host on A's side.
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

    /// <summary>The walk-out band (m, level, centre to centre): past touch range, inside the reach-out.</summary>
    const float ReachOutNear = 2.4f;

    const float ReachOutFar = 3.6f;

    static readonly float[] ReachOutTurns = { 0f, 40f, -40f };

    /// <summary>The share of <see cref="PalmReach.Arm"/> a stretched arm is posed at.</summary>
    const float ReachOutFull = 0.95f;

    /// <summary>The look this far off the host (deg) is clearly past the game's reach cone.</summary>
    const float ReachOutAway = SocialIntent.ReachConeDegrees + 5f;

    /// <summary>The product's shoulder estimate, from the live head: its own value stands still in kick mode.</summary>
    static Vector3 ReachOutShoulderNow(bool left)
    {
        var turn = VRInput.HeadRotation.N();
        return ReachOut
            .Shoulder(
                HeadNeck.Point(VRInput.HeadPosition.N(), turn, HeadNeck.Offset, 1f),
                BodySlotLayout.HeadYawDeg(turn),
                left
            )
            .U();
    }

    /// <summary>A grip rotation whose palm faces <paramref name="palm"/>, the fingers as near <paramref name="along"/> as
    /// that allows.</summary>
    static Quaternion PalmTurn(bool left, Vector3 along, Vector3 palm)
    {
        var p = palm.normalized;
        var f = Vector3.ProjectOnPlane(along, p);
        if (f.sqrMagnitude < 1e-4f)
            f = Vector3.ProjectOnPlane(Vector3.up, p);
        f.Normalize();
        return HandLook(f, left ? Vector3.Cross(f, p) : Vector3.Cross(p, f));
    }

    /// <summary><paramref name="to"/> pitched <paramref name="degrees"/> down about the level axis across it.</summary>
    static Vector3 PitchedDown(Vector3 to, float degrees) =>
        Quaternion.AngleAxis(degrees, Vector3.Cross(Vector3.up, to).normalized) * to;

    static Vector3 ReachOutDirection(bool left, Vector3 world) =>
        (VRRig.Instance.Origin.InverseTransformPoint(world) - ReachOutShoulderNow(left)).normalized;

    /// <summary>The <paramref name="left"/> hand (tracking space) on its shoulder's line toward <paramref name="world"/>
    /// turned <paramref name="yawOff"/> degrees about up, at <paramref name="stretch"/> of the arm.</summary>
    static Vector3 ReachOutAt(bool left, Vector3 world, float stretch, float yawOff = 0f) =>
        ReachOutShoulderNow(left)
        + Quaternion.AngleAxis(yawOff, Vector3.up)
            * ReachOutDirection(left, world)
            * (stretch * PalmReach.Arm);

    /// <summary>The hand at <see cref="ReachOutAt"/>, its palm the direction to <paramref name="world"/> pitched
    /// <paramref name="palmOff"/> degrees down. Plain <see cref="SetHand"/> puts the thumb up, which leaves the palm about
    /// 70 degrees off, inside the rule.</summary>
    void ReachOutPose(
        bool left,
        Vector3 world,
        float stretch = ReachOutFull,
        float yawOff = 0f,
        float palmOff = 45f
    )
    {
        var to = ReachOutDirection(left, world);
        HoldTurn(left, PalmTurn(left, to, PitchedDown(to, palmOff)));
        SetHand(left, ReachOutAt(left, world, stretch, yawOff));
    }

    /// <summary>The same stretched arm with a handshake wrist: the fingers at the host, the palm level and inward, square
    /// to them (85 degrees off at 3 m, counting their hands).</summary>
    void ReachOutSquare(bool left, Character host)
    {
        var to = ReachOutDirection(left, host.Center);
        var right = Vector3.Cross(Vector3.up, to);
        HoldTurn(left, PalmTurn(left, to, left ? right : -right));
        SetHand(left, ReachOutAt(left, host.Center, ReachOutFull));
    }

    /// <summary>The live hand as the product reads it, tracking space: the stretch, and the arm's, the palm's and the
    /// worse of the two angles to the host, each the smallest over their centre and both hands.</summary>
    static void ReachOutRead(
        bool left,
        Character host,
        out float stretch,
        out float arm,
        out float palm,
        out float facing,
        out bool hangs
    )
    {
        ref var state = ref VRInput.Hand(left);
        var shoulder = ReachOutShoulderNow(left).N();
        var hand = state.Position.N();
        var normal = (state.Rotation * GripFrame.Palm(left).U()).N();
        stretch = ReachOut.Stretch(shoulder, hand, PalmReach.Arm);
        hangs = PalmReach.Hangs(shoulder, hand, normal);
        arm = palm = facing = 180f;
        foreach (
            var part in new[]
            {
                host.Center,
                HostPart(host, BodypartType.Hand_L),
                HostPart(host, BodypartType.Hand_R),
            }
        )
        {
            var target = VRRig.Instance.Origin.InverseTransformPoint(part).N();
            arm = Mathf.Min(arm, ReachOut.AimDegrees(shoulder, hand, target));
            palm = Mathf.Min(palm, ReachOut.AimDegrees(shoulder, shoulder + normal, target));
            facing = Mathf.Min(
                facing,
                PalmReach.FacingDegrees(shoulder, hand, normal, target, false)
            );
        }
    }

    /// <summary>What is wrong with a pose that must prove something, null when nothing is: the host needs no help (an
    /// earlier stray catch would pass a must-not-reach phase for nothing), a part that must be good is not, a palm that
    /// must be away is not, or the other hand has a pick.</summary>
    static string ReachOutStaging(
        bool left,
        Character host,
        bool needArm = true,
        bool needPalm = true,
        bool palmAway = false
    )
    {
        if (host == null)
            return "no host";
        if (!CharacterGrabbing.TargetCanBeHelped(host, Character.localCharacter))
            return "the host needs no help";
        ReachOutRead(
            left,
            host,
            out float stretch,
            out float arm,
            out float palm,
            out float facing,
            out _
        );
        const float Most = PalmReach.AcquireDegrees;
        if (needArm && (stretch < PalmReach.MinStretch || arm > Most))
            return F($"the arm is {stretch:0.00} out and {arm:0} deg off the host");
        if (needPalm && palm > Most)
            return F($"the palm is {palm:0} deg off the host");
        if (needArm && needPalm && facing > Most)
            return F(
                $"no part of the host has both arm ({arm:0} deg) and palm ({palm:0} deg) on it"
            );
        if (palmAway && palm < 80f)
            return F($"the palm is only {palm:0} deg off the host");
        return SocialHands.Instance.ReachOutFriend(!left) != null
            ? $"the {Side(!left)} hand has a pick too"
            : null;
    }

    /// <summary>Fails the step as <c>staging:</c> when <see cref="ReachOutStaging"/> finds something.</summary>
    bool ReachOutStaged(
        bool left,
        Character host,
        string what,
        bool needArm = true,
        bool needPalm = true,
        bool palmAway = false
    )
    {
        if (ReachOutStaging(left, host, needArm, needPalm, palmAway) is not { } wrong)
            return true;
        Fail($"staging: {what}: {wrong}; {ReachOutState(left)}");
        return false;
    }

    /// <summary>Holds <paramref name="pose"/>, re-read every frame, until <paramref name="done"/> or
    /// <paramref name="seconds"/> pass. Ends on the frame <paramref name="done"/> turns true.</summary>
    static IEnumerator Posed(Action pose, Func<bool> done, float seconds)
    {
        for (float end = Now + seconds; !done() && Now < end; )
        {
            pose();
            yield return null;
        }
    }

    /// <summary>Holds a pose that must not reach. The pose is checked on its first settled frame and on its last
    /// (<see cref="ReachOutStaged"/>); <paramref name="also"/> names anything else that went wrong, null for nothing.</summary>
    IEnumerator ReachOutNoReach(
        bool left,
        Character host,
        string what,
        Action pose,
        float seconds,
        bool needArm = true,
        bool needPalm = true,
        bool palmAway = false,
        Func<string> also = null
    )
    {
        var c = Character.localCharacter;
        float end = Now + seconds;
        for (int frame = 1; ; frame++)
        {
            pose();
            yield return null;
            // Before the staging check: a reach that started has freed the host.
            if (c.data.isReaching || c.data.sinceGrabFriend < 0.3f)
            {
                Fail(
                    $"{what}: a reach started (caught {c.data.sinceGrabFriend < 0.3f}): {ReachOutState(left)}"
                );
                yield break;
            }
            bool last = Now >= end;
            // The first frame still shows the pose before.
            if (
                (frame == 2 || last)
                && !ReachOutStaged(left, host, what, needArm, needPalm, palmAway)
            )
                yield break;
            if (frame >= 2 && also?.Invoke() is { } wrong)
            {
                Fail($"{what}: {wrong}; {ReachOutState(left)}");
                yield break;
            }
            if (last)
                yield break;
        }
    }

    /// <summary>For <see cref="ReachOutNoReach"/> after a grip: no extension took it.</summary>
    static string ReachOutClaimed(bool left) =>
        PhysicalInteraction.HandAction(left) == GripPressAction.Extension
            ? "an extension took the grip"
            : null;

    /// <summary>The pose alone, grip open, must start the game's reach within 0.5 s, by this hand and not the other, and
    /// catch the host within <paramref name="catchWithin"/> s of it. Ends on the frame of the catch.</summary>
    IEnumerator ReachOutCatches(bool left, Character host, Action pose, float catchWithin = 3f)
    {
        var c = Character.localCharacter;
        Script(left).Grip = 0f;
        float start = Now;
        yield return Posed(pose, () => c.data.isReaching, 0.5f);
        if (!c.data.isReaching)
        {
            // Off its feet every hand of A's is busy (PhysicalInteraction.HandBusy): a slip off a lip, not the reach.
            var wrong =
                ReachOutStaging(left, host)
                ?? (
                    GripIntent.OnFeet(c.data.isGrounded, c.data.sinceGrounded)
                        ? null
                        : "A is off its feet"
                );
            Fail(
                $"{(wrong != null ? $"staging: {wrong}; " : "")}no reach within 0.5 s of the {Side(left)} palm held out: {ReachOutState(left)}"
            );
            yield break;
        }
        reachOutStarted = Now - start;
        var social = SocialHands.Instance;
        if (social.ReachOutFriend(left) != host || social.ReachOutFriend(!left) != null)
        {
            Fail(
                $"the reach is not the {Side(left)} hand's alone (the {Side(!left)} hand's pick {social.ReachOutFriend(!left) != null}): {ReachOutState(left)}"
            );
            yield break;
        }
        yield return Posed(pose, () => c.data.sinceGrabFriend < 0.3f, catchWithin);
        if (c.data.sinceGrabFriend >= 0.3f)
            Fail(
                F(
                    $"the reach never caught the host in {catchWithin:0} s (look {ReachOutLookOff(c, host):0} deg off): {ReachOutState(left)}"
                )
            );
    }

    /// <summary>How long (s) the last <see cref="ReachOutCatches"/> held the palm out before the reach started.</summary>
    float reachOutStarted;

    static float ReachOutLookOff(Character c, Character host) =>
        Vector3.Angle(c.data.lookDirection, host.Center - c.Center);

    /// <summary>The hand drawn to its parking spot, open: the reach ends within 0.5 s.</summary>
    IEnumerator ReachOutDrawnBack(bool left, string what)
    {
        var c = Character.localCharacter;
        yield return MoveTrack(left, ReachOutParked(left), 0.2f);
        FreeTurn(left);
        yield return WaitFor(() => !c.data.isReaching, 0.5f);
        if (c.data.isReaching)
            Fail(
                $"{what}: the reach went on 0.5 s after the hand was drawn back: {ReachOutState(left)}"
            );
    }

    /// <summary>The head on the host, given time to turn: the game catches along the look.</summary>
    IEnumerator ReachOutLook(Vector3 at)
    {
        LookAtPoint(at);
        yield return Wait(0.3f);
    }

    /// <summary>The hand goes to its parking spot with its turn kept, and only then the grip opens: a fist opened on a
    /// stretched arm is an open palm, a reach.</summary>
    IEnumerator ReachOutOpen(bool left)
    {
        yield return MoveTrack(left, ReachOutParked(left), 0.2f);
        FreeTurn(left);
        yield return GripTo(left, 0f, 0.1f);
        yield return Wait(0.3f);
    }

    /// <summary>
    /// A caught reach held for <paramref name="seconds"/> through <paramref name="fists"/> (start and end of each clench,
    /// 0.1 s to close or open): it must not let go while the host needed help within the last 0.8 s, and each fist must be
    /// the friend's (<c>Extension</c>). Ends early once they have needed none for that long. <paramref name="trace"/> gets
    /// a line per 0.25 s and every frame whose ground flag was down.
    /// </summary>
    IEnumerator ReachOutKeeps(
        bool left,
        Character host,
        string what,
        Action pose,
        float seconds,
        (float From, float To)[] fists,
        float[] curls,
        StringBuilder trace
    )
    {
        var c = Character.localCharacter;
        float start = Now;
        float helped = Now;
        float y0 = host.Center.y;
        float next = 0f;
        bool closing = false;
        while (Now - start < seconds && Now - helped <= 0.8f)
        {
            float t = Now - start;
            bool fist = Array.Exists(fists, f => t >= f.From && t < f.To);
            var action = PhysicalInteraction.HandAction(left);
            if (closing && !fist && action != GripPressAction.Extension)
            {
                Fail(
                    F(
                        $"{what}: the fist closed on the caught host read {action} at {t:0.00} s ({PhysicalInteraction.LastGripNote});{trace}"
                    )
                );
                yield break;
            }
            // Off its feet the fist is the wall catch, not the friend's.
            if (fist && !closing && !GripIntent.OnFeet(c.data.isGrounded, c.data.sinceGrounded))
            {
                Fail(F($"staging: {what}: A was off its feet as the fist closed;{trace}"));
                yield break;
            }
            closing = fist;
            pose();
            Script(left).SkeletalCurls = fist ? curls : null;
            Script(left).Grip = Mathf.MoveTowards(
                Script(left).Grip,
                fist ? 1f : 0f,
                Time.unscaledDeltaTime / 0.1f
            );
            yield return null;
            t = Now - start;
            if (CharacterGrabbing.TargetCanBeHelped(host, c))
                helped = Now;
            if (!c.data.isGrounded)
                trace.Append(F($" {t:0.00}s ground flag down;"));
            if (t >= next)
            {
                trace.Append(
                    F(
                        $" {t:0.00}s rise {host.Center.y - y0:0.00} climbing {host.data.isClimbing} grip {Script(left).Grip:0.0} reaching {c.data.isReaching};"
                    )
                );
                next += 0.25f;
            }
            if (!c.data.isReaching && Now - helped <= 0.8f)
            {
                Fail(
                    F(
                        $"{what}: the reach ended {t:0.00} s after the catch, the host last in trouble {Now - helped:0.00} s before: {ReachOutState(left)};{trace}"
                    )
                );
                yield break;
            }
        }
        Script(left).SkeletalCurls = null;
        if (Script(left).Grip > 0f)
            yield return GripTo(left, 0f, 0.1f);
    }

    /// <summary>The right grip takes <paramref name="item"/>: it glows within 0.5 s and ends in the hand.</summary>
    IEnumerator ReachOutTakes(Item item, string what, Action pose)
    {
        ushort id = item.itemID;
        bool Glows() => ReferenceEquals(PhysicalInteraction.GripPreview(false), item);
        yield return Posed(pose, Glows, 0.5f);
        if (!Glows())
        {
            Fail(
                $"{what}: the {item.name} did not glow within 0.5 s ({PhysicalInteraction.PreviewNote(false)})"
            );
            yield break;
        }
        yield return GripTo(false, 1f, 0.1f);
        yield return WaitFor(
            () => PhysicalInteraction.HandAction(false) != GripPressAction.None,
            0.5f
        );
        var action = PhysicalInteraction.HandAction(false);
        // At the hand the grip grabs it; along the aim it may go through the game's interact (#429).
        if (action is not (GripPressAction.GrabItem or GripPressAction.Interact))
        {
            Fail(
                $"{what}: the grip read {action}, which takes no item ({PhysicalInteraction.LastGripNote})"
            );
            yield break;
        }
        yield return WaitFor(() => HoldsId(id), 2f);
        if (!HoldsId(id))
            Fail($"{what}: the grip never brought the item to the hand");
    }

    /// <summary>Moves a spawned item (kinematic, <see cref="SpawnTestItem"/>); nothing once it was taken.</summary>
    static void PutItem(Item item, Vector3 at)
    {
        if (item == null)
            return;
        if (item.rig != null)
            item.rig.position = at;
        item.transform.position = at;
    }

    /// <summary>Behind A and out of reach: where a phase keeps its prop until it needs it.</summary>
    static Vector3 ReachOutBehind(Character c) =>
        c.Center - Flat(c.data.lookDirection) * 3f + Vector3.up * 0.5f;

    /// <summary>What the game's interact would act on, by name; null for nothing.</summary>
    static string ReachOutHovered() =>
        Interaction.instance == null
            ? null
            : Interaction.instance.currentHovered switch
            {
                null => null,
                Component h when h != null => h.name,
                var other => other.GetType().Name,
            };

    static string ReachOutState(bool left)
    {
        var social = SocialHands.Instance;
        var c = Character.localCharacter;
        var host = Host();
        bool busy = PhysicalInteraction.HandBusy(c, left, out var probe);
        string aim = "no host";
        if (host != null)
        {
            ReachOutRead(
                left,
                host,
                out float stretch,
                out float arm,
                out float palm,
                out _,
                out bool hangs
            );
            aim = F(
                $"palm {palm:0} deg and arm {arm:0} deg off the host, stretch {stretch:0.00}, hangs {hangs}, the host's Web {host.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Web):0.00}"
            );
        }
        return F(
            $"busy {busy} (probe {probe}), pointed glow {PhysicalInteraction.PreviewPointed(left)}, why {social.ReachOutWhy(left)}, picked {social.ReachOutFriend(left) != null}, {aim}, grounded {c.data.isGrounded} ({c.data.sinceGrounded:0.00} s since)"
        );
    }

    /// <summary>A step turned the rig 100 degrees off the host and has not turned it back yet: its <c>finally</c> does.</summary>
    bool reachOutTurned;

    /// <summary>Turns A 100 degrees off the host, the hands parked, and SKIPs when that leaves the look too near the
    /// game's cone. No glance may be on: it would turn the head back.</summary>
    IEnumerator ReachOutTurnAway(Character c, Character host)
    {
        VRRig.Instance.RotateYaw(-100f);
        reachOutTurned = true;
        yield return Wait(0.5f);
        float off = ReachOutLookOff(c, host);
        if (off <= ReachOutAway)
            SetupSkip(
                F($"the turn left the look {off:0} deg off the host, inside the cone's margin")
            );
    }

    void ReachOutTurnBack()
    {
        if (reachOutTurned)
            VRRig.Instance.RotateYaw(100f);
        reachOutTurned = false;
    }

    /// <summary>For a step's <c>finally</c>: whatever ended it, no hand keeps a pose, a curl or a grip.</summary>
    void ReachOutTidy()
    {
        EndGlance();
        ReachOutTurnBack();
        FreeTurn(true);
        FreeTurn(false);
        Script(true).SkeletalCurls = Script(false).SkeletalCurls = null;
        Script(true).Grip = Script(false).Grip = 0f;
    }

    /// <summary>
    /// vr.421-reach-out-cone: A looks 100 degrees away, the open palm still on the webbed host. The reach is on but catches
    /// nobody, and the hand says WrongAngle once, not again when the pose is taken again. Then an ordinary Steam Frame fist
    /// (the index off the trigger, which reads as pointing) closes before any catch: it holds the reach and the reason
    /// answers it. Mutants: <c>ReachCue.Quiet = 0</c>; <c>ClenchesOnFriend</c> taking IsPointing alone as aiming elsewhere.
    /// Ends with the host still webbed (FriendJudge), so the hands are parked before A turns back.
    /// </summary>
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
        var social = SocialHands.Instance;
        void Pose() => ReachOutPose(false, host.Center);
        static float ReasonAt() => CueLog.Capture.Hand(false).ReasonAt;
        try
        {
            yield return ReachOutTurnAway(c, host);
            if (stepSkip != null)
                yield break;
            float off = ReachOutLookOff(c, host);
            // It only grows without a catch, so any later value under it is one.
            float grab = c.data.sinceGrabFriend;
            // The quiet wait an earlier step or try left must not swallow the cue.
            social.Reset();
            float mark = CueMark();
            yield return Posed(Pose, () => c.data.isReaching, 0.5f);
            if (!c.data.isReaching)
            {
                Fail(
                    "no reach within 0.5 s of the palm held out, looking away: "
                        + ReachOutState(false)
                );
                yield break;
            }
            if (
                social.ReachOutFriend(false) != host
                || social.ReachOutWhy(false) != DenyReason.WrongAngle
            )
            {
                Fail("the reach is not on the host with WrongAngle: " + ReachOutState(false));
                yield break;
            }
            if (!ReachOutStaged(false, host, "looking away"))
                yield break;
            yield return ExpectCue(false, DenyReason.WrongAngle, mark, false, 2f);
            if (!stepOk)
                yield break;
            var cue = cueNote;
            float told = ReasonAt();
            yield return Posed(Pose, () => ReasonAt() != told, mark + 3f - CueMark());
            if (ReasonAt() != told)
            {
                Fail("the reason played a second time within 3 s of one pose");
                yield break;
            }

            yield return ReachOutDrawnBack(false, "looking away");
            if (!stepOk)
                yield break;
            yield return Posed(Pose, () => c.data.isReaching, 0.5f);
            if (!c.data.isReaching)
            {
                Fail("the palm held out again did not reach within 0.5 s: " + ReachOutState(false));
                yield break;
            }
            yield return Posed(Pose, () => ReasonAt() != told, 1.5f);
            if (ReasonAt() != told)
            {
                Fail("the reason played again for the same friend within its quiet wait");
                yield break;
            }

            if (!c.data.isReaching || social.ReachOutFriend(false) != host)
            {
                Fail("staging: no uncaught reach to close the fist on: " + ReachOutState(false));
                yield break;
            }
            // The pose's own cue must not hold back the fist's (DenyGate.SameSeconds).
            Affordance.ResetGate();
            mark = CueMark();
            Script(false).SkeletalCurls = CurlsPointGrip;
            yield return GripTo(false, 1f, 0.1f);
            yield return WaitFor(
                () => PhysicalInteraction.HandAction(false) != GripPressAction.None,
                0.5f
            );
            if (!GripIntent.IsPointing(LocalAvatar.ControllerCurls(false)))
            {
                Fail("staging: the Steam Frame fist does not read as pointing");
                yield break;
            }
            var action = PhysicalInteraction.HandAction(false);
            if (action != GripPressAction.Extension)
            {
                bool rival =
                    ReachOutHovered() != null
                    && Interaction.instance.currentHovered is not CharacterInteractible;
                Fail(
                    rival
                        ? $"staging: the hand's aim met {ReachOutHovered()}, so the fist took that ({action})"
                        : $"the fist on an uncaught reach read {action}, not the reach's ({PhysicalInteraction.LastGripNote})"
                );
                yield break;
            }
            yield return Posed(Pose, () => !c.data.isReaching, 1f);
            if (!c.data.isReaching)
            {
                Fail("the fist ended the reach: " + ReachOutState(false));
                yield break;
            }
            yield return ExpectCue(false, DenyReason.WrongAngle, mark, false, 1.6f);
            if (!stepOk)
                yield break;
            if (!ReachOutStaged(false, host, "the fist, looking away"))
                yield break;
            Script(false).SkeletalCurls = null;
            yield return ReachOutOpen(false);
            yield return WaitFor(() => !c.data.isReaching, 0.5f);
            if (c.data.isReaching)
            {
                Fail("the reach went on after the fist was drawn back and opened");
                yield break;
            }
            if (c.data.sinceGrabFriend < grab)
            {
                Fail("the reach caught the host while A looked away");
                yield break;
            }
            stepNote = F(
                $"look {off:0} deg off: reaching, {cue}, once; pointing fist: {action}, {cueNote}"
            );
            yield return ReachOutPark();
            ReachOutTurnBack();
        }
        finally
        {
            ReachOutTidy();
        }
    }

    /// <summary>
    /// vr.422-reach-out-idle: the webbed host in the look cone and a hand that must not reach: the arm out with the palm
    /// turned away, down past them or square to them (a handshake), a half-bent arm and one out to the side with the palm on
    /// them, and a fist closed inside the dwell (#79). The same arm with only the wrist turned must reach. On the dummy also
    /// arms swinging at the sides, a straight-arm wave (mp-check fails any emote outside the emote step), and an Apple at the
    /// hand and one it points at, which go first. Mutants: <c>FacingDegrees</c> reading the arm alone; the GripPreview term
    /// dropped from <c>HandBusy</c> (the pointed Apple). Ends with the host webbed (FriendJudge).
    /// </summary>
    IEnumerator MpReachOutIdle()
    {
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ReachOutStandOff();
        if (stepSkip != null || !stepOk)
            yield break;
        var host = Host();
        try
        {
            yield return ReachOutLook(host.Center);
            yield return ReachOutPark();
            yield return WaitFor(() => SocialHands.Instance.ReachOutFriend(false) == null, 2f);
            if (SocialHands.Instance.ReachOutFriend(false) != null)
            {
                SetupFailed("the host stayed picked with the hand parked: " + ReachOutState(false));
                yield break;
            }
            Script(false).Grip = 0f;
            yield return ReachOutNoReach(
                false,
                host,
                "palm turned away",
                () => ReachOutPose(false, host.Center, palmOff: 180f),
                1f,
                needPalm: false,
                palmAway: true
            );
            if (!stepOk)
                yield break;
            yield return ReachOutNoReach(
                false,
                host,
                "palm down past the host",
                () => ReachOutPose(false, host.Center, palmOff: 100f),
                1f,
                needPalm: false,
                palmAway: true
            );
            if (!stepOk)
                yield break;
            yield return ReachOutNoReach(
                false,
                host,
                "handshake wrist",
                () => ReachOutSquare(false, host),
                1f,
                needPalm: false,
                palmAway: true
            );
            if (!stepOk)
                yield break;
            yield return ReachOutNoReach(
                false,
                host,
                "half-bent arm",
                () => ReachOutPose(false, host.Center, 0.45f),
                1f,
                needArm: false
            );
            if (!stepOk)
                yield break;
            yield return ReachOutNoReach(
                false,
                host,
                "arm out to the side",
                () => ReachOutPose(false, host.Center, yawOff: 90f),
                1f,
                needArm: false
            );
            if (!stepOk)
                yield break;
            yield return ReachOutPark();
            yield return ReachOutNoReach(
                true,
                host,
                "left palm turned away",
                () => ReachOutPose(true, host.Center, palmOff: 180f),
                1f,
                needPalm: false,
                palmAway: true
            );
            if (!stepOk)
                yield break;
            yield return ReachOutPark();

            // Snapped onto the host and closed within 0.05 s: shorter than the dwell (#79). The scripted thumb stays off the
            // buttons on purpose: this fist must not be the thumbs-up every peer sees (#146; mp-check fails on any).
            ReachOutPose(false, host.Center);
            yield return GripTo(false, 1f, 0.05f);
            yield return ReachOutNoReach(
                false,
                host,
                "snap grip",
                () => ReachOutPose(false, host.Center),
                0.5f,
                also: () => ReachOutClaimed(false)
            );
            if (!stepOk)
                yield break;
            yield return ReachOutOpen(false);

            // The pair to the poses above: the same arm, only the wrist turned.
            yield return ReachOutCatches(false, host, () => ReachOutPose(false, host.Center));
            if (!stepOk)
                yield break;
            string note = F(
                $"palm away, down, square, half-bent, to the side, left palm away and a snap grip: no reach; the wrist turned to them: reached in {reachOutStarted:0.00} s"
            );
            yield return ReachOutWebbed();
            if (!stepOk)
                yield break;
            if (DummyFriend.Active)
            {
                yield return ReachOutArmsMoving(host);
                if (!stepOk)
                    yield break;
                note += "; " + stepNote;
                yield return ReachOutItemFirst(host);
                if (!stepOk)
                    yield break;
                note += "; an Apple at the hand and one pointed at went first";
            }
            stepNote = note;
            yield return ReachOutPark();
        }
        finally
        {
            ReachOutTidy();
        }
    }

    /// <summary>vr.422 (a) and (b): both arms swinging at the sides, and a raised straight-arm wave with the palm on the
    /// host. The wave runs from the frame the hand arrives and is parked from its last stroke: held still for 0.15 s, the
    /// raised palm is a reach.</summary>
    IEnumerator ReachOutArmsMoving(Character host)
    {
        float start = Now;
        void Swing()
        {
            HeadFrame(out _, out _, out var right);
            float degrees = 40f * Mathf.Sin(2f * Mathf.PI * (Now - start));
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 0;
                // Opposite arms, as in a walk; a turn about the right axis swings a hanging arm back.
                var arm = Quaternion.AngleAxis(left ? degrees : -degrees, right) * Vector3.down;
                HoldTurn(left, PalmTurn(left, arm, left ? right : -right));
                SetHand(left, ReachOutShoulderNow(left) + arm * 0.65f);
            }
        }
        yield return ReachOutNoReach(
            false,
            host,
            "arms swinging at the sides",
            Swing,
            2f,
            needArm: false,
            needPalm: false
        );
        if (!stepOk)
            yield break;
        yield return ReachOutPark();
        stepNote = "arms swinging: no reach";
        if (!EmotesFeature.Gestures.Value || GestureEmotes.WaveAnim == null)
        {
            stepNote += "; wave left out: gesture emotes are off or the wheel has no wave";
            yield break;
        }
        // Past the emote cooldown (2 s) and a wave still going on.
        yield return Wait(2.5f);
        int plays = GestureEmotes.PlayCount;
        start = Now;
        void Wave()
        {
            var to = ReachOutDirection(false, host.Center);
            var across = Vector3.Cross(Vector3.up, to).normalized;
            // The palm square on them, fingers up; the hand just under the eyes, where a wave counts as raised.
            HoldTurn(false, PalmTurn(false, Vector3.up, to));
            SetHand(
                false,
                ReachOutShoulderNow(false)
                    + Flat(to) * 0.5f
                    + Vector3.up * 0.22f
                    + across * (0.2f * Mathf.Sin(2f * Mathf.PI * 1.5f * (Now - start)))
            );
        }
        yield return ReachOutNoReach(
            false,
            host,
            "straight-arm wave",
            Wave,
            1.6f,
            needArm: false,
            needPalm: false
        );
        if (!stepOk)
            yield break;
        yield return ReachOutPark();
        if (GestureEmotes.PlayCount == plays || GestureEmotes.LastPlayed != GestureEmotes.WaveAnim)
        {
            Fail(
                $"the straight-arm wave at the host played no wave emote (last '{GestureEmotes.LastPlayed}')"
            );
            yield break;
        }
        stepNote += ", a straight-arm wave only waved";
        yield return Wait(2f);
    }

    /// <summary>vr.422 (c) and (d): the palm on the host with an Apple at the hand, then with the arm between the host and an
    /// Apple the hand points at. Both glow, stop the reach and are what the grip takes.</summary>
    IEnumerator ReachOutItemFirst(Character host)
    {
        var rig = VRRig.Instance;
        var c = Character.localCharacter;
        Vector3 AtHand() => rig.Origin.TransformPoint(ReachOutAt(false, host.Center, ReachOutFull));
        var apple = SpawnTestItem("Apple", AtHand());
        if (apple == null)
            yield break;
        // There before the hand is.
        yield return Wait(0.2f);
        void AtItem()
        {
            PutItem(apple, AtHand());
            ReachOutPose(false, host.Center);
        }
        float glowBy = Now + 0.3f;
        yield return ReachOutNoReach(
            false,
            host,
            "an Apple at the hand",
            AtItem,
            1f,
            also: () =>
                Now > glowBy && !ReferenceEquals(PhysicalInteraction.GripPreview(false), apple)
                    ? "it does not glow"
                    : null
        );
        if (!stepOk)
            yield break;
        yield return ReachOutTakes(apple, "an Apple at the hand", AtItem);
        if (!stepOk)
            yield break;
        // Parked with the Apple in hand: an emptied palm on the host would free them.
        yield return ReachOutPark();
        yield return FreeHands();
        if (!stepOk)
            yield break;

        // Pointed at, 1.5 m out to the host's right. A hand aimed with its thumb up has the palm to its left, toward them:
        // the turn is widened until the palm rule alone would start.
        var eye = rig.Head.position;
        var spot = Vector3.zero;
        for (float yaw = 30f; yaw <= 60f; yaw += 10f)
        {
            spot =
                eye
                + Quaternion.AngleAxis(yaw, Vector3.up)
                    * Flat(host.Center - eye)
                    * Mathf.Sqrt(1.5f * 1.5f - 0.5f * 0.5f)
                + Vector3.down * 0.5f;
            var palm = Vector3.Cross(ReachOutDirection(false, spot), Vector3.up);
            if (Vector3.Angle(palm, ReachOutDirection(false, host.Center)) < 70f)
                break;
        }
        var far = SpawnTestItem("Apple", spot);
        if (far == null)
            yield break;
        yield return Wait(0.2f);
        FreeTurn(false);
        SetHand(false, ReachOutAt(false, spot, 0.8f));
        // AimHand every frame, no SetHand: that would undo the turn.
        void Aim()
        {
            if (far != null)
                AimHand(rig, false, far.Center());
        }
        bool Pointed() =>
            PhysicalInteraction.PreviewPointed(false)
            && ReferenceEquals(PhysicalInteraction.GripPreview(false), far);
        glowBy = Now + 0.5f;
        yield return ReachOutNoReach(
            false,
            host,
            "pointing at an Apple",
            Aim,
            1.5f,
            also: () =>
                Now > glowBy && !Pointed()
                    ? $"it does not glow as pointed at ({PhysicalInteraction.PreviewNote(false)}, {FlatDistance(far.Center(), c.Center):0.00} m)"
                    : null
        );
        if (!stepOk)
            yield break;
        yield return ReachOutTakes(far, "pointing at an Apple", Aim);
        if (!stepOk)
            yield break;
        yield return ReachOutPark();
        yield return FreeHands();
    }

    /// <summary>
    /// vr.423-reach-out-hands-full: holding an item, the free hand's open palm at the webbed host is refused HandsFull (the
    /// game's CanGrab, CharacterGrabbing.cs:319-321), at once by a fist too, and nothing catches. Then the #149 pair
    /// (<see cref="ReachOutCompassInPath"/>). The item is fetched before the web: the fetch stretches an open, empty hand,
    /// which would catch a webbed host within 4 m, while with an item in hand the game reaches for nobody, so the web lasts.
    /// Mutant: the hands-full answer deleted from <c>OnGripPress</c>. Ends with the host webbed (FriendJudge).
    /// </summary>
    IEnumerator MpReachOutHandsFull()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // Any plain item at hand, passing over one the walk cannot reach (MP run 15b: the walk to the nearest stuck 1.1 m
        // short). The #149 phase needs a second grip, so the Compass goes first.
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
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ReachOutStandOff(freeHands: false);
        if (stepSkip != null || !stepOk || c.data.currentItem == null)
        {
            stepSkip ??=
                c.data.currentItem == null
                    ? SelfTestReport.CouldNotSetUp("the item left the hand on the walk")
                    : null;
            yield return ReachOutPark();
            yield return FreeHands();
            yield break;
        }
        bool free = !LocalHold.ItemInLeftHand;
        var host = Host();
        void Pose() => ReachOutPose(free, host.Center);
        try
        {
            yield return ReachOutLook(host.Center);
            // The holding hand low on its own side, clear of the arm, so this asks about a hand with nothing beside it.
            yield return CarryFoodBack(!free);
            // The quiet wait an earlier step or try left must not swallow the cue.
            SocialHands.Instance.Reset();
            float mark = CueMark();
            yield return Posed(
                Pose,
                () => CueLog.Capture.Fired(free, DenyReason.HandsFull, mark, out _),
                1f
            );
            yield return ExpectCue(free, DenyReason.HandsFull, mark);
            if (!stepOk)
            {
                failNote += "; " + ReachOutState(free);
                yield break;
            }
            var cue = cueNote;
            yield return ReachOutNoReach(free, host, "holding an item", Pose, 0.5f);
            if (!stepOk)
                yield break;

            Affordance.ResetGate();
            mark = CueMark();
            yield return GripTo(free, 1f, 0.05f);
            yield return WaitFor(
                () => PhysicalInteraction.HandAction(free) != GripPressAction.None,
                0.2f
            );
            if (ReachOutHovered() is { } rival)
            {
                Fail($"staging: the game hovered {rival} at the press, so the grip was for that");
                yield break;
            }
            // 0.3 s from the press, which the 0.05 s ramp makes.
            yield return ExpectCue(free, DenyReason.HandsFull, mark, 0.35f);
            if (!stepOk)
                yield break;
            var pressed = cueNote;
            yield return ReachOutNoReach(free, host, "a fist holding an item", Pose, 0.5f);
            if (!stepOk)
                yield break;
            stepNote = $"open palm refused: {cue}; fist: {pressed}";
            yield return ReachOutOpen(free);
            yield return ReachOutCompassInPath(free, host, 0f, joins: false);
            if (!stepOk)
                yield break;
            yield return ReachOutOpen(free);
            // Toward the holding hand's side.
            yield return ReachOutCompassInPath(free, host, free ? 40f : -40f, joins: true);
            if (!stepOk)
                yield break;
            yield return ReachOutOpen(free);
            yield return ReachOutPark();
            yield return FreeHands();
        }
        finally
        {
            ReachOutTidy();
        }
    }

    /// <summary>
    /// vr.423's #149 pair: the held Compass brought beside the reaching hand, its second grip inside
    /// <see cref="TwoHandPose.SecondGripReach"/> of that hand but outside the tight grab radius. With the arm on the host
    /// the grip must not join the Compass and is refused HandsFull. With the arm <paramref name="yawOff"/> degrees off and
    /// the palm still on them (<paramref name="joins"/>) the wide reach cone still holds them, yet the grip is an ordinary
    /// second-hand join (Core <see cref="PalmReach.PassDegrees"/>). Mutants: <c>&amp;&amp; !reachWins</c> dropped in
    /// GripIntent.OnPress (the first reads SecondHand); <c>ReachingPast</c> returning <c>On</c> alone (the second does not).
    /// </summary>
    IEnumerator ReachOutCompassInPath(bool free, Character host, float yawOff, bool joins)
    {
        string what = joins ? "#149 join" : "#149 pass";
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
            float near = grab + 0.02f;
            float far = TwoHandPose.SecondGripReach - 0.02f;
            float d = 0f;
            // Steered by the item itself until it has rested there: it lags its controller by up to half a metre while
            // the body turns under the arms (b60: 0.12 to 0.42 m from the hand after a fixed 0.5 s).
            float restedFor = 0f;
            for (float end = Now + 6f; Now < end && restedFor < 0.3f; )
            {
                ReachOutPose(free, host.Center, yawOff: yawOff);
                var pf = rig.Hand(free).position;
                info.SecondLineWorld(!free, out var a, out var b);
                var q = NearestOnSegment(pf, a, b);
                // Beside the arm line on the holding hand's side, where the Compass would swing in, and a little back
                // from the hand, so the holding arm is not at its full stretch.
                var ahead = Quaternion.AngleAxis(yawOff, Vector3.up) * Flat(host.Center - pf);
                var side = (
                    Vector3.Cross(Vector3.up, ahead) * (free ? 1f : -1f) - ahead * 0.5f
                ).normalized;
                var move = HandScript
                    .Steer((pf + side * 0.18f - q).N(), Time.unscaledDeltaTime)
                    .U();
                var shoulder = ReachOutShoulderNow(!free);
                Script(!free).Position =
                    shoulder
                    + Vector3.ClampMagnitude(
                        Script(!free).Position + rig.Origin.InverseTransformVector(move) - shoulder,
                        PalmReach.Arm * 0.95f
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
            if (SocialHands.Instance.ReachOutFriend(free) != host)
            {
                Fail(
                    $"{what}: the Compass beside the hand dropped the pick on the host: {ReachOutState(free)} ({PhysicalInteraction.PreviewNote(free)})"
                );
                yield break;
            }
            Affordance.ResetGate();
            float mark = CueMark();
            yield return GripTo(free, 1f, 0.1f);
            // The hand reads the ramp's last value in the next frame (GroundGrip, #354).
            yield return WaitFor(
                () => PhysicalInteraction.HandAction(free) != GripPressAction.None,
                0.5f
            );
            var action = PhysicalInteraction.HandAction(free);
            if (joins)
            {
                yield return WaitFor(() => LocalHold.TwoHand, 0.5f);
                if (action != GripPressAction.SecondHand || !LocalHold.TwoHand)
                {
                    Fail(
                        F(
                            $"{what}: the press read {action}, two-handed {LocalHold.TwoHand}, not an ordinary join with the arm {yawOff:0} deg off the host ({PhysicalInteraction.LastGripNote})"
                        )
                    );
                    yield break;
                }
                stepNote += F($"; {what}: arm {yawOff:0} deg off, SecondHand");
                yield break;
            }
            if (action == GripPressAction.SecondHand || LocalHold.TwoHand)
            {
                Fail(
                    $"{what}: the reaching hand joined the Compass ({action}, two-handed {LocalHold.TwoHand})"
                );
                yield break;
            }
            yield return ExpectCue(free, DenyReason.HandsFull, mark);
            if (!stepOk)
                yield break;
            yield return ReachOutNoReach(
                free,
                host,
                what,
                () => ReachOutPose(free, host.Center),
                0.5f
            );
            if (stepOk)
                stepNote += F(
                    $"; {what}: Compass second grip {d:0.00} m from the reaching hand, {action}, HandsFull"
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

    /// <summary>
    /// vr.424-reach-out-far: an open palm held out at the webbed host 3 m away, no grip at any time, starts the game's reach
    /// within 0.5 s, catches them and frees them, and drawing the hand back ends it; the right hand, then the left with the
    /// host webbed again. This is the step that fails without #451's rule, where no reach starts from the pose. On the dummy
    /// four phases follow (<see cref="ReachOutLetGoByLook"/>, <see cref="ReachOutPackOnAim"/>,
    /// <see cref="ReachOutFallFist"/>, <see cref="ReachOutUpFist"/>), the one that leaves the friend webbed first. The step
    /// must end with the friend caught and out of the web (FriendJudge: Web at most 0.05, last grabbed at most 5 s before),
    /// so nothing slower than the park follows the last catch.
    /// </summary>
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
        string note = "";
        try
        {
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 1;
                void Pose() => ReachOutPose(left, host.Center);
                if (left)
                {
                    yield return ReachOutWebbed();
                    if (!stepOk)
                        yield break;
                }
                yield return ReachOutLook(host.Center);
                yield return ReachOutCatches(left, host, Pose);
                if (!stepOk)
                    yield break;
                float caught = Now;
                yield return Posed(Pose, () => !host.refs.afflictions.isStruggling, 3f);
                if (host.refs.afflictions.isStruggling)
                {
                    Fail("the reach caught the host, but the host was still webbed 3 s later");
                    yield break;
                }
                float free = Now - caught;
                if (
                    Script(left).Grip != 0f
                    || PhysicalInteraction.HandAction(left) != GripPressAction.None
                )
                {
                    Fail(
                        F(
                            $"the {Side(left)} hand gripped (script {Script(left).Grip:0.00}, {PhysicalInteraction.HandAction(left)}): the palm alone must do it"
                        )
                    );
                    yield break;
                }
                yield return ReachOutDrawnBack(left, $"{Side(left)} hand");
                if (!stepOk)
                    yield break;
                note += F(
                    $"{(left ? "; " : "")}{Side(left)} palm from {Vector3.Distance(c.Center, host.Center):0.0} m, no grip: reached in {reachOutStarted:0.00} s, caught, free {free:0.0} s later"
                );
            }
            if (DummyFriend.Active)
            {
                yield return ReachOutLetGoByLook(c, host);
                if (!stepOk)
                    yield break;
                note += "; " + stepNote;
                yield return ReachOutPackOnAim(c, host);
                if (!stepOk)
                    yield break;
                note += "; " + stepNote;
                yield return ReachOutFallFist(c, host);
                if (!stepOk)
                    yield break;
                note += "; " + stepNote;
                yield return ReachOutUpFist(c, host);
                if (!stepOk)
                    yield break;
                note += "; " + stepNote;
            }
            stepNote = note;
            yield return ReachOutPark();
        }
        finally
        {
            ReachOutTidy();
        }
    }

    /// <summary>
    /// vr.424's first phase on the dummy: a caught friend is let go by the look, and the hand is an ordinary hand again. The
    /// rig turns 100 degrees on the frame of the catch, the arm and palm kept on the friend, who is webbed again once the
    /// look has left the game's cone: a catch in between would take the web off. An Apple at the hand then tells the two
    /// states apart: a reach that has not caught ends at once with an item there, one that has holds for a second after the
    /// last catch (Core <see cref="PalmReach.HelpGrace"/>). Mutant: <c>PalmReach.Holds</c> returning <c>Caught</c>.
    /// Leaves the friend webbed.
    /// </summary>
    IEnumerator ReachOutLetGoByLook(Character c, Character host)
    {
        const string What = "let go by the look";
        void Pose() => ReachOutPose(false, host.Center);
        yield return ReachOutWebbed();
        if (!stepOk)
            yield break;
        yield return ReachOutLook(host.Center);
        var apple = SpawnTestItem("Apple", ReachOutBehind(c));
        if (apple == null)
            yield break;
        yield return ReachOutCatches(false, host, Pose);
        if (!stepOk)
            yield break;
        // The glance would hold the head on the friend through the turn.
        EndGlance();
        VRRig.Instance.RotateYaw(-100f);
        reachOutTurned = true;
        yield return Posed(Pose, () => ReachOutLookOff(c, host) >= ReachOutAway, 0.6f);
        // The look follows the rig a frame or more late, and Reach reads it every physics step: one with it off.
        yield return new WaitForFixedUpdate();
        float since = c.data.sinceGrabFriend;
        if (ReachOutLookOff(c, host) < ReachOutAway || since > 0.6f)
        {
            Fail(
                F(
                    $"staging: {What}: the look stood {ReachOutLookOff(c, host):0} deg off {since:0.00} s after the last catch, wanted {ReachOutAway:0} within 0.6 s"
                )
            );
            yield break;
        }
        // Not ReachOutWebbed: it would park the hand.
        yield return Ask(MpRequest.Web, afterWarp: false);
        if (AskFailed)
            yield break;
        yield return Posed(Pose, () => CharacterGrabbing.TargetCanBeHelped(host, c), 0.3f);
        void WithApple()
        {
            Pose();
            PutItem(apple, VRRig.Instance.Hand(false).position);
        }
        bool held = false;
        while (true)
        {
            WithApple();
            yield return null;
            float now = c.data.sinceGrabFriend;
            string wrong =
                ReachOutLookOff(c, host) < ReachOutAway ? "the look came back to the host"
                : !CharacterGrabbing.TargetCanBeHelped(host, c) ? "the host needs no help"
                : now < since ? "the host was caught again"
                : null;
            if (wrong != null)
            {
                Fail(F($"staging: {What}: {wrong}, {now:0.00} s after the last catch"));
                yield break;
            }
            since = now;
            if (!held && since >= 0.85f)
            {
                held = true;
                if (!c.data.isReaching)
                {
                    Fail(
                        F(
                            $"staging: {What}: the reach was over {since:0.00} s after the last catch, so nothing shows the hand held a caught friend: {ReachOutState(false)}"
                        )
                    );
                    yield break;
                }
            }
            if (held && !c.data.isReaching)
                break;
            if (since > 1.7f)
            {
                Fail(
                    F(
                        $"{What}: still reaching {since:0.00} s after the last catch, an item at the hand: {ReachOutState(false)}"
                    )
                );
                yield break;
            }
        }
        yield return ReachOutTakes(apple, What, WithApple);
        if (!stepOk)
            yield break;
        yield return ReachOutPark();
        yield return FreeHands();
        if (!stepOk)
            yield break;
        ReachOutTurnBack();
        yield return Wait(0.3f);
        stepNote = F(
            $"{What}: over {since:0.00} s after the last catch, then the hand took an Apple"
        );
    }

    /// <summary>
    /// vr.424's second phase on the dummy: a backpack comes onto the aim of the hand that has just caught the friend, as a
    /// caught friend's own pack does when the game pulls them close. The reach must hold and the pack's wheel stay shut;
    /// the same pack then opens for the hand drawn in, which proves it was a target. Mutant: <c>HoldsFriend</c> dropped
    /// from both <c>PackPanel.CanPoint</c> and <c>UpdateReachOut</c>.
    /// </summary>
    IEnumerator ReachOutPackOnAim(Character c, Character host)
    {
        const string What = "a pack on the aim";
        if (!Inventory.PackHold.PanelOn)
        {
            stepNote = What + ": left out, the pack panel is off";
            yield break;
        }
        var rig = VRRig.Instance;
        void Pose() => ReachOutPose(false, host.Center);
        yield return ReachOutWebbed();
        if (!stepOk)
            yield break;
        yield return ReachOutLook(host.Center);
        var pack = SpawnTestItem("Backpack", ReachOutBehind(c));
        if (pack == null)
            yield break;
        yield return ReachOutCatches(false, host, Pose);
        if (!stepOk)
            yield break;
        float helped = Now;
        for (float end = Now + 0.7f; Now < end; )
        {
            Pose();
            var aim = rig.Aim(false);
            PutItem(pack, pack.transform.position + aim.position + aim.forward - pack.Center());
            yield return null;
            if (CharacterGrabbing.TargetCanBeHelped(host, c))
                helped = Now;
            if (Now - helped > 0.8f)
            {
                Fail($"staging: {What}: the host was up too long for the reach to hold");
                yield break;
            }
            if (!c.data.isReaching || Panels.PointHand == 1)
            {
                Fail(
                    $"{What}: reaching {c.data.isReaching}, the wheel on the reaching hand {Panels.PointHand == 1}: {ReachOutState(false)}"
                );
                yield break;
            }
        }
        var ray = rig.Aim(false);
        bool meets =
            HandAim.FirstHit(
                c,
                ray.position,
                ray.forward,
                PackDrop.PointSearch,
                out var hit,
                QueryTriggerInteraction.Ignore
            ) && ReferenceEquals(hit.collider.GetComponentInParent<Item>(), pack);
        float away = Vector3.Distance(rig.Head.position, pack.Center());
        if (!meets || away >= 1.8f)
        {
            Fail(F($"staging: {What}: the ray meets it {meets}, {away:0.00} m from the head"));
            yield break;
        }
        yield return ReachOutDrawnBack(false, What);
        if (!stepOk)
            yield break;
        yield return AimFor(rig, false, () => pack.Center(), 0.5f, () => Panels.PointHand == 1);
        if (Panels.PointHand != 1)
        {
            Fail(
                F(
                    $"staging: {What}: the drawn-in hand did not open its wheel in 0.5 s ({away:0.00} m from the head), so it was no target"
                )
            );
            yield break;
        }
        DespawnOne(pack.gameObject);
        yield return WaitFor(() => Panels.PointHand < 0, 1f);
        stepNote = What + ": the reach held, no wheel; it opened for the drawn-in hand";
    }

    /// <summary>
    /// vr.424's third phase on the dummy: A jumps on the frame of the catch and closes the fist once the body has been off
    /// the ground past the grace (<see cref="GripIntent.OnFeet"/>): that grip is the wall catch, never the friend's. The
    /// freed friend keeps the pick for <see cref="PalmReach.HelpGrace"/>, so the reach is still live at the press.
    /// Mutant: <c>PalmReach.TakesClench</c> ignoring <c>OnFeet</c>.
    /// </summary>
    IEnumerator ReachOutFallFist(Character c, Character host)
    {
        const string What = "a fist in a fall";
        void Pose() => ReachOutPose(false, host.Center);
        bool Falling() => !GripIntent.OnFeet(c.data.isGrounded, c.data.sinceGrounded);
        yield return ReachOutWebbed();
        if (!stepOk)
            yield break;
        yield return ReachOutLook(host.Center);
        yield return ReachOutCatches(false, host, Pose);
        if (!stepOk)
            yield break;
        yield return PressJump();
        // The game holds sinceGrounded at 0 for a jump's first 0.1 s (CharacterMovement.cs:655-662).
        yield return Posed(Pose, Falling, 1f);
        bool Live() =>
            Falling() && c.data.isReaching && SocialHands.Instance.ReachOutFriend(false) == host;
        if (!Live())
        {
            Fail($"staging: {What}: no live reach off the ground: {ReachOutState(false)}");
            yield break;
        }
        yield return GripTo(false, 1f, 0.03f);
        yield return Posed(Pose, () => PhysicalInteraction.GripClosed(false), 0.1f);
        if (!Live() || !PhysicalInteraction.GripClosed(false))
        {
            Fail(
                $"staging: {What}: closed {PhysicalInteraction.GripClosed(false)}, no live reach off the ground at the press: {ReachOutState(false)}"
            );
            yield break;
        }
        while (Falling() && PhysicalInteraction.HandAction(false) != GripPressAction.Extension)
        {
            Pose();
            yield return null;
        }
        // The press was read off the ground, and a grip keeps what it took until it opens.
        if (PhysicalInteraction.HandAction(false) == GripPressAction.Extension)
        {
            Fail($"{What}: the friend took the grip ({PhysicalInteraction.LastGripNote})");
            yield break;
        }
        stepNote = $"{What}: {PhysicalInteraction.HandAction(false)}, not the friend's";
        yield return ReachOutOpen(false);
        yield return WaitFor(() => c.data.isGrounded, 3f);
    }

    /// <summary>
    /// vr.424's last phase on the dummy: a fist closed on the catch and kept closed lets go a second after the friend is up,
    /// keeps its grip, and holds them again when they need it again. Mutant: <c>Reaches</c> ignoring
    /// <see cref="PalmReach.InTrouble"/>. Ends the step with the friend just caught and free.
    /// </summary>
    IEnumerator ReachOutUpFist(Character c, Character host)
    {
        const string What = "a fist kept closed";
        void Pose() => ReachOutPose(false, host.Center);
        yield return ReachOutWebbed();
        if (!stepOk)
            yield break;
        yield return ReachOutLook(host.Center);
        yield return ReachOutCatches(false, host, Pose);
        if (!stepOk)
            yield break;
        float caught = Now;
        void Fist()
        {
            Pose();
            Script(false).Grip = Mathf.Clamp01((Now - caught) / 0.1f);
        }
        static bool Owned() => PhysicalInteraction.HandAction(false) == GripPressAction.Extension;
        yield return Posed(Fist, () => !c.data.isReaching, 0.6f);
        if (!c.data.isReaching || !Owned())
        {
            Fail(
                F(
                    $"{What}: {Now - caught:0.00} s after the catch reaching {c.data.isReaching}, the grip {PhysicalInteraction.HandAction(false)}: {ReachOutState(false)}"
                )
            );
            yield break;
        }
        yield return Posed(Fist, () => !c.data.isReaching, caught + 1.7f - Now);
        if (c.data.isReaching)
        {
            Fail(
                F(
                    $"{What}: still reaching {Now - caught:0.00} s after the catch, the friend up: {ReachOutState(false)}"
                )
            );
            yield break;
        }
        float over = Now - caught;
        yield return Posed(Fist, () => c.data.isReaching || !Owned(), 0.5f);
        if (c.data.isReaching || !Owned())
        {
            Fail(
                $"{What}: after it let go, reaching {c.data.isReaching}, the grip {PhysicalInteraction.HandAction(false)}"
            );
            yield break;
        }
        // Not ReachOutWebbed: the fist stays where it is.
        yield return Ask(MpRequest.Web, afterWarp: false);
        if (AskFailed)
            yield break;
        yield return Posed(Fist, () => c.data.isReaching && c.data.sinceGrabFriend < 0.3f, 1f);
        if (!c.data.isReaching || c.data.sinceGrabFriend >= 0.3f)
        {
            Fail(
                $"{What}: the friend webbed again was not caught within 1 s: {ReachOutState(false)}"
            );
            yield break;
        }
        yield return Posed(Fist, () => !host.refs.afflictions.isStruggling, 3f);
        if (host.refs.afflictions.isStruggling)
        {
            Fail($"{What}: caught again, but still webbed 3 s later");
            yield break;
        }
        yield return ReachOutOpen(false);
        stepNote = F($"{What}: let go {over:0.00} s after the catch, caught them again");
    }

    /// <summary>
    /// vr.425-reach-out-grace-fist (#79): the reach is on, the look turned away so it catches nobody, then the arm draws in to
    /// 0.40 of its length: the reach ends, with no grace. A fist closed there, the palm still on the host, must not reach.
    /// Ends with the host still webbed (FriendJudge), so the hands are parked before A turns back.
    /// </summary>
    IEnumerator MpReachOutGraceFist()
    {
        yield return ReachOutWebbed();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return ReachOutStandOff();
        if (stepSkip != null || !stepOk)
            yield break;
        var c = Character.localCharacter;
        var host = Host();
        void Bent() => ReachOutPose(false, host.Center, 0.4f);
        try
        {
            yield return ReachOutTurnAway(c, host);
            if (stepSkip != null)
                yield break;
            yield return Posed(
                () => ReachOutPose(false, host.Center),
                () => c.data.isReaching,
                0.5f
            );
            if (!c.data.isReaching)
            {
                Fail("no reach within 0.5 s of the palm held out: " + ReachOutState(false));
                yield break;
            }
            float start = Now;
            yield return Posed(Bent, () => !c.data.isReaching, 0.5f);
            if (c.data.isReaching)
            {
                Fail("the reach went on 0.5 s after the arm drew in: " + ReachOutState(false));
                yield break;
            }
            float over = Now - start;
            yield return GripTo(false, 1f, 0.05f);
            // The press is read the frame after the ramp ends (#347).
            yield return WaitFor(
                () => PhysicalInteraction.HandAction(false) != GripPressAction.None,
                0.25f
            );
            var action = PhysicalInteraction.HandAction(false);
            if (action == GripPressAction.None)
            {
                Fail("staging: no press");
                yield break;
            }
            yield return ReachOutNoReach(
                false,
                host,
                "a fist on a drawn-in arm",
                Bent,
                0.5f,
                needArm: false,
                also: () => ReachOutClaimed(false)
            );
            if (!stepOk)
                yield break;
            stepNote = F(
                $"the arm drawn in ended the reach in {over:0.00} s; a fist there: {action}, no reach"
            );
            yield return ReachOutOpen(false);
            yield return ReachOutPark();
            ReachOutTurnBack();
        }
        finally
        {
            ReachOutTidy();
        }
    }

    /// <summary>
    /// vr.420-reach-out-ledge (the issue's pose): A stands at a lip over a 2.3-4 m steep drop, the host warped
    /// onto the face below (<see cref="HostTo"/>, so with either side hosting) and climbing (<see cref="MpRequest.StartClimb"/>), so
    /// helpable (TargetCanBeHelped: climbing below, CharacterGrabbing.cs:304). A looks down at them and holds an open palm
    /// down to them: the game's reach catches and drags them up (CharacterGrabbing.Reach, :269-275).
    /// </summary>
    IEnumerator MpReachOutLedge() => MpReachOutLedge(LedgeReach);

    /// <summary><see cref="MpReachOutLedge()"/> with another <paramref name="reach"/> from the lip, the host climbing
    /// below (dummy.vr.451, #451). A reach sets <see cref="ledgeHostLeft"/> when the host left the face before it
    /// caught them.</summary>
    IEnumerator MpReachOutLedge(Func<Character, Character, IEnumerator> reach)
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // Before the host climbs: a climber below is helpable.
        yield return ReachOutPark();
        var c = Character.localCharacter;
        warpHome = c.Center;
        yield return LedgeSpot(c);
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        // The host can leave the face between the setup and the reach, which then has nobody in trouble to help (b66 c1, c2b,
        // r2f: the same lip): staged once more.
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
            yield return ReachOutPark();
        }
        if (ledgeHostLeft != null)
            SetupSkip("the host left the face before the catch twice: " + ledgeHostLeft);
        yield return BringHostBack(c, host);
    }

    /// <summary>Set by a reach when the host no longer climbs below before the catch: how they stood.</summary>
    string ledgeHostLeft;

    /// <summary>The host left the face before anyone caught them: noted for <see cref="MpReachOutLedge()"/>, which stages
    /// it once more, and a failure that followed from it is taken back.</summary>
    bool LedgeHostGone(Character c, Character host)
    {
        if (host.data.isClimbing && CharacterGrabbing.TargetCanBeHelped(host, c))
            return false;
        ledgeHostLeft = LedgeHostState(c, host);
        stepOk = true;
        failNote = null;
        return true;
    }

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

    /// <summary><see cref="MpReachOutLedge()"/> from the lip, the host climbing below: the right palm held down to them, no
    /// grip, catches them; a clench and its opening with the arm still out keep them; they rise; the hand drawn to the chest
    /// ends it (looking down the lip, any lower spot still counts as an arm held out). Mutant: the clench claim removed from
    /// <c>PhysicalInteraction.Decide</c>.</summary>
    IEnumerator LedgeReach(Character c, Character host)
    {
        void Pose()
        {
            LookAtPoint(host.Center);
            ReachOutPose(false, NearestPart(host, false));
        }
        try
        {
            yield return ReachOutLook(host.Center);
            if (LedgeHostGone(c, host))
                yield break;
            float y = host.Center.y;
            float grab = c.data.sinceGrabFriend;
            yield return ReachOutCatches(false, host, Pose);
            if (!stepOk)
            {
                failNote += "; " + LedgeHostState(c, host);
                if (c.data.sinceGrabFriend >= grab)
                    LedgeHostGone(c, host);
                yield break;
            }
            var trace = new StringBuilder();
            // The highest the pull got them, the clench's 0.6 s included: off this thin wing they fall again within it.
            float peak = 0f;
            void Rising()
            {
                Pose();
                peak = Mathf.Max(peak, host.Center.y - y);
            }
            yield return ReachOutKeeps(
                false,
                host,
                "a clench on the caught host",
                Rising,
                0.6f,
                new[] { (0f, 0.3f) },
                null,
                trace
            );
            if (!stepOk)
                yield break;
            yield return Posed(Rising, () => peak >= LedgeRise || !host.data.isClimbing, 3f);
            if (peak < LedgeRise)
            {
                Fail(
                    F(
                        $"caught, but the host rose only {peak:0.00} m (climbing {host.data.isClimbing});{trace}"
                    )
                );
                yield break;
            }
            yield return ReachOutDrawnBack(false, "over the lip");
            if (!stepOk)
                yield break;
            stepNote = F(
                $"{stepNote}; palm down {c.Center.y - y:0.0} m over the lip, no grip: reached in {reachOutStarted:0.00} s, caught, kept through a clench, host rose {peak:0.00} m (climbing {host.data.isClimbing});{trace}"
            );
            yield return ReachOutPark();
        }
        finally
        {
            ReachOutTidy();
        }
    }

    /// <summary>The least the pull must lift the host (m): leaving the wall alone is no help. Up onto the ledge is
    /// dummy.vr.451c's and 451d's to show, on rock; here the host tops out on a thin wing and falls.</summary>
    const float LedgeRise = 0.3f;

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
    /// already tried. <paramref name="also"/> takes the lip's ground point, its outward heading and the hang.</summary>
    IEnumerator FindLedge(
        Character c,
        float minDrop = LedgeDropMin,
        float maxDrop = LedgeDropMax,
        float floorOut = 0f,
        float radius = LedgeRadius,
        Vector3? avoid = null,
        Func<Vector3, Vector3, Vector3, bool> also = null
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
                    if (
                        !Lip(ground.point, dir, mask, out var hang, minDrop, maxDrop, floorOut)
                        || (also != null && !also(ground.point, dir, hang))
                    )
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
        var up =
            SocialHands.Instance.ReachOutShoulder(left)
            + Vector3.up * (PeerArmStretch * PalmReach.Arm);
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
