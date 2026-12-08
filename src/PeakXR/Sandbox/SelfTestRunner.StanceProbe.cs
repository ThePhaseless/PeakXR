using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Framework;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// The #169 M0 probes: <c>vr.314-idle-eyes</c> records the eye model per idle, which picks the fixed VR idle, in a
/// <c>[selftest] vr.314 summary:</c> line; <c>vr.315-pivot-probe</c> is the real-pivot probe, which drives the product
/// pivot through snaps and asserts (<c>I15@vr.315-pivot-probe</c>, <c>vr.315-slope</c>, <c>vr.315-equip-once</c>) and
/// records <c>vr.315-noise-floor</c>. Their record-only keys are in <see cref="StanceJudges.RecordOnlyByDesign"/>.
/// </summary>
internal sealed partial class SelfTestRunner
{
    // ---------------------------------------------------------------- vr.314

    static AccessTools.FieldRef<CharacterAnimations, int> idleIndex;

    /// <summary>
    /// <c>vr.314-idle-eyes</c> (#169 M0, record only): the eye model per idle, which picks the fixed VR idle.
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
    /// same (#169 M0 run). With <paramref name="peerShot"/> (an MP run) the apple comes from the master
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

    /// <summary>
    /// <c>vr.315-pivot-probe</c>: the scripted head still at the case's home pose, a still stand, then the real-pivot
    /// snaps (<see cref="PivotProbeReal"/>, #169 M7), which drive the product pivot and assert. On every exit the step
    /// empties the hands and the hotbar and warps the body back to where it started.
    /// </summary>
    IEnumerator PivotProbeStep()
    {
        Character c = null;
        yield return CaseSetup(x => c = x, needRoomScale: false);
        if (c == null)
            yield break;
        var fails = new List<string>();
        var notes = new List<string>();
        var rig = VRRig.Instance;
        ScriptHead(CaseHome(rig), LevelNow());
        var probeStart = Feet(c);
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
                SandboxActions.Warp(c, probeStart + (c.Center - Feet(c)));
        });
        yield return StillStand(c, 3f);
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

        /// <summary>Each foot's height over the ground under it as the snap began, and on the last judged frame.</summary>
        public float StandL;
        public float StandR;
        public float OverL;
        public float OverR;

        /// <summary>Each foot's greatest height over the ground in the judged window (the hop, #195), and the hip
        /// body's up axis (world x, z) as the snap began and on the last judged frame: a pelvis that rolls to the
        /// slope shows here.</summary>
        public float PeakL;
        public float PeakR;
        public Vector2 HipUp0;
        public Vector2 HipUp;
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
    /// vr.315's real-pivot part (#169 M7): snaps of 30, 90 and 180 degrees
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
    /// last piece, the #169 M0 decision's threshold; the peak during the pieces a note) and
    /// <c>vr.315-equip-once</c> through the equip (at most one piece and one hold step per <c>Time.fixedTime</c>).
    /// The step's restores (<see cref="PivotProbeStep"/>) put the apple and the stand back.
    /// </summary>
    IEnumerator PivotProbeReal(Character c, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        // The level, item and equip cases share this stand (a 14.2 degree face read slope effects as I5, I15, I17).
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

        // The slab stands on the segment's home spot, not where the earlier cases left the body (one run stood 1 m
        // from the previous one).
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

    /// <summary>One condition's snaps of 30, 90 and 180 degrees (then 15 and 20 on the slope) with the head still, each read for a second;
    /// the slope's I5 only up to 90, a player's largest snap.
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
        // The slab also takes the two smallest snap settings, after the others so their facings stay comparable
        // across runs (#195: the legs' pose starts at 15 degrees).
        foreach (
            float degrees in slope ? new[] { 30f, 90f, 180f, 15f, 20f } : new[] { 30f, 90f, 180f }
        )
        {
            string at = F($"{label}, snap {degrees:0}");
            // The hold's 1 s cooldown after the warp's gate.
            yield return WaitFor(() => Time.time - c.timeLastWarped >= 2.2f, 3f);
            var item = HeldItem();
            var hand = HoldingHand(c);
            var watch = new SnapWatch();
            // The lower foot over the slab as this snap begins: a standing foot's height there, fresh each snap so a
            // sink across snaps still reads.
            float standing = Mathf.Min(FootOverGround(footL), FootOverGround(footR));
            StartCoroutine(
                WatchSnap(c, item, hand, footL, footR, watch, slope ? standing : float.NaN)
            );
            var w = StanceSampler.Open();
            // The level and item snap 90 trace every physics step for its second: the bend against the lean offset
            // and the feet through the pieces (the sent head without P and the 0.122 m foot lift).
            if ((degrees == 90f && equip == null) || slope || (equip != null && degrees >= 180f))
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
                    $"[selftest] vr.315 real {at}: {w.Pieces} pieces ({w.PieceTravel:0.000} m), drawn root {w.RootMost:0.000} m, {w.RootOffPieces:0.000} m off the pieces, ledger dropped {w.Dropped:0.000} m, {w.LedgeRefusals} ledge and {w.SweepRefusals} sweep refusals, {w.HoldSteps} hold steps, repeats {w.PieceRepeats} pieces / {w.HoldRepeats} hold steps, item {watch.GapOff:0.000} m off its controller-held pose ({watch.SnapGapOff:0.000} m before {SnapItemGrace:0.00} s after the last piece; {watch.GapAt025:0.000} / {watch.GapAt05:0.000} / {watch.GapAt10:0.000} m at 0.25 / 0.5 / 1 s after it), {watch.ItemOff:0.000} m off its hand, feet {watch.Depth:0.000} m below their stand ({watch.DepthPeak:0.000} m during the pieces; over the ground L {watch.StandL:0.000} R {watch.StandR:0.000} m before, L {watch.OverL:0.000} R {watch.OverR:0.000} m after, peak L {watch.PeakL:0.000} R {watch.PeakR:0.000} m; hip up ({watch.HipUp0.x:0.000},{watch.HipUp0.y:0.000}) before, ({watch.HipUp.x:0.000},{watch.HipUp.y:0.000}) after), queued {AvatarPatches.BodyFacing.Pending.magnitude:0.000} m; without the welded item the root is {w.RootOffPiecesBare:0.000} m off the pieces (the item's shift of the root {LevelOf(w.ItemShift0):0.000} m at the open, {LevelOf(w.ItemShiftEnd):0.000} m on the judged frame, {LevelOf(w.ItemShiftEnd - w.ItemShift0):0.000} m apart; {w.ItemMassEnd:0.000} kg welded then)"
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
            // #264: an equip that lands during the window is judged on the root less the welded item, the body's parts
            // alone (RigDriver.ViewRoot, RigDriver.cs:2585-2590): the 5 kg item arriving on the hand moved the view
            // root 0.011 m by its own mass while the parts kept to the pieces (0.002 m). An item welded from the open
            // turns with the body and stays in the root (the apple's snaps read 0.000-0.004 m with it, 0.009-0.024 m
            // without).
            float offPieces = equipped ? w.RootOffPiecesBare : w.RootOffPieces;
            string rootText = equipped
                ? F(
                    $"the drawn root without the equipped item {w.RootOffPiecesBare:0.000} m off {w.Pieces} pieces ({w.RootOffPieces:0.000} m with it, {w.ItemMassEnd:0.000} kg)"
                )
                : F($"the drawn root {w.RootOffPieces:0.000} m off {w.Pieces} pieces");
            StanceJudges.Judge(
                "I15@vr.315-pivot-probe",
                offPieces <= StanceJudges.I15OffPieces
                    && w.Dropped < 0.01f
                    && (degrees < 180f || w.RootMost <= StanceJudges.I15HalfTurn)
                    && (!hasItem || (gapSeen ? watch.GapOff <= 0.02f : watch.ItemOff <= 0.02f)),
                F(
                    $"{at}: {rootText}, moved {w.RootMost:0.000} m, the ledger dropped {w.Dropped:0.000} m{itemText}"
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
            // A player's snap stops at 90 (Comfort.SnapTurnAngle), so the slope's 180 stays a test-only case (#195).
            if (slope && degrees <= 90f)
            {
                // I5 on the slope (#195): the game's own stand on a cross slope leaves the downhill foot hovering,
                // so the lift is read over both where the foot stood and where it comes to rest: the hop.
                float restL = FootOverGround(footL);
                float restR = FootOverGround(footR);
                float hop = Mathf.Max(
                    watch.PeakL - Mathf.Max(watch.StandL, restL),
                    watch.PeakR - Mathf.Max(watch.StandR, restR)
                );
                StanceJudges.Judge(
                    "I5@vr.315-pivot-probe",
                    w.Pushes == 0 && hop < 0.02f,
                    F(
                        $"{at}: {w.Pushes} pushes, a foot hopped {hop:0.000} m over its stand and its rest (over the ground L {watch.StandL:0.000} R {watch.StandR:0.000} m before, peak L {watch.PeakL:0.000} R {watch.PeakR:0.000} m, at rest L {restL:0.000} R {restR:0.000} m)"
                    ),
                    "0 pushes, 0.02 m",
                    fails,
                    notes,
                    w
                );
            }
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
                $"{label}, the head still, three 1 s windows (max / mean): I15 root off the pieces {MaxMean(windows, w => w.RootOffPieces)} m, per frame against the drawn pieces {MaxMean(windows, w => w.RootOffPiecesMost)} m, I17 debt jump {MaxMean(windows, w => Mathf.Max(w.DebtJumpTurn, w.DebtJumpOther))} m, I1 view step {MaxMean(windows, w => w.ViewStepMost)} m, I1-height gap {MaxMean(windows, w => w.HeightGapMost)} m, I1-height excess {MaxMean(windows, w => w.HeightExcessMost)} m, I3 eyes {MaxMean(windows, w => w.EyesOffMost)} m, {judged} judged frames, fps {MaxMean(windows, w => w.Fps, "0")} (longest frame {MaxMean(windows, w => w.FrameMost * 1000f, "0.0")} ms)"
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
        SnapWatch e,
        float floor = float.NaN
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
        e.StandL = standL;
        e.StandR = standR;
        e.PeakL = standL;
        e.PeakR = standR;
        e.HipUp0 = e.HipUp = HipUp(c);
        // On a slope one foot may hover as the snap begins and stand after it: the depth is then read against the
        // standing foot's height (floor), not the hover it left.
        if (!float.IsNaN(floor))
            standL = standR = floor;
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
                e.OverL = FootOverGround(footL);
                e.OverR = FootOverGround(footR);
                e.PeakL = Mathf.Max(e.PeakL, e.OverL);
                e.PeakR = Mathf.Max(e.PeakR, e.OverR);
                e.HipUp = HipUp(c);
                float depth = Mathf.Max(standL - e.OverL, standR - e.OverR);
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

    /// <summary>The hand bone holding the current item, null with none.</summary>
    static Bodypart HoldingHand(Character c) =>
        c.data.currentItem != null
        && c.refs.ragdoll.partDict.TryGetValue(
            LocalHold.ItemInLeftHand ? BodypartType.Hand_L : BodypartType.Hand_R,
            out var hand
        )
            ? hand
            : null;

    /// <summary>The hip body's up axis, level part (world x, z): zero for an upright pelvis.</summary>
    static Vector2 HipUp(Character c)
    {
        var hip = c != null && c.refs.hip != null ? c.refs.hip.Rig : null;
        if (hip == null)
            return Vector2.zero;
        var up = hip.rotation * Vector3.up;
        return new Vector2(up.x, up.z);
    }

    /// <summary>A foot bone's height over the ground straight under it, 0 without one.</summary>
    static float FootOverGround(Bodypart foot)
    {
        if (foot == null)
            return 0f;
        var at = foot.transform.position;
        float ground = GroundY(at);
        return float.IsNaN(ground) ? 0f : at.y - ground;
    }
}
