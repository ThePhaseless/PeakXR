using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using HandPoses = (
    UnityEngine.Vector3 Left,
    UnityEngine.Quaternion LeftTurn,
    UnityEngine.Vector3 Right,
    UnityEngine.Quaternion RightTurn
);
using NVector2 = System.Numerics.Vector2;

namespace PeakXR.Sandbox;

/// <summary><c>vr.397-walk-arm-swing</c>: whether the arms a walking player swings rock the view.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>vr.397: each hand's swing fore and aft of hanging (real m) and how often (1/s): a brisk walk's.</summary>
    const float WalkSwingReach = 0.3f;
    const float WalkSwingHertz = 1f;

    /// <summary>vr.397: seconds of stick before the read, when the follow's lag (0.2 s) and the start are over, and of the
    /// read: whole swings.</summary>
    const float WalkSwingLead = 1.2f;
    const float WalkSwingRead = 2f;

    /// <summary>vr.397: the most the view may swing against the mass centre (m, peak to peak, each axis), and an item taken
    /// in a walk may move it over the trunk: <see cref="StanceJudges.I18Lead"/>, the slack a stick walk's view has against
    /// the body's travel.</summary>
    const float WalkSwingMost = StanceJudges.I18Lead;

    /// <summary>vr.397: the least reach swing (m, peak to peak) that makes a case: half of what the game's force balance gives
    /// two arms swung together (0.033-0.071 m).</summary>
    const float WalkSwingCase = 0.015f;

    /// <summary>vr.397: seconds of the fifth walk before the apple is given, after the lead.</summary>
    const float WalkTakeAfter = 0.8f;

    /// <summary>vr.397: seconds after the apple is in hand that count for the equip: its snaps and the weld take four physics
    /// steps (CharacterItems.cs:599-636); later the arms settle by pulling on the trunk, as a swing does.</summary>
    const float WalkTakeRead = 0.2f;

    /// <summary>vr.397: how far ahead the hands go as the apple is given, and how far up (real m).</summary>
    const float WalkTakeReach = 0.45f;
    const float WalkTakeRise = 0.4f;

    /// <summary>vr.397: the most the free hand may still be off its controller (m) in the first frame with the apple in hand:
    /// the equip's snaps carry it there (0.004-0.060 m in 16 walks); a lost snap left it 0.24-0.41 m short (#392). Half
    /// way.</summary>
    const float WalkTakeCarry = 0.15f;

    const float WalkLaneLength = 16f;

    /// <summary>One walk's reads: the view as drawn, the view against the mass centre the body moves by, that mass centre,
    /// the trunk without the arms, and the two's difference.</summary>
    sealed class SwingWalk
    {
        public string Name;
        public float Left;
        public float Right;
        public WalkRipple Seen;
        public WalkRipple View;
        public WalkRipple Centre;
        public WalkRipple Trunk;
        public WalkRipple Reach;
        public bool Grounded = true;

        /// <summary>The walk an apple is taken in, and how far the view then left its place over the trunk.</summary>
        public bool Takes;
        public bool Taken;
        public float ReachJump;

        /// <summary>How far the free hand was off its controller in the first frame with the apple in hand, NaN unread.</summary>
        public float Carried = float.NaN;
        public (float Before, float After) Lurch;

        public string Note() =>
            F(
                $"{Name}: {Centre.Speed:0.00} m/s; at the swing's, along: the view {View.SwingAlong:0.0000} m against the mass centre ({View.SwingAcross:0.0000} across), mass centre {Centre.SwingAlong:0.0000} m, trunk {Trunk.SwingAlong:0.0000} m, reach {Reach.SwingAlong:0.0000} m; the view as drawn {Seen.SwingAlong:0.0000} m, its whole ripple {Seen.Along:0.0000} m along and {Seen.Across:0.0000} m across, {Seen.FrameStep:0.0000} m in a frame{(Grounded ? "" : "; LEFT THE GROUND")}"
            );
    }

    /// <summary>
    /// <c>vr.397-walk-arm-swing</c>: on a level test lane (3 by <see cref="WalkLaneLength"/> m, built over the ground), four
    /// stick walks from the same spot, the head still. Three over <see cref="WalkSwingRead"/> s each, read at the end of every
    /// rendered frame: hands hanging, swung in opposite phases and swung together. Judged is what the mod adds: the view, less
    /// the follow's lag, against the mass centre, which keeps its course while the trunk swings (0.061-0.067 m in the first
    /// runs). At the swing's frequency (Core <see cref="WalkRipple"/>) it may move at most <see cref="WalkSwingMost"/> along
    /// the walk and across it. What the mass centre itself does is the game's, printed with the view as drawn. That view read, with
    /// the hands still, 0.001 to 0.025 m at that frequency and 0.007 m a frame, the walk's own ripple and a lag that
    /// follows the frame time. Fails with no case when the swing together moved the reach under <see cref="WalkSwingCase"/>.
    /// In the fourth walk the hands hang, then go <see cref="WalkTakeReach"/> m ahead at once as an apple is given, so the
    /// equip carries arms that have not come yet (hanging ones moved the reach 0.004 to 0.010 m): the view's place over the trunk may leave its own noise by at
    /// most <see cref="WalkSwingMost"/> within <see cref="WalkTakeRead"/> s of the apple in hand. The equip puts the arms on their animation with no pull on the trunk, so the mass
    /// centre jumps, and a view that rides it lurches. The arm-swing sprint is off: it would change the speed.
    /// </summary>
    IEnumerator WalkArmSwingStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null)
        {
            Fail("no character or rig");
            yield break;
        }
        var from = Feet(c);
        OnRestore(() =>
        {
            if (c != null)
                SandboxActions.Warp(c, from + (c.Center - Feet(c)));
        });
        OnRestore(ReleaseHead);
        if (!WalkLane(from, out var start, out var ahead))
        {
            SetupSkip("no room for the test lane over the ground");
            yield break;
        }
        EmptyHotbar(c);
        SetForStep("Locomotion", "ArmSwingSprint", false);
        var walks = new[]
        {
            new SwingWalk { Name = "hands still" },
            new SwingWalk
            {
                Name = "opposite",
                Left = 1f,
                Right = -1f,
            },
            new SwingWalk
            {
                Name = "together",
                Left = 1f,
                Right = 1f,
            },
            new SwingWalk { Name = "an apple taken", Takes = true },
        };
        foreach (var walk in walks)
            yield return SwingWalkOnce(c, rig, start, ahead, walk);

        var notes = new List<string>();
        var fails = new List<string>();
        foreach (var walk in walks)
        {
            if (!walk.Takes)
                notes.Add(walk.Note());
            if (!walk.Grounded || !(walk.Centre.Speed >= 1f))
                fails.Add(walk.Name + ": no steady walk on the lane");
        }
        if (!(walks[2].Reach.SwingAlong >= WalkSwingCase))
            fails.Add(
                F(
                    $"no swing case: two arms swung together moved the reach {walks[2].Reach.SwingAlong:0.000} m, under {WalkSwingCase:0.000} m"
                )
            );
        foreach (var walk in walks)
        {
            if (
                !walk.Takes
                && !(
                    walk.View.SwingAlong <= WalkSwingMost && walk.View.SwingAcross <= WalkSwingMost
                )
            )
                fails.Add(
                    F(
                        $"{walk.Name}: the view swings {walk.View.SwingAlong:0.0000} m along and {walk.View.SwingAcross:0.0000} m across against the mass centre (limit {WalkSwingMost:0.000} m each way)"
                    )
                );
        }
        var take = walks[3];
        float lurch = take.Lurch.After - take.Lurch.Before;
        string taken = F(
            $"{take.Name} in the walk: the reach moved {take.ReachJump:0.000} m; the view left its place over the trunk by {take.Lurch.After:0.0000} m, {take.Lurch.Before:0.0000} m before it"
        );
        notes.Add(taken);
        string carried = F(
            $"the equip left the free hand {take.Carried:0.000} m off its controller"
        );
        notes.Add(carried);
        if (!take.Taken || !(take.ReachJump >= WalkSwingCase))
            fails.Add(F($"no item case (in hand {take.Taken}): ") + taken);
        else
        {
            if (float.IsNaN(take.Carried))
                fails.Add("the free hand was not read in the first frame with the apple in hand");
            else if (!(take.Carried <= WalkTakeCarry))
                fails.Add(
                    carried
                        + F($" (limit {WalkTakeCarry:0.00} m): its snaps did not reach the arms")
                );
            if (!(lurch <= WalkSwingMost))
                fails.Add(taken + F($" (limit {WalkSwingMost:0.000} m more)"));
        }
        Plugin.Log.LogInfo("[selftest] vr.397 " + string.Join(" | ", notes));
        if (fails.Count > 0)
            Fail(string.Join("; ", fails) + " | " + string.Join(" | ", notes));
        else
            stepNote = string.Join(" | ", notes);
    }

    /// <summary>One of vr.397's walks, from the lane's start.</summary>
    IEnumerator SwingWalkOnce(Character c, VRRig rig, Vector3 start, Vector3 ahead, SwingWalk walk)
    {
        ReleaseHead();
        rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), ahead, Vector3.up));
        yield return Wait(0.6f);
        yield return WarpStand(c, start);
        // The pivot's warp gate, as the other walks wait.
        yield return WaitFor(() => Time.time - c.timeLastWarped >= 2.2f, 3f);
        var home = CaseHome(rig);
        var level = LevelNow();
        ScriptHead(home, level);
        var turn = HandLook(level * new Vector3(0f, -1f, 0.2f), level * Vector3.forward);
        HandPoses Swung(float swing) =>
            (
                home + level * new Vector3(-0.28f, -0.85f, 0.03f + walk.Left * swing),
                turn,
                home + level * new Vector3(0.28f, -0.85f, 0.03f + walk.Right * swing),
                turn
            );
        yield return TcHandsTo(Swung(0f), 0.4f);
        yield return RecenterHead(rig);
        home = CaseHome(rig);
        level = LevelNow();
        ScriptHead(home, level);

        bool stick = !VRInput.LeftHanded;
        var times = new List<float>(512);
        var seen = new List<NVector2>(512);
        var view = new List<NVector2>(512);
        var centre = new List<NVector2>(512);
        var trunk = new List<NVector2>(512);
        var reaches = new List<NVector2>(512);
        var over = new List<NVector2>(512);
        var end = new WaitForEndOfFrame();
        float takeAt = walk.Takes ? WalkSwingLead + WalkTakeAfter : float.PositiveInfinity;
        float until = WalkSwingLead + WalkSwingRead + (walk.Takes ? WalkTakeAfter : 0f);
        var reach0 = Vector3.zero;
        bool asked = false;
        float tookAt = float.PositiveInfinity;
        float t0 = Time.unscaledTime;
        Script(stick).Stick = new Vector2(0f, 1f);
        while (Time.unscaledTime - t0 < until)
        {
            float t = Time.unscaledTime - t0;
            PlaceHands(
                Swung(WalkSwingReach * Mathf.Sin(2f * Mathf.PI * WalkSwingHertz * t)),
                Vector3.zero,
                Quaternion.identity,
                t < takeAt ? Vector3.zero : level * new Vector3(0f, WalkTakeRise, WalkTakeReach)
            );
            yield return end;
            if (t >= WalkSwingLead)
            {
                var root = RigDriver.ViewRoot(c);
                var reach = RigDriver.ViewReach(c);
                times.Add(t);
                seen.Add(Level2(rig.Head.position));
                // Where the view is going: the follow's lag changes with the frame time and with the equip's halt.
                var goal = rig.Head.position + RigDriver.LastViewStep.LagOut;
                // On the walk's line, so its axes are the walk's.
                view.Add(Level2(ahead * t + goal - root));
                centre.Add(Level2(root));
                trunk.Add(Level2(root - reach));
                reaches.Add(Level2(ahead * t + reach));
                if (c.data.currentItem != null && float.IsPositiveInfinity(tookAt))
                {
                    tookAt = t;
                    walk.Carried = FreeHandOff(c);
                }
                bool counts = t < tookAt + WalkTakeRead;
                if (counts)
                    over.Add(Level2(goal - (root - reach)));
                if (t < takeAt)
                    reach0 = reach;
                else if (counts)
                    walk.ReachJump = Mathf.Max(walk.ReachJump, LevelOf(reach - reach0));
                walk.Grounded &= c.data.isGrounded || c.data.sinceGrounded < HoldGate.GroundGrace;
            }
            if (t >= takeAt && !asked)
            {
                asked = true;
                if (!SandboxActions.GiveItem(FindItem(SandboxActions.Items, AppleFragment), false))
                    break;
            }
            yield return null;
        }
        Script(stick).Stick = Vector2.zero;
        walk.Taken = c.data.currentItem != null;
        if (walk.Takes)
            walk.Lurch = WalkRipple.Lurch(times, over, takeAt);
        walk.Seen = WalkRipple.Read(times, seen, WalkSwingHertz);
        walk.View = WalkRipple.Read(times, view, WalkSwingHertz);
        walk.Centre = WalkRipple.Read(times, centre, WalkSwingHertz);
        walk.Trunk = WalkRipple.Read(times, trunk, WalkSwingHertz);
        walk.Reach = WalkRipple.Read(times, reaches, WalkSwingHertz);
        yield return TcHandsTo(Swung(0f), 0.3f);
        yield return Wait(0.5f);
        if (walk.Taken)
            yield return DropHeld();
    }

    /// <summary>How far the hand that holds nothing is drawn off where its controller puts it (m), NaN unread.</summary>
    static float FreeHandOff(Character c)
    {
        bool left = !Avatar.LocalHold.ItemInLeftHand;
        var driver = Avatar.AvatarPoseDriver.Of(c);
        return
            driver != null
            && driver.HandTarget(left, out var at)
            && c.refs.ragdoll.partDict.TryGetValue(
                left ? BodypartType.Hand_L : BodypartType.Hand_R,
                out var hand
            )
            ? Vector3.Distance(hand.transform.position, at)
            : float.NaN;
    }

    /// <summary>A level Map-layer lane over <paramref name="feet"/>, removed after the step: the beach has no level 9 m. The
    /// lowest of a few heights and headings with nothing in the 2.4 m over it; <paramref name="start"/> is 1 m in from its
    /// near end. False when none is clear.</summary>
    bool WalkLane(Vector3 feet, out Vector3 start, out Vector3 ahead)
    {
        var size = new Vector3(3f, 0.4f, WalkLaneLength);
        foreach (float height in new[] { 3f, 6f, 10f })
        {
            for (int i = 0; i < 8; i++)
            {
                var turn = Quaternion.Euler(0f, i * 45f, 0f);
                ahead = turn * Vector3.forward;
                start = feet + Vector3.up * height;
                var middle = start + ahead * (WalkLaneLength / 2f - 1f);
                if (
                    Physics.CheckBox(
                        middle + Vector3.up * 1f,
                        new Vector3(size.x / 2f, 1.4f, size.z / 2f),
                        turn,
                        HelperFunctions.AllPhysicalExceptCharacter,
                        QueryTriggerInteraction.Ignore
                    )
                )
                    continue;
                var lane = GameObject.CreatePrimitive(PrimitiveType.Cube);
                lane.name = "PeakXR_TestLane";
                lane.layer = LayerMask.NameToLayer("Map");
                OnRestore(() =>
                {
                    if (lane != null)
                        Object.Destroy(lane);
                });
                lane.transform.SetPositionAndRotation(middle - Vector3.up * (size.y / 2f), turn);
                lane.transform.localScale = size;
                Physics.SyncTransforms();
                return true;
            }
        }
        start = ahead = Vector3.zero;
        return false;
    }
}
