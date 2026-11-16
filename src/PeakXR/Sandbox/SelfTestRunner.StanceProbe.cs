using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;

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
    /// from a still stand with the scripted head still, one log line each. X is the smallest input that lifts a foot
    /// 0.02 m, <c>MinInput</c> max(X, 0.5) as the design sets it, <c>MinPush</c> the shortest push at
    /// <c>MinInput</c> that lifts a foot. Then, forward, back, left and right at <c>MinInput</c>: the push length on a
    /// 0.10-0.35 s grid (0.025 s steps) whose travel 1.5 s after lands nearest 0.15 m, and three more pushes of it;
    /// k counts the directions whose median lands within 0.05 m of 0.15 m, and a <c>vr.313 closes:</c> line gives each
    /// direction's length, median and spread. The body warps back to its start when it has drifted 1.5 m. The MP half
    /// (the copy's travel on B) is vr.316's push-response window.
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

        // X, the smallest input that lifts a foot; the design's MinInput is max(X, 0.5) (design 7.3), and every
        // figure "at min-input" below is read at that.
        float liftInput = float.NaN;
        foreach (var r in reads)
        {
            if (r.Lift >= 0.02f && !(r.Input >= liftInput))
                liftInput = r.Input;
        }
        float minInput = float.IsNaN(liftInput) ? float.NaN : Mathf.Max(liftInput, 0.5f);
        float minPush = float.NaN;
        foreach (var r in reads)
        {
            if (r.Input == minInput && r.Lift >= 0.02f && !(r.Seconds >= minPush))
                minPush = r.Seconds;
        }
        // Per direction: the push length on a 0.10-0.35 s grid (0.025 s steps) whose travel 1.5 s after lands
        // nearest 0.15 m, then three more pushes of it; k counts directions whose median lands within HoldBand.
        int k = 0;
        var closes = new List<string>();
        if (!float.IsNaN(minInput))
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
                float best = float.NaN;
                float bestOff = float.PositiveInfinity;
                for (int i = 0; i <= 10; i++)
                {
                    float seconds = 0.1f + (0.025f * i);
                    if (LevelOf(Feet(c) - start) > 1.5f)
                        yield return WarpStand(c, start);
                    int n = reads.Count;
                    yield return ProbePush(c, "grid " + dir, stick, minInput, seconds, reads);
                    if (reads.Count == n)
                        break;
                    float late = reads[n].Late;
                    if (Mathf.Abs(late - 0.15f) < bestOff)
                    {
                        bestOff = Mathf.Abs(late - 0.15f);
                        best = seconds;
                    }
                    // shortcut: assumes travel grows with push length, so past the band's top (0.2 m) a longer push
                    // only lands further; sweep the whole grid if a run shows travel falling with length.
                    if (late > 0.2f)
                        break;
                }
                var lates = new float[3];
                int got = 0;
                for (int j = 0; j < lates.Length && !float.IsNaN(best); j++)
                {
                    if (LevelOf(Feet(c) - start) > 1.5f)
                        yield return WarpStand(c, start);
                    int n = reads.Count;
                    yield return ProbePush(c, "closes " + dir, stick, minInput, best, reads);
                    if (reads.Count > n)
                        lates[got++] = reads[n].Late;
                }
                if (got == 0)
                {
                    closes.Add(dir + " no read");
                    continue;
                }
                float median = ReadableText.Median(lates, got); // sorts the read part, so the spread is its ends
                float spread = lates[got - 1] - lates[0];
                if (Mathf.Abs(median - 0.15f) <= 0.05f)
                    k++;
                closes.Add(
                    F(
                        $"{dir} {best:0.000} s median {median:0.000} m spread {spread:0.000} m over {got}"
                    )
                );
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
        string closing = F(
            $"input {minInput:0.0} (a foot lifts from {liftInput:0.0}); {(closes.Count == 0 ? "no closing pushes" : string.Join("; ", closes))}"
        );
        Plugin.Log.LogInfo("[selftest] vr.313 summary: " + summary);
        Plugin.Log.LogInfo("[selftest] vr.313 closes: " + closing);
        var fails = new List<string>();
        var notes = new List<string>();
        StanceJudges.Judge(
            "vr.313-step-response",
            true,
            summary + F($" ({reads.Count} pushes; closes: {closing})"),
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
        // Each foot over the ground under itself, as I5 reads it: the mid-feet ray reads a slope's run or a ledge's drop.
        float groundL0 = GroundOr(StanceSampler.GroundL, root0.y);
        float groundR0 = GroundOr(StanceSampler.GroundR, root0.y);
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
            float groundL = GroundOr(StanceSampler.GroundL, groundL0);
            float groundR = GroundOr(StanceSampler.GroundR, groundR0);
            var l = footL.transform.position;
            var rr = footR.transform.position;
            r.LeftTravel = Mathf.Max(r.LeftTravel, LevelOf(l - left0));
            r.RightTravel = Mathf.Max(r.RightTravel, LevelOf(rr - right0));
            r.LeftLift = Mathf.Max(r.LeftLift, l.y - groundL - (left0.y - groundL0));
            r.RightLift = Mathf.Max(r.RightLift, rr.y - groundR - (right0.y - groundR0));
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
    /// an apple held on the character's own idle (the game plays <c>holdingItemIdleIndex</c>, 2 at CharacterAnimations.cs:29,
    /// :255, and in VR <see cref="AvatarPoseDriver"/> holds it on the own idle), the held read compared against the own
    /// idle's eyes (the upright idle's when the own is out of range) with the game's item idle 2 beside it, each read
    /// on a still stand with the lean off (<see cref="ReadIdle"/>): the drawn eyes and the head joint against the mass
    /// centre, a witness pair and one log line each, under <c>vr.314-idle</c>. With the lean on, the drawn eyes sit on
    /// the calibrated spot and the eye model (<see cref="RigDriver.EyeModel"/>) stops learning, so every idle read the
    /// same (M0 run). With <paramref name="peerShot"/> (an MP run) the apple comes from the master
    /// (<see cref="GiveOnline"/>) and B shoots the item idle (C35). The lean and the walk then come back on with the
    /// character's own idle re-learned, and a second pickup and its drop each keep the drawn eyes within 0.17 m of the
    /// view 6 s after, with no push (<c>vr.314-item-switch</c>). The idle the character had is set back after.
    /// Concludes the step.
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

        // Lean off (ClosedGate "setting off"); the eye model learns each idle meanwhile, so the walk is pinned off too or
        // the view gliding off the still head would push the body.
        var leanBack = SetForStep("Avatar", "BodyLean", false);
        var walk = LocomotionConfig.RoomScaleSetting;
        bool walkWas = walk.Value;
        Action walkBack = () => walk.Value = walkWas;
        OnRestore(walkBack);
        walk.Value = false;
        var driver = AvatarPoseDriver.Of(c);
        yield return WaitFor(() => driver == null || driver.LeanWeight <= 0f, 2f);
        if (leanBack == null || driver != null && driver.LeanWeight > 0f)
            notes.Add(
                F(
                    $"the lean did not go off (setting {(leanBack == null ? "missing" : "off")}, weight {(driver != null ? driver.LeanWeight : 0f):0.00})"
                )
            );

        var eyes = new Vector2[count];
        var drawnEyes = new bool[count];
        int upright = 0;
        float uprightLean = float.PositiveInfinity;
        var read = new IdleRead();
        for (int i = 0; i < count; i++)
        {
            SetIdle(c, i);
            yield return ReadIdle(c, F($"idle {i}"), read);
            eyes[i] = read.Eyes;
            drawnEyes[i] = read.AllDrawn;
            if (read.Lean < uprightLean)
            {
                uprightLean = read.Lean;
                upright = i;
            }
            yield return Witness(F($"vr314-idle-{i}"));
        }

        // The own idle under the item, so the read is what the product plays with an item (AvatarPoseDriver.HoldOwnIdle).
        bool wasInRange = was >= 0 && was < count;
        int baseIdle = wasInRange ? was : upright;
        SetIdle(c, baseIdle);
        EmptyHotbar(c);
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        yield return peerShot ? GiveOnline(apple) : GiveAndHold(apple);
        if (!stepOk)
        {
            SetIdle(c, was);
            yield break;
        }
        yield return ReadIdle(c, "item idle", read);
        int itemIdleIndex = c.refs.animations.holdingItemIdleIndex;
        float apart = Vector2.Distance(read.Eyes, eyes[baseIdle]);
        yield return Witness("vr314-item-idle");
        if (peerShot)
            yield return PeerShot("C35-item-idle");
        yield return DropHeld();
        if (!stepOk)
        {
            SetIdle(c, was);
            yield break;
        }

        // Back to the product's state: the own idle re-learned (the model glides at 1/s), then the lean and the walk.
        SetIdle(c, was);
        // The eye model's fallback point (RigDriver.TryEyePoint) is not ReadIdle's head joint, so only drawn eyes compare.
        if (was >= 0 && was < count && drawnEyes[was])
        {
            var own = eyes[was];
            yield return WaitFor(() => Vector2.Distance(Model(), own) < 0.02f, 6f);
            float gap = Vector2.Distance(Model(), own);
            if (gap >= 0.02f)
                notes.Add(F($"eye model {gap:0.000} m off idle {was}'s eyes after 6 s"));
        }
        else
        {
            if (was >= 0 && was < count)
                notes.Add(
                    F(
                        $"idle {was} was not read from the drawn eyes alone, so the eye model's re-learn was not checked"
                    )
                );
            yield return Wait(3f);
        }
        leanBack?.Invoke();
        walkBack();
        yield return WaitFor(() => driver == null || driver.LeanWeight >= 1f, 2f);

        EmptyHotbar(c);
        var pick = StanceSampler.Open();
        float t0 = Now;
        yield return peerShot ? GiveOnline(apple) : GiveAndHold(apple);
        if (!stepOk)
        {
            StanceSampler.Close(pick);
            SetIdle(c, was);
            yield break;
        }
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

        string baseName = wasInRange ? "own" : F($"upright (own idle {was} out of range)");
        string summary = F(
            $"item held: eyes {apart:0.000} m off the {baseName} idle {baseIdle} (item idle index {itemIdleIndex})"
        );
        if (count > 2)
            summary += F(
                $"; the game's item idle 2 sits {Vector2.Distance(eyes[2], eyes[baseIdle]):0.000} m off it"
            );
        Plugin.Log.LogInfo("[selftest] vr.314 summary: " + summary);
        StanceJudges.Judge(
            "vr.314-idle",
            true,
            summary
                + F(
                    $" ({count} idles read with the lean off, from the {read.Source}; the character's own {was})"
                ),
            "record only",
            fails,
            notes
        );
        Conclude(fails, notes);
    }

    static Vector2 Model() => new(RigDriver.EyeModel.X, RigDriver.EyeModel.Y);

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

    /// <summary>One idle as <see cref="ReadIdle"/> read it.</summary>
    sealed class IdleRead
    {
        public Vector2 Eyes;
        public float Lean;
        public string Source;

        /// <summary>Every averaged frame read the drawn eyes, so the read compares with the eye model.</summary>
        public bool AllDrawn;
    }

    /// <summary>Waits 1.5 s and for a still stand, then averages over 0.5 s the drawn eyes
    /// (<see cref="RigDriver.TryEyeRenderers"/>; the head joint without them) and the head joint, each against the mass
    /// centre in the body's heading, the frame the eye model samples in (RigDriver's eye sampling); logs them with the
    /// eye model for contrast. <see cref="IdleRead.Lean"/> is the head joint's level distance (smallest is most
    /// upright).</summary>
    static IEnumerator ReadIdle(Character c, string what, IdleRead into)
    {
        yield return Wait(1.5f);
        yield return StillStand(c, 2f);
        var eyes = Vector2.zero;
        var head = Vector3.zero;
        int n = 0;
        int drawn = 0;
        float end = Now + 0.5f;
        while (Now < end)
        {
            var root = RigDriver.ViewRoot(c);
            float facing = RigDriver.BodyHeading(c, 0f);
            var joint = c.refs.head.transform.position;
            bool have = RigDriver.TryEyeRenderers(c, out var eye);
            var at = Core.RigMath.EyeOffset((have ? eye : joint).N(), root.N(), facing);
            eyes += new Vector2(at.X, at.Y);
            head += Quaternion.Euler(0f, -facing, 0f) * (joint - root);
            n++;
            if (have)
                drawn++;
            yield return null;
        }
        n = Mathf.Max(n, 1);
        eyes /= n;
        head /= n;
        into.Eyes = eyes;
        into.Lean = new Vector2(head.z, head.x).magnitude;
        into.AllDrawn = drawn == n;
        into.Source =
            drawn == n ? "eye renderers"
            : drawn == 0 ? "head joint"
            : "eye renderers and head joint";
        var model = RigDriver.EyeModel;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.314 {what}: eyes ({eyes.x:0.000},{eyes.y:0.000}) m (forward, up of the mass centre, {into.Source}, {n} frames, lean off), head joint {head.z:0.000} m forward {head.x:0.000} m right {head.y:0.000} m up of it, eye model ({model.X:0.000},{model.Y:0.000})"
            )
        );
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

        /// <summary>The largest <c>HeldItemGap</c> over the five frames (-1 with no hand-carried item).</summary>
        public float Gap = -1f;
        public float Depth;
    }

    /// <summary>
    /// <c>vr.315-pivot-probe</c> (design 7.3): the manual part (M0, record only), then the real-pivot part (M7), which
    /// drives the product pivot and asserts.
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
        if (stepOk)
            yield return PivotProbeReal(c, fails, notes);
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>What one real snap showed, frame by frame: the held item's largest gap from its controller-held pose
    /// from <see cref="SnapItemGrace"/> after the pivot's last piece (<see cref="PiecesLanded"/>; <see cref="GapOff"/>)
    /// and before then (<see cref="SnapGapOff"/>; both -1 while never seen), its largest distance from its place on the
    /// hand bone, each foot's deepest below its stand after the pieces (<see cref="Depth"/>) and during them
    /// (<see cref="DepthPeak"/>: a turn on a slope moves each foot across it), and the gap's decay 0.25, 0.5 and 1 s
    /// after the last piece (NaN until reached, -1 with no gap); for vr.311's trace, the gap on the first frame after
    /// the last piece (<see cref="GapAt0"/>) and the drawn root's level travel from the snap to there
    /// (<see cref="RootLanded"/>) and from <see cref="Root0"/>, where it stood at the snap.</summary>
    sealed class SnapWatch
    {
        public bool On = true;

        /// <summary>Cleared when the snap's window closes: only the decay marks are still taken.</summary>
        public bool Judging = true;
        public float ItemOff;
        public float GapOff = -1f;
        public float SnapGapOff = -1f;
        public float Depth;
        public float DepthPeak;
        public float GapAt025 = float.NaN;
        public float GapAt05 = float.NaN;
        public float GapAt10 = float.NaN;
        public float GapAt0 = float.NaN;
        public float RootLanded = float.NaN;
        public Vector3 Root0;
    }

    /// <summary>
    /// vr.315's real-pivot part (M7, design 7.3 "vr.315 rerun on the real pivot"): snaps of 30, 90 and 180 degrees
    /// through the product snap turn (<c>VRRig.RotateYaw</c>, as vr.300), so the product pivot moves the body: empty
    /// handed on level ground, with an apple in hand, on the 30 degree test slab (built from the segment's home spot and
    /// facing, <see cref="HomeStand"/>, the body warped there first, and removed after it), and with the apple equipped from its
    /// slot (<c>CharacterItems.EquipSlot</c>, CharacterItems.cs:482, whose <c>Equip</c> runs the ragdoll's step by hand,
    /// CharacterItems.cs:606, :619) while the 180's pieces are still queued. Per snap, from the product's counters and
    /// the drawn root: <c>I15@vr.315-pivot-probe</c> (the root's travel within 0.01 m of the applied pieces, 0.9 m for
    /// the 180, the ledger dropping under 0.01 m, the item within 0.02 m of its controller-held pose from
    /// <see cref="SnapItemGrace"/> after the pivot's last piece, the gap before then, its decay and the hand bone as
    /// notes, or within 0.02 m of the hand bone when the item is not hand-carried),
    /// <c>vr.315-slope</c> on the slab (each foot under 0.005 m below its stand from <see cref="SnapItemGrace"/> after the
    /// last piece, the M0 decision's threshold; the peak during the pieces a note) and
    /// <c>vr.315-equip-once</c> through the equip (at most one piece and one hold step per <c>Time.fixedTime</c>).
    /// The manual part's restores put the apple and the stand back.
    /// </summary>
    IEnumerator PivotProbeReal(Character c, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        // The manual part's slab still stands 1.5 m ahead of its start, where a warp to level ground can land.
        RemoveTestSlab();
        // The level, item and equip cases share this stand (r7's 14.2 degree face read slope effects as I5, I15, I17).
        yield return LevelStand(c, rig, "vr.315 level, item and equip", notes);
        bool onSlab = testSlab != null;
        var start = Feet(c);
        var forward = Flat(c.data.lookDirection_Flat);
        yield return WarpStand(c, start);
        yield return RealSnaps(c, rig, "level", null, false, fails, notes);

        EmptyHotbar(c);
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        if (!stepOk)
            yield break;
        yield return WarpStand(c, start);
        yield return RealSnaps(c, rig, "with an item", null, false, fails, notes);
        yield return DropHeld();

        // The slab stands on the segment's home spot, not where the earlier cases left the body (r6 stood 1 m from r5).
        var slopeFeet = start;
        var slopeAhead = forward;
        // The level slab can lie where the slope's slab goes.
        RemoveTestSlab();
        if (HomeStand(out var homeSpot, out var homeFacing))
        {
            yield return FaceHome(rig, homeFacing);
            // Off start before the slab exists: it runs 1.5-6.5 m ahead of the spot, and start is within 2 m of it.
            yield return WarpStand(c, homeSpot);
            slopeFeet = homeSpot;
            slopeAhead = homeFacing;
            notes.Add("vr.315-slope: stood on " + HomeNote(homeSpot, homeFacing));
        }
        else
            notes.Add(
                "vr.315-slope: no settle home spot, the slab stands where the settle left the body"
            );
        if (!TestSlope(slopeFeet, slopeAhead, 30f, out var slope))
            notes.Add("vr.315-slope: skipped, something lies on the 30 degree test slab");
        else
        {
            yield return WarpStand(c, slope.point);
            yield return RealSnaps(c, rig, "on the slope", null, true, fails, notes);
        }
        // A slab built from the home spot can cover start, where the equip case stands.
        RemoveTestSlab();

        if (onSlab)
        {
            // Start was on the level slab, gone with the slope's: a new one for the equip case.
            yield return LevelStand(c, rig, "vr.315 equip", notes);
            start = Feet(c);
        }
        else
            yield return WarpStand(c, start);
        EmptyHotbar(c);
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        var slot = c.refs.items.currentSelectedSlot;
        if (!stepOk || slot.IsNone)
            notes.Add("vr.315-equip-once: skipped, no apple in a hotbar slot");
        else
        {
            c.refs.items.EquipSlot(Optionable<byte>.None);
            yield return WaitFor(() => HeldItem() == null, 2f);
            yield return RealSnaps(
                c,
                rig,
                "with an equip",
                () => c.refs.items.EquipSlot(slot),
                false,
                fails,
                notes
            );
            yield return WaitFor(() => HeldItem() != null, 2f);
        }
        yield return DropHeld();
        yield return WarpStand(c, start);
    }

    /// <summary>Destroys the last <see cref="TestSlope"/> slab now, not at the step's restore.</summary>
    void RemoveTestSlab()
    {
        if (testSlab != null)
            UnityEngine.Object.DestroyImmediate(testSlab);
        testSlab = null;
    }

    /// <summary>One condition's snaps of 30, 90 and 180 degrees with the head still, each read for a second.
    /// <paramref name="equip"/>, when given, runs on the 180's first physics step that leaves pieces queued.</summary>
    IEnumerator RealSnaps(
        Character c,
        VRRig rig,
        string label,
        Action equip,
        bool slope,
        List<string> fails,
        List<string> notes
    )
    {
        ScriptHead(CaseHome(rig), LevelNow());
        // The pivot's gate waits out a warp's second and a still stand.
        yield return WaitFor(() => AvatarPatches.BodyFacing.GateOpen, 3f);
        if (!AvatarPatches.BodyFacing.GateOpen)
            notes.Add($"vr.315 {label}: the pivot's gate was still closed after 3 s");
        var parts = c.refs.ragdoll.partDict;
        parts.TryGetValue(BodypartType.Foot_L, out var footL);
        parts.TryGetValue(BodypartType.Foot_R, out var footR);
        var tick = new WaitForFixedUpdate();
        if (equip == null)
            yield return NoiseFloor(c, label, tick, fails, notes);
        foreach (float degrees in new[] { 30f, 90f, 180f })
        {
            string at = F($"{label}, snap {degrees:0}");
            // The hold's 1 s cooldown after the warp's gate (run 2026-11-14-rig-final t1152.13-t1153.69).
            yield return WaitFor(() => Time.time - c.timeLastWarped >= 2.2f, 3f);
            var item = HeldItem();
            var hand = HoldingHand(c);
            var watch = new SnapWatch();
            StartCoroutine(WatchSnap(c, item, hand, footL, footR, watch));
            var w = StanceSampler.Open();
            // The level and item snap 90 trace every physics step for its second: the bend against the lean offset
            // and the feet through the pieces (round 6, the sent head without P and the 0.122 m foot lift).
            if (degrees == 90f && !slope && equip == null)
                RigDriver.TraceEveryStepUntil = Time.unscaledTime + 1f;
            rig.RotateYaw(degrees);
            bool equipped = false;
            float t0 = Now;
            while (Now - t0 < 1f)
            {
                yield return tick;
                if (
                    equip != null
                    && degrees >= 180f
                    && !equipped
                    && AvatarPatches.BodyFacing.Pending.sqrMagnitude > 0f
                )
                {
                    equipped = true;
                    equip();
                }
            }
            StanceSampler.Close(w);
            watch.Judging = false;
            yield return WaitFor(() => !float.IsNaN(watch.GapAt10), 1.5f);
            watch.On = false;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.315 real {at}: {w.Pieces} pieces ({w.PieceTravel:0.000} m), drawn root {w.RootMost:0.000} m, {w.RootOffPieces:0.000} m off the pieces, ledger dropped {w.Dropped:0.000} m, {w.LedgeRefusals} ledge and {w.SweepRefusals} sweep refusals, {w.HoldSteps} hold steps, repeats {w.PieceRepeats} pieces / {w.HoldRepeats} hold steps, item {watch.GapOff:0.000} m off its controller-held pose ({watch.SnapGapOff:0.000} m before {SnapItemGrace:0.00} s after the last piece; {watch.GapAt025:0.000} / {watch.GapAt05:0.000} / {watch.GapAt10:0.000} m at 0.25 / 0.5 / 1 s after it), {watch.ItemOff:0.000} m off its hand, feet {watch.Depth:0.000} m below their stand ({watch.DepthPeak:0.000} m during the pieces), queued {AvatarPatches.BodyFacing.Pending.magnitude:0.000} m"
                )
            );
            bool hasItem = item != null && hand != null;
            // The judged gap only: one seen only in the snap's grace judges nothing.
            bool gapSeen = watch.GapOff >= 0f;
            string itemText = "";
            if (hasItem && gapSeen)
            {
                itemText = F(
                    $", the item {watch.GapOff:0.000} m off its controller-held pose from {SnapItemGrace:0.00} s after the pivot's last piece ({watch.SnapGapOff:0.000} m before; the hand bone {watch.ItemOff:0.000} m)"
                );
                notes.Add(
                    F(
                        $"vr.315 {at}: the item's gap {watch.GapAt025:0.000} m 0.25 s after the last piece, {watch.GapAt05:0.000} m at 0.5 s, {watch.GapAt10:0.000} m at 1 s"
                    )
                );
            }
            else if (hasItem)
                itemText = F(
                    $", the item {watch.ItemOff:0.000} m off its hand (item not hand-carried)"
                );
            StanceJudges.Judge(
                "I15@vr.315-pivot-probe",
                w.RootOffPieces <= StanceJudges.I15OffPieces
                    && w.Dropped < 0.01f
                    && (degrees < 180f || w.RootMost <= StanceJudges.I15HalfTurn)
                    && (!hasItem || (gapSeen ? watch.GapOff <= 0.02f : watch.ItemOff <= 0.02f)),
                F(
                    $"{at}: the drawn root {w.RootOffPieces:0.000} m off {w.Pieces} pieces, moved {w.RootMost:0.000} m, the ledger dropped {w.Dropped:0.000} m{itemText}"
                ),
                F(
                    $"{StanceJudges.I15OffPieces:0.000} m off the pieces, {StanceJudges.I15HalfTurn:0.000} m for the 180, under 0.01 m dropped, item 0.02 m"
                ),
                fails,
                notes,
                w
            );
            if (slope)
                StanceJudges.Judge(
                    "vr.315-slope",
                    watch.Depth < 0.005f,
                    F(
                        $"{at}: the feet {watch.Depth:0.000} m below their stand from {SnapItemGrace:0.00} s after the pivot's last piece ({watch.DepthPeak:0.000} m during the pieces)"
                    ),
                    "0.005 m",
                    fails,
                    notes,
                    w
                );
            if (equip != null && degrees >= 180f)
                StanceJudges.Judge(
                    "vr.315-equip-once",
                    equipped && w.PieceRepeats == 0 && w.HoldRepeats == 0,
                    equipped
                        ? F(
                            $"{at}: an EquipSlot with {w.Pieces} pieces landing, {w.PieceRepeats} pieces and {w.HoldRepeats} hold steps in a repeated fixedTime ({w.HoldSteps} hold steps)"
                        )
                        : F($"{at}: no pieces queued to equip during"),
                    "0 repeats",
                    fails,
                    notes,
                    w
                );
            yield return StillStand(c, 3f);
        }
    }

    /// <summary>
    /// <c>vr.315-noise-floor</c> (record only): before a condition's snaps, after the same waits, the head held still
    /// with no input for three windows as long as a snap's. What each limit's metric reads when nothing turns, with the
    /// fps it was read at, since a per-frame limit measured at 30 fps does not hold at 18: the drawn root off the
    /// pieces (I15), the debt's largest one-frame jump on any frame (I17), the view's level step (I1), the view off the
    /// body's eye height and the vertical step past its rate (<c>I1-height</c>), the drawn eyes off the view (I3). The
    /// limits in <see cref="StanceJudges"/> are set from it as max(current, 1.5 x floor).
    /// </summary>
    static IEnumerator NoiseFloor(
        Character c,
        string label,
        WaitForFixedUpdate tick,
        List<string> fails,
        List<string> notes
    )
    {
        yield return WaitFor(() => Time.time - c.timeLastWarped >= 2.2f, 3f);
        var windows = new StanceWindow[3];
        for (int i = 0; i < windows.Length; i++)
        {
            windows[i] = StanceSampler.Open();
            float t0 = Now;
            while (Now - t0 < 1f)
                yield return tick;
            StanceSampler.Close(windows[i]);
        }
        int judged = 0;
        foreach (var w in windows)
            judged += w.FloorFrames;
        StanceJudges.Judge(
            "vr.315-noise-floor",
            true,
            F(
                $"{label}, the head still, three 1 s windows (max / mean): I15 root off the pieces {MaxMean(windows, w => w.RootOffPieces)} m, I17 debt jump {MaxMean(windows, w => Mathf.Max(w.DebtJumpTurn, w.DebtJumpOther))} m, I1 view step {MaxMean(windows, w => w.ViewStepMost)} m, I1-height gap {MaxMean(windows, w => w.HeightGapMost)} m, I1-height excess {MaxMean(windows, w => w.HeightExcessMost)} m, I3 eyes {MaxMean(windows, w => w.EyesOffMost)} m, {judged} judged frames, fps {MaxMean(windows, w => w.Fps, "0")} (longest frame {MaxMean(windows, w => w.FrameMost * 1000f, "0.0")} ms)"
            ),
            "record only",
            fails,
            notes
        );
    }

    /// <summary>"max / mean" of <paramref name="of"/> over the windows that read it (NaN skipped; NaN when none did).</summary>
    static string MaxMean(
        StanceWindow[] windows,
        Func<StanceWindow, float> of,
        string format = "0.0000"
    )
    {
        float most = float.NaN;
        float sum = 0f;
        int n = 0;
        foreach (var w in windows)
        {
            float v = of(w);
            if (float.IsNaN(v))
                continue;
            most = float.IsNaN(most) ? v : Mathf.Max(most, v);
            sum += v;
            n++;
        }
        float mean = n > 0 ? sum / n : float.NaN;
        return most.ToString(format, CultureInfo.InvariantCulture)
            + " / "
            + mean.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>Every frame while <see cref="SnapWatch.On"/>: the item against its controller-held pose and its place on
    /// the hand, and each foot's depth below where it stood when the snap began, split at
    /// <see cref="PiecesLanded"/>; then the gap's decay marks after the last piece. Started in the snap's frame, so its
    /// <c>t0</c> is the snap's.</summary>
    static IEnumerator WatchSnap(
        Character c,
        Item item,
        Bodypart hand,
        Bodypart footL,
        Bodypart footR,
        SnapWatch e
    )
    {
        var local =
            item != null && hand != null
                ? hand.transform.InverseTransformPoint(item.transform.position)
                : Vector3.zero;
        float standL = FootOverGround(footL);
        float standR = FootOverGround(footR);
        var driver = AvatarPoseDriver.Of(c);
        float t0 = Now;
        float snapAt = Time.time;
        e.Root0 = StanceSampler.Root;
        float landedAt = float.NaN;
        while (e.On && c != null && Now - t0 < 10f)
        {
            float gap = driver != null ? driver.HeldItemGap : -1f;
            if (e.Judging)
            {
                bool landed = PiecesLanded(snapAt);
                if (gap >= 0f && !landed)
                    e.SnapGapOff = Mathf.Max(e.SnapGapOff, gap);
                else if (gap >= 0f)
                    e.GapOff = Mathf.Max(e.GapOff, gap);
                if (item != null && hand != null)
                    e.ItemOff = Mathf.Max(
                        e.ItemOff,
                        Vector3.Distance(
                            hand.transform.TransformPoint(local),
                            item.transform.position
                        )
                    );
                float depth = Mathf.Max(
                    standL - FootOverGround(footL),
                    standR - FootOverGround(footR)
                );
                if (landed)
                    e.Depth = Mathf.Max(e.Depth, depth);
                else
                    e.DepthPeak = Mathf.Max(e.DepthPeak, depth);
            }
            // The decay counts from the snap's last piece, or from the snap when it landed none.
            float since = Time.time - Mathf.Max(snapAt, AvatarPatches.BodyFacing.LastPieceAt);
            bool queued = AvatarPatches.BodyFacing.Pending.sqrMagnitude >= 1e-6f;
            // Re-taken while pieces keep landing, so it is the frame after the last of them.
            if (
                !queued
                && AvatarPatches.BodyFacing.LastPieceAt >= snapAt
                && AvatarPatches.BodyFacing.LastPieceAt != landedAt
            )
            {
                landedAt = AvatarPatches.BodyFacing.LastPieceAt;
                e.GapAt0 = gap;
                e.RootLanded = FlatDistance(StanceSampler.Root, e.Root0);
            }
            if (!queued && since >= 0.25f && float.IsNaN(e.GapAt025))
                e.GapAt025 = gap;
            if (!queued && since >= 0.5f && float.IsNaN(e.GapAt05))
                e.GapAt05 = gap;
            if (!queued && since >= 1f && float.IsNaN(e.GapAt10))
                e.GapAt10 = gap;
            yield return null;
        }
    }

    /// <summary>
    /// vr.315's manual part, the scripted head still: on a still stand, without and with an apple in hand, ten 0.05 m
    /// shifts with <c>CharacterRagdoll.MoveAllRigsInDirection</c> (CharacterRagdoll.cs:272, <c>MovePosition</c> on each
    /// part) and the item moved as <c>WarpPlayer</c> moves it (Character.cs:1909-1923), then the same with
    /// <c>rb.position</c> set directly (<c>vr.315-primitive</c>); on a 30 degree test slab (<see cref="TestSlope"/>),
    /// ten level shifts and ten along the ground's plane (<c>vr.315-slope-manual</c>: each foot's depth below its stand
    /// and the <c>avarageVelocity</c> spike); and an apple equipped from its hotbar slot
    /// (<c>CharacterItems.EquipSlot</c>, CharacterItems.cs:482) in the middle of ten shifts (<c>vr.315-equip-manual</c>:
    /// pieces per <c>Time.fixedTime</c>; the hold steps get their counter with the pivot). Each shift logs, for its five frames after, the hip's <c>rb.position</c> against its
    /// transform, the drawn root's and the view's travel, <c>avarageVelocity</c> and <see cref="RigDriver.ViewVelocity"/>,
    /// the item's offset from its hand and whether the body stays grounded.
    /// </summary>
    IEnumerator PivotProbeManual(Character c, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        ScriptHead(CaseHome(rig), LevelNow());
        var start = Feet(c);
        // Whatever exit the step takes, no apple stays in hand or in the hotbar for later steps.
        OnRestore(() =>
        {
            if (c == null)
                return;
            if (c.data.currentItem != null)
                c.refs.items.EquipSlot(Optionable<byte>.None);
            EmptyHotbar(c);
        });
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

        string slopeSummary;
        if (!TestSlope(start, forward, 30f, out var slope))
        {
            slopeSummary = "slope part skipped (something lies on the test slab)";
            notes.Add("vr.315-slope-manual: skipped, something lies on the 30 degree test slab");
        }
        else
        {
            float levelDepth = 0f;
            float slopedDepth = 0f;
            float levelSpike = 0f;
            float slopedSpike = 0f;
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
            slopeSummary = F(
                $"slope foot depth level {levelDepth:0.000} / sloped {slopedDepth:0.000} m, velocity spike level/sloped {levelSpike:0.00}/{slopedSpike:0.00} m/s"
            );
        }

        // The equip goes through a real slot, as the game's: the apple given into a hotbar slot and pocketed, then
        // EquipSlot halfway through the shifts. A world item equipped with no slot can never drop
        // (DoDropping needs currentSelectedSlot.IsSome, CharacterItems.cs:264).
        yield return WarpStand(c, start);
        int perFixed = 0;
        EmptyHotbar(c);
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        var slot = c.refs.items.currentSelectedSlot;
        if (!stepOk || slot.IsNone)
            notes.Add("vr.315-equip-manual: skipped, no apple in a hotbar slot");
        else
        {
            // Pocketed (EquipSlot None, CharacterItems.cs:482): the slot keeps the apple, the hands are empty.
            c.refs.items.EquipSlot(Optionable<byte>.None);
            yield return WaitFor(() => HeldItem() == null, 2f);
            var reads = new List<ShiftRead>();
            yield return Shifts(
                c,
                "equip",
                false,
                level,
                () => c.refs.items.EquipSlot(slot),
                reads,
                k => perFixed = k
            );
            StanceJudges.Judge(
                "vr.315-equip-manual",
                true,
                F(
                    $"an EquipSlot in the middle of ten shifts: at most {perFixed} pieces per fixedTime (the real-pivot part counts the hold steps)"
                ),
                "record only",
                fails,
                notes
            );
            yield return WaitFor(() => HeldItem() != null, 2f);
        }
        yield return DropHeld();

        string summary = F(
            $"MovePosition residual {move:0.000} m/s (baseline {baseline:0.000}) vs rb.position {set:0.000}; {slopeSummary}; equip pieces/hold steps per fixedTime {perFixed}/-"
        );
        Plugin.Log.LogInfo("[selftest] vr.315 summary: " + summary);
    }

    /// <summary>
    /// Ten shifts of <paramref name="delta"/>, each right after a physics step as <c>WarpPlayer</c> moves the body
    /// (Character.cs:1909-1923): with <c>MovePosition</c> (<c>MoveAllRigsInDirection</c>) or <c>rb.position</c> set
    /// directly, the held item with it; <paramref name="equip"/>, when given, runs after the fifth. Five frames
    /// read after each; <paramref name="perFixed"/> gets the most shifts one <c>Time.fixedTime</c> took.
    /// </summary>
    static IEnumerator Shifts(
        Character c,
        string label,
        bool direct,
        Func<Vector3> delta,
        Action equip,
        List<ShiftRead> reads,
        Action<int> perFixed
    )
    {
        yield return StillStand(c, 3f);
        var rig = VRRig.Instance;
        var driver = AvatarPoseDriver.Of(c);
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
            if (i == 4)
                equip?.Invoke();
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
                if (driver != null && driver.HeldItemGap >= 0f)
                    r.Gap = Mathf.Max(r.Gap, driver.HeldItemGap);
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
                    $"[selftest] vr.315 {label} shift {i + 1}: hip rb.position {r.HipOff:0.0000} m off its transform, drawn root {r.Root:0.000} m, view {r.View:0.000} m, avarageVelocity {r.Residual:0.000} m/s (peak {r.Spike:0.000}), ViewVelocity {RigDriver.ViewVelocity(c).magnitude:0.000} m/s, item {r.ItemOff:0.000} m off its hand ({r.Gap:0.000} m off its controller-held pose), feet {r.Depth:0.000} m below their stand, grounded {grounded}"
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
