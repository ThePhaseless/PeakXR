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
        Component segment = null;
        for (float until = Now + 3f; Now < until; )
        {
            segment = Interaction.instance.currentHovered as RopeSegment;
            if (segment != null)
                break;
            yield return null;
        }
        if (segment == null)
        {
            Fail("the rope never became the hovered target");
            yield break;
        }
        var at = segment.transform.position;
        string where = F(
            $"hovered {segment.name}, {Vector3.Distance(EyeNow(), at):0.00} m from the eye"
        );

        // The fist: closed at the side, thumb off the buttons, on whatever the head looks at.
        bool hand = !VRInput.LeftHanded;
        HeadFrame(out var head, out var forward, out var right);
        var side = hand ? -right : right;
        var body0 = c.Center;
        int denials = Affordance.Count;
        yield return MoveTrack(
            hand,
            head + side * 0.3f + Vector3.down * 0.6f + forward * 0.05f,
            0.3f
        );
        where += F($", the fist {Vector3.Distance(rig.Hand(hand).position, at):0.00} m from it");
        Fist(hand, forward);
        bool climbed = false;
        float moved = 0f;
        for (float until = Now + 1.5f; Now < until; )
        {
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
