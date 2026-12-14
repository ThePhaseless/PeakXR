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

    /// <summary>vr.397: the most the swing may add to the view's ripple over the still walks' (m, peak to peak, each axis):
    /// <see cref="StanceJudges.I18Lead"/>, the slack a stick walk's view has against the body's travel. And in a frame:
    /// <see cref="StanceJudges.I1FrameStep"/>, what the view may step with nobody moving it.</summary>
    const float WalkSwingMost = StanceJudges.I18Lead;

    /// <summary>vr.397: the least reach swing (m, peak to peak) that makes a case: half of what the game's force balance gives
    /// two arms swung together (0.033-0.071 m).</summary>
    const float WalkSwingCase = 0.015f;

    /// <summary>vr.397: the most the still walks' own ripple at the swing's frequency may take off a swinging one's (m): the
    /// two need not be in phase, so a larger floor could hide a rocking view.</summary>
    const float WalkSwingFloor = 0.004f;

    const float WalkLaneLength = 16f;

    /// <summary>One walk's reads: the view, the mass centre the body moves by, the trunk without the arms, and the two's
    /// difference.</summary>
    sealed class SwingWalk
    {
        public string Name;
        public float Left;
        public float Right;
        public WalkRipple View;
        public WalkRipple Centre;
        public WalkRipple Trunk;
        public WalkRipple Reach;
        public bool Grounded = true;

        public string Note() =>
            F(
                $"{Name}: {View.Speed:0.00} m/s, the view's ripple {View.Along:0.0000} m along and {View.Across:0.0000} m across (at the swing's {View.SwingAlong:0.0000} and {View.SwingAcross:0.0000}), {View.FrameStep:0.0000} m in a frame; at the swing's, along: mass centre {Centre.SwingAlong:0.0000} m, trunk {Trunk.SwingAlong:0.0000} m, reach {Reach.SwingAlong:0.0000} m{(Grounded ? "" : "; LEFT THE GROUND")}"
            );
    }

    /// <summary>
    /// <c>vr.397-walk-arm-swing</c>: on a level test lane (3 by <see cref="WalkLaneLength"/> m, built over the ground), four
    /// stick walks from the same spot, the head still: hands hanging, swung in opposite phases, swung together, and hanging
    /// again. Over <see cref="WalkSwingRead"/> s of each, read at the end of every rendered frame, the view's track less its
    /// straight line at a constant speed (Core <see cref="WalkRipple"/>). Each swinging walk may add at most
    /// <see cref="WalkSwingMost"/> at the swing's frequency, along the walk (the speed's ripple) and across it, and
    /// <see cref="StanceJudges.I1FrameStep"/> to the step in a frame (all but the top twentieth, which hitches make), over the larger of the two still walks, whose
    /// own part at that frequency counts for at most <see cref="WalkSwingFloor"/>. The
    /// swing is read at its own frequency, as a stride is at another; the whole ripple is printed beside it. The note's mass
    /// centre and trunk say which of the two the swing moves: the game answers an arm's pull on the trunk
    /// (Bodypart.cs:193-205), so in a walk the mass centre should keep its course. Fails with no case when the swing together
    /// moved the reach under <see cref="WalkSwingCase"/>. The arm-swing sprint is off: it would change the speed.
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
            new SwingWalk { Name = "hands still again" },
        };
        foreach (var walk in walks)
            yield return SwingWalkOnce(c, rig, start, ahead, walk);

        var notes = new List<string>();
        var fails = new List<string>();
        foreach (var walk in walks)
        {
            notes.Add(walk.Note());
            if (!walk.Grounded || !(walk.View.Speed >= 1f))
                fails.Add(walk.Name + ": no steady walk on the lane");
        }
        if (!(walks[2].Reach.SwingAlong >= WalkSwingCase))
            fails.Add(
                F(
                    $"no swing case: two arms swung together moved the reach {walks[2].Reach.SwingAlong:0.000} m, under {WalkSwingCase:0.000} m"
                )
            );
        float along = Mathf.Min(
            Mathf.Max(walks[0].View.SwingAlong, walks[3].View.SwingAlong),
            WalkSwingFloor
        );
        float across = Mathf.Min(
            Mathf.Max(walks[0].View.SwingAcross, walks[3].View.SwingAcross),
            WalkSwingFloor
        );
        float frame = Mathf.Max(walks[0].View.FrameStep, walks[3].View.FrameStep);
        foreach (var walk in new[] { walks[1], walks[2] })
        {
            float addAlong = walk.View.SwingAlong - along;
            float addAcross = walk.View.SwingAcross - across;
            float addFrame = walk.View.FrameStep - frame;
            string added = F(
                $"{walk.Name} adds {addAlong:0.0000} m along, {addAcross:0.0000} m across and {addFrame:0.0000} m in a frame to the still walks' {along:0.0000}, {across:0.0000} and {frame:0.0000}"
            );
            if (
                addAlong <= WalkSwingMost
                && addAcross <= WalkSwingMost
                && addFrame <= StanceJudges.I1FrameStep
            )
                notes.Add(added);
            else
                fails.Add(
                    added
                        + F(
                            $" (limit {WalkSwingMost:0.000} m each way, {StanceJudges.I1FrameStep:0.0000} m in a frame)"
                        )
                );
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
        var view = new List<NVector2>(512);
        var centre = new List<NVector2>(512);
        var trunk = new List<NVector2>(512);
        var reaches = new List<NVector2>(512);
        var end = new WaitForEndOfFrame();
        float t0 = Time.unscaledTime;
        Script(stick).Stick = new Vector2(0f, 1f);
        while (Time.unscaledTime - t0 < WalkSwingLead + WalkSwingRead)
        {
            float t = Time.unscaledTime - t0;
            PlaceHands(
                Swung(WalkSwingReach * Mathf.Sin(2f * Mathf.PI * WalkSwingHertz * t)),
                Vector3.zero,
                Quaternion.identity,
                Vector3.zero
            );
            yield return end;
            if (t >= WalkSwingLead)
            {
                var root = RigDriver.ViewRoot(c);
                var reach = RigDriver.ViewReach(c);
                times.Add(t);
                view.Add(Level2(rig.Head.position));
                centre.Add(Level2(root));
                trunk.Add(Level2(root - reach));
                // On the walk's line, so its axes are the walk's.
                reaches.Add(Level2(ahead * t + reach));
                walk.Grounded &= c.data.isGrounded || c.data.sinceGrounded < HoldGate.GroundGrace;
            }
            yield return null;
        }
        Script(stick).Stick = Vector2.zero;
        walk.View = WalkRipple.Read(times, view, WalkSwingHertz);
        walk.Centre = WalkRipple.Read(times, centre, WalkSwingHertz);
        walk.Trunk = WalkRipple.Read(times, trunk, WalkSwingHertz);
        walk.Reach = WalkRipple.Read(times, reaches, WalkSwingHertz);
        yield return TcHandsTo(Swung(0f), 0.3f);
        yield return Wait(0.5f);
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
