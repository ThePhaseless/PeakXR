using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Climb;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>rope-remote-grab</c> (#453, "the rope did not work" in a two-player session): every single-player rope step hangs
/// a rope A owns, so none reads the path a friend's rope takes. Here B shoots the rope (<see cref="MpRequest.HangRope"/>),
/// so A's <c>Rope.GetRopeSegments</c> returns the remote collider segments RopeSyncer fills (Rope.cs:186-193, 405-441).
/// A then (a) closes an open hand on the remote segment nearest it, (b) from 1.5 m points at a climbable segment it
/// looks at and grips, and (c) from 1.5 m closes a fist at its side while only the head looks at the rope (#281).
/// (a) and (b) must rope-climb B's rope within 1 s, (c) must not.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string RopeRemoteId = "rope-remote-grab";

    /// <summary>How long (s) after B's spool-out A waits for B's rope to reach it with at least two segments.</summary>
    const float RemoteRopeWait = 5f;

    /// <summary>A grip within this of the rope line is on it (ClimbHands.LineRadius).</summary>
    const float RemoteRopeOnLine = 0.12f;

    IEnumerator MpRopeRemoteGrab()
    {
        if (!InteractConfig.Instance.PhysicalGrab)
        {
            stepSkip = "Interaction.PhysicalGrab off: the gaze grab is the rope grab";
            yield break;
        }
        if (DummyFriend.Active)
        {
            SetupSkip(
                "the dummy shares A's process, so its rope would be A's own (IsMine): two clients only"
            );
            yield break;
        }
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        HeadFrame(out _, out var forward, out _);
        var ahead = Flat(rig.Origin.TransformDirection(forward));
        if (!RopeRoom(c.Center, ahead))
        {
            SetupSkip(F($"no clear space for a hanging rope 0.7 m ahead of A at {c.Center}"));
            yield break;
        }
        var top = c.Center + ahead * 0.7f + Vector3.up * 2.6f;
        bool asked = true;
        bodyRestore = () =>
        {
            testRope = null;
            EndGlance();
            Script(true).Stick = Vector2.zero;
            if (asked)
                SendRequest(MpRequest.Line(++mpRequestId, MpRequest.HangRopeOff, Unix), out _);
        };
        // B waits out the spool-out (5 s) and 1.5 s of settling before it answers.
        yield return Ask(MpRequest.HangRope, 15f, ahead, from: top, refusalSkips: true);
        if (AskFailed)
            yield break;
        string bSaid = askAckNote;

        // B's rope on this client: the view B named, else the nearest rope not ours.
        int viewId = RopeViewId(bSaid);
        Rope rope = null;
        int count = 0;
        for (float until = Now + RemoteRopeWait; Now < until && count < 2; )
        {
            var view = viewId > 0 ? PhotonView.Find(viewId) : null;
            rope = view != null ? view.GetComponent<Rope>() : RemoteRopeNear(top);
            count = rope != null ? rope.GetRopeSegments().Count : 0;
            yield return null;
        }
        string onA =
            rope == null
                ? $"no rope of B's on this client (view {viewId}, none within 4 m of the shot point)"
                : F(
                    $"B's rope here: {count} remote segments, climbable {rope.isClimbable}, creator left {rope.creatorLeft}, mine {rope.photonView.IsMine}"
                );
        Plugin.Log.LogInfo($"[selftest] {RopeRemoteId}: B said '{bSaid}'; {onA}");
        if (rope == null)
        {
            SetupSkip($"{onA} {RemoteRopeWait:0} s after B's answer (B said '{bSaid}')");
            yield break;
        }
        if (count < 2)
        {
            Fail(
                $"{onA} {RemoteRopeWait:0} s after B's spool-out (B said '{bSaid}'): this client never got the remote segments of a rope B owns (#453 hypothesis 2, Rope.SetSyncData fills them, Rope.cs:405-441)"
            );
            yield break;
        }
        testRope = rope;
        var notes = new List<string> { "B: " + bSaid, onA };

        // (a) An open hand closes on the remote segment nearest it.
        var segment = RopeSegmentNear(false, out _, out _);
        yield return MoveTo(false, () => segment.position, 0.6f);
        var live = NearestRopeSegment(rig.Hand(false).position, out float off);
        if (live != null && off > 0.08f)
        {
            segment = live;
            yield return MoveTo(false, () => segment.position, 0.2f);
        }
        float from = Script(false).Grip;
        for (float start = Now; ; )
        {
            float t = Mathf.Clamp01((Now - start) / 0.1f);
            SetHand(false, rig.Origin.InverseTransformPoint(segment.position));
            Script(false).Grip = Mathf.Lerp(from, 1f, t);
            if (t >= 1f)
                break;
            yield return null;
        }
        float line = ClimbHands.RopeDistance(rope, rig.Hand(false).position);
        bool reached = false;
        for (float until = Now + 1f; Now < until && !reached; )
        {
            SetHand(false, rig.Origin.InverseTransformPoint(segment.position));
            reached = c.data.isRopeClimbing && c.data.heldRope == rope;
            yield return null;
        }
        string reach = F(
            $"(a) reach: hand {line:0.00} m from B's rope line at the grip, climbing B's rope {reached}; {PhysicalInteraction.LastGripNote}; {TraversalGrips.LastNote}"
        );
        Plugin.Log.LogInfo($"[selftest] {RopeRemoteId}: {reach}");
        notes.Add(reach);
        yield return ReleaseRope(c);
        if (!reached && line > RemoteRopeOnLine)
        {
            SetupSkip(
                F(
                    $"the hand closed {line:0.00} m from B's rope line, past {RemoteRopeOnLine}: it never got onto the remote rope; {string.Join("; ", notes)}"
                )
            );
            yield break;
        }
        if (!reached)
        {
            Fail(
                F(
                    $"an open hand closed {line:0.00} m from B's rope line (within {RemoteRopeOnLine}) and did not take it in 1 s: the remote segments are here but the grip does not claim them (#453); {string.Join("; ", notes)}"
                )
            );
            yield break;
        }

        // (b) From 1.5 m, the head on a climbable segment, the hand points at it and grips.
        yield return StepBackFrom(c, top, 1.5f);
        bool hand = false;
        var aim = AimRopeSegment(Flat(rig.Origin.TransformDirection(forward)));
        if (aim == null)
        {
            SetupSkip(
                $"no climbable remote segment {FarRopeLookNear:0.0}-{FarRopeLookFar:0.0} m from the eye after stepping back; {string.Join("; ", notes)}"
            );
            yield break;
        }
        for (float until = Now + 0.6f; Now < until; )
        {
            LookAtPoint(aim.position, exact: true);
            yield return null;
        }
        string hovered =
            Interaction.instance.currentHovered != null
                ? Interaction.instance.currentHovered.ToString()
                : "nothing";
        Script(hand).TriggerTouch = false;
        Script(hand).Trigger = 0f;
        HandBesideHead(hand);
        for (float until = Now + 0.4f; Now < until; )
        {
            LookAtPoint(aim.position, exact: true);
            AimHand(rig, hand, aim.position);
            yield return null;
        }
        yield return GripTo(hand, 1f, 0.1f);
        bool pointed = false;
        for (float until = Now + 1f; Now < until && !pointed; )
        {
            AimHand(rig, hand, aim.position);
            pointed = c.data.isRopeClimbing && c.data.heldRope == rope;
            yield return null;
        }
        string point = F(
            $"(b) pointed from {Vector3.Distance(EyeNow(), aim.position):0.00} m, game hovering {hovered}: climbing B's rope {pointed}; {PhysicalInteraction.LastGripNote}; {TraversalGrips.LastNote}"
        );
        Plugin.Log.LogInfo($"[selftest] {RopeRemoteId}: {point}");
        notes.Add(point);
        yield return ReleaseRope(c);
        if (!pointed)
        {
            Fail(
                $"a hand pointed at B's rope did not take it in 1 s (#453: the pointed pick on a remote segment); {string.Join("; ", notes)}"
            );
            yield break;
        }

        // (c) From 1.5 m, only the head on the rope and a fist at the side: no climb (#281).
        yield return StepBackFrom(c, top, 1.5f);
        HeadFrame(out var head, out var fwd, out var right);
        yield return MoveTrack(hand, head + right * 0.3f + Vector3.down * 0.6f + fwd * 0.05f, 0.3f);
        for (float until = Now + 0.6f; Now < until; )
        {
            LookAtPoint(aim.position, exact: true);
            yield return null;
        }
        float fistLine = ClimbHands.RopeDistance(rope, rig.Hand(hand).position);
        if (FlatDistance(c.Center, top) < 1.2f || fistLine < 0.5f)
        {
            SetupSkip(
                F(
                    $"could not stand clear of B's rope for the fist: body {FlatDistance(c.Center, top):0.00} m from under its top, the fist hand {fistLine:0.00} m from its line (inside the 0.5 m grip capsule); {string.Join("; ", notes)}"
                )
            );
            yield break;
        }
        Fist(hand, fwd);
        bool fisted = false;
        for (float until = Now + 1.5f; Now < until; )
        {
            LookAtPoint(aim.position, exact: true);
            fisted |= c.data.isRopeClimbing;
            yield return null;
        }
        string fist = $"(c) head-only fist: climbing {fisted}; {PhysicalInteraction.LastGripNote}";
        notes.Add(fist);
        yield return ReleaseRope(c);
        if (fisted)
            Fail(
                $"a fist at the side took B's rope the head only looked at (#281); {string.Join("; ", notes)}"
            );
        else
            Note(string.Join("; ", notes));
    }

    /// <summary>The view id in B's <c>rope view N</c> answer, or 0.</summary>
    static int RopeViewId(string said)
    {
        const string key = "rope view ";
        int i = said?.IndexOf(key, StringComparison.Ordinal) ?? -1;
        if (i < 0)
            return 0;
        i += key.Length;
        int end = i;
        while (end < said.Length && char.IsDigit(said[end]))
            end++;
        return int.TryParse(
            said.AsSpan(i, end - i),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out int id
        )
            ? id
            : 0;
    }

    /// <summary>The nearest rope within 4 m of <paramref name="point"/> that this client does not own.</summary>
    static Rope RemoteRopeNear(Vector3 point)
    {
        Rope best = null;
        float bestSq = 16f;
        foreach (var r in FindObjectsByType<Rope>(FindObjectsSortMode.None))
        {
            if (r == null || r.photonView == null || r.photonView.IsMine)
                continue;
            float sq = (r.transform.position - point).sqrMagnitude;
            if (sq < bestSq)
            {
                best = r;
                bestSq = sq;
            }
        }
        return best;
    }

    /// <summary>Opens both hands and ends any climb, then waits for the feet: no warp, B sees A where it is.</summary>
    IEnumerator ReleaseRope(Character c)
    {
        Script(true).Grip = 0f;
        Script(false).Grip = 0f;
        yield return Wait(0.5f);
        if (c.data.isRopeClimbing || c.data.isClimbing)
            c.refs.climbing.StopAnyClimbing();
        yield return WaitFor(() => c.data.isGrounded, 3f);
        yield return Wait(0.3f);
    }

    /// <summary>Walks backward with the stick until the body is <paramref name="distance"/> from under
    /// <paramref name="top"/>, up to 5 s.</summary>
    IEnumerator StepBackFrom(Character c, Vector3 top, float distance)
    {
        Script(true).Stick = new Vector2(0f, -0.7f);
        yield return WaitFor(() => FlatDistance(c.Center, top) >= distance, 5f);
        Script(true).Stick = Vector2.zero;
        yield return Wait(0.5f);
    }
}
