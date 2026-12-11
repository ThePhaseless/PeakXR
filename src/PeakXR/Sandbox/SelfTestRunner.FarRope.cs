using System.Collections;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>vr.629: an empty fist does not climb a rope only the head looks at (#281).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Nearest a segment the head looks at may be to the eye (m): closer, it sits inside the start of the
    /// game's 0.5 m pick sphere, 0.25 m ahead of the eye, which reports no hit point (Interaction.cs:239-263).</summary>
    const float FarRopeLookNear = 0.8f;

    /// <summary>Farthest a segment the head looks at may be (m): inside the game's 2 m interact (Interaction.cs:7).</summary>
    const float FarRopeLookFar = 1.9f;

    /// <summary>Frames in a row the game must hover the rope before the fist closes.</summary>
    const int FarRopeHoverFrames = 2;

    /// <summary>The test rope's climbable segment (<c>RopeSegment.IsInteractible</c>, RopeSegment.cs:49-52) the head can
    /// look at with the least turn off the level world <paramref name="forward"/>, <see cref="FarRopeLookNear"/> to
    /// <see cref="FarRopeLookFar"/> from the eye; null without one. The least turn picks the hanging part ahead over
    /// the coil at the feet, which a fist at the side could reach.</summary>
    Transform AimRopeSegment(Vector3 forward)
    {
        var c = Character.localCharacter;
        var eye = EyeNow();
        Transform best = null;
        float bestAngle = float.MaxValue;
        foreach (var t in testRope.GetRopeSegments())
        {
            if (t == null)
                continue;
            float d = Vector3.Distance(t.position, eye);
            float angle = Vector3.Angle(forward, t.position - eye);
            if (
                d < FarRopeLookNear
                || d > FarRopeLookFar
                || angle >= bestAngle
                || !t.TryGetComponent<RopeSegment>(out var seg)
                || !seg.IsInteractible(c)
            )
                continue;
            best = t;
            bestAngle = angle;
        }
        return best;
    }

    /// <summary>
    /// A test rope hangs 1.4 m ahead, past the hand's reach and inside the game's 2 m interact
    /// (Interaction.cs:7). Once the head ray hovers it, a plain fist closed at the side (vr.127's) presses the grip's
    /// fallback interact on it: no rope climb, the body stays put, and the fist hand gets "Too far" (b6 log: the hip
    /// jumped 2.6 m onto a rope the head hovered, <c>GrabRopeRpc</c>, RopeSegment.cs:41-48). Then the same hand points
    /// at the hovered segment and grips: a pointed pick is a deliberate aim and still climbs it.
    /// </summary>
    IEnumerator FarRopeFistStep()
    {
        if (!InteractConfig.Instance.PhysicalGrab)
        {
            stepSkip = "Interaction.PhysicalGrab off: the gaze grab is the rope grab";
            yield break;
        }
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        yield return HangRope(height: 2.6f, ahead: 1.4f);
        if (testRope == null)
            yield break;
        // The fist hand goes to the side first, so the fist closes the frame the hover holds.
        bool hand = !VRInput.LeftHanded;
        HeadFrame(out var head, out var forward, out var right);
        var side = hand ? -right : right;
        yield return MoveTrack(
            hand,
            head + side * 0.3f + Vector3.down * 0.6f + forward * 0.05f,
            0.3f
        );
        // The head looks straight at a climbable segment, kept on it as the rope moves. The fresh rope hangs
        // somewhere else every run, partly coiled on the ground and still moving, and the fixed head ray hovered
        // it only now and then: 1 in 3 runs alone never hovered it in 3 s, or lost it in the 0.3 s before the
        // fist (#321).
        // HeadFrame's forward is in tracking space; the segments are in the world, where the rig's origin is turned.
        var aim = AimRopeSegment(Flat(rig.Origin.TransformDirection(forward)));
        if (aim == null)
        {
            SetupSkip(
                F(
                    $"no climbable rope segment {FarRopeLookNear:0.0}-{FarRopeLookFar:0.0} m from the eye to look at"
                )
            );
            yield break;
        }
        RopeSegment segment = null;
        int held = 0;
        float lookAt = Now;
        for (float until = Now + 3f; Now < until && held < FarRopeHoverFrames; )
        {
            LookAtPoint(aim.position, exact: true);
            // The test rope's own segment: another rope in the map does not count.
            segment = Interaction.instance.currentHovered as RopeSegment;
            held = segment != null && segment.rope == testRope ? held + 1 : 0;
            yield return null;
        }
        if (held < FarRopeHoverFrames)
        {
            Fail(
                F(
                    $"the rope never became the hovered target with the head on {aim.name}, {Vector3.Distance(EyeNow(), aim.position):0.00} m from the eye, {Vector3.Angle(VRRig.Instance.Head.forward, aim.position - EyeNow()):0.0} degrees off the head's ray, hovered {(Interaction.instance.currentHovered != null ? Interaction.instance.currentHovered.ToString() : "nothing")}"
                )
            );
            yield break;
        }
        var at = segment.transform.position;
        string where = F(
            $"hovered {segment.name} {FarRopeHoverFrames} frames after {Now - lookAt:0.00} s of looking at {aim.name}, {Vector3.Distance(EyeNow(), at):0.00} m from the eye"
        );

        // The fist: closed at the side, thumb off the buttons, on whatever the head looks at.
        var body0 = c.Center;
        int denials = Affordance.Count;
        where += F($", the fist {Vector3.Distance(rig.Hand(hand).position, at):0.00} m from it");
        Fist(hand, forward);
        bool climbed = false;
        float moved = 0f;
        for (float until = Now + 1.5f; Now < until; )
        {
            LookAtPoint(aim.position, exact: true);
            climbed |= c.data.isRopeClimbing;
            moved = Mathf.Max(moved, Vector3.Distance(c.Center, body0));
            yield return null;
        }
        string grip = PhysicalInteraction.LastGripNote;
        Script(hand).Grip = 0f;
        yield return Wait(0.3f);
        if (climbed || moved > 0.3f)
        {
            Fail(
                F(
                    $"an empty fist took the rope: climbing {climbed}, the body moved {moved:0.00} m; {where}; {grip}"
                )
            );
            yield return LetGoAll(c);
            yield break;
        }
        string cue = Affordance.Enabled
            ? "fist refused with Too far"
            : "cue not checked: ui.affordance off";
        if (
            Affordance.Enabled
            && (
                Affordance.Count == denials
                || Affordance.LastReason != DenyReason.OutOfReach
                || Affordance.LastLeft != hand
            )
        )
        {
            Fail(
                $"the refused fist got no Too far at its hand (denials {Affordance.Count - denials}, last {Affordance.LastReason} on the {(Affordance.LastLeft ? "left" : "right")}); {where}; {grip}"
            );
            yield break;
        }

        // A pointed pick still takes the rope.
        if (!InteractConfig.Instance.HandAimedInteract)
        {
            Note(
                F(
                    $"{cue}, body moved {moved:0.00} m; {where}; pointed half not run: Interaction.HandAimedInteract off"
                )
            );
            yield break;
        }
        Script(hand).TriggerTouch = false;
        Script(hand).Trigger = 0f;
        HandBesideHead(hand);
        for (float until = Now + 0.4f; Now < until; )
        {
            AimHand(rig, hand, at);
            yield return null;
        }
        yield return GripTo(hand, 1f, 0.1f);
        for (float until = Now + 1.5f; Now < until && !c.data.isRopeClimbing; )
        {
            AimHand(rig, hand, at);
            yield return null;
        }
        bool pointedClimbs = c.data.isRopeClimbing;
        string pointedGrip = PhysicalInteraction.LastGripNote;
        yield return LetGoAll(c);
        if (!pointedClimbs)
            Fail($"a hand pointed at the rope did not take it; {where}; {pointedGrip}");
        else
            Note(F($"{cue}, body moved {moved:0.00} m; the pointed hand climbed; {where}"));
    }
}
