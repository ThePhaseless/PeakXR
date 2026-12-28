using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact.Climb;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The climbing rope on the airport's wall (#453): there once on the first visit (vr.666), and there once and
/// climbable after a run (vr.667). The game spawns it only in <c>OnJoinedRoom</c> (RopeAnchorWithRope.cs:20-24), and
/// a run ends by loading the airport inside the same room.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string RopeBackId = "vr.667-airport-rope-back";

    /// <summary>The way back to the airport <see cref="RopeBackId"/> needs when the run still stands in a level.</summary>
    static readonly string[] RopeTripIds = { "08d-rope-airport" };

    /// <summary>Segments of a spooled-out wall rope: 40 (<c>Rope.MaxSegments</c>), less a few still to come.</summary>
    const int WallRopeSegments = 36;

    /// <summary>Longest wait (s) for the rope: the game spools it out in 5 s (RopeAnchorWithRope.cs:10).</summary>
    const float WallRopeWait = 15f;

    /// <summary>Seconds until the ropes are counted again, long enough for a second one to spool out too.</summary>
    const float WallRopeAgain = 8f;

    /// <summary>Rope.cs:63, set on every client by <c>AttachToAnchor_Rpc</c> (Rope.cs:270).</summary>
    static AccessTools.FieldRef<Rope, RopeAnchor> ropeAnchorRef;

    /// <summary>The wall's anchor and rope, as <see cref="WallRope"/> last found them.</summary>
    RopeAnchorWithRope wallAnchor;
    Rope wallRope;

    /// <summary>The scene's ropes that hang from <paramref name="anchor"/>.</summary>
    static List<Rope> RopesOn(RopeAnchorWithRope anchor)
    {
        ropeAnchorRef ??= GameMember.Field<Rope, RopeAnchor>("attachedToAnchor");
        // Not anchor.anchor: Awake sets that, and an inactive anchor has not run it.
        var at = anchor.GetComponent<RopeAnchor>();
        var ropes = new List<Rope>();
        foreach (var rope in FindObjectsByType<Rope>(FindObjectsSortMode.None))
            if (at != null && ropeAnchorRef(rope) == at)
                ropes.Add(rope);
        return ropes;
    }

    /// <summary>Waits for the airport wall's rope to spool out and fails unless exactly one hangs there, then and
    /// <see cref="WallRopeAgain"/> later. Leaves <see cref="wallAnchor"/> and <see cref="wallRope"/>.</summary>
    IEnumerator WallRope()
    {
        wallRope = null;
        wallAnchor = FindAnyObjectByType<RopeAnchorWithRope>();
        if (wallAnchor == null)
        {
            Fail("the airport has no rope anchor (RopeAnchorWithRope)");
            yield break;
        }
        float from = Now;
        var ropes = RopesOn(wallAnchor);
        while (
            (ropes.Count == 0 || ropes[0].SegmentCount < WallRopeSegments)
            && Now < from + WallRopeWait
        )
        {
            yield return Wait(0.25f);
            ropes = RopesOn(wallAnchor);
        }
        if (ropes.Count == 0)
        {
            Fail(
                $"no rope on the airport wall's anchor (in room {PhotonNetwork.InRoom}, owner {wallAnchor.photonView.IsMine}, VR {VRSession.Active})"
            );
            yield break;
        }
        wallRope = ropes[0];
        int first = ropes.Count;
        int segments = wallRope.SegmentCount;
        float took = Now - from;
        yield return Wait(WallRopeAgain);
        int again = RopesOn(wallAnchor).Count;
        var note = F(
            $"{first} rope(s) with {segments} segments after {took:0.0} s, {again} rope(s) {WallRopeAgain:0} s later"
        );
        if (first != 1 || again != 1)
            Fail("not exactly one rope on the airport wall's anchor: " + note);
        else if (segments < WallRopeSegments)
            Fail($"the wall's rope did not spool out to {WallRopeSegments} segments: {note}");
        Note(note);
    }

    /// <summary>
    /// <see cref="RopeBackId"/>, after the last level step. A run that already stands at the airport got there from a
    /// level in the same room, so only a run still in a level goes back first (<c>08d-rope-airport</c>).
    /// </summary>
    IEnumerator AirportRopeAfterRun()
    {
        if (!VRStepRuns(RopeBackId))
            yield break;
        if (!InScene("Airport"))
            yield return Run("08d-rope-airport", 180f, RopeTrip());
        if (!InScene("Airport") || !Ready)
        {
            Skip(
                RopeBackId,
                SelfTestReport.CouldNotSetUp("the airport did not load after a level")
            );
            yield break;
        }
        SandboxActions.SetGodMode(true);
        yield return ScriptedHandsStep("vr.667-airport-rope-back", 120f, AirportRopeBackStep());
        // Also after a failed or timed-out step.
        testRope = null;
        yield return WarpBack();
    }

    /// <summary>08d-rope-airport: logs the level's rope anchors without a rope, which PeakXR leaves alone (a note for
    /// #453, not judged), then loads the airport.</summary>
    IEnumerator RopeTrip()
    {
        var anchors = FindObjectsByType<RopeAnchorWithRope>(
            FindObjectsInactive.Include,
            FindObjectsSortMode.None
        );
        var bare = new List<string>();
        foreach (var anchor in anchors)
            if (RopesOn(anchor).Count == 0)
                bare.Add(
                    ScenePath(anchor.transform)
                        + (anchor.gameObject.activeInHierarchy ? "" : " (inactive)")
                );
        var note =
            $"level rope anchors without a rope: {bare.Count} of {anchors.Length}"
            + (bare.Count > 0 ? ": " + string.Join(", ", bare) : "");
        Plugin.Log.LogInfo("[selftest] " + note);
        yield return BackToAirport();
        Note(note);
    }

    /// <summary>
    /// <c>vr.667-airport-rope-back</c> (#453): at the airport after a run exactly one rope hangs on the climbing wall,
    /// and each hand takes it from a stand at arm's length from the wall.
    /// </summary>
    /// <remarks>No <see cref="HandStep"/>: its <see cref="Settle"/> takes a scene without a <c>MapHandler</c> for the
    /// Beach and would warp to the beach's home spot.</remarks>
    IEnumerator AirportRopeBackStep()
    {
        Recover();
        ClosePause();
        yield return DropHeld();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null || rig.Head == null)
        {
            Fail("no character or rig");
            yield break;
        }
        EmptyHotbar(c);
        SnapshotItems();

        yield return WallRope();
        if (wallAnchor == null)
            yield break;
        // The same view with and without the rope: the wall's top and what hangs from it.
        yield return ShotAt(
            "vr-667-wall-rope",
            wallAnchor.anchor.anchorPoint.position + Vector3.down * 1.5f,
            4f
        );
        if (!stepOk)
            yield break;
        if (!ClimbHands.RopeHands)
        {
            Note(stepNote + "; grips not checked: Interaction.RopeHandOverHand off");
            yield break;
        }
        if (!ClimbWall(rig.Head, out var stand, out var why))
        {
            Fail("setup did not hold: no place to stand at the climbing wall: " + why);
            yield break;
        }
        testRope = wallRope;
        foreach (bool left in new[] { true, false })
        {
            yield return TakeWallRope(c, rig, stand, left);
            // Back at the spawn after each hand, so the next one starts with its own warp.
            yield return LetGoAll(c);
            if (!stepOk)
                yield break;
        }
        Note(stepNote + "; both hands took it");
    }

    /// <summary>
    /// A floor point to stand on at the airport's climbing wall (<c>Map/Climbing Wall/Climbing wall</c>, a rock pillar on
    /// Map with <see cref="wallAnchor"/> on its top corner): at arm's length from the face under the rope, on the side the
    /// head is on, so the wall and the rope are both in reach.
    /// </summary>
    bool ClimbWall(Transform head, out Vector3 stand, out string why)
    {
        // Arm's length: holds in reach, the body clear of the face.
        const float armsLength = 0.6f;
        // The hall is on Map, doors on MirrorHidden, mirrors on MIrror, fences and kiosks on Default.
        int solid = LayerMask.GetMask("Terrain", "Map", "Default", "MirrorHidden", "MIrror");
        stand = default;
        float floor = Physics.Raycast(
            head.position,
            Vector3.down,
            out var below,
            2.5f,
            solid,
            QueryTriggerInteraction.Ignore
        )
            ? below.point.y
            : head.position.y - 1.6f;
        var anchor = wallAnchor.transform;
        var wall = anchor.parent != null ? anchor.parent.GetComponentInParent<Collider>() : null;
        if (wall == null)
        {
            why = "the rope anchor hangs from no wall collider";
            return false;
        }
        var under = wallAnchor.anchor.anchorPoint.position;
        under.y = floor;
        var away = Vector3.ProjectOnPlane(head.position - under, Vector3.up);
        away = away.sqrMagnitude > 0.01f ? away.normalized : -Flat(head.forward).normalized;
        // From well outside the pillar's ~12 m base, chest high, against the wall alone (Collider.Raycast), so fences on
        // the way do not count.
        var from = under + away * 15f + Vector3.up * 1.3f;
        if (!wall.Raycast(new Ray(from, -away), out var face, 16f))
        {
            why = "no face of the wall towards the head";
            return false;
        }
        var normal = Vector3.ProjectOnPlane(face.normal, Vector3.up);
        normal = normal.sqrMagnitude > 0.01f ? normal.normalized : away;
        var over = face.point + normal * armsLength;
        over.y = floor + 1.5f;
        if (
            !Physics.Raycast(
                over,
                Vector3.down,
                out var ground,
                2.2f,
                solid,
                QueryTriggerInteraction.Ignore
            )
            || ground.normal.y < 0.7f
            || Mathf.Abs(ground.point.y - floor) > 0.7f
            // Chest up only: the pillar's foot flares out, and a flare under the knees is still a fine place to stand.
            || Physics.CheckCapsule(
                ground.point + Vector3.up * 1f,
                ground.point + Vector3.up * 1.7f,
                0.3f,
                solid,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            why = "no clear floor in front of it within a step of the spawn's";
            return false;
        }
        stand = ground.point;
        why = null;
        return true;
    }

    /// <summary>Stands the body still at <paramref name="feet"/>, facing the rope, and takes it with one hand.</summary>
    IEnumerator TakeWallRope(Character c, VRRig rig, Vector3 feet, bool left)
    {
        string hand = left ? "left" : "right";
        VRInput.TestOverride = IdleHands;
        warpedForProp = true;
        yield return SettleWarp(c, feet);
        var near = NearestRopeSegment(rig.Head.position, out _);
        if (near == null)
        {
            Fail("the wall's rope is gone");
            yield break;
        }
        yield return TurnToward(near.position, "vr.667 facing the rope");
        yield return SettleRecenter(rig);
        if (!stepOk)
            yield break;
        yield return StandStill(c);
        // The grab judges the step; a body the rope still nudges only explains a miss.
        if (SettleProblem(c, needSpot: false) is { } moving)
            stepExtras.Add($"{hand} hand: not standing still under the rope: {moving}");
        BeginHands();
        // At chest height: the rope runs down to the floor, and the grab takes the segment nearest the hand.
        var chest = VRInput.HeadRotation * new Vector3(left ? -0.12f : 0.12f, 0f, 0.35f);
        SetHand(left, VRInput.HeadPosition + new Vector3(chest.x, -0.3f, chest.z));
        yield return Wait(0.3f);
        yield return GrabRope(left);
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        if (!c.data.isRopeClimbing)
            Fail($"the {hand} hand did not keep the rope for 0.5 s");
        yield return Shot("vr-667-rope-in-" + hand);
    }
}
