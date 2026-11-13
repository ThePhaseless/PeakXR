using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Framework;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The M0 probes of the design's 7.3 table (#169), record only: <c>vr.313-step-response</c> measures the game's
/// response to short stick pushes, which sets the walk's constants; <c>vr.314-idle-eyes</c> the eye model per idle,
/// which picks the fixed VR idle; <c>vr.315-pivot-probe</c> how a manual rigid shift of the body presents, which picks
/// the pivot's primitive. Each logs a <c>[selftest] vr.31x summary:</c> line the M0 run reads, and its keys are in
/// <see cref="StanceJudges.RecordOnlyByDesign"/>.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>vr.313's pushes: stick inputs and their lengths (s), forward, sideways and back.</summary>
    static readonly float[] ProbeInputs = { 0.3f, 0.5f, 0.7f, 1f };

    static readonly float[] ProbeSeconds = { 0.1f, 0.15f, 0.2f, 0.3f, 0.5f };

    /// <summary>The animator's forward input, as the game sets it (AnimatorValues.cs:18, CharacterAnimations.cs:57).</summary>
    static readonly int AnimInputY = Animator.StringToHash("Input Y");

    /// <summary>One vr.313 push: the mass centre's travel along it at its end and 1.5 s later and its most, the
    /// fastest level speed, each foot's level travel and lift over its stand, the animator's forward input at its
    /// peak, and whether <c>BodyHold</c> was armed.</summary>
    sealed class PushRead
    {
        public string Dir;
        public float Input;
        public float Seconds;
        public float End;
        public float Late;
        public float Peak;
        public float Speed;
        public float LeftTravel;
        public float LeftLift;
        public float RightTravel;
        public float RightLift;
        public float InputY;
        public bool Held;

        public float Lift => Mathf.Max(LeftLift, RightLift);

        public float SpringBack => Peak - Late;
    }

    /// <summary>
    /// <c>vr.313-step-response</c> (design 7.3, M0, record only): with <c>Locomotion.RoomScaleWalking</c> pinned off
    /// (restored after, on success, failure and timeout) so the stance walk cannot push, stick pushes through
    /// <see cref="LocomotionInput.TestPush"/> of 0.3, 0.5, 0.7 and 1.0 for 0.1-0.5 s, forward, sideways and back, each
    /// from a still stand with the scripted head still, one log line each. <c>MinInput</c> is the smallest input that
    /// lifts a foot 0.02 m, <c>MinPush</c> the shortest push at it that does; then four pushes at <c>MinInput</c>
    /// (forward, back, left, right) of the length whose forward travel came nearest 0.15 m, k of them landing within
    /// 0.05 m of 0.15 m 1.5 s after. The body warps back to its start when it has drifted 1.5 m. The MP half (the copy's
    /// travel on B) is vr.316's push-response window.
    /// </summary>
    IEnumerator StepResponseStep()
    {
        Character c = null;
        yield return CaseSetup(x => c = x, needRoomScale: false);
        if (c == null)
            yield break;
        var setting = LocomotionConfig.RoomScaleSetting;
        bool was = setting.Value;
        OnRestore(() => setting.Value = was);
        setting.Value = false;
        var rig = VRRig.Instance;
        ScriptHead(CaseHome(rig), LevelNow());
        var start = Feet(c);
        OnRestore(() =>
        {
            if (c != null)
                c.photonView.RPC(
                    "WarpPlayerRPC",
                    RpcTarget.All,
                    start + (c.Center - Feet(c)),
                    false
                );
        });
        var reads = new List<PushRead>();
        foreach (
            var (dir, stick) in new[]
            {
                ("forward", new Vector2(0f, 1f)),
                ("sideways", new Vector2(1f, 0f)),
                ("back", new Vector2(0f, -1f)),
            }
        )
        {
            foreach (float input in ProbeInputs)
            {
                foreach (float seconds in ProbeSeconds)
                {
                    if (LevelOf(Feet(c) - start) > 1.5f)
                        yield return WarpStand(c, start);
                    yield return ProbePush(c, dir, stick, input, seconds, reads);
                }
            }
        }

        float minInput = float.NaN;
        foreach (var r in reads)
        {
            if (r.Lift >= 0.02f && !(r.Input >= minInput))
                minInput = r.Input;
        }
        float minPush = float.NaN;
        float best = float.NaN;
        float bestOff = float.PositiveInfinity;
        foreach (var r in reads)
        {
            if (r.Input != minInput)
                continue;
            if (r.Lift >= 0.02f && !(r.Seconds >= minPush))
                minPush = r.Seconds;
            if (r.Dir == "forward" && Mathf.Abs(r.Late - 0.15f) < bestOff)
            {
                bestOff = Mathf.Abs(r.Late - 0.15f);
                best = r.Seconds;
            }
        }
        int k = 0;
        if (!float.IsNaN(best))
        {
            foreach (
                var (dir, stick) in new[]
                {
                    ("forward", new Vector2(0f, 1f)),
                    ("back", new Vector2(0f, -1f)),
                    ("left", new Vector2(-1f, 0f)),
                    ("right", new Vector2(1f, 0f)),
                }
            )
            {
                if (LevelOf(Feet(c) - start) > 1.5f)
                    yield return WarpStand(c, start);
                int n = reads.Count;
                yield return ProbePush(c, "closes " + dir, stick, minInput, best, reads);
                if (reads.Count > n && Mathf.Abs(reads[n].Late - 0.15f) <= 0.05f)
                    k++;
            }
        }
        float spring = float.NaN;
        foreach (var r in reads)
        {
            if (r.Input == minInput && !(r.SpringBack <= spring))
                spring = r.SpringBack;
        }
        string summary = F(
            $"min-input {minInput:0.0} lifts-foot-in {minPush:0.00} s; one push closes 0.15 m {k}/4 at min-input; spring-back {spring:0.000} m"
        );
        Plugin.Log.LogInfo("[selftest] vr.313 summary: " + summary);
        var fails = new List<string>();
        var notes = new List<string>();
        StanceJudges.Judge(
            "vr.313-step-response",
            true,
            summary + F($" ({reads.Count} pushes, the 4 closing ones {best:0.00} s long)"),
            "record only",
            fails,
            notes
        );
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>One vr.313 push from a still stand, read over its length and 1.5 s after, logged and added to
    /// <paramref name="reads"/>.</summary>
    IEnumerator ProbePush(
        Character c,
        string dir,
        Vector2 stick,
        float input,
        float seconds,
        List<PushRead> reads
    )
    {
        yield return StillStand(c, 3f);
        var driver = AvatarPoseDriver.Of(c);
        var parts = c.refs.ragdoll.partDict;
        if (
            !parts.TryGetValue(BodypartType.Foot_L, out var footL)
            || !parts.TryGetValue(BodypartType.Foot_R, out var footR)
            || footL == null
            || footR == null
        )
        {
            Fail("no feet");
            yield break;
        }
        // The game moves along the flat look (CharacterMovement): the stick's x is right of it, y along it.
        var look = Flat(c.data.lookDirection_Flat);
        var along = (Vector3.Cross(Vector3.up, look) * stick.x + look * stick.y).normalized;
        var root0 = RigDriver.ViewRoot(c);
        var left0 = footL.transform.position;
        var right0 = footR.transform.position;
        float ground0 = GroundOr(StanceSampler.Ground, root0.y);
        var r = new PushRead
        {
            Dir = dir,
            Input = input,
            Seconds = seconds,
            End = float.NaN,
        };
        LocomotionInput.TestPush(stick * input, seconds);
        float t0 = Time.time;
        var last = root0;
        while (Time.time - t0 < seconds + 1.5f)
        {
            yield return null;
            var root = RigDriver.ViewRoot(c);
            float a = Vector3.Dot(root - root0, along);
            r.Peak = Mathf.Max(r.Peak, a);
            r.Speed = Mathf.Max(
                r.Speed,
                LevelOf(root - last) / Mathf.Max(Time.unscaledDeltaTime, 1e-4f)
            );
            last = root;
            if (float.IsNaN(r.End) && Time.time - t0 >= seconds)
                r.End = a;
            float ground = GroundOr(StanceSampler.Ground, ground0);
            var l = footL.transform.position;
            var rr = footR.transform.position;
            r.LeftTravel = Mathf.Max(r.LeftTravel, LevelOf(l - left0));
            r.RightTravel = Mathf.Max(r.RightTravel, LevelOf(rr - right0));
            r.LeftLift = Mathf.Max(r.LeftLift, l.y - ground - (left0.y - ground0));
            r.RightLift = Mathf.Max(r.RightLift, rr.y - ground - (right0.y - ground0));
            if (c.refs.animator != null)
                r.InputY = Mathf.Max(r.InputY, Mathf.Abs(c.refs.animator.GetFloat(AnimInputY)));
            r.Held |= driver != null && driver.BodyHeld;
        }
        r.Late = Vector3.Dot(RigDriver.ViewRoot(c) - root0, along);
        reads.Add(r);
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.313 push {dir} {input:0.0} for {seconds:0.00} s: travel {r.End:0.000} m at its end, {r.Late:0.000} m 1.5 s later, peak {r.Peak:0.000} m, peak speed {r.Speed:0.00} m/s, spring-back {r.SpringBack:0.000} m, feet L {r.LeftTravel:0.000}/{r.LeftLift:0.000} m R {r.RightTravel:0.000}/{r.RightLift:0.000} m (travel/lift), Input Y peak {r.InputY:0.00}, hold armed {r.Held}"
            )
        );
    }

    static float GroundOr(float ground, float fallback) => float.IsNaN(ground) ? fallback : ground;

    // ---------------------------------------------------------------- vr.314

    static AccessTools.FieldRef<CharacterAnimations, int> idleIndex;

    /// <summary>
    /// <c>vr.314-idle-eyes</c> (design 7.3, M0, record only): the eye model per idle, which picks the fixed VR idle.
    /// </summary>
    IEnumerator IdleEyesStep()
    {
        Character c = null;
        yield return CaseSetup(x => c = x, needRoomScale: false);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        ScriptHead(CaseHome(rig), LevelNow());
        yield return IdleEyes(peerShot: false);
        ReleaseHead();
    }

    /// <summary>
    /// Each idle index (<c>SetCharacterIdle_RPC</c>, CharacterCustomization.cs:705, so a peer sees it too) and then
    /// the item idle with an apple held (<c>holdingItemIdleIndex</c> 2, CharacterAnimations.cs:29, :255), still for
    /// 2 s each: the eye model (<see cref="RigDriver.EyeModel"/>), the head joint against the mass centre and a witness
    /// pair, one log line each, under <c>vr.314-idle</c>. With <paramref name="peerShot"/> (an MP run) the apple comes
    /// from the master (<see cref="GiveOnline"/>) and B shoots the item idle (C35). The pickup and the drop each keep
    /// the drawn eyes within 0.17 m of the view 6 s after, with no push (<c>vr.314-item-switch</c>). The idle the character had is set back after. Concludes the step.
    /// </summary>
    internal IEnumerator IdleEyes(bool peerShot)
    {
        var c = Character.localCharacter;
        if (c == null || c.refs.customization == null || c.refs.animations == null)
        {
            Fail("no character");
            yield break;
        }
        // decomp: CharacterAnimations.cs:27, the idle index it plays with empty hands.
        idleIndex ??= GameMember.Field<CharacterAnimations, int>("_idle");
        int was = idleIndex(c.refs.animations);
        OnRestore(() => SetIdle(c, was));
        int count = Mathf.Max(1, c.refs.customization.maxIdles);
        var fails = new List<string>();
        var notes = new List<string>();
        var eyes = new Vector2[count];
        int upright = 0;
        float uprightLean = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
        {
            SetIdle(c, i);
            yield return Wait(2f);
            eyes[i] = ReadIdle(c, F($"idle {i}"), out float lean);
            if (lean < uprightLean)
            {
                uprightLean = lean;
                upright = i;
            }
            yield return Witness(F($"vr314-idle-{i}"));
        }

        EmptyHotbar(c);
        var pick = StanceSampler.Open();
        float t0 = Now;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        yield return peerShot ? GiveOnline(apple) : GiveAndHold(apple);
        if (!stepOk)
        {
            StanceSampler.Close(pick);
            SetIdle(c, was);
            yield break;
        }
        yield return Wait(2f);
        var item = ReadIdle(c, "item idle", out _);
        float apart = Vector2.Distance(item, eyes[upright]);
        yield return Witness("vr314-item-idle");
        if (peerShot)
            yield return PeerShot("C35-item-idle");
        yield return WaitFor(() => false, 6f - (Now - t0));
        StanceSampler.Close(pick);
        ItemSwitch(c, "pickup", pick, fails, notes);
        var drop = StanceSampler.Open();
        t0 = Now;
        yield return DropHeld();
        yield return WaitFor(() => false, 6f - (Now - t0));
        StanceSampler.Close(drop);
        ItemSwitch(c, "drop", drop, fails, notes);
        SetIdle(c, was);

        string summary = F(
            $"upright idle {upright} eyes ({eyes[upright].x:0.000},{eyes[upright].y:0.000}); item idle 2 eyes off by {apart:0.000} m"
        );
        Plugin.Log.LogInfo("[selftest] vr.314 summary: " + summary);
        StanceJudges.Judge(
            "vr.314-idle",
            true,
            summary + F($" ({count} idles, the character's own {was})"),
            "record only",
            fails,
            notes
        );
        Conclude(fails, notes);
    }

    /// <summary>
    /// The give on an MP run: <see cref="SandboxActions.GiveItem(Item)"/> refuses online, so this asks the master (B by
    /// default, A itself under <c>-mprole a-host</c>) through the game's own <c>InstantiateAndGrab</c>
    /// (GameUtils.cs:263-277), which spawns a room item at the hip and hands it over. The room item is the master's, so it stays out of <c>spawned</c>; the step drops it.
    /// </summary>
    IEnumerator GiveOnline(Item item)
    {
        if (item == null || GameUtils.instance == null)
        {
            Fail(item == null ? "item not in the database" : "no GameUtils");
            yield break;
        }
        GameUtils.instance.InstantiateAndGrab(item, Character.localCharacter);
        yield return Until(() => Holding(item), 5f, "given item not in hand");
        // As GiveAndHold: one Update so LocalHold.ItemInLeftHand is current.
        yield return null;
    }

    /// <summary>Sets the idle on every client, as <c>SetRandomIdle</c> does (CharacterCustomization.cs:565-571), but
    /// not buffered.</summary>
    static void SetIdle(Character c, int index)
    {
        if (c != null)
            c.photonView.RPC("SetCharacterIdle_RPC", RpcTarget.All, index);
    }

    /// <summary>Logs the eye model (forward, up of the mass centre) and the head joint's offset from the mass centre in
    /// the body's heading; hands back the eye model and the head joint's level distance (smallest is most upright).</summary>
    static Vector2 ReadIdle(Character c, string what, out float lean)
    {
        var model = RigDriver.EyeModel;
        var off = c.refs.head.transform.position - RigDriver.ViewRoot(c);
        var facing = Quaternion.Euler(0f, RigDriver.BodyHeading(c, 0f), 0f);
        float forward = Vector3.Dot(off, facing * Vector3.forward);
        float side = Vector3.Dot(off, facing * Vector3.right);
        lean = new Vector2(forward, side).magnitude;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.314 {what}: eyes ({model.X:0.000},{model.Y:0.000}) m (forward, up of the mass centre), head joint {forward:0.000} m forward {side:0.000} m right {off.y:0.000} m up of it"
            )
        );
        return new Vector2(model.X, model.Y);
    }

    /// <summary><c>vr.314-item-switch</c>: 6 s after a pickup or a drop, no push and the drawn eyes within 0.17 m of the
    /// view (I3's limit).</summary>
    static void ItemSwitch(
        Character c,
        string what,
        StanceWindow w,
        List<string> fails,
        List<string> notes
    )
    {
        float off = StanceJudges.EyesOff(c, out _);
        StanceJudges.Judge(
            "vr.314-item-switch",
            w.Pushes == 0 && off <= StanceJudges.EyesLimit(false),
            F($"6 s after the {what}: {w.Pushes} pushes, drawn eyes {off:0.000} m off the view"),
            "0 pushes, 0.17 m",
            fails,
            notes,
            w
        );
    }

    // ---------------------------------------------------------------- vr.315

    /// <summary>What one manual shift showed over the five frames after it.</summary>
    sealed class ShiftRead
    {
        public float Residual;
        public float Spike;
        public float HipOff;
        public float Root;
        public float View;
        public float ItemOff;
        public float Depth;
    }

    /// <summary>
    /// <c>vr.315-pivot-probe</c> (design 7.3, M0, record only). One coroutine per part, so the real-pivot part (M7)
    /// follows the manual one here.
    /// </summary>
    IEnumerator PivotProbeStep()
    {
        Character c = null;
        yield return CaseSetup(x => c = x, needRoomScale: false);
        if (c == null)
            yield break;
        var fails = new List<string>();
        var notes = new List<string>();
        yield return PivotProbeManual(c, fails, notes);
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.315's manual part, the scripted head still: on a still stand, without and with an apple in hand, ten 0.05 m
    /// shifts with <c>CharacterRagdoll.MoveAllRigsInDirection</c> (CharacterRagdoll.cs:272, <c>MovePosition</c> on each
    /// part) and the item moved as <c>WarpPlayer</c> moves it (Character.cs:1909-1923), then the same with
    /// <c>rb.position</c> set directly (<c>vr.315-primitive</c>); on a slope of 25-35 degrees, ten level shifts and ten
    /// along the ground's plane (<c>vr.315-slope-manual</c>: each foot's depth below its stand and the
    /// <c>avarageVelocity</c> spike); and an apple equipped (<c>CharacterItems.Equip</c>, CharacterItems.cs:582) in the
    /// middle of ten shifts (<c>vr.315-equip-manual</c>: pieces per <c>Time.fixedTime</c>; the hold steps get their
    /// counter with the pivot). Each shift logs, for its five frames after, the hip's <c>rb.position</c> against its
    /// transform, the drawn root's and the view's travel, <c>avarageVelocity</c> and <see cref="RigDriver.ViewVelocity"/>,
    /// the item's offset from its hand and whether the body stays grounded.
    /// </summary>
    IEnumerator PivotProbeManual(Character c, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        ScriptHead(CaseHome(rig), LevelNow());
        var start = Feet(c);
        OnRestore(() =>
        {
            if (c != null)
                c.photonView.RPC(
                    "WarpPlayerRPC",
                    RpcTarget.All,
                    start + (c.Center - Feet(c)),
                    false
                );
        });
        yield return StillStand(c, 3f);
        float baseline = 0f;
        for (int i = 0; i < 10; i++)
        {
            yield return null;
            baseline += c.data.avarageVelocity.magnitude / 10f;
        }
        var forward = Flat(c.data.lookDirection_Flat);
        Func<Vector3> level = () => forward * 0.05f;
        float move = 0f;
        float set = 0f;
        foreach (bool item in new[] { false, true })
        {
            if (item)
            {
                EmptyHotbar(c);
                yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
                if (!stepOk)
                    yield break;
            }
            foreach (bool direct in new[] { false, true })
            {
                yield return WarpStand(c, start);
                var reads = new List<ShiftRead>();
                string label =
                    (direct ? "rb.position" : "MovePosition") + (item ? " with an item" : "");
                yield return Shifts(c, label, direct, level, null, reads, _ => { });
                float mean = MeanOf(reads, r => r.Residual);
                if (direct)
                    set = Mathf.Max(set, mean);
                else
                    move = Mathf.Max(move, mean);
            }
        }
        yield return DropHeld();
        StanceJudges.Judge(
            "vr.315-primitive",
            true,
            F(
                $"MovePosition left {move:0.000} m/s of avarageVelocity over the five frames after a shift, rb.position {set:0.000} m/s, standing still {baseline:0.000} m/s"
            ),
            "record only",
            fails,
            notes
        );

        float levelDepth = float.NaN;
        float slopedDepth = float.NaN;
        float levelSpike = float.NaN;
        float slopedSpike = float.NaN;
        if (!FindSlope(c, 25f, 35f, out var slope))
            notes.Add("vr.315: no 25-35 degree slope within 30 m");
        else
        {
            var n = slope.normal;
            // Along the ground's plane: the level piece lifted or lowered so it stays on the slope.
            Func<Vector3> sloped = () =>
            {
                var d = forward * 0.05f;
                d.y = -(d.x * n.x + d.z * n.z) / n.y;
                return d;
            };
            foreach (bool along in new[] { false, true })
            {
                yield return WarpStand(c, slope.point);
                var reads = new List<ShiftRead>();
                yield return Shifts(
                    c,
                    along ? "sloped" : "level on the slope",
                    false,
                    along ? sloped : level,
                    null,
                    reads,
                    _ => { }
                );
                float depth = MostOf(reads, r => r.Depth);
                float spike = MostOf(reads, r => r.Spike);
                if (along)
                {
                    slopedDepth = depth;
                    slopedSpike = spike;
                }
                else
                {
                    levelDepth = depth;
                    levelSpike = spike;
                }
            }
            StanceJudges.Judge(
                "vr.315-slope-manual",
                true,
                F(
                    $"on a {Vector3.Angle(n, Vector3.up):0} deg slope: the feet {levelDepth:0.000} m below their stand with level pieces, {slopedDepth:0.000} m with sloped ones; avarageVelocity spike {levelSpike:0.00}/{slopedSpike:0.00} m/s"
                ),
                "record only",
                fails,
                notes
            );
        }

        yield return WarpStand(c, start);
        int perFixed = 0;
        Item equip = null;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        yield return SpawnItem(apple, c.Center + forward * 0.6f);
        if (stepOk && SandboxActions.LastSpawned != null)
            equip = SandboxActions.LastSpawned.GetComponent<Item>();
        if (equip == null)
            notes.Add("vr.315: no item to equip");
        else
        {
            var reads = new List<ShiftRead>();
            yield return Shifts(c, "equip", false, level, equip, reads, k => perFixed = k);
            StanceJudges.Judge(
                "vr.315-equip-manual",
                true,
                F(
                    $"an Equip in the middle of ten shifts: at most {perFixed} pieces per fixedTime; hold steps not counted before the pivot"
                ),
                "record only",
                fails,
                notes
            );
            yield return DropHeld();
        }

        string summary = F(
            $"MovePosition residual {move:0.000} m/s (baseline {baseline:0.000}) vs rb.position {set:0.000}; slope foot depth level {levelDepth:0.000} / sloped {slopedDepth:0.000} m, velocity spike level/sloped {levelSpike:0.00}/{slopedSpike:0.00} m/s; equip pieces/hold steps per fixedTime {perFixed}/-"
        );
        Plugin.Log.LogInfo("[selftest] vr.315 summary: " + summary);
    }

    /// <summary>
    /// Ten shifts of <paramref name="delta"/>, each right after a physics step as <c>WarpPlayer</c> moves the body
    /// (Character.cs:1909-1923): with <c>MovePosition</c> (<c>MoveAllRigsInDirection</c>) or <c>rb.position</c> set
    /// directly, the held item with it; <paramref name="equip"/>, when given, equipped after the fifth. Five frames
    /// read after each; <paramref name="perFixed"/> gets the most shifts one <c>Time.fixedTime</c> took.
    /// </summary>
    static IEnumerator Shifts(
        Character c,
        string label,
        bool direct,
        Func<Vector3> delta,
        Item equip,
        List<ShiftRead> reads,
        Action<int> perFixed
    )
    {
        yield return StillStand(c, 3f);
        var rig = VRRig.Instance;
        var parts = c.refs.ragdoll.partDict;
        parts.TryGetValue(BodypartType.Foot_L, out var footL);
        parts.TryGetValue(BodypartType.Foot_R, out var footR);
        float standL = FootOverGround(footL);
        float standR = FootOverGround(footR);
        var tick = new WaitForFixedUpdate();
        float lastFixed = float.NaN;
        int inFixed = 0;
        int most = 0;
        for (int i = 0; i < 10; i++)
        {
            yield return tick;
            var d = delta();
            if (direct)
            {
                foreach (var part in c.refs.ragdoll.partList)
                {
                    if (part == null || part.Rig == null)
                        continue;
                    if (part.Rig.isKinematic)
                        part.Rig.transform.position += d;
                    else
                        part.Rig.position += d;
                }
            }
            else
                c.refs.ragdoll.MoveAllRigsInDirection(d);
            var held = c.data.currentItem;
            if (held != null && held.rig != null)
            {
                if (held.rig.isKinematic)
                    held.rig.transform.position += d;
                else if (direct)
                    held.rig.position += d;
                else
                    held.rig.MovePosition(held.rig.position + d);
            }
            inFixed = Time.fixedTime == lastFixed ? inFixed + 1 : 1;
            lastFixed = Time.fixedTime;
            most = Mathf.Max(most, inFixed);
            if (equip != null && i == 4)
                c.refs.items.Equip(equip);
            var hand = HoldingHand(c);
            var itemOn =
                held != null && hand != null
                    ? hand.transform.InverseTransformPoint(held.transform.position)
                    : Vector3.zero;
            var r = new ShiftRead();
            var root0 = RigDriver.ViewRoot(c);
            var view0 = rig.Head.position;
            bool grounded = true;
            for (int f = 0; f < 5; f++)
            {
                yield return null;
                var hip = c.refs.hip.Rig;
                r.HipOff = Mathf.Max(
                    r.HipOff,
                    Vector3.Distance(hip.position, hip.transform.position)
                );
                float v = c.data.avarageVelocity.magnitude;
                r.Residual += v / 5f;
                r.Spike = Mathf.Max(r.Spike, v);
                r.Root = LevelOf(RigDriver.ViewRoot(c) - root0);
                r.View = LevelOf(rig.Head.position - view0);
                if (held != null && hand != null)
                    r.ItemOff = Mathf.Max(
                        r.ItemOff,
                        Vector3.Distance(
                            hand.transform.TransformPoint(itemOn),
                            held.transform.position
                        )
                    );
                r.Depth = Mathf.Max(
                    r.Depth,
                    Mathf.Max(standL - FootOverGround(footL), standR - FootOverGround(footR))
                );
                grounded &= c.data.isGrounded;
            }
            reads.Add(r);
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.315 {label} shift {i + 1}: hip rb.position {r.HipOff:0.0000} m off its transform, drawn root {r.Root:0.000} m, view {r.View:0.000} m, avarageVelocity {r.Residual:0.000} m/s (peak {r.Spike:0.000}), ViewVelocity {RigDriver.ViewVelocity(c).magnitude:0.000} m/s, item {r.ItemOff:0.000} m off its hand, feet {r.Depth:0.000} m below their stand, grounded {grounded}"
                )
            );
        }
        perFixed(most);
    }

    /// <summary>The hand bone holding the current item, null with none.</summary>
    static Bodypart HoldingHand(Character c) =>
        c.data.currentItem != null
        && c.refs.ragdoll.partDict.TryGetValue(
            LocalHold.ItemInLeftHand ? BodypartType.Hand_L : BodypartType.Hand_R,
            out var hand
        )
            ? hand
            : null;

    /// <summary>A foot bone's height over the ground straight under it, 0 without one.</summary>
    static float FootOverGround(Bodypart foot)
    {
        if (foot == null)
            return 0f;
        var at = foot.transform.position;
        float ground = GroundY(at);
        return float.IsNaN(ground) ? 0f : at.y - ground;
    }

    static float MeanOf(List<ShiftRead> reads, Func<ShiftRead, float> of)
    {
        float sum = 0f;
        foreach (var r in reads)
            sum += of(r);
        return reads.Count > 0 ? sum / reads.Count : float.NaN;
    }

    static float MostOf(List<ShiftRead> reads, Func<ShiftRead, float> of)
    {
        float most = float.NaN;
        foreach (var r in reads)
            most = float.IsNaN(most) ? of(r) : Mathf.Max(most, of(r));
        return most;
    }
}
