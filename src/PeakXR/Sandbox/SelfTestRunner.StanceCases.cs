using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using BepInEx.Logging;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;
using HandPoses = (
    UnityEngine.Vector3 Left,
    UnityEngine.Quaternion LeftTurn,
    UnityEngine.Vector3 Right,
    UnityEngine.Quaternion RightTurn
);

namespace PeakXR.Sandbox;

/// <summary>
/// The new stance cases (#52, #167, #169): a lean over a ledge, a recenter with the head
/// turned, a stick walk with snaps, a body that cannot step after the head, snaps with an item, a glance from a rest and the step
/// warning. Each is a stance step: I1, I2 and I4 run over it through <see cref="StanceJudges"/>, and every clause
/// reports under its key. In #169 M0 every key records.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The drop an edge must have for vr.307 (I9, m).</summary>
    const float EdgeDrop = 1.5f;

    /// <summary>How far the feet stand short of the edge in vr.307 (m): the toes near it, the body on solid ground.</summary>
    const float EdgeBack = 0.35f;

    /// <summary>How far the feet stand short of the edge for vr.307's 0.25 m step part and its C20 repeat (m): the walk
    /// moves the feet by about the 0.25 m lean (0.262 m from <see cref="EdgeBack"/> left them
    /// 0.088 m short, since they stand 0.28 m behind the eyes), so from 0.15 m they pass the edge by about 0.1 m.</summary>
    const float EdgeStepBack = 0.15f;

    /// <summary>How far vr.307 looks for an edge from where it stands (m).</summary>
    const float EdgeSearch = 3f;

    /// <summary>The scripted head's home: where the tracked head stands now, at the calibrated eye height. Not the room
    /// anchor, which a placement puts the eyes' forward offset behind the head (RigMath.ZeroDebtAnchor).</summary>
    static Vector3 CaseHome(VRRig rig) =>
        new(
            VRInput.HeadPosition.x,
            RigMath.TrackedEyeHeight(rig.HeightOffset),
            VRInput.HeadPosition.z
        );

    /// <summary>The scripted head's level heading now (tracking space).</summary>
    static Quaternion LevelNow() =>
        Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));

    static float LevelOf(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    static System.Numerics.Vector2 Level2(Vector3 v) => new(v.x, v.z);

    /// <summary>The level part of <paramref name="v"/>, its length kept (<see cref="Flat"/> normalises).</summary>
    static Vector3 Flat0(Vector3 v) => new(v.x, 0f, v.z);

    /// <summary>
    /// <see cref="StanceSetup"/> without its baseline, for the steps that take one at their own standing point or with
    /// the body held (<see cref="HoldBodyStill"/>), or take none: the arms tracked, open ground, a recenter. Null with the step failed or skipped.
    /// </summary>
    IEnumerator CaseSetup(Action<Character> ready)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null || rig == null)
        {
            Fail("no pose driver or rig");
            yield break;
        }
        if (LocomotionConfig.LeanRadiusSetting == null)
        {
            stepSkip = "player.locomotion missing: the body does not walk by itself";
            yield break;
        }
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no clear 1.3 m to step in in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.8f);
        yield return RecenterHead(rig);
        OnRestore(ReleaseHead);
        ready(c);
    }

    /// <summary>Sets a setting for the rest of the step; the returned action, and the step's restore, put it back.
    /// Null when the setting does not exist.</summary>
    Action SetForStep<T>(string section, string key, T value)
    {
        if (!Plugin.Settings.TryGetEntry<T>(section, key, out var entry))
            return null;
        var was = entry.Value;
        Action back = () => entry.Value = was;
        OnRestore(back);
        entry.Value = value;
        return back;
    }

    /// <summary>Waits until the mass centre's level speed stays under 0.05 m/s for 0.5 s, grounded, at most
    /// <paramref name="most"/> seconds: a still stand to start a measured motion from.</summary>
    static IEnumerator StillStand(Character c, float most)
    {
        float t0 = Now;
        float calm = Now;
        var last = RigDriver.ViewRoot(c);
        while (Now - t0 < most && Now - calm < 0.5f)
        {
            yield return null;
            var root = RigDriver.ViewRoot(c);
            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            if (!c.data.isGrounded || LevelOf(root - last) / dt >= 0.05f)
                calm = Now;
            last = root;
        }
    }

    /// <summary>Warps the body to stand on <paramref name="feet"/> (a ground point) and waits for a still stand.</summary>
    static IEnumerator WarpStand(Character c, Vector3 feet)
    {
        var lift = c.Center - Feet(c);
        SandboxActions.Warp(c, feet + lift);
        yield return Wait(0.5f);
        yield return WaitFor(() => !c.warping && c.data.fullyConscious && c.data.isGrounded, 8f);
        // The game's warp ends within 0.2 m of its target and moves nothing for a shorter way (Character.cs:1954), so
        // vr.307 stood 0.15-0.6 m from an edge it means to stand 0.35 m from (#470): the rest of the way is moved here,
        // between two ground points, so on a slope it runs along the ground.
        var rest = feet - Feet(c);
        c.refs.ragdoll.HaltBodyVelocity();
        c.refs.ragdoll.MoveAllRigsInDirection(rest);
        yield return StillStand(c, 3f);
    }

    // ---------------------------------------------------------------- vr.307

    /// <summary>An edge with a drop of <see cref="EdgeDrop"/> or more within <see cref="EdgeSearch"/> on 16 headings
    /// (as <see cref="ClearHeading"/> turns), reached over level ground with nothing in the way: where the feet stand,
    /// <see cref="EdgeBack"/> short of it, and the way out over it.</summary>
    static bool FindEdge(Character c, out Vector3 stand, out Vector3 outward)
    {
        var feet = Feet(c);
        var facing = Flat(VRRig.Instance.Head.forward);
        for (int i = 0; i < 16; i++)
        {
            float turn = (i + 1) / 2 * 22.5f * (i % 2 == 0 ? 1f : -1f);
            var dir = Quaternion.Euler(0f, turn, 0f) * facing;
            for (float d = 0.3f; d <= EdgeSearch; d += 0.1f)
            {
                var at = feet + dir * d;
                float drop = Terrain(at + Vector3.up, Vector3.down, 1.3f + EdgeDrop, out var hit)
                    ? feet.y - hit.point.y
                    : float.PositiveInfinity;
                if (drop >= EdgeDrop)
                {
                    if (
                        d - EdgeBack < 0.2f
                        || Physics.SphereCast(
                            c.Center,
                            0.3f,
                            dir,
                            out _,
                            d,
                            HelperFunctions.AllPhysicalExceptCharacter,
                            QueryTriggerInteraction.Ignore
                        )
                    )
                        break;
                    stand = feet + dir * (d - 0.05f - EdgeBack);
                    outward = dir;
                    return true;
                }
                // A step up or down on the way is rough ground, not a clean edge.
                if (Mathf.Abs(drop) > 0.3f)
                    break;
            }
        }
        stand = outward = default;
        return false;
    }

    /// <summary>No edge near: the climb test ledge (vr.54's, #142), <paramref name="height"/> m over
    /// <paramref name="feet"/> (1.7 for vr.307), wider and deeper so the feet have room on top; its foot stays 1.3 m
    /// under the feet whatever the height. Its stand is <see cref="EdgeBack"/> short of its far edge, facing out.
    /// Removed after the step; the block is returned for a caller that tries another.</summary>
    GameObject TestLedge(
        Vector3 feet,
        Vector3 forward,
        float height,
        out Vector3 stand,
        out Vector3 outward
    )
    {
        var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
        block.name = "PeakXR_TestLedge";
        block.layer = LayerMask.NameToLayer("Map");
        OnRestore(() =>
        {
            if (block != null)
                UnityEngine.Object.Destroy(block);
        });
        var center = feet + forward * 2.75f;
        float tall = height + 1.3f;
        center.y = feet.y + height - tall / 2f;
        block.transform.SetPositionAndRotation(center, Quaternion.LookRotation(forward));
        block.transform.localScale = new Vector3(3f, tall, 2.5f);
        Physics.SyncTransforms();
        stand = feet + forward * (2.75f + 1.25f - EdgeBack);
        stand.y = feet.y + height;
        outward = forward;
        return block;
    }

    /// <summary>Turns (deg) off the start's heading that vr.307 tries for its slope slab, in order.</summary>
    static readonly float[] SlopeTurns = { 0f, 90f, -90f, 180f };

    /// <summary>The last <see cref="TestSlope"/> slab, null once destroyed.</summary>
    GameObject testSlab;

    /// <summary>A walkable slope of <paramref name="angle"/> degrees, the same every run: natural ground near the spawn
    /// has none on some runs (#169 M0's second vr.315 run found no 25-35 degree slope within 30 m). A 3 by 6 m
    /// Map-layer slab (as vr.146's) rising away along <paramref name="ahead"/> (flat, unit), its low edge 1.5 m
    /// ahead of <paramref name="feet"/> at their height; <paramref name="slope"/> is its top's middle, where the
    /// feet stand.
    /// Removed after the step, or by the next call. False when something else lies on that middle.</summary>
    bool TestSlope(Vector3 feet, Vector3 ahead, float angle, out RaycastHit slope)
    {
        // A slab lives until its step restores, so a second call in the same step (vr.315's level stand, then its slope
        // case) would have its ray hit the first slab.
        if (testSlab != null)
            UnityEngine.Object.DestroyImmediate(testSlab);
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        testSlab = slab;
        slab.name = "PeakXR_TestSlope";
        slab.layer = LayerMask.NameToLayer("Map");
        OnRestore(() =>
        {
            if (slab != null)
                UnityEngine.Object.Destroy(slab);
        });
        float a = angle * Mathf.Deg2Rad;
        var uphill = ahead * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
        var normal = Vector3.up * Mathf.Cos(a) - ahead * Mathf.Sin(a);
        var top = feet + ahead * 1.5f + uphill * 3f;
        slab.transform.SetPositionAndRotation(
            top - normal * 0.2f,
            Quaternion.LookRotation(uphill, normal)
        );
        slab.transform.localScale = new Vector3(3f, 0.4f, 6f);
        Physics.SyncTransforms();
        return Terrain(top + Vector3.up * 6f, Vector3.down, 8f, out slope)
            && slope.collider.gameObject == slab;
    }

    /// <summary>How far round the stand vr.307's snaps need the slab clear (m, level, each way): the snaps carry the
    /// feet up to 0.67 m round the head, and the ledge guard's corner rays and the torso sweep reach past them.</summary>
    const float SlabClearHalf = 1f;

    static readonly Collider[] SlabOverlap = new Collider[8];

    /// <summary>The first collider but the slab in the 2 m a standing body takes over <see cref="testSlab"/>'s top,
    /// level and upright within <see cref="SlabClearHalf"/> of <paramref name="slope"/> (<see cref="SlopeClearance"/>:
    /// from 0.02 m over the surface, since a bump of about 0.07 m tips the guard's corner plane past 50 degrees, to 2 m
    /// over it), on the sweep's mask, which holds the guard's; null when clear. <see cref="TestSlope"/> checks only the
    /// middle's ray: on 11-28 something 0.3-0.6 m off it refused a snap's 0.05 m piece in two full runs, through the
    /// sweep once and the guard's corner plane once (#240).</summary>
    Collider OnSlabTop(RaycastHit slope)
    {
        var yaw = Quaternion.LookRotation(-Flat(slope.normal));
        float angle = Vector3.Angle(slope.normal, Vector3.up);
        foreach (var b in SlopeClearance.Boxes(angle, SlabClearHalf, 2f, 0.02f))
        {
            int count = Physics.OverlapBoxNonAlloc(
                slope.point + yaw * new Vector3(b.Centre.X, b.Centre.Y, b.Centre.Z),
                new Vector3(b.Half.X, b.Half.Y, b.Half.Z),
                SlabOverlap,
                yaw * Quaternion.Euler(-b.Pitch, 0f, 0f),
                HelperFunctions.AllPhysicalExceptCharacter,
                QueryTriggerInteraction.Ignore
            );
            for (int i = 0; i < count; i++)
                if (SlabOverlap[i].gameObject != testSlab)
                    return SlabOverlap[i];
        }
        return null;
    }

    /// <summary>What <see cref="WatchEdge"/> saw while it ran.</summary>
    sealed class EdgeWatch
    {
        public bool On = true;
        public int Pushes0;
        public float Past = float.NegativeInfinity;
        public float PastBeforePush = float.NegativeInfinity;
        public int Airborne;
        public bool Takeover;
        public float Bend;
    }

    /// <summary>Every frame while <see cref="EdgeWatch.On"/>, so a blocking shot leaves it no gap: how far
    /// <c>FeetMid</c> went past the edge (before and after the part's first push), airborne frames, a takeover of the
    /// view and the target bend.</summary>
    static IEnumerator WatchEdge(Character c, Vector3 edge, Vector3 outward, EdgeWatch e)
    {
        var driver = AvatarPoseDriver.Of(c);
        // Capped, so a step that timed out (and never cleared On) does not leave it running.
        float t0 = Now;
        while (e.On && c != null && Now - t0 < 60f)
        {
            float past = Vector3.Dot(RigDriver.FeetMid(c) - edge, outward);
            e.Past = Mathf.Max(e.Past, past);
            if (StanceCounters.Pushes == e.Pushes0)
                e.PastBeforePush = Mathf.Max(e.PastBeforePush, past);
            if (!c.data.isGrounded)
                e.Airborne++;
            e.Takeover |= RigDriver.ViewDetached || !RigDriver.ViewOnBody;
            if (driver != null)
                e.Bend = Mathf.Max(e.Bend, driver.LeanDegrees);
            yield return null;
        }
    }

    /// <summary>
    /// <c>vr.307-ledge-lean</c> (#167): finds an edge with a drop of 1.5 m or more on 16 headings, else
    /// stands on the climb test ledge. Before each part the body is put back on the edge's stand and waits for a still
    /// stand there. The head leans out over the edge to about 0.08 m of debt (<see cref="HeadForDebt"/>) for 3 s with
    /// four 45 degree snaps (<c>vr.307-inside-band</c>: no push and the mass centre within 0.05 m of the pivot's
    /// pieces, the feet's travel a note since the snaps carry the body round the head; the lean bends out
    /// at least 3 degrees, grounded, no takeover, no tick; the pivot clause <c>I9a@vr.307-ledge-lean</c>: no pivot
    /// piece lands past the edge, judged until the part's first push); then from <see cref="EdgeStepBack"/> short of
    /// the edge 0.25 m out and held (<c>I9b@vr.307-ledge-lean</c>: a push after the walk's delay, the feet past the
    /// edge, no notice, the warp back; I19: ticks before the push); a 0.25 m control lean back onto the stand's open
    /// side (<c>vr.307-control</c>: walks within 2.5 s); and four 45 degree snaps with the head 0.1 m off on a 40
    /// degree test slab ahead of the start (<see cref="TestSlope"/>; <c>I9-slope@vr.307-ledge-lean</c>: no pivot piece
    /// refused). C19, C20.
    /// </summary>
    IEnumerator LedgeLeanStep()
    {
        Character c = null;
        yield return CaseSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var start = Feet(c);
        var ahead = Flat(rig.Head.forward);
        OnRestore(() =>
        {
            if (c != null)
                SandboxActions.Warp(c, start + (c.Center - Feet(c)));
        });
        var notes = new List<string>();
        var fails = new List<string>();
        string where;
        if (FindEdge(c, out var stand, out var outward))
            where = "an edge of the map";
        else
        {
            _ = TestLedge(Feet(c), ahead, 1.7f, out stand, out outward);
            where = "the climb test ledge";
        }
        var edge = stand + outward * EdgeBack;
        notes.Add($"vr.307: standing at {where}");
        HandPoses hands = default;
        var home = Vector3.zero;
        var level = Quaternion.identity;
        // Where the last BackToEdge warped the feet: <back> short of the edge.
        var standAt = stand;
        IEnumerator BackToEdge(float back)
        {
            ReleaseHead();
            standAt = edge - outward * back;
            yield return WarpStand(c, standAt);
            rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), outward, Vector3.up));
            yield return Wait(0.8f);
            yield return RecenterHead(rig);
            home = CaseHome(rig);
            level = LevelNow();
            hands = HandsNow();
            ScriptHead(home, level);
        }

        // The lean out to 0.08 m of debt, with four 45 degree snaps, inside the band.
        yield return BackToEdge(EdgeBack);
        yield return StanceJudges.Baseline();
        var forward = level * Vector3.forward;
        var inside = new EdgeWatch { Pushes0 = StanceCounters.Pushes };
        StartCoroutine(WatchEdge(c, edge, outward, inside));
        StanceJudges.Part = "vr.307-inside-band";
        var w = StanceSampler.Open();
        var insideLean = forward * HeadForDebt(0.08f);
        yield return MoveHead(home, level, hands, Vector3.zero, insideLean, 0.6f);
        // The snaps turn the play space about the eye: the head stays out over the edge (two right, then two left).
        yield return Wait(0.4f);
        rig.RotateYaw(45f);
        yield return Wait(0.6f);
        rig.RotateYaw(45f);
        yield return Wait(1f);
        yield return ShotNow("C19-edge-lean");
        yield return Witness("C19-edge-lean");
        rig.RotateYaw(-45f);
        yield return Wait(0.6f);
        rig.RotateYaw(-45f);
        yield return Wait(0.6f);
        StanceSampler.Close(w);
        inside.On = false;
        string part = StanceJudges.Part;
        StanceJudges.Judge(
            part,
            w.Pushes == 0 && w.RootOffPiecesMost <= 0.05f,
            F(
                $"inside-band lean out: {w.Pushes} pushes, mass centre {w.RootOffPiecesMost:0.000} m beyond {w.Pieces} pivot pieces ({w.PieceTravel:0.000} m), the feet moved {w.FeetMost:0.000} m (the snaps carry the body round the head, design 2.3.1)"
            ),
            "0 pushes, 0.05 m",
            fails,
            notes,
            w
        );
        StanceJudges.Judge(
            part,
            inside.Bend >= 3f,
            F($"inside-band lean out: target bend {inside.Bend:0.0} deg"),
            "3 deg",
            fails,
            notes,
            w
        );
        StanceJudges.Judge(
            part,
            inside.Airborne == 0 && !inside.Takeover,
            F(
                $"inside-band lean out: {inside.Airborne} airborne frames, takeover {inside.Takeover}"
            ),
            "grounded, no takeover",
            fails,
            notes,
            w
        );
        StanceJudges.NoTick("inside-band lean out", w, fails, notes);
        bool pushedInside = !float.IsNaN(w.FirstPushAt);
        if (pushedInside)
            notes.Add(
                "pivot clause ends at a push in the inside-band part (the walk starts at 0.15 m, so this push is a fault)"
            );
        float pivotPast = pushedInside ? inside.PastBeforePush : inside.Past;
        StanceJudges.Judge(
            "I9a@vr.307-ledge-lean",
            pivotPast <= 0f,
            F(
                $"inside-band lean out{(pushedInside ? " until its first push" : "")}: the feet {pivotPast:0.000} m past the edge; {w.Pieces} pivot pieces, {w.LedgeRefusals} refused by the ledge guard, {w.SweepRefusals} by the sweep"
            ),
            "0 m past the edge",
            fails,
            notes,
            w
        );
        if (inside.Past > 0.3f || inside.Airborne > 30 || c.data.fallSeconds > 0f)
            notes.Add("vr.307-inside-band: fell in the inside-band part");
        yield return MoveHead(home, level, hands, insideLean, Vector3.zero, 0.6f);
        StanceJudges.Part = null;

        // The 0.25 m lean out, past the band: a real step off the edge.
        yield return BackToEdge(EdgeStepBack);
        forward = level * Vector3.forward;
        var off = new EdgeWatch { Pushes0 = StanceCounters.Pushes };
        StartCoroutine(WatchEdge(c, edge, outward, off));
        float since = CueMark();
        w = StanceSampler.Open();
        yield return MoveHead(home, level, hands, Vector3.zero, forward * 0.25f, 0.6f);
        float held = StanceSampler.Clock;
        yield return WaitFor(() => w.Pushes > 0, StanceDelay + 3f);
        yield return Wait(2f);
        yield return WaitFor(() => c.data.fullyConscious && c.data.isGrounded && StanceQuiet, 8f);
        StanceSampler.Close(w);
        off.On = false;
        bool notice =
            CueLog.Capture.Fired(true, DenyReason.NotNow, since, out _)
            || CueLog.Capture.Fired(false, DenyReason.NotNow, since, out _);
        float after = w.FirstPushAt - held;
        StanceJudges.Judge(
            "I19",
            w.OffTicks > 0 && w.DominantTicks == 0 && !(w.FirstTickAt >= w.FirstPushAt),
            float.IsNaN(w.FirstPushAt)
                ? F($"0.25 m out: no push, {w.OffTicks} off-hand ticks")
                : F(
                    $"0.25 m out: {w.OffTicks} off-hand ticks, {w.DominantTicks} on the dominant hand, the first {w.FirstTickAt - w.FirstPushAt:0.00} s from the push"
                ),
            "off hand only, before the push",
            fails,
            notes,
            w
        );
        yield return BackToEdge(EdgeBack);
        float warped = LevelOf(RigDriver.FeetMid(c) - standAt);
        StanceJudges.Judge(
            "I9b@vr.307-ledge-lean",
            !float.IsNaN(after)
                && after >= StanceDelay - 0.1f
                && off.Past > 0f
                && !notice
                && warped <= 0.3f,
            float.IsNaN(after)
                ? F(
                    $"0.25 m out: no walk, the feet {off.Past:0.000} m past the edge, notice {notice}, back on the stand within {warped:0.00} m"
                )
                : F(
                    $"0.25 m out: a push {after:0.00} s after the lean held (delay {StanceDelay:0.00} s), the feet {off.Past:0.000} m past the edge, notice {notice}, back on the stand within {warped:0.00} m"
                ),
            "a push after the delay, past the edge, no notice, back within 0.3 m",
            fails,
            notes,
            w
        );

        // The control: the same lean onto the open stand behind, which walks.
        forward = level * Vector3.forward;
        w = StanceSampler.Open();
        float leaned = StanceSampler.Clock;
        yield return MoveHead(home, level, hands, Vector3.zero, -forward * 0.25f, 0.6f);
        yield return WaitFor(() => w.Pushes > 0, 3f);
        StanceSampler.Close(w);
        float walked = w.FirstPushAt - leaned;
        StanceJudges.Judge(
            "vr.307-control",
            walked <= 2.5f,
            float.IsNaN(walked)
                ? "the 0.25 m control lean: no walk in 3 s"
                : F($"the 0.25 m control lean walked {walked:0.00} s after it began"),
            "2.5 s",
            fails,
            notes,
            w
        );
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        yield return MoveHead(home, level, hands, -forward * 0.25f, Vector3.zero, 0.6f);
        yield return StanceSettle();

        // Unjudged repeat for the picture: 0.2 s after the 0.25 m lean's push starts.
        yield return BackToEdge(EdgeStepBack);
        forward = level * Vector3.forward;
        int pushes = StanceCounters.Pushes;
        yield return MoveHead(home, level, hands, Vector3.zero, forward * 0.25f, 0.6f);
        yield return WaitFor(() => StanceCounters.Pushes > pushes, StanceDelay + 3f);
        if (StanceCounters.Pushes > pushes)
        {
            yield return Wait(0.2f);
            yield return Witness("C20-edge-step");
        }
        else
            notes.Add("C20: no push to picture");
        yield return Wait(2f);
        yield return WaitFor(() => c.data.fullyConscious && c.data.isGrounded, 8f);

        // A walkable slope: four 45 degree snaps with the head 0.1 m off. The slab starts 3 m further out, past the
        // test ledge's far side (4 m ahead), so the two never overlap. The start's heading can face ground or a rock
        // over the slab (every filtered run skipped, every full run judged): the slab turns to either side and behind
        // before the step gives up, and the skip names what lay on it. Turned, it clears the ledge's 3 m wide strip.
        ReleaseHead();
        RaycastHit slope = default;
        var slabDir = ahead;
        bool onSlab = false;
        var onTheSlab = new List<string>(SlopeTurns.Length);
        foreach (float turn in SlopeTurns)
        {
            var dir = Quaternion.Euler(0f, turn, 0f) * ahead;
            bool built = TestSlope(start + dir * 3f, dir, 40f, out slope);
            var over = built ? OnSlabTop(slope) : null;
            if (built && over == null)
            {
                onSlab = true;
                slabDir = dir;
                if (turn != 0f)
                    notes.Add(
                        F(
                            $"I9-slope: the slab turned {turn:0} deg off the start's heading ({string.Join("; ", onTheSlab)})"
                        )
                    );
                break;
            }
            onTheSlab.Add(
                over != null
                    ? F(
                        $"{turn:0} deg: {over.name} on layer {LayerMask.LayerToName(over.gameObject.layer)} within {SlabClearHalf:0.0} m of the stand"
                    )
                : slope.collider != null
                    ? F(
                        $"{turn:0} deg: {slope.collider.name} {slope.point.y - start.y:0.00} m over the start's feet"
                    )
                : F($"{turn:0} deg: the ray hit nothing")
            );
        }
        // First, so the skip's record leads with it.
        if (!onSlab)
            notes.Insert(
                0,
                "I9-slope: skipped, something lies on the 40 degree test slab: "
                    + string.Join("; ", onTheSlab)
            );
        else
        {
            yield return WarpStand(c, slope.point);
            // A turned slab: face up it, so the lean and the snaps still run up the slope.
            if (slabDir != ahead)
                rig.RotateYaw(Vector3.SignedAngle(Flat(rig.Head.forward), slabDir, Vector3.up));
            yield return RecenterHead(rig);
            home = CaseHome(rig);
            level = LevelNow();
            hands = HandsNow();
            forward = level * Vector3.forward;
            ScriptHead(home, level);
            w = StanceSampler.Open();
            yield return MoveHead(home, level, hands, Vector3.zero, forward * 0.1f, 0.6f);
            foreach (float yaw in new[] { 45f, 45f, -45f, -45f })
            {
                rig.RotateYaw(yaw);
                yield return Wait(0.6f);
            }
            StanceSampler.Close(w);
            StanceJudges.Judge(
                "I9-slope@vr.307-ledge-lean",
                w.LedgeRefusals == 0 && w.SweepRefusals == 0 && w.TurnRefusals == 0,
                F(
                    $"four snaps on a {Vector3.Angle(slope.normal, Vector3.up):0} deg slope: {w.Pieces} pivot pieces, {w.LedgeRefusals} refused by the ledge guard, {w.SweepRefusals} by the sweep, {w.TurnRefusals} turns refused, the feet moved {w.FeetMost:0.000} m, {w.Pushes} pushes"
                ),
                "0 refused",
                fails,
                notes,
                w
            );
            yield return MoveHead(home, level, hands, forward * 0.1f, Vector3.zero, 0.6f);
        }
        ReleaseHead();
        Conclude(fails, notes);
        // A cluttered slab is no product fault but leaves I9-slope unjudged: a SKIP, not a PASS, unless a part failed.
        // The whole-step judges still read the parts that ran, and their failure fails the step.
        if (!onSlab && fails.Count == 0)
        {
            SetupSkip(stepNote);
            stepSkipJudged = true;
        }
    }

    // ---------------------------------------------------------------- vr.308

    /// <summary>
    /// <c>vr.308-recenter-turned</c> (#169 F1): the scripted head turns on its neck 90, then 180 degrees from the
    /// play space's forward and the player recenters there. <c>vr.308</c>: the debt within 0.02 m once the blink has
    /// cleared, and no push for 3 s; I3 at rest; I2 over the step. The recenter aims at the look, so the body is free to
    /// finish its turn to the rested head after the blink (up to the head-on-neck angle) while the hold keeps it in
    /// place; a note gives that turn. Each time the head turns back and recenters to start the next from the play
    /// space's forward. C24 after each blink.
    /// </summary>
    IEnumerator RecenterTurnedStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = LevelNow();
        var hands = HandsNow();
        ScriptHead(home, level);
        var fails = new List<string>();
        var notes = new List<string>();
        foreach (float yaw in new[] { 90f, 180f })
        {
            string at = F($"turned {yaw:0}");
            yield return TurnHead(home, level, hands, 0f, yaw, 0f);
            yield return Wait(0.5f);
            bool done = false;
            Action onRecenter = () => done = true;
            rig.Recentered += onRecenter;
            rig.Recenter();
            yield return WaitFor(() => done, 3f);
            rig.Recentered -= onRecenter;
            yield return WaitFor(() => FadeView.Alpha < 0.05f, 2f);
            // #170 item 11: a blink still drawn would be measured as the stance, so this case is not measured.
            if (FadeView.Alpha >= 0.05f)
                fails.Add(
                    F($"{at}: the recenter blink never cleared (drawn {FadeView.Alpha:0.00})")
                );
            else
            {
                float debt = LevelOf(RigDriver.StanceDebt);
                float h0 = RigDriver.BodyHeading(c, 0f);
                var w = StanceSampler.Open();
                yield return Wait(3f);
                StanceSampler.Close(w);
                notes.Add(
                    F(
                        $"{at}: the body turned {Mathf.DeltaAngle(h0, RigDriver.BodyHeading(c, 0f)):0} deg after the blink"
                    )
                );
                StanceJudges.Judge(
                    "vr.308",
                    done && debt <= 0.02f && w.Pushes == 0,
                    F(
                        $"{at}: debt {debt:0.000} m after the blink, {w.Pushes} pushes in 3 s{(done ? "" : ", no recenter")}"
                    ),
                    "0.02 m, 0 pushes",
                    fails,
                    notes,
                    w
                );
                yield return StanceRest(7f);
                StanceJudges.I3(c, at, false, fails, notes);
                yield return Witness(F($"C24-recentered-{yaw:0}"));
                yield return LookDownShot(F($"C24-look-down-{yaw:0}"));
            }
            yield return TurnHead(home, level, hands, yaw, 0f, 0f);
            yield return RecenterHead(rig);
        }
        ReleaseHead();
        Conclude(fails, notes);
    }

    // ---------------------------------------------------------------- vr.309
    // Four steps, each from its own setup's recentred home: the stick share walks the body under the head, so moving
    // the head back to the old home left 0.118 m of debt that the next 0.12 m pushed past Start, and the wall clause
    // began with 0.137 m the share then took. One step per case keeps a red on its own cause.

    /// <summary>
    /// <c>vr.309-stick-snap</c>: a 1.5 s stick walk with three 30 degree snaps, stop, hold 3 s
    /// (<c>vr.309-no-push</c>; I3 at 3 s; C25 2 s after the stop). No step warning tick over the step.
    /// </summary>
    IEnumerator StickSnapStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        ScriptHead(CaseHome(rig), LevelNow());
        var fails = new List<string>();
        var notes = new List<string>();
        bool hand = !VRInput.LeftHanded;
        Script(hand).Stick = new Vector2(0f, 1f);
        float t0 = Now;
        int snaps = 0;
        while (Now - t0 < 1.5f)
        {
            if (snaps < 3 && Now - t0 >= 0.3f + 0.4f * snaps)
            {
                rig.RotateYaw(30f);
                snaps++;
            }
            yield return null;
        }
        Script(hand).Stick = Vector2.zero;
        float stop = Now;
        var still = StanceSampler.Open();
        yield return Wait(2f);
        yield return Witness("C25-after-stick-snaps");
        yield return LookDownShot("C25-look-down");
        yield return WaitFor(() => false, 3f - (Now - stop));
        StanceSampler.Close(still);
        StanceJudges.Judge(
            "vr.309-no-push",
            still.Pushes == 0,
            F($"after the stick walk with snaps: {still.Pushes} pushes in 3 s"),
            "0 pushes",
            fails,
            notes,
            still
        );
        StanceJudges.I3(c, "3 s after the stick walk with snaps", false, fails, notes);
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>
    /// <c>vr.309b-stick-forward</c> and <c>vr.309c-stick-right</c>: the head held for 0.12 m of debt
    /// (<see cref="HeadForDebt"/>) forward or right, a 1 s stick walk forward, stop. I18: forward, the offset within
    /// 0.05 m 1 s after the stop (<see cref="JudgeStickReturn"/>); right, the offset changed at most 0.02 m and the view
    /// led the body along the stick (the head's level forward: the self-test pins <c>MoveRelativeTo</c> to Head) by at
    /// most <see cref="StanceJudges.I18Lead"/> more than a no-debt control walk of the same step did (same stick, axis
    /// and timing, after the no-push window), since a stick walk leads on its own; a control with no lead read fails;
    /// both, the view never past the body's travel. <c>vr.309-no-push</c> for 3 s after the stop. No step warning tick.
    /// </summary>
    IEnumerator StickHeldStep(bool right)
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = LevelNow();
        var hands = HandsNow();
        ScriptHead(home, level);
        var fails = new List<string>();
        var notes = new List<string>();
        bool hand = !VRInput.LeftHanded;
        string side = right ? "right" : "forward";
        var held = level * (right ? Vector3.right : Vector3.forward) * HeadForDebt(0.12f);
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        yield return Wait(1f);
        var w = StanceSampler.Open();
        if (right)
            w.LeadAxis = StickAxis(rig);
        var debt0 = RigDriver.StanceDebt;
        var root0 = StanceSampler.Root;
        Script(hand).Stick = new Vector2(0f, 1f);
        yield return Wait(1f);
        Script(hand).Stick = Vector2.zero;
        var after = StanceSampler.Open();
        yield return Wait(1f);
        StanceSampler.Close(w);
        // Captured at the close: the live counters keep counting through the control walk below.
        var d = RigDriver.StanceDebt - debt0;
        float lead = w.LeadMost;
        float rootTravel = w.RootTravel;
        float viewTravel = w.ViewTravel;
        float viewPast = w.ViewPastMost;
        float shareSum = w.StickAbsorbed;
        if (!right)
            JudgeStickReturn(
                debt0,
                RigDriver.StanceDebt,
                StanceSampler.Root - root0,
                w,
                fails,
                notes
            );
        yield return Wait(2f);
        StanceSampler.Close(after);
        StanceJudges.Judge(
            "vr.309-no-push",
            after.Pushes == 0,
            F(
                $"after the walk with the head held for 0.12 m of debt {side}: {after.Pushes} pushes in 3 s"
            ),
            "0 pushes",
            fails,
            notes,
            after
        );
        if (right)
        {
            // The floor: the same stick walk with no debt, after the no-push window so it does not add travel to it.
            yield return RecenterHead(rig);
            home = CaseHome(rig);
            level = LevelNow();
            ScriptHead(home, level);
            yield return Wait(1f);
            var floorW = StanceSampler.Open();
            floorW.LeadAxis = StickAxis(rig);
            Script(hand).Stick = new Vector2(0f, 1f);
            yield return Wait(1f);
            Script(hand).Stick = Vector2.zero;
            yield return Wait(1f);
            StanceSampler.Close(floorW);
            float floorLead = floorW.LeadMost;
            float floorTravel = floorW.RootTravel;
            bool controlRead = floorTravel >= StanceWindow.LeadAxisFrom && !float.IsNaN(floorLead);
            string control = controlRead
                ? F(
                    $"the no-debt control led by {floorLead:0.0000} m over {floorTravel:0.000} m, so the debt added {lead - floorLead:0.0000} m"
                )
                : F(
                    $"the control read no lead: its travel {floorTravel:0.000} m (lead read after {StanceWindow.LeadAxisFrom:0.0} m), lead {floorLead:0.0000} m"
                );
            StanceJudges.Judge(
                "I18",
                LevelOf(d) <= 0.02f
                    && rootTravel >= StanceWindow.LeadAxisFrom
                    && controlRead
                    && !float.IsNaN(lead)
                    && !(lead - floorLead > StanceJudges.I18Lead)
                    && viewTravel <= rootTravel + 0.01f,
                F(
                    $"head held for 0.12 m of debt right: the offset changed {LevelOf(d):0.000} m over the walk; the view travelled {viewTravel:0.000} m on the body's {rootTravel:0.000} m; the view led the body along the stick by at most {lead:0.0000} m after {StanceWindow.LeadAxisFrom:0.0} m (per frame {viewPast:0.0000} m), {control}, the stick share took {shareSum:0.000} m"
                ),
                F(
                    $"0.02 m, lead less the no-debt control's {StanceJudges.I18Lead:0.00} m along the stick"
                ),
                fails,
                notes,
                w
            );
        }
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>The stick's forward walk heading, level (x, z): the head's level forward, since the self-test pins
    /// <c>Locomotion.MoveRelativeTo</c> to Head.</summary>
    static Vector2 StickAxis(VRRig rig)
    {
        var axis = Flat(rig.Head.forward);
        return new Vector2(axis.x, axis.z).normalized;
    }

    /// <summary>vr.309d's wall gaps (#196): each rig capsule's distance to the wall's near face less its radius (m),
    /// named by its part, and in <paramref name="nearest"/> the least one. The face is a plane across the body, so a
    /// capsule's nearest point is an end of its axis. A capsule since destroyed or disabled is skipped.</summary>
    static string WallGaps(
        List<CapsuleCollider> cols,
        List<BodypartType> parts,
        Vector3 face,
        Vector3 ahead,
        bool radii,
        out string nearest
    )
    {
        var text = new System.Text.StringBuilder();
        float least = float.PositiveInfinity;
        nearest = "none";
        for (int i = 0; i < cols.Count; i++)
        {
            var col = cols[i];
            if (col == null || !col.enabled)
                continue;
            var s = BodyShapes.Shape(col, null, false);
            float gap =
                Mathf.Min(Vector3.Dot(face - s.A.U(), ahead), Vector3.Dot(face - s.B.U(), ahead))
                - s.Radius;
            if (gap < least)
            {
                least = gap;
                nearest = F($"{parts[i]} {gap:0.000} m");
            }
            text.Append(text.Length > 0 ? ", " : "").Append(F($"{parts[i]} {gap:0.000}"));
            if (radii)
                text.Append(F($" (r {s.Radius:0.000})"));
        }
        return text.ToString();
    }

    /// <summary>
    /// <c>vr.309d-stick-wall</c>: a Map-layer wall 0.3 m ahead of the torso's front, the stick held into
    /// it, a 90 degree snap, and the stick still into the wall for 1.7 s. <c>vr.309-wall</c>: the ledger drops at most
    /// 0.005 m; the view's level travel is within 0.01 m of the body's less the drawn pieces and the stick share's
    /// travel; and the share taken after the debt's peak since the snap takes at most the debt that closed, per frame
    /// along that frame's share direction (<see cref="ShareClosedTally"/>; a frame with no share reads its debt change
    /// along the last share's direction, so a bounce's regrowth counts against the share) + 0.01 m. Per frame, since
    /// the share's heading follows the body and turns as it slides along the wall: one direction over the window read
    /// 0.071 m closed on a 0.100 m slide that closed all it shared. The snap leaves the debt 45 degrees off the walk, so
    /// the debt's length falls by less than the share takes with no fault (#196: 0.073 m shared on (-0.113, 0.113) left
    /// (-0.015, 0.112), 0.047 m of length); a share before the peak would count in the sum and not in what closed. Known
    /// gap: a debt that keeps rising while the share takes moves the peak to the end and the clause reads nothing, so
    /// the note gives the peak's time after the snap and the share between them. The drawn pieces' travel toward the
    /// wall is a note, not judged: a piece moves the dynamic rig bodies, so a static wall pushes a capsule carried into
    /// it back out, and the drop and the view-body gap read that push (#196). By design the snap
    /// pivots about the head, so its pieces move the body and not the view. A turn whose hands' or item's sweep hits
    /// the wall, or a piece whose sweep of any rig capsule meets a wall it moves into, refuses its piece into the rest
    /// offset, and the stick share then brings the body back under the head
    /// (<c>avatar.local</c>), so a share on that debt is the product's rule, not a fault (a share of 0.140 m on a
    /// refused chord). A scalar share well above the share vector's length would be the body bouncing on the wall;
    /// the note records both after the peak, the body's travel along the share's direction since the peak (a bounce
    /// along a fixed heading keeps the sum on the vector, but not on that travel), and the travel since the snap, which
    /// tells a slide from a bounce. The snap's log line gives every rig capsule's gap to the wall (head and arms too);
    /// named by the filter, every physics step through the step logs the gaps again,
    /// the hip's velocity toward the wall and the rigid turns since the snap, to name the part the wall shoves (#196).
    /// The turn back (-90 degrees) at the wall is a note: its pieces, their level sum toward the wall and its sweep
    /// refusals, since a piece away from or along a wall the body touches must still land. No step warning tick.
    /// </summary>
    IEnumerator StickWallStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        ScriptHead(CaseHome(rig), LevelNow());
        var fails = new List<string>();
        var notes = new List<string>();
        bool hand = !VRInput.LeftHanded;
        var ahead = Flat(rig.Head.forward);
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = "PeakXR_TestWallAhead";
        wall.layer = LayerMask.NameToLayer("Map");
        OnRestore(() =>
        {
            if (wall != null)
                UnityEngine.Object.Destroy(wall);
        });
        var face = RigDriver.ViewRoot(c) + ahead * (0.25f + 0.3f);
        face.y = Feet(c).y + 1.25f;
        wall.transform.SetPositionAndRotation(face + ahead * 0.15f, Quaternion.LookRotation(ahead));
        wall.transform.localScale = new Vector3(3f, 2.5f, 0.3f);
        Physics.SyncTransforms();
        yield return Wait(0.3f);
        var into = StanceSampler.Open();
        var view0 = rig.Head.position;
        var body0 = StanceSampler.Root;
        var arms0 = RigDriver.ViewArmsOff;
        Script(hand).Stick = new Vector2(0f, 1f);
        yield return Wait(0.3f);
        // Every rig capsule with its part, head and arms too, for the wall gaps (#196): found once, read every step.
        var gapCols = new List<CapsuleCollider>();
        var gapParts = new List<BodypartType>();
        var own = new List<CapsuleCollider>();
        foreach (var part in c.refs.ragdoll.partList)
        {
            if (part == null)
                continue;
            own.Clear();
            BodyShapes.Own(part, own);
            foreach (var col in own)
            {
                gapCols.Add(col);
                gapParts.Add(part.partType);
            }
        }
        // Named by the filter, every physics step logs pivot-ground with the piece sweep's hits and the wall gaps
        // (#196); a full run skips those lines.
        bool traced = filter != null && filter.Matches("vr.309d-stick-wall");
        if (traced)
            RigDriver.TraceEveryStepUntil = Time.unscaledTime + 1.7f;
        // Where the wall is, to read the sweep's hits against (#196): its near face and normal, the root's gap, and
        // every capsule's gap less its radius.
        var gapsAtSnap = WallGaps(gapCols, gapParts, face, ahead, true, out var nearestAtSnap);
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.309d wall: near face through ({face.x:0.000}, {face.y:0.000}, {face.z:0.000}), normal ({-ahead.x:0.000}, {-ahead.z:0.000}), the drawn root {Vector3.Dot(face - StanceSampler.Root, ahead):0.000} m from it at the snap; nearest {nearestAtSnap}; gaps {gapsAtSnap}"
            )
        );
        var prevDebt = RigDriver.StanceDebt;
        var prevShare = into.StickShare;
        int rigid0 = AvatarPatches.Pivot.RigidTurns;
        rig.RotateYaw(90f);
        var rootAtSnap = StanceSampler.Root;
        var drawnAtSnap = StanceSampler.Drawn;
        float sumAtSnap = into.StickAbsorbed;
        float snapTime = Time.unscaledTime;
        bool gapsOn = true;
        // Every physics step until the step ends: the part nearest the wall, the hip's velocity toward it (the shove
        // reads as a flip from toward to away) and the rigid turns since the snap, which mark the lines after the turn.
        IEnumerator LogGaps()
        {
            var tick = new WaitForFixedUpdate();
            while (true)
            {
                yield return tick;
                if (!gapsOn || wall == null || c == null)
                    yield break;
                var gaps = WallGaps(gapCols, gapParts, face, ahead, false, out var nearest);
                var hip = c.refs.hip != null ? c.refs.hip.Rig : null;
                float toward = hip != null ? Vector3.Dot(hip.linearVelocity, ahead) : float.NaN;
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.309d gaps t+{Time.unscaledTime - snapTime:0.000}: nearest {nearest}, hip toward the wall {toward:0.00} m/s, rigid turns {AvatarPatches.Pivot.RigidTurns - rigid0}; {gaps}"
                    )
                );
            }
        }
        if (traced)
            StartCoroutine(LogGaps());
        // The share is judged from the level debt's peak after the snap, with the share counters, the debt vector and
        // the body read on that same frame: the snap's pieces raise the debt over the next frames, and a share taken
        // before the peak (or before the snap) would count in the sum but not in what closed.
        float debtPeak = -1f;
        Vector3 debtAtPeak = default,
            shareAtPeak = default,
            rootAtPeak = default,
            drawnAtPeak = default;
        float sumAtPeak = 0f,
            peakTime = snapTime;
        // What the share closed since the peak, frame by frame along each frame's share direction: the share's heading
        // turns as the body slides along the wall (#196). The share and the debt read here come from the same LateUpdate.
        var tally = new ShareClosedTally();
        // The wall is on the left after a right snap.
        Script(hand).Stick = new Vector2(-1f, 0f);
        for (float until = Time.unscaledTime + 1.7f; Time.unscaledTime < until; )
        {
            yield return null;
            var debtNow = RigDriver.StanceDebt;
            var shareNow = into.StickShare;
            if (LevelOf(debtNow) > debtPeak)
            {
                debtPeak = LevelOf(debtNow);
                debtAtPeak = debtNow;
                sumAtPeak = into.StickAbsorbed;
                shareAtPeak = shareNow;
                rootAtPeak = StanceSampler.Root;
                drawnAtPeak = StanceSampler.Drawn;
                peakTime = Time.unscaledTime;
                tally.Reset();
            }
            else
                tally.Add(Level2(prevDebt), Level2(debtNow), Level2(shareNow - prevShare));
            prevDebt = debtNow;
            prevShare = shareNow;
        }
        Script(hand).Stick = Vector2.zero;
        StanceSampler.Close(into);
        var drawn = into.DrawnPieces;
        var share = into.StickShare;
        float shareSum = into.StickAbsorbed;
        float dropped = into.Dropped;
        int pieces = into.Pieces;
        int turns = into.TurnRefusals;
        int sweeps = into.SweepRefusals;
        var debtEnd = RigDriver.StanceDebt;
        var shareAfter = share - shareAtPeak;
        float sumAfter = shareSum - sumAtPeak;
        float vecAfter = LevelOf(shareAfter);
        // Context for the note: the debt's fall from its peak along the window's summed share direction, which reads
        // short when the share's heading turns along the wall; the judge reads the per-frame tally.
        float closed = StickShareNet.ClosedAlong(
            Level2(debtAtPeak),
            Level2(debtEnd),
            Level2(shareAfter)
        );
        var dir = vecAfter > 1e-6f ? shareAfter / vecAfter : Vector3.zero;
        float bodyAlong = Vector3.Dot(
            StanceSampler.Root - rootAtPeak - (StanceSampler.Drawn - drawnAtPeak),
            dir
        );
        float intoWallPieces = Vector3.Dot(drawn, ahead);
        // The view leaves out the part of the mass centre's travel that is the arms' (RigDriver.ViewArmsOff), and a walk
        // pays what is left of it: that moves the view over the centre, not over the body (vr.318 corrects the same way).
        var armsPaid = RigDriver.ViewArmsOff - arms0;
        float apart = LevelOf(
            rig.Head.position - view0 + armsPaid - (StanceSampler.Root - body0 - drawn - share)
        );
        var since = StanceSampler.Root - rootAtSnap - (StanceSampler.Drawn - drawnAtSnap);
        float intoWall = Vector3.Dot(since, ahead);
        StanceJudges.Judge(
            "vr.309-wall",
            dropped <= 0.005f
                && apart <= 0.01f
                && LevelOf(armsPaid) <= 0.02f
                && sumAfter <= tally.Closed + 0.01f,
            F(
                $"into the wall: the ledger dropped {dropped:0.000} m; {pieces} pieces drawn {LevelOf(drawn):0.000} m, {intoWallPieces:0.000} m toward the wall (context: dropped and apart catch a piece the wall shoves back); the view and the body {apart:0.000} m apart in level travel less the drawn pieces, the share and the {LevelOf(armsPaid):0.000} m the arms' part changed (body {LevelOf(StanceSampler.Root - body0):0.000} m); the stick share took {shareSum:0.000} m over the step, {sumAfter:0.000} m after the debt's post-snap peak (its vector {vecAfter:0.000} m, so {sumAfter - vecAfter:0.000} m of sum over vector, the bounce sign); the peak came {peakTime - snapTime:0.00} s after the snap, with {sumAtPeak - sumAtSnap:0.000} m shared between them (a debt still rising while the share takes moves the peak late and leaves it there); the debt went from ({debtAtPeak.x:0.000}, {debtAtPeak.z:0.000}) at the peak ({debtPeak:0.000} m) to ({debtEnd.x:0.000}, {debtEnd.z:0.000}) ({LevelOf(debtEnd):0.000} m), so {tally.Closed:0.000} m closed per frame along each frame's share direction, {closed:0.000} m along the window's summed share direction ({closed - vecAfter:0.000} m more than the share vector: positive when something besides the share closed it, negative when it grew back) and {debtPeak - LevelOf(debtEnd):0.000} m of length; the body moved {bodyAlong:0.000} m along the share's direction since the peak, less its drawn pieces; since the snap, less its drawn pieces, the body moved {LevelOf(since):0.000} m, {intoWall:0.000} m toward the wall; {turns} turn and {sweeps} sweep refusals"
            ),
            "0.005 m dropped, 0.01 m apart less the drawn pieces, the share and the arms' part (itself at most 0.02 m), share after the debt's post-snap peak within the debt it closed, per frame along each frame's share direction, + 0.01 m",
            fails,
            notes,
            into
        );
        // The turn back at the wall, unjudged (#196): a piece away from or along a wall the body touches must land.
        var back = StanceSampler.Open();
        if (traced)
            RigDriver.TraceEveryStepUntil = Time.unscaledTime + 1.5f;
        rig.RotateYaw(-90f);
        yield return StanceSettle();
        StanceSampler.Close(back);
        gapsOn = false;
        notes.Add(
            F(
                $"vr.309d turn back at the wall: {back.Pieces} pieces drawn {LevelOf(back.DrawnPieces):0.000} m, {Vector3.Dot(back.DrawnPieces, ahead):0.000} m toward the wall; {back.SweepRefusals} sweep refusals"
            )
        );
        ReleaseHead();
        Conclude(fails, notes);
    }

    // ---------------------------------------------------------------- vr.310

    /// <summary>
    /// <c>vr.310-body-held</c> (#52): a standing body that cannot step after the head, held through
    /// <see cref="HoldBodyStill"/>. In play the walk halts so on moving or steep ground (there <c>StanceWalk</c> is
    /// suppressed; here it may not walk at all), the lean and the turns go on, and the offset ends in the same 1 m fade. A 45
    /// degree snap held 4 s (<c>vr.310-snaps</c>: no push); a 0.25 m lean held 4 s (<c>vr.310-lean</c>: target bend at
    /// least 5 degrees, no push; no tick; C27); the head 0.8 m away through a 180 degree snap (I15: the root moves at
    /// most 0.9 m; <c>vr.310-far-180</c>: the debt D after it within 0.05 m of <c>BodyPivot.RigShift</c>'s
    /// R(180)·Dk + (D - Dk), Dk = D clamped to <c>Start</c>, so the band turns and the excess stays); the head
    /// 1.25 m away along D (<c>vr.310-far-fade</c>: one recenter fade; I2 over the step). Along D, because after the 180
    /// the play space's forward points back at the body (D fell from 0.621 to 0.255 m). 1.25 m,
    /// not 1.1: the body carries up to 0.15 m of the offset, so at 1.1 m D0 peaked at 0.947 m, under
    /// <c>RecenterDistance</c> (1 m, RoomScale.cs:33), and no fade was owed.
    /// </summary>
    IEnumerator BodyHeldStep()
    {
        Character c = null;
        yield return CaseSetup(x => c = x);
        if (c == null)
            yield break;
        HoldBodyStill();
        yield return StanceJudges.Baseline();
        var rig = VRRig.Instance;
        var driver = AvatarPoseDriver.Of(c);
        var home = CaseHome(rig);
        var level = LevelNow();
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        ScriptHead(home, level);
        var fails = new List<string>();
        var notes = new List<string>();

        var snap = StanceSampler.Open();
        rig.RotateYaw(45f);
        yield return Wait(4f);
        StanceSampler.Close(snap);
        StanceJudges.Judge(
            "vr.310-snaps",
            snap.Pushes == 0,
            F($"a 45 degree snap held 4 s: {snap.Pushes} pushes"),
            "0 pushes",
            fails,
            notes,
            snap
        );

        var lean = StanceSampler.Open();
        var to = Lean(forward, 0.25f);
        yield return MoveHead(home, level, hands, Vector3.zero, to, 0.6f);
        float bend = 0f;
        float t0 = Now;
        bool shot = false;
        while (Now - t0 < 4f)
        {
            if (!shot && Now - t0 >= 2f)
            {
                shot = true;
                yield return Witness("C27-lean-body-held");
            }
            bend = Mathf.Max(bend, driver.LeanDegrees);
            yield return null;
        }
        StanceSampler.Close(lean);
        StanceJudges.Judge(
            "vr.310-lean",
            bend >= 5f && lean.Pushes == 0,
            F($"a 0.25 m lean held 4 s: target bend {bend:0.0} deg, {lean.Pushes} pushes"),
            "5 deg, 0 pushes",
            fails,
            notes,
            lean
        );
        StanceJudges.NoTick("0.25 m lean", lean, fails, notes);
        yield return MoveHead(home, level, hands, to, Vector3.zero, 0.6f);
        yield return Wait(1f);

        // The head 0.8 m away through a 180 degree snap.
        yield return MoveHead(home, level, hands, Vector3.zero, forward * 0.8f, 1.5f);
        yield return Wait(0.5f);
        float before = LevelOf(rig.Head.position - RigDriver.ViewRoot(c));
        // D, the debt BodyPivot.RigShift reads (RigDriver.PivotTerms), and what the shift leaves of it (world m).
        var d0 = Flat0(RigDriver.StanceDebt);
        var dk = Vector3.ClampMagnitude(d0, LocomotionInput.StanceStart);
        var expected = Quaternion.Euler(0f, 180f, 0f) * dk + (d0 - dk);
        int pieces0 = StanceCounters.Pieces;
        int refused0 =
            StanceCounters.SweepRefusals
            + StanceCounters.LedgeRefusals
            + StanceCounters.TurnRefusals;
        int drops0 = StanceCounters.PivotDrops;
        var far = StanceSampler.Open();
        rig.RotateYaw(180f);
        yield return Wait(1f);
        StanceSampler.Close(far);
        float left = LevelOf(rig.Head.position - RigDriver.ViewRoot(c));
        var d1 = Flat0(RigDriver.StanceDebt);
        float off = Vector3.Distance(d1, expected);
        StanceJudges.Judge(
            "I15",
            far.RootMost <= StanceJudges.I15HalfTurn,
            F(
                $"the 180 with the head {before:0.00} m off: the drawn root moved {far.RootMost:0.000} m"
            ),
            F($"{StanceJudges.I15HalfTurn:0.000} m"),
            fails,
            notes,
            far
        );
        notes.Add(
            F(
                $"vr.310-far-180: the head {before:0.000} m off the drawn root before the 180, {left:0.000} m after; {StanceCounters.Pieces - pieces0} pieces applied, {StanceCounters.SweepRefusals + StanceCounters.LedgeRefusals + StanceCounters.TurnRefusals - refused0} refused, {StanceCounters.PivotDrops - drops0} ledger drops"
            )
        );
        StanceJudges.Judge(
            "vr.310-far-180",
            d0.magnitude >= 0.5f && off <= 0.05f,
            d0.magnitude >= 0.5f
                ? F(
                    $"D {d0.magnitude:0.000} m before the 180, {d1.magnitude:0.000} m after, against {expected.magnitude:0.000} m: {off:0.000} m off"
                )
                : F($"D {d0.magnitude:0.000} m before the 180: no debt there to judge"),
            "within 0.05 m of R(180)·Dk + (D - Dk)",
            fails,
            notes,
            far
        );

        // The head 1.25 m away along D: one recenter fade.
        var awayRaw = Flat0(rig.Origin.InverseTransformDirection(RigDriver.HeadOffBody));
        var away = awayRaw.normalized;
        if (awayRaw.sqrMagnitude < 1e-6f)
        {
            away = -forward;
            notes.Add(
                "vr.310-far-fade: no D to step along, the head steps back along the play space"
            );
        }
        var from = forward * 0.8f;
        float startOff = RigDriver.HeadOffBodyDebt;
        float more = Mathf.Max(0f, 1.25f - startOff);
        int fades = 0;
        bool dark = false;
        t0 = Now;
        while (Now - t0 < 3.5f)
        {
            var at = from + away * (more * Mathf.SmoothStep(0f, 1f, (Now - t0) / 0.5f));
            ScriptHead(home + at, level);
            PlaceHands(hands, home, Quaternion.identity, at);
            bool d = VRFade.Target > 0.5f;
            if (d && !dark)
                fades++;
            dark = d;
            yield return null;
        }
        StanceJudges.Judge(
            "vr.310-far-fade",
            fades == 1,
            F($"the head 1.25 m off (from {startOff:0.000} m): {fades} recenter fades"),
            "1",
            fails,
            notes
        );
        // Home again and recentered there, so the next step starts from a head on the anchor.
        ScriptHead(home, level);
        PlaceHands(hands, home, Quaternion.identity, Vector3.zero);
        yield return RecenterHead(rig);
        ReleaseHead();
        Conclude(fails, notes);
    }

    // ---------------------------------------------------------------- vr.310b

    /// <summary>
    /// <c>vr.310b-paused-recenter</c> (#405): a solo pause stops scaled time (PauseMenuHandler.cs:21-24), so a recenter
    /// fade begun under the pause menu could never finish and would hold black over it. With the body held still and the
    /// pause menu open, the head 1.25 m out for 1 s (as <c>vr.310-far-fade</c>: the body carries up to 0.15 m of it):
    /// <see cref="VRFade.Target"/> stays 0 while the head is past the recenter distance (<c>vr.310b-paused-no-fade</c>;
    /// without the pause the fade starts on the first such frame, so a head never past it fails the clause). The menu closed with the head still there: one recenter fade within 3 s and the
    /// head back within 0.5 m of the body (<c>vr.310b-recenter-after</c>).
    /// </summary>
    IEnumerator PausedRecenterStep()
    {
        if (!Photon.Pun.PhotonNetwork.OfflineMode)
        {
            stepSkip = "online: the pause menu does not stop time";
            yield break;
        }
        Character c = null;
        yield return CaseSetup(x => c = x);
        if (c == null)
            yield break;
        HoldBodyStill();
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = LevelNow();
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        ScriptHead(home, level);
        OnRestore(ClosePause);
        var fails = new List<string>();
        var notes = new List<string>();

        c.input.pauseWasPressed = true;
        GUIManager.instance.UpdatePaused();
        yield return Until(
            () => GUIManager.InPauseMenu && Time.timeScale == 0f,
            5f,
            "the pause menu did not open and stop time"
        );
        if (!stepOk)
            yield break;
        // The head out 1.25 m (CaseSetup cleared 1.3 m ahead) and held 1 s under the menu.
        var at = forward * 1.25f;
        float recenterAt = new RoomAnchorMath().RecenterDistance;
        float most = 0f;
        float pausedOff = 0f;
        string holder = null;
        float t0 = Now;
        while (Now - t0 < 1.3f)
        {
            var step = at * Mathf.SmoothStep(0f, 1f, (Now - t0) / 0.3f);
            ScriptHead(home + step, level);
            PlaceHands(hands, home, Quaternion.identity, step);
            pausedOff = Mathf.Max(pausedOff, RigDriver.HeadOffBodyDebt);
            if (VRFade.Target > most)
            {
                most = VRFade.Target;
                holder = VRFade.Holder;
            }
            yield return null;
        }
        StanceJudges.Judge(
            "vr.310b-paused-no-fade",
            pausedOff > recenterAt && most <= 0.01f,
            F(
                $"the head at most {pausedOff:0.00} m off under the pause menu (recenter at {recenterAt:0.00} m): fade at most {most:0.00}"
            ) + (holder != null ? " (" + holder + ")" : ""),
            "past the recenter distance, fade 0",
            fails,
            notes
        );

        ClosePause();
        int fades = 0;
        bool dark = false;
        t0 = Now;
        while (Now - t0 < 3f)
        {
            ScriptHead(home + at, level);
            PlaceHands(hands, home, Quaternion.identity, at);
            bool d = VRFade.Target > 0.5f;
            if (d && !dark)
                fades++;
            dark = d;
            yield return null;
        }
        float left = RigDriver.HeadOffBodyDebt;
        StanceJudges.Judge(
            "vr.310b-recenter-after",
            fades == 1 && left <= 0.5f,
            F($"menu closed: {fades} recenter fades, the head {left:0.00} m off the body after"),
            "1 fade, 0.5 m",
            fails,
            notes
        );
        // Home again and recentered there, so the next step starts from a head on the anchor.
        ScriptHead(home, level);
        PlaceHands(hands, home, Quaternion.identity, Vector3.zero);
        yield return RecenterHead(rig);
        Conclude(fails, notes);
    }

    // ---------------------------------------------------------------- vr.311

    /// <summary>Counts PeakXR's "left the hand weld" lines (<c>AvatarPoseDriver.Held</c>) while added to the log.</summary>
    sealed class WeldTap : ILogListener
    {
        int count;

        public int Count => Volatile.Read(ref count);

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (
                eventArgs.Data?.ToString() is { } text
                && text.Contains("left the hand weld", StringComparison.Ordinal)
            )
                Interlocked.Increment(ref count);
        }

        public void Dispose() { }
    }

    /// <summary>How long after a snap's last pivot piece the held item's gap is left out (s): <c>VRRig.RotateYaw</c>
    /// turns the origin about the eye, so the controller-held target jumps by the snap's chord, and the welded item comes
    /// back through the hand, which the pieces move with the body for their whole span (vr.315:
    /// 11-12 pieces, 0.22-0.24 s for a 180); 0.25 s is four of <c>ItemFollow.Tau</c>'s 0.06 s.</summary>
    const float SnapItemGrace = 0.25f;

    /// <summary>The pivot's pieces for a snap at <paramref name="snapAt"/> (<c>Time.time</c>) have all landed, and
    /// <see cref="SnapItemGrace"/> has passed since the last of them and since the snap (a snap whose pieces have not
    /// queued yet, or that queues none).</summary>
    static bool PiecesLanded(float snapAt) =>
        Time.time - snapAt >= SnapItemGrace
        && AvatarPatches.BodyFacing.Pending.sqrMagnitude < 1e-6f
        && Time.time - AvatarPatches.BodyFacing.LastPieceAt >= SnapItemGrace;

    /// <summary>The body's own heading rate (deg/s, <see cref="StanceSampler.OwnHeadingRate"/>: no snap) past which
    /// vr.311 reads the item's gap as the body's turn: a body turn runs at 120, idle sway at a few.</summary>
    const float ItemTurnRate = 10f;

    /// <summary>vr.311: the item's gap from its controller-held pose while the body's own heading turns under a still
    /// hand (m). The pivot leaves the hands and the item in place then; what is left is the arm following its shoulder
    /// round, 0.041-0.046 m at 120 deg/s. Turned with the body, the item read 0.077-0.087 m (#169).</summary>
    const float ItemTurnGap = 0.06f;

    /// <summary>What <see cref="WatchItem"/> saw: the held item's largest gap from its controller-held pose
    /// (<c>AvatarPoseDriver.HeldItemGap</c>; -1 while never seen) while <see cref="Snapping"/>
    /// (<see cref="SnapGapMost"/>), while <see cref="Judging"/> (<see cref="GapMost"/>) and otherwise
    /// (<see cref="SwingGapMost"/>, the scripted swings and the settle); and the same for its distance from where it sat
    /// on the hand bone (<see cref="Most"/>, <see cref="SwingMost"/>; not while snapping), which a one-hand VR item
    /// leaves when the body moves under still controllers.</summary>
    sealed class ItemWatch
    {
        public bool On = true;
        public bool Judging = true;
        public bool Snapping;
        public float Most;
        public float SwingMost;
        public float GapMost = -1f;
        public float SwingGapMost = -1f;
        public float SnapGapMost = -1f;
        public float Last;

        /// <summary>The part of the step running now, and where and at what body heading rate (deg/s) the judged gap
        /// peaked: a peak while the body's heading turns is the body's turn, not the snap's.</summary>
        public string Phase = "";
        public string GapMostPhase = "";
        public float GapMostSwing;

        /// <summary>The judged gap while the body's own heading turned, and for <see cref="SnapItemGrace"/> after: the
        /// shoulder then swings round a still hand, and the arm follows it as it follows a hand's swing.</summary>
        public float TurnGapMost = -1f;
        public float TurnedAt = float.NegativeInfinity;

        /// <summary>Whether <c>HeldItemGap</c> was seen in a judged frame: false when the item is not hand-carried
        /// there (a gap seen only in a snap's grace or the swings judges nothing).</summary>
        public bool GapSeen => GapMost >= 0f;

        /// <summary>Seconds the distance has stayed within 1 mm of <see cref="Last"/>, where this steady span began.</summary>
        public float SteadyFor;
    }

    /// <summary>Every frame while <see cref="ItemWatch.On"/>: the item against its controller-held pose and against its
    /// place on the holding hand bone.</summary>
    static IEnumerator WatchItem(Character c, Item item, ItemWatch e)
    {
        var driver = AvatarPoseDriver.Of(c);
        var parts = c.refs.ragdoll.partDict;
        if (
            !parts.TryGetValue(
                LocalHold.ItemInLeftHand ? BodypartType.Hand_L : BodypartType.Hand_R,
                out var hand
            )
            || hand == null
        )
            yield break;
        var local = hand.transform.InverseTransformPoint(item.transform.position);
        float t0 = Now;
        while (e.On && item != null && hand != null && Now - t0 < 60f)
        {
            float d = Vector3.Distance(
                hand.transform.TransformPoint(local),
                item.transform.position
            );
            float gap = driver != null ? driver.HeldItemGap : -1f;
            if (Mathf.Abs(StanceSampler.OwnHeadingRate) >= ItemTurnRate)
                e.TurnedAt = Now;
            if (gap >= 0f)
            {
                if (e.Snapping)
                    e.SnapGapMost = Mathf.Max(e.SnapGapMost, gap);
                else if (e.Judging && Now - e.TurnedAt < SnapItemGrace)
                    e.TurnGapMost = Mathf.Max(e.TurnGapMost, gap);
                else if (e.Judging && gap > e.GapMost)
                {
                    e.GapMost = gap;
                    e.GapMostPhase = e.Phase;
                    e.GapMostSwing = driver.SwingRate;
                }
                else
                    e.SwingGapMost = Mathf.Max(e.SwingGapMost, gap);
            }
            if (!e.Snapping && e.Judging)
                e.Most = Mathf.Max(e.Most, d);
            else if (!e.Snapping)
                e.SwingMost = Mathf.Max(e.SwingMost, d);
            float steady = gap >= 0f ? gap : d;
            // Against where the steady span began, not the frame before: at 39 fps a gap still closing at 0.03 m/s
            // moves under 1 mm a frame, and the hold was then judged from 0.028 m of the swing's lag.
            if (Mathf.Abs(steady - e.Last) < 0.001f)
                e.SteadyFor += Time.deltaTime;
            else
            {
                e.SteadyFor = 0f;
                e.Last = steady;
            }
            yield return null;
        }
    }

    /// <summary>
    /// <c>vr.311-item-snap</c>: an apple in hand (sandbox give), four 30 degree snaps, a 90 and a held 90
    /// degree head turn. Per snap I15 (the drawn root's travel, no slide), I17 and I5; I5 through the held turn; I15 on
    /// the item: within 0.02 m of its controller-held pose (<c>HeldItemGap</c>, where a one-hand VR item sits; the
    /// hand bone moves off it when the body moves under still controllers) through the snaps from
    /// <see cref="SnapItemGrace"/> after each one's last pivot piece (<see cref="PiecesLanded"/>) and the 4 s hold once
    /// the item has settled after the outward swing; the snaps until then (the target jumps by the snap's chord and the
    /// pieces carry the hand), the hand-bone distance and the
    /// scripted swings (where the weld lets it lag by design: 0.187 m over the whole turn)
    /// are notes; with no gap seen, the hand bone is judged as before. <c>vr.311</c>: the item still held and no weld
    /// release logged. C26 after the 90. Each snap logs a <c>vr.311 trace</c> line: the drawn root at the last piece and at
    /// the window's end, the turn's shift and the item's gap after the last piece, which split the root's move between
    /// the turn and the item's settle (snap 90: I15 0.048 m with the item 0.108 m off).
    /// </summary>
    IEnumerator ItemSnapStep()
    {
        var notes = new List<string>();
        // Before the setup: its turn and baseline then stand on the level stand (a 14.2 degree face read slope
        // effects).
        var c0 = Character.localCharacter;
        var rig0 = VRRig.Instance;
        if (c0 != null && rig0 != null)
            yield return LevelStand(c0, rig0, "vr.311", notes);
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        // The setup's restore replaces the level slab's.
        OnRestore(RemoveTestSlab);
        EmptyHotbar(c);
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        if (!stepOk)
        {
            ReleaseHead();
            yield break;
        }
        // The setup's baseline stood empty handed, the hands elsewhere: with the apple held the torso stands 0.05 m
        // further over the hip, which every rest then read as a lean (I4 0.057 m).
        yield return StanceJudges.Baseline(retake: true);
        var item = HeldItem();
        using var weld = new WeldTap();
        BepInEx.Logging.Logger.Listeners.Add(weld);
        OnRestore(() => BepInEx.Logging.Logger.Listeners.Remove(weld));
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = LevelNow();
        var hands = HandsNow();
        ScriptHead(home, level);
        yield return Wait(1f);
        var fails = new List<string>();
        var watch = new ItemWatch();
        StartCoroutine(WatchItem(c, item, watch));
        foreach (
            var (name, degrees) in new[]
            {
                ("snap 30 1", 30f),
                ("snap 30 2", 30f),
                ("snap 30 3", 30f),
                ("snap 30 4", 30f),
                ("snap 90", 90f),
            }
        )
        {
            // The trace splits the root's move between the turn (the root at the last piece, the turn's shift) and the
            // item's settle after it (the gap's decay).
            var trace = new SnapWatch();
            StartCoroutine(WatchSnap(c, item, HoldingHand(c), null, null, trace));
            var shift0 = AvatarPatches.Pivot.TurnShift;
            var w = StanceSampler.Open();
            watch.Snapping = true;
            watch.Phase = name;
            // The snap 90 traces every physics step for 1 s: the lean's want against the pieces still to land.
            if (degrees >= 90f)
                RigDriver.TraceEveryStepUntil = Time.unscaledTime + 1f;
            rig.RotateYaw(degrees);
            float t0 = Now;
            float snapAt = Time.time;
            yield return WaitFor(() => PiecesLanded(snapAt), 1f);
            watch.Snapping = false;
            yield return Wait(Mathf.Max(0f, 1f - (Now - t0)));
            StanceSampler.Close(w);
            float rootEnd = FlatDistance(StanceSampler.Root, trace.Root0);
            float shift = (AvatarPatches.Pivot.TurnShift - shift0).Length();
            trace.Judging = false;
            yield return WaitFor(() => !float.IsNaN(trace.GapAt05), 1f);
            trace.On = false;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.311 trace {name}: {w.Pieces} pieces ({w.PieceTravel:0.000} m), drawn root {trace.RootLanded:0.000} m at the last piece and {rootEnd:0.000} m at the window end ({w.RootOffPieces:0.000} m off the pieces), turn shift {shift:0.000} m, item gap {trace.GapAt0:0.000} / {trace.GapAt025:0.000} / {trace.GapAt05:0.000} m at 0 / 0.25 / 0.5 s after the last piece"
                )
            );
            SnapTravel(name, w, false, fails, notes);
            StanceJudges.I17(name, w, fails, notes);
            StanceJudges.I5(name, w, fails, notes);
            if (degrees >= 90f)
                yield return Witness("C26-item-after-90");
        }
        var turn = StanceSampler.Open();
        watch.Judging = false;
        watch.Phase = "the settled hold";
        int lowerTurns0 = AvatarPatches.Pivot.LowerTurns;
        yield return TurnHead(home, level, hands, 0f, 90f, 0f);
        float settleAt = Now;
        yield return WaitFor(() => watch.SteadyFor >= 0.2f, 1f);
        if (watch.SteadyFor < 0.2f)
            notes.Add("the item had not settled 1 s after the swing");
        watch.Judging = true;
        yield return Wait(Mathf.Max(0f, 4f - (Now - settleAt)));
        watch.Judging = false;
        // Read at the end of the 90 degree turn's hold, the hips 25 degrees behind the chest.
        JudgeTwistItem(c, 1f, fails, notes);
        yield return TurnHead(home, level, hands, 90f, 0f, 0f);
        StanceSampler.Close(turn);
        int lowerTurns = AvatarPatches.Pivot.LowerTurns - lowerTurns0;
        StanceJudges.I5("a held 90 degree head turn", turn, fails, notes);
        watch.On = false;
        bool gapSeen = watch.GapSeen;
        StanceJudges.Judge(
            "I15",
            gapSeen
                ? watch.GapMost <= 0.02f && watch.TurnGapMost <= ItemTurnGap
                : watch.Most <= 0.02f,
            gapSeen
                ? F(
                    $"through the snaps (from {SnapItemGrace:0.00} s after each one's last pivot piece) and the settled hold the item {watch.GapMost:0.000} m off its controller-held pose (the hand bone {watch.Most:0.000} m; {watch.SnapGapMost:0.000} m in the snaps before then; the peak in {watch.GapMostPhase}, the body's heading turning {watch.GapMostSwing:0} deg/s), {(watch.TurnGapMost >= 0f ? F($"{watch.TurnGapMost:0.000} m") : "none seen")} while the body's own heading turned ({lowerTurns} lower-body turns)"
                )
                : F(
                    $"through the snaps and the settled hold the item moved {watch.Most:0.000} m off its place on the hand"
                ),
            F($"0.02 m, {ItemTurnGap:0.00} m while the body's heading turns"),
            fails,
            notes
        );
        if (!gapSeen)
            notes.Add("item not hand-carried");
        notes.Add(
            F(
                $"the scripted swings and the settle, the weld's lag: the item {watch.SwingGapMost:0.000} m off its controller-held pose, {watch.SwingMost:0.000} m off its place on the hand"
            )
        );
        bool held = HeldItem() == item;
        StanceJudges.Judge(
            "vr.311",
            held && weld.Count == 0,
            F(
                $"the item {(held ? "still held" : "no longer held")}, {weld.Count} weld releases logged"
            ),
            "held, 0 releases",
            fails,
            notes
        );
        BepInEx.Logging.Logger.Listeners.Remove(weld);
        // After the weld judge: the catch-up turns the hips under the item, by design.
        // The same held twist to the left, which the 90 degree turn above never makes (#183: both ways).
        yield return TurnHead(home, level, hands, 0f, -90f, 0f);
        yield return Wait(2f);
        JudgeTwistItem(c, -1f, fails, notes);
        yield return TurnHead(home, level, hands, -90f, 0f, 0f);
        // Outward (toward the holding hand's side), then inward across the body; then the true mirror of the first:
        // the item in the other hand, turned to that hand's side (#183, handedness).
        float out0 = VRInput.LeftHanded ? -1f : 1f;
        yield return WalkTurnItem(c, item, home, level, hands, out0, "outward", fails, notes);
        float outwardPeak = walkTurnPeak;
        yield return WalkTurnItem(c, item, home, level, hands, -out0, "inward", fails, notes);
        yield return DropHeld();
        if (SetForStep("Input", "DominantHand", VRInput.LeftHanded ? "Right" : "Left") == null)
            notes.Add("vr.311-walk-turn mirror: skipped, no Input.DominantHand setting");
        else
        {
            yield return null;
            yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
            yield return Wait(1f);
            var other = HeldItem();
            bool swapped = other != null && LocalHold.ItemInLeftHand == out0 > 0f;
            if (swapped)
            {
                // The scripted hands as they stand with the item in this hand.
                var now = HandsNow();
                yield return WalkTurnItem(
                    c,
                    other,
                    home,
                    level,
                    now,
                    -out0,
                    "outward",
                    fails,
                    notes
                );
                // The held twist again with the item in this hand: the lean leaves no more of the swing than in the other.
                for (float side = 1f; side >= -1f; side -= 2f)
                {
                    yield return TurnHead(home, level, now, 0f, side * 90f, 0f);
                    yield return Wait(2f);
                    JudgeTwistItem(c, side, fails, notes);
                    yield return TurnHead(home, level, now, side * 90f, 0f, 0f);
                }
            }
            StanceJudges.Judge(
                "vr.311-walk-mirror",
                swapped && Mathf.Abs(outwardPeak - walkTurnPeak) <= WalkTurnMirror,
                swapped
                    ? F(
                        $"the gap's peak {outwardPeak:0.000} m outward with the item in the {(out0 > 0f ? "right" : "left")} hand, {walkTurnPeak:0.000} m in the other"
                    )
                    : "the item did not come to the other hand after the dominant hand changed",
                F($"{WalkTurnMirror:0.000} m apart"),
                fails,
                notes
            );
        }
        yield return DropHeld();
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>vr.311-walk-turn: the head's and hands' turn (degrees), past <c>BodyTurn.TwistLimit</c> so the hips
    /// trail the chest, the stick's push (forward, short of a full walk so the body stays on a slab) and how long it is
    /// held (s): the hips' catch-up at <c>BodyTurn.CatchUpRate</c> takes 3 physics steps or more, the rest reads the
    /// item settling.</summary>
    const float WalkTurnDegrees = 70f;
    const float WalkTurnStick = 0.4f;
    const float WalkTurnSeconds = 0.5f;

    /// <summary>vr.311-walk-turn: the least step-to-step change of the item's gap (m) that counts toward a reversal,
    /// and the most reversals allowed through the catch-up (from where its hump starts, <see cref="CatchUpGap.RiseStart"/>,
    /// to the step after its last lower-body turn). One path for the whole catch-up gives one: the gap grows with the turn
    /// and falls once the turns end; a step with no new rendered frame reads on the same curve. A path that alternates
    /// step to step flips on every step of it (#169). Inward, the swing's lag still closing before the hump rose read as
    /// a second reversal whenever the hump peaked a step before the window's end (6 of 154 inward runs, 13-17 Dec).</summary>
    const float WalkTurnJitter = 0.005f;
    const int WalkTurnReversals = 1;

    /// <summary>vr.311-walk-turn: the most the item's gap reads (m) from the catch-up's first step until the twist's
    /// lean has let go after it (#183). Read in game: 0.034 and 0.038 m without a twist lean (40 degree twist limit);
    /// 0.056 and 0.051 m with the lean letting go as the hips turned; 0.037, 0.049 and 0.055 m with the lean kept
    /// through the catch-up and let go at <c>BodyLean.TwistReleaseRate</c>. Kept, the release adds no second hump; the
    /// catch-up's own hump scatters 0.037-0.055 m run to run, and reads 0.064 m with the lean forced to zero, so it is
    /// not the lean's (#265). Read from where the hump starts (<see cref="CatchUpGap.RiseStart"/>), between steps with a new
    /// rendered frame.</summary>
    const float WalkTurnGapMost = 0.06f;

    /// <summary>vr.311-walk-turn turned inward, the item hand swinging across the body: the gap is already 0.06-0.08 m
    /// when the stick is pushed, before the catch-up does anything. Read 0.083 and 0.092 m with the twist's lean and
    /// 0.102 m without it (the lean forced to zero), so the lean adds nothing to it; its own limit from that baseline
    /// (#265). That lag at the push is the scripted swing's (0.122 m once, when the swing's last frame came late) and is
    /// no longer judged: the hump from <see cref="CatchUpGap.RiseStart"/> read 0.072 m at most over 154 inward runs.</summary>
    const float WalkTurnGapInward = 0.12f;

    /// <summary>vr.311-walk-mirror: the most the outward walk-turn's gap peak differs between the item in one hand and
    /// in the other (#183, handedness), both from an untwisted stand. 0.015 m came from one run (0.052 against 0.049 m);
    /// six alone runs on 2026-12-02 (builds 377ea683 to aa7c662a) read 0.002-0.019 m apart, the right hand 0.039-0.061 m
    /// and the left 0.038-0.053 m, and the step a peak lands on, with or without a new frame, moves it up to 0.008 m
    /// (#265).</summary>
    const float WalkTurnMirror = 0.02f;

    /// <summary>The last <see cref="WalkTurnItem"/>'s gap peak (m), for the mirror clause.</summary>
    float walkTurnPeak;

    /// <summary>vr.311-walk-turn: the fewest of the catch-up's steps that must have a gap, so an item that left the
    /// hand, or a hold with no controller-held pose, cannot pass with nothing counted. Every step counts, with a new
    /// rendered frame or not: a 4-step catch-up under two frames had 2.</summary>
    const int WalkTurnGaps = 3;

    /// <summary>vr.311-twist-item: the most the drawn eyes stand off the view (m, level), to either side. What the tilt cap
    /// leaves of the swing is 0.082 to 0.086 m, read with no debt, with the item and without. The stance leaves up to 0.024 m
    /// of debt unpaid under its start, and it adds in part: the first turn left, always with 0.024 m, reads 0.091 to 0.098 m,
    /// the turns after it 0.068 to 0.086 m. The item's hand makes no difference.</summary>
    const float TwistItemMost = 0.105f;

    /// <summary><c>vr.311-twist-item</c>: the twist's lean under a held item's stoop, where the swing is past the tilt
    /// cap: the cap holds the spine at <c>BodyLean.TwistTiltMost</c> and leaves more of the swing than with empty hands
    /// (0.074 and 0.083 m at 12 degrees, accepted on #183). Needs the twist at the limit, or the eyes pass on a body
    /// that is not twisted, and the lean within the cap.</summary>
    static void JudgeTwistItem(Character c, float side, List<string> fails, List<string> notes)
    {
        var driver = AvatarPoseDriver.Of(c);
        float eyes = StanceJudges.EyesOff(c, out _);
        float twist = AvatarPatches.BodyFacing.Twist;
        float lean = driver != null ? driver.LeanDegrees : float.NaN;
        StanceJudges.Judge(
            "vr.311-twist-item",
            eyes <= TwistItemMost
                // To the side asked, at the limit and not past it.
                && side * twist >= BodyTurn.TwistLimit - 1f
                && side * twist <= BodyTurn.TwistLimit + 1f
                && lean <= BodyLean.TwistTiltMost + 0.5f,
            F(
                $"{(side > 0f ? "right" : "left")}: the drawn eyes {eyes:0.000} m off the view at a {twist:0.0} deg twist with an item, lean {lean:0.0} deg"
            ),
            F(
                $"{TwistItemMost:0.000} m, a twist of {BodyTurn.TwistLimit:0} ± 1 deg to that side, {BodyLean.TwistTiltMost + 0.5f:0.0} deg of lean"
            ),
            fails,
            notes
        );
    }

    /// <summary>
    /// <c>vr.311-walk-turn</c> (#169, #183): the head and hands turn 70 degrees, which brings the chest round on the
    /// hands while the hips trail it by up to <c>BodyTurn.TwistLimit</c>; then the stick pushes before they have
    /// settled, so the hips catch up under move input at <c>BodyTurn.CatchUpRate</c>: 720 degrees a second, 12 degrees
    /// a step at the game's 60 Hz physics step (<c>Time.fixedDeltaTime</c>, as <c>BodyPivot.PosesLegs</c> counts it). That
    /// catch-up turns only the hip and the legs (<c>Pivot.LowerTurns</c> up, at least 3) and leaves the upper body, the
    /// hands and the item on their controllers; no rig turns, so <c>Pivot.RigidTurns</c> stays unchanged (a body-only
    /// turn of the item mixed with a rigid one jolted it step to step). The item's gap, read every physics step, reverses at most
    /// <see cref="WalkTurnReversals"/> time by <see cref="WalkTurnJitter"/> or more through the catch-up from where its hump
    /// starts (<see cref="CatchUpGap"/>), with the item still held and a gap on at least <see cref="WalkTurnGaps"/> of those
    /// steps; the series is in the value.
    /// Run to the right and to the left (<paramref name="side"/>).
    /// The gap's peak is judged on through the twist's lean letting go after the catch-up
    /// (<see cref="WalkTurnGapMost"/>, #183). Each step also logs a <c>walk-turn trace</c> line after the judge
    /// (<see cref="WalkTurnTrace"/>, #265).
    /// </summary>
    IEnumerator WalkTurnItem(
        Character c,
        Item item,
        Vector3 home,
        Quaternion level,
        HandPoses hands,
        float side,
        string way,
        List<string> fails,
        List<string> notes
    )
    {
        var driver = AvatarPoseDriver.Of(c);
        // Every run starts untwisted, so the three are the same turn (the outward run in the other hand started
        // twisted away from its turn and the first one toward it: 0.014 against 0.030 m on the first step). A short
        // stick push is not standing, so both headings catch up to the look (as vr.45c clears a twist).
        if (Mathf.Abs(AvatarPatches.BodyFacing.Twist) > 3f)
            LocomotionInput.TestPush(new Vector2(0f, 0.3f), 0.15f);
        yield return Wait(2f);
        float twist0 = AvatarPatches.BodyFacing.Twist;
        yield return TurnHead(home, level, hands, 0f, side * WalkTurnDegrees, 0f);
        int rigid0 = AvatarPatches.Pivot.RigidTurns;
        int lower0 = AvatarPatches.Pivot.LowerTurns;
        bool hand = !VRInput.LeftHanded;
        var gaps = new List<float>();
        var fresh = new List<bool>();
        int frame = Time.frameCount;
        var tick = new WaitForFixedUpdate();
        // Kept and logged after the judge, so no log write lands between the steps it measures.
        var trace = new List<string>();
        var place = driver != null ? driver.HeldItemPlace : Vector3.zero;
        var itemAt = item.rig != null ? item.rig.position : Vector3.zero;
        var bodyAt = c.Center;
        // The catch-up's steps: from its first lower-body turn to the one after its last, for the reversal count. The
        // steps before it still close the head turn's own gap, which is no reversal of the catch-up; the peak runs on
        // through the lean's release (released).
        int from = -1;
        int turning = 0;
        int released = 0;
        int turns = lower0;
        Script(hand).Stick = new Vector2(0f, WalkTurnStick);
        float t0 = Now;
        // The twist's lean is kept while the twist is being closed and lets go after (BodyLean.TwistHeld): the steps go on until it
        // has, so the judge covers the shoulders coming back under the hand, which the player sees too.
        bool leaning = driver != null && driver.TwistLean > 1e-4f;
        bool leaned = leaning;
        while (Now - t0 < WalkTurnSeconds || (leaning && Now - t0 < WalkTurnSeconds + 1.5f))
        {
            yield return tick;
            if (Now - t0 >= WalkTurnSeconds)
                Script(hand).Stick = Vector2.zero;
            gaps.Add(driver != null ? driver.HeldItemGap : -1f);
            // The gap's target follows the controller's pose, which is new once a rendered frame.
            fresh.Add(Time.frameCount != frame);
            frame = Time.frameCount;
            trace.Add(
                WalkTurnTrace(c, driver, gaps.Count, fresh[^1], ref place, ref itemAt, ref bodyAt)
            );
            if (AvatarPatches.Pivot.LowerTurns != turns)
            {
                turns = AvatarPatches.Pivot.LowerTurns;
                if (from < 0)
                    from = Mathf.Max(0, gaps.Count - 2);
                turning = gaps.Count + 1;
            }
            bool was = leaning;
            leaning = driver != null && driver.TwistLean > 1e-4f;
            leaned |= leaning;
            if (from >= 0 && (leaning || was))
                released = gaps.Count + 1;
        }
        Script(hand).Stick = Vector2.zero;
        int rigid = AvatarPatches.Pivot.RigidTurns - rigid0;
        int lower = AvatarPatches.Pivot.LowerTurns - lower0;
        int to = Mathf.Min(turning, gaps.Count);
        from = Mathf.Clamp(from, 0, to);
        // Through the catch-up and the lean's release after it: how far the item stood off the hand at most.
        int through = Mathf.Min(Mathf.Max(released, to), gaps.Count);
        // From where the swing's lag stops closing and the catch-up's hump starts (CatchUpGap): inward the swing left
        // 0.02-0.12 m of it at the push, and a hump that peaked a step early then read that close as a second reversal.
        int start = CatchUpGap.RiseStart(gaps, fresh, from, through, WalkTurnJitter);
        int reversals = CatchUpGap.Reversals(gaps, fresh, start, to, WalkTurnJitter);
        float peak = CatchUpGap.Peak(gaps, fresh, start, through);
        walkTurnPeak = peak;
        bool inward = string.Equals(way, "inward", System.StringComparison.Ordinal);
        // Every step with a gap, read or not: the item held on its controller-held pose. Counted on rendered frames
        // only, a 4-step catch-up between two frames had 2.
        int seen = 0;
        for (int i = from; i < to; i++)
            if (gaps[i] >= 0f)
                seen++;
        bool held = HeldItem() == item;
        var series = new System.Text.StringBuilder();
        for (int i = 0; i < gaps.Count; i++)
            series
                .Append(series.Length > 0 ? " " : "")
                .Append(F($"{gaps[i]:0.000}"))
                .Append(fresh[i] ? "" : "=");
        StanceJudges.Judge(
            "vr.311-walk-turn",
            held
                && seen >= WalkTurnGaps
                && rigid == 0
                && lower >= 3
                && reversals <= WalkTurnReversals
                && peak <= (inward ? WalkTurnGapInward : WalkTurnGapMost)
                // A lean still held when the steps ran out never let go: the shoulders stay off the hips. One that
                // was never there let nothing go, and a run that started twisted is another turn.
                && leaned
                && !leaning
                && Mathf.Abs(twist0) <= 3f,
            F(
                $"{way}, the item in the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand, from a {twist0:0.0} deg twist, the stick pushed {side * WalkTurnDegrees:0} degrees into a head turn: the item {(held ? "still held" : "no longer held")}, {lower} lower-body turns, {rigid} rigid turns, the item's gap on {seen} of the catch-up's steps {from + 1}-{to}, its hump from step {start + 1} reversed {reversals} times by {WalkTurnJitter:0.000} m or more to step {to} and at most {peak:0.000} m through step {through} (the catch-up and the twist lean's release, {(leaning ? "the lean still held at the end" : leaned ? "the lean let go" : "no lean seen")}; per step over {gaps.Count}, = on a step with no new frame: {series})"
            ),
            F(
                $"held, a gap on at least {WalkTurnGaps} steps, at least 3 lower-body turns, 0 rigid turns, {WalkTurnReversals} reversal, {(inward ? WalkTurnGapInward : WalkTurnGapMost):0.000} m, the lean there and let go, from at most 3 deg of twist"
            ),
            fails,
            notes
        );
        for (int i = 0; i < trace.Count; i++)
            Plugin.Log.LogInfo(trace[i]);
        yield return TurnHead(home, level, hands, side * WalkTurnDegrees, 0f, 0f);
        yield return Wait(1f);
    }

    /// <summary>One physics step of <c>vr.311-walk-turn</c> for #265, which asks why the item's gap is larger at a
    /// measured world scale: the eye model's lever E the hips' piece is cut from (<c>BodyPivot.BodyShift</c>), whether the
    /// model may resample (the hands within <c>EyeCalibration.MaxHandReach</c> of the head, level, real metres), the pieces
    /// the step landed, the holding hand against its controller and its grip, and how far the item's place moved since
    /// the last step (<paramref name="place"/>, updated) beside the item's and the body's own step (<paramref name="itemAt"/>,
    /// <paramref name="bodyAt"/>, updated).</summary>
    static string WalkTurnTrace(
        Character c,
        AvatarPoseDriver driver,
        int step,
        bool fresh,
        ref Vector3 place,
        ref Vector3 itemAt,
        ref Vector3 bodyAt
    )
    {
        var rig = VRRig.Instance;
        bool tracked = rig != null && rig.Head != null;
        var head = tracked ? rig.Head.position.N() : default;
        float reachL =
            tracked && rig.LeftHand != null
                ? EyeCalibration.LevelReach(head, rig.LeftHand.position.N(), rig.Scale)
                : float.NaN;
        float reachR =
            tracked && rig.RightHand != null
                ? EyeCalibration.LevelReach(head, rig.RightHand.position.N(), rig.Scale)
                : float.NaN;
        // The same call as the eye model's gate (RigDriver.UpdateEyeOffset), so the trace reads what it reads.
        bool handsIn =
            tracked
            && rig.LeftHand != null
            && rig.RightHand != null
            && EyeCalibration.HandsIn(
                head,
                VRInput.Left.Tracked,
                rig.LeftHand.position.N(),
                VRInput.Right.Tracked,
                rig.RightHand.position.N(),
                rig.Scale
            );
        var piece = AvatarPatches.BodyFacing.StepPiece;
        var itemPiece = AvatarPatches.BodyFacing.StepItemPiece;
        float gap = driver != null ? driver.HeldItemGap : -1f;
        var placeNow = driver != null && gap >= 0f ? driver.HeldItemPlace : place;
        float placeDelta = Vector3.Distance(placeNow, place);
        place = placeNow;
        // Once the stick pushes, the view walks with the body and the place with it: against the body's own step the
        // place's and the item's tell a target that moved from an item that stayed behind.
        // Positions, not velocities: the pivot writes poses straight (AvatarPatches.Pivot.MoveBody).
        var item = c.data.currentItem != null ? c.data.currentItem.rig : null;
        var itemNow = item != null ? item.position : itemAt;
        // World vectors, as the pieces are: a gap along the pieces is the weld dragging the item after the hand they
        // moved, one against the body's step is the item trailing the walk (#265).
        var gapNow = gap >= 0f ? itemNow - placeNow : Vector3.zero;
        var bodyMove = c.Center - bodyAt;
        float itemStep = Vector3.Distance(itemNow, itemAt);
        itemAt = itemNow;
        float bodyStep = Vector3.Distance(c.Center, bodyAt);
        bodyAt = c.Center;
        return F(
            $"[selftest] vr.311-walk-turn trace step {step}{(fresh ? "" : "=")} fixed {Time.fixedTime:0.000} gap {gap:0.000} gapXZ ({gapNow.x:0.000},{gapNow.z:0.000}) bodyXZ ({bodyMove.x:0.000},{bodyMove.z:0.000}) E {RigDriver.Pivot.EyeLessNeck:0.000} eyesF {RigDriver.EyeModel.X:0.000} rigScale {(rig != null ? rig.Scale : float.NaN):0.000} handsIn {(handsIn ? 1 : 0)} reachL {reachL:0.000} reachR {reachR:0.000} piece ({piece.X:0.000},{piece.Y:0.000}) {piece.Length():0.000} itemPiece ({itemPiece.X:0.000},{itemPiece.Y:0.000}) {itemPiece.Length():0.000} lowerDeg {AvatarPatches.BodyFacing.StepLowerDegrees:0.00} toController {(driver != null ? driver.HeldHandToController : -1f):0.000} toItem {(driver != null ? driver.HeldHandToItem : -1f):0.000} placeDelta {placeDelta:0.000} itemStep {itemStep:0.000} bodyStep {bodyStep:0.000} twistLean {(driver != null ? driver.TwistLean : 0f):0.000} legShift {(driver != null ? driver.LegShiftNow.magnitude : 0f):0.000} walkFade {RigDriver.WalkFadeNow:0.00} viewHold {RigDriver.ViewHoldWhy ?? "on"} speed {c.data.avarageVelocity.magnitude:0.00}"
        );
    }

    // ---------------------------------------------------------------- vr.312

    /// <summary>vr.312 (b)'s drawn-eye limit (m) after a walk that closed, the closed-walk spread of #123 read from the
    /// lean-view traces: the debt, which drifts a little past HoldBand after the close (0.047-0.055 m), the idle-sway
    /// view hold (0.010-0.014 m) and the renderers off the eye model (0.020-0.025 m), up to 0.094 m, plus margin. I3
    /// also judges the debt on its own (<see cref="SelfTestChecks.ClosedWalkDebt"/>). Past this is a report, not a
    /// wider limit.</summary>
    const float GlanceClosedEyes = 0.10f;

    /// <summary>
    /// <c>vr.312-glance-from-rest</c>: (a) the head forward to about 0.08 m of debt
    /// (<see cref="HeadForDebt"/>) and held, a 70 degree glance out and back 0.5 s in, hold 3 s: no push and the mass
    /// centre within 0.02 m, then I3 at rest; (b) the head 0.25 m forward and held until its walk rests, the same glance
    /// within 0.3 s of the rest, hold 3 s: no second push, then I3 (<see cref="GlanceClosedEyes"/> after a walk that
    /// closed, the rest band after one that rested short). Both under <c>vr.312</c>; no step warning tick in
    /// either glance.
    /// </summary>
    IEnumerator GlanceFromRestStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = LevelNow();
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        ScriptHead(home, level);
        var fails = new List<string>();
        var notes = new List<string>();

        var held = forward * HeadForDebt(0.08f);
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        var a = StanceSampler.Open();
        yield return Wait(0.5f);
        yield return Glance(home + held, level, forward);
        yield return Wait(3f);
        StanceSampler.Close(a);
        StanceJudges.Judge(
            "vr.312",
            a.Pushes == 0 && a.RootMost <= 0.02f,
            F(
                $"(a) a glance from 0.08 m of debt: {a.Pushes} pushes, mass centre {a.RootMost:0.000} m"
            ),
            "0 pushes, 0.02 m",
            fails,
            notes,
            a
        );
        StanceJudges.NoTick("(a) a glance from 0.08 m of debt", a, fails, notes);
        yield return StanceRest(7f);
        StanceJudges.I3(c, "(a) after the glance", false, fails, notes);
        yield return MoveHead(home, level, hands, held, Vector3.zero, 0.6f);
        yield return StanceSettle();

        held = forward * 0.25f;
        int pushes = StanceCounters.Pushes;
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        yield return WaitFor(() => StanceCounters.Pushes > pushes, StanceDelay + 3f);
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        var b = StanceSampler.Open();
        yield return Glance(home + held, level, forward);
        yield return Wait(3f);
        StanceSampler.Close(b);
        // Which rest the walk came to is the product's call, not the step's: the branch goes in the lines.
        bool closed = StanceCounters.Pushes > pushes && LocomotionInput.StanceClosed;
        string rest = closed ? "the walk closed" : "the walk rested short";
        StanceJudges.Judge(
            "vr.312",
            b.Pushes == 0,
            F(
                $"(b) a glance as {rest}: {b.Pushes} more pushes, mass centre {b.RootMost:0.000} m, debt {LevelOf(StanceSampler.Debt):0.000} m"
            ),
            "0 pushes",
            fails,
            notes,
            b
        );
        StanceJudges.NoTick("(b) a glance as the walk rested", b, fails, notes);
        yield return StanceRest(7f);
        // The mass centre is only reported: the body still drifts 0.01-0.02 m after the walk declares its rest. I3
        // after the glance: the rest band (0.17 m) when the walk rested short, GlanceClosedEyes when it closed.
        StanceJudges.I3(
            c,
            "(b) after the glance, " + rest,
            closed,
            fails,
            notes,
            closed ? GlanceClosedEyes : StanceJudges.EyesLimit(false)
        );
        yield return MoveHead(home, level, hands, held, Vector3.zero, 0.6f);
        yield return StanceSettle();
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>One of vr.302's glances (70 degrees out and back in 1 s) from eyes at <paramref name="eye"/>.</summary>
    IEnumerator Glance(Vector3 eye, Quaternion level, Vector3 forward)
    {
        float t0 = Now;
        while (Now - t0 < 1f)
        {
            ScriptGlance(eye, level, forward, Now - t0);
            yield return null;
        }
        ScriptHead(eye, level);
    }

    // ---------------------------------------------------------------- vr.317

    /// <summary>How far (m) past the walk's own step distance vr.317's walk home goes, clear of the step and inside
    /// AtOnceFor's 0.20 m floor.</summary>
    const float WalkHomePast = 0.03f;

    /// <summary>
    /// <c>vr.317-step-warning</c>: the step warning, read from <c>CueCapture</c> through I19, three times:
    /// as set, with <c>Interaction.Haptics</c> off, and with <c>Input.DominantHand</c> flipped (restored after). Until
    /// the warning exists every tick clause records zero ticks. Runs 2 and 3 warp back to the first run's feet: each
    /// run's stick walk carries the body about 2.5 m forward, and three of them put the last run on rough ground (the
    /// hip bouncing 0.07 m).
    /// </summary>
    IEnumerator StepWarningStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        // The ground under the body, as WarpStand takes it.
        var feet0 = Feet(c);
        var fails = new List<string>();
        var notes = new List<string>();
        yield return WarnRun("as set", fails, notes);
        var haptics = SetForStep("Interaction", "Haptics", false);
        if (haptics == null)
            notes.Add("no Interaction.Haptics setting");
        else
        {
            yield return WarpStand(c, feet0);
            // Past the pivot gate (1 s) and the hold's cooldown (1 s) after the warp.
            yield return Wait(2.2f);
            yield return WarnRun("haptics off", fails, notes);
            haptics();
        }
        string other = VRInput.LeftHanded ? "Right" : "Left";
        var hand = SetForStep("Input", "DominantHand", other);
        if (hand == null)
            notes.Add("no Input.DominantHand setting");
        else
        {
            yield return WarpStand(c, feet0);
            yield return Wait(2.2f);
            yield return WarnRun(other.ToLowerInvariant() + "-handed", fails, notes);
            hand();
        }
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>
    /// One vr.317 run: the head eased 0 to 0.14 m forward over 2 s and held 3 s (silent under 0.10 m; past it ticks on
    /// the off hand only, rising); back to 0.05 m (silent within 0.05 s of dropping under 0.08 m); held at about 0.10 m
    /// of debt (<see cref="HeadForDebt"/>) with 0.01 m of noise for 5 s (toggled at most once); eased to 0.25 m and held
    /// until the push (ticks while held, silent within 0.05 s of the push); the walk home from 0.25 m (off hand only;
    /// a tick with no push fails unless the walk closed Blocked or Suppressed; silent within 0.05 s or a frame of its
    /// push; the head walks on past home when the 0.25 m walk rested short, so the step still comes); a glance from
    /// 0.08 m of debt; the move to the 0.13 m hold (off hand only) and a 1 s stick walk from it (no
    /// tick). The walk home's no-push clause is the no-false-positive check: <see cref="StanceSettle"/> holds the head
    /// still and waits while the walk is owed, up to <see cref="StanceWaitMax"/>, so a walk still owed then is a step
    /// that never came, and a settle timeout fails it (a run pushed on all three walks home).
    /// Only a Blocked or Suppressed close, the walk reporting why it cannot step, excuses a
    /// tick. Both new cycles also need the gate open at the first tick (<c>CanStep</c>), which restates the warning's own
    /// gate and catches only a gate regression; the 0.13 m hold has no independent check, because the stick cuts it
    /// short. Starts recentered with home where the head is: the last run's stick walk took the body under its 0.13 m
    /// head, so the old home sat 0.105-0.13 m behind the body and the 0.25 m clause never pushed.
    /// </summary>
    IEnumerator WarnRun(string run, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        yield return RecenterHead(rig);
        var home = CaseHome(rig);
        var level = LevelNow();
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        ScriptHead(home, level);
        yield return Wait(0.5f);
        string off = VRInput.LeftHanded ? "the right controller" : "the left controller";
        void Hold(float d)
        {
            ScriptHead(home + forward * d, level);
            PlaceHands(hands, home, Quaternion.identity, forward * d);
        }

        // Eased 0 to 0.14 m over 2 s, at a constant speed so 0.10 m comes at a known time, and held 3 s.
        var under = StanceSampler.Open();
        StanceWindow over = null;
        float t0 = Now;
        while (Now - t0 < 2f)
        {
            float d = 0.14f * (Now - t0) / 2f;
            if (over == null && d >= 0.10f)
            {
                StanceSampler.Close(under);
                over = StanceSampler.Open();
            }
            Hold(d);
            yield return null;
        }
        Hold(0.14f);
        if (over == null)
        {
            StanceSampler.Close(under);
            over = StanceSampler.Open();
        }
        yield return Wait(3f);
        StanceSampler.Close(over);
        StanceJudges.Judge(
            "I19",
            under.Ticks == 0,
            F($"{run}: easing to 0.10 m, {under.Ticks} ticks"),
            "0 ticks under 0.10 m",
            fails,
            notes,
            under
        );
        StanceJudges.Judge(
            "I19",
            over.OffTicks > 0
                && over.DominantTicks == 0
                && !(over.LastTickAmplitude < over.FirstTickAmplitude),
            F(
                $"{run}: 0.10-0.14 m and held, {over.OffTicks} ticks on {off}, {over.DominantTicks} on the dominant hand, amplitude {over.FirstTickAmplitude:0.00} to {over.LastTickAmplitude:0.00}{(run == "haptics off" ? " (recorded with Interaction.Haptics off; the capture keeps delivered-or-muted for a feel)" : "")}"
            ),
            "off hand only, rising",
            fails,
            notes,
            over
        );

        // Back to 0.05 m, timed from the walk's own off point (ToStep, which falls steadily here; WarnToStep can rise
        // past it while the head moves and fall back): it runs about 5 % past the head (HeadForDebt) and is read a
        // frame later (0.15 s at 18 fps).
        var drop = StanceSampler.Open();
        var stance = StanceSampler.Walk;
        float under08 = float.NaN;
        float offAt = float.NaN;
        t0 = Now;
        while (Now - t0 < 1.6f)
        {
            float d = Mathf.Lerp(0.14f, 0.05f, Mathf.SmoothStep(0f, 1f, (Now - t0) / 0.6f));
            if (float.IsNaN(under08) && d < 0.08f)
                under08 = StanceSampler.Clock;
            if (
                float.IsNaN(offAt)
                && stance != null
                && stance.ToStep >= StepWarn.Stretch + StepWarn.OffMargin
            )
                offAt = StanceSampler.Clock;
            Hold(d);
            yield return null;
        }
        StanceSampler.Close(drop);
        // Without the walk to read, the head's crossing stands in.
        float from = stance != null ? offAt : under08;
        float late = drop.LastTickAt - from;
        float allow = Mathf.Max(0.05f, drop.FrameMost);
        bool ticked = !float.IsNaN(drop.LastTickAt);
        StanceJudges.Judge(
            "I19",
            !ticked || !float.IsNaN(from) && late <= allow,
            !ticked ? $"{run}: back to 0.05 m, no tick"
                : float.IsNaN(from)
                    ? F(
                        $"{run}: back to 0.05 m, ticks but the walk never reached its off point ({StepWarn.Stretch + StepWarn.OffMargin:0.00} m to the step; {(stance != null ? stance.ToStep : float.NaN):0.000} m at the end)"
                    )
                : F(
                    $"{run}: back to 0.05 m, the last tick {late:0.00} s after the walk's off point ({drop.LastTickAt - under08:0.00} s after the head dropped under 0.08 m, the walk {offAt - under08:0.00} s after the head), longest frame {drop.FrameMost * 1000f:0} ms{(stance == null ? ", timed from the head: no walk to read" : "")}"
                ),
            F($"0.05 s or the longest frame ({allow:0.00} s)"),
            fails,
            notes,
            drop
        );

        // Held at 0.10 m of debt with 0.01 m of noise for 5 s.
        float noiseAt = HeadForDebt(0.10f);
        yield return MoveHead(home, level, hands, forward * 0.05f, forward * noiseAt, 0.4f);
        var noise = StanceSampler.Open();
        t0 = Now;
        while (Now - t0 < 5f)
        {
            Hold(noiseAt + 0.01f * (Mathf.PerlinNoise((Now - t0) * 3f, 0.37f) * 2f - 1f));
            yield return null;
        }
        Hold(noiseAt);
        StanceSampler.Close(noise);
        bool onAtEnd =
            !float.IsNaN(noise.LastTickAt)
            && StanceSampler.Clock - noise.LastTickAt <= StanceWindow.TickGap;
        int toggles = noise.TickRuns * 2 - (onAtEnd ? 1 : 0);
        StanceJudges.Judge(
            "I19",
            toggles <= 1,
            F(
                $"{run}: 0.10 m of debt with 0.01 m of noise for 5 s, {toggles} toggles ({noise.Ticks} ticks)"
            ),
            "1 toggle",
            fails,
            notes,
            noise
        );

        // Eased to 0.25 m and held until the push.
        var push = StanceSampler.Open();
        yield return MoveHead(home, level, hands, forward * noiseAt, forward * 0.25f, 0.6f);
        yield return WaitFor(() => push.Pushes > 0, StanceWaitMax);
        yield return Wait(0.5f);
        StanceSampler.Close(push);
        if (float.IsNaN(push.FirstPushAt))
            notes.Add($"I19 {run}: 0.25 m held, no push, the silence after it not judged");
        else
        {
            float after = push.LastTickAt - push.FirstPushAt;
            StanceJudges.Judge(
                "I19",
                push.OffTicks > 0 && push.DominantTicks == 0 && !(after > 0.05f),
                F(
                    $"{run}: 0.25 m held until the push, {push.OffTicks} ticks on {off}, {push.DominantTicks} on the dominant hand, the last {after:0.00} s after the push"
                ),
                "ticking off hand only, silent 0.05 s after the push",
                fails,
                notes,
                push
            );
        }
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);

        // The walk home from 0.25 m: its debt ticks, then walks.
        var home0 = StanceSampler.Open();
        yield return MoveHead(home, level, hands, forward * 0.25f, Vector3.zero, 0.6f);
        // A 0.25 m walk that rests short leaves the body ahead of home: fix5's rested 0.078 m short, so home sat 0.145 m
        // of debt from it, inside the 0.15 m step, and the warning ticked for a step that never came. Walk the head on
        // back until the walk's own distance to the step is WalkHomePast past it, then call that spot home.
        yield return null;
        float toStepHome = StanceSampler.Walk != null ? StanceSampler.Walk.ToStep : float.NaN;
        float shortOfStep = float.IsNaN(toStepHome) ? 0f : toStepHome + WalkHomePast;
        var homeEnd = Vector3.zero;
        if (shortOfStep > 0f)
        {
            homeEnd = -forward * shortOfStep;
            yield return MoveHead(home, level, hands, Vector3.zero, homeEnd, 0.3f);
        }
        yield return StanceSettle();
        bool blockedAtClose =
            LocomotionInput.StanceBlocked
            || StanceSampler.Walk != null && StanceSampler.Walk.Reason == StanceBlock.Suppressed;
        bool timedOut = stanceTimedOut;
        StanceSampler.Close(home0);
        bool pushed = !float.IsNaN(home0.FirstPushAt);
        // A tick with no push warned for a step that never came; a settle that timed out is that failure.
        bool falseTick = home0.Ticks > 0 && !pushed && !blockedAtClose;
        float homeAfter = home0.LastTickAt - home0.FirstPushAt;
        float homeAllow = Mathf.Max(0.05f, home0.FrameMost);
        StanceJudges.Judge(
            "I19",
            home0.DominantTicks == 0
                && !falseTick
                && (home0.Ticks == 0 || home0.FirstTickCanStep)
                && (!pushed || !(homeAfter > homeAllow)),
            F(
                $"{run}: the walk home from 0.25 m, {home0.OffTicks} ticks on {off}, {home0.DominantTicks} on the dominant hand, {home0.Pushes} pushes, the last tick {homeAfter:0.00} s after the first push (allowed {homeAllow:0.00} s), debt at close {LevelOf(StanceSampler.Debt):0.000} m, blocked or suppressed at close {blockedAtClose}, settle timed out {timedOut}, walked on {Mathf.Max(0f, shortOfStep):0.000} m past home ({toStepHome:0.000} m to the step there){(!pushed && home0.Ticks > 0 && blockedAtClose ? "; ticked with no push; the walk closed blocked or suppressed, the silence not judged" : "")}; {home0.TickNote}"
            ),
            "off hand only, no tick without a push unless the walk closed blocked or suppressed, silent 0.05 s or a frame after its push, the gate open at the first tick",
            fails,
            notes,
            home0
        );
        // The body now stands under the walked-on spot: every later hold is measured from it. A walk home that rested
        // short instead leaves its rest, which the walk measures the next step from: flakes run 3 rested 0.117 m off
        // and a later 0.039 m hold read 0.044 m to the step and ticked. Start the rest of the run from a recenter then.
        home += homeEnd;
        if (!LocomotionInput.StanceClosed)
        {
            notes.Add(
                F(
                    $"I19 {run}: the walk home rested {LevelOf(StanceSampler.Debt):0.000} m off the view, recentered before the glance"
                )
            );
            yield return RecenterHead(rig);
            home = CaseHome(rig);
            ScriptHead(home, level);
            yield return Wait(0.5f);
        }

        // A glance from 0.08 m of debt.
        var glanceAt = forward * HeadForDebt(0.08f);
        yield return MoveHead(home, level, hands, Vector3.zero, glanceAt, 0.6f);
        yield return Wait(1f);
        var glance = StanceSampler.Open();
        yield return Glance(home + glanceAt, level, forward);
        yield return Wait(0.5f);
        StanceSampler.Close(glance);
        StanceJudges.NoTick(run + ": a glance from 0.08 m of debt", glance, fails, notes);

        // A 1 s stick walk from 0.13 m of debt. The raw 0.13 m head read 0.158 m, past Start, and the window opened
        // before the stick registered. The warning may tick on the move to the hold, before
        // the stick: that cycle is judged on its own (off hand, the gate open), since the stick cuts the hold short.
        var pre = StanceSampler.Open();
        yield return MoveHead(home, level, hands, glanceAt, forward * HeadForDebt(0.13f), 0.4f);
        yield return Wait(0.5f);
        bool stickHand = !VRInput.LeftHanded;
        Script(stickHand).Stick = new Vector2(0f, 1f);
        yield return WaitFor(() => !LocomotionInput.StickIdle, 0.5f);
        StanceSampler.Close(pre);
        StanceJudges.Judge(
            "I19",
            pre.DominantTicks == 0 && (pre.Ticks == 0 || pre.FirstTickCanStep),
            F(
                $"{run}: the move to the 0.13 m hold, {pre.OffTicks} ticks on {off}, {pre.DominantTicks} on the dominant hand, debt at close {LevelOf(StanceSampler.Debt):0.000} m; {pre.TickNote}"
            ),
            "off hand only, the gate open at the first tick",
            fails,
            notes,
            pre
        );
        var walk = StanceSampler.Open();
        yield return Wait(1f);
        Script(stickHand).Stick = Vector2.zero;
        yield return Wait(1f);
        StanceSampler.Close(walk);
        StanceJudges.NoTick(run + ": a 1 s stick walk from 0.13 m of debt", walk, fails, notes);
        // The walk took the body under the head; the next run re-homes there.
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
    }
}
