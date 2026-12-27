using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.Rig;
using PeakXR.UI.Passport;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.504-hold-sweep</c>: every holdable item of the game's <c>ItemDatabase</c>, held in the right hand and then the
/// left at one neutral controller pose, judged on how it sits in the drawn hand (Core <see cref="HoldSweep"/>):
/// levitation, the forearm inside it, a stick across the fist, the item off its controller, the ragdoll hand off its
/// controller and the second grip. The game's own hold is the baseline, so an item the game itself holds off its hand
/// is listed as such, not failed. A hold that lifts its holder off the ground fails the step (#230).
/// docs/research/hold-points.md predicts what it finds.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The weld moves to a new hand once the equip's attach settles (AvatarPoseDriver.AttachSettle).</summary>
    const float SweepSettle = 0.5f;

    /// <summary>Seconds past the settle a hand gets to land on its grip with the item on its pose before it is read
    /// anyway (vr.244's hands landed within 0.03 s in run 21).</summary>
    const float SweepLand = 2f;

    /// <summary>Seconds past the settle a stick's main line gets to finish its walk (ItemHoldInfo.MainWalk: FireWood's
    /// 11.7 ms at about 1 ms a frame is some 12 frames).</summary>
    const float SweepWalkWait = 3f;

    /// <summary>Seconds one item may take, give to release, before the sweep records it and moves on.</summary>
    const float SweepItemBudget = 15f;

    /// <summary>Seconds the step may take per item in the database, shots and releases included.</summary>
    internal const float SweepPerItem = 9f;

    /// <summary>How many of the worst items the step's verdict names.</summary>
    const int SweepWorst = 12;

    /// <summary>Of the forearm from the elbow, the share judged for the item inside it: the last fifth is where the
    /// palm closes and a handle already passes the wrist.</summary>
    const float SweepForearmShare = 0.8f;

    /// <summary>The forearm's radius where the ragdoll gives no capsule: the scout's drawn forearm (hold-points.md).</summary>
    const float SweepForearmFallback = 0.1f;

    /// <summary>Hold only these items: the next argument is a comma-separated list of item names as the shots spell
    /// them (<see cref="SweepFileName"/>: <c>Cursed-Skull,Airplane-Food</c>). For a quick run on a few items. A name that
    /// matches no item fails the step (<see cref="SweepUnmatched"/>).</summary>
    const string SweepItemsFlag = "-peakxr-sweep-items";

    struct SweepHold
    {
        public HoldReading R;
        public HoldSweepVerdict V;
        public string Brief;

        /// <summary>Why some reading of a drawn-surface table item fell back on the colliders this frame, or null.</summary>
        public string Fallback;
    }

    /// <summary>What asked for the held item's use during one hold, read every input frame while
    /// <see cref="SelfTestInputPatch.BlockUse"/> keeps it from the game.</summary>
    struct SweepGesture
    {
        public bool Mouth;
        public bool Face;
        public bool Other;
        public bool Trigger;
        public bool MouthZone;
        public bool FaceZone;
        public bool BodyZone;
        public bool FaceBox;
        public bool BodyBox;
        public float MouthGap;
        public float FaceGap;
        public float EyeHand;
        public float EyeItem;

        /// <summary>Seconds the holder has been off the ground, and the longest such run during the hold.</summary>
        public float AirRun;
        public float AirMax;

        public readonly bool Any => Mouth || Face || Other || Trigger;

        /// <summary>A rest here would start the use: the item in its zone and the hand where the route needs it
        /// (<see cref="HeadUseReach"/> at the mouth and face, <see cref="HeldGestures.HandAtBody"/> for the press).</summary>
        public readonly bool InZone => MouthZone || FaceZone || BodyZone;

        /// <summary>The item's drawn box stood in a use zone, wherever the hand was (#229).</summary>
        public readonly bool BoxZone => MouthGap <= SweepMouthRadius || FaceBox || BodyBox;

        /// <summary>The zones a rest would start from, or with <paramref name="box"/> those the drawn box reached.</summary>
        public readonly string Zones(bool box) =>
            F(
                    $"{((box ? MouthGap <= SweepMouthRadius : MouthZone) ? $"mouth (gap {MouthGap:0.000} m of {SweepMouthRadius:0.00})" : "")}{((box ? FaceBox : FaceZone) ? $" face ({FaceGap:0.000} m from the spot)" : "")}{((box ? BodyBox : BodyZone) ? " body" : "")}, hand {EyeHand:0.000} m from the eyes"
                )
                .Trim();

        public readonly string Text =>
            F(
                $"{(Mouth ? "mouth " : "")}{(Face ? "face " : "")}{(Other ? "body or bugle " : "")}{(Trigger ? "trigger " : "")}(least mouth gap {MouthGap:0.000} m, face spot {FaceGap:0.000} m; eye to hand {EyeHand:0.000} m, eye to item {EyeItem:0.000} m)"
            );
    }

    /// <summary>The eat zone's radius (interact.physical's <c>Mouth</c>, <see cref="MouthGesture.Radius"/>'s default).</summary>
    const float SweepMouthRadius = 0.12f;

    /// <summary>Most the body may stand off the head before an item is given, metres: past it the rig is recentred,
    /// as a body pushed off its head (a pack given onto the ground before the hips did it by 0.08 m in run 2) leaves
    /// the next items 0.04-0.09 m off their controller pose.</summary>
    const float SweepHeadOffBody = 0.03f;

    /// <summary>How far the body may move during an item before its hold is void, and how far it may stand from
    /// where the sweep started before it is warped back, metres.</summary>
    const float SweepHomeRadius = 0.5f;

    /// <summary>Seconds off the ground that void a hold: a Glider lifted by its give rose 0.4-0.5 m in 0.3 s and then
    /// glided (#230).</summary>
    const float SweepAirborne = 0.2f;

    /// <summary>
    /// Takes the held item out of the game while it is still in the hand, never through a drop: a dropped item can act
    /// (in run 3 a MagicBeanVine stood before the hands and held the next items back, probably from the dropped
    /// MagicBean) and lies where it pushes the body.
    /// <see cref="ReleaseHeld"/> when that leaves it in hand.
    /// </summary>
    IEnumerator SweepRelease(Character c)
    {
        var held = HeldItem();
        heldReleaseNote = "";
        if (held != null)
        {
            var view = held.GetComponent<PhotonView>();
            if (view != null && (view.IsMine || PhotonNetwork.IsMasterClient))
                PhotonNetwork.Destroy(held.gameObject);
            yield return WaitFor(() => HeldItem() == null, 2f);
        }
        if (HeldItem() != null)
        {
            yield return ReleaseHeld();
            yield break;
        }
        heldReleased = true;
        EmptyHotbar(c);
    }

    static SweepGesture sweepGesture;

    /// <summary>The sweep is reading holds: other steps that keep the use from the game (vr.12's food reach) write no
    /// vr.504 traces.</summary>
    static bool sweepSampling;
    static int sweepGestureKey = -1;
    static int sweepGestureLogged;

    static void SweepGestureReset()
    {
        sweepGesture = new SweepGesture
        {
            MouthGap = float.PositiveInfinity,
            FaceGap = float.PositiveInfinity,
            EyeHand = float.PositiveInfinity,
            EyeItem = float.PositiveInfinity,
        };
        sweepGestureKey = -1;
    }

    /// <summary>
    /// One input frame of the sweep, after every gesture wrote its request and before the block clears it: which route
    /// asks for the held item's use and from how far, in real metres. One <c>[selftest] vr.504 trace</c> line when
    /// that changes and every 30th frame, so a use that starts from the resting hold shows its distances (#221).
    /// </summary>
    internal static void SweepGestureSample(CharacterInput input)
    {
        if (!sweepSampling)
            return;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var item = c != null ? c.data.currentItem : null;
        if (item == null || rig == null || rig.Head == null)
            return;
        bool left = LocalHold.ItemInLeftHand;
        var hand = rig.Hand(left);
        if (hand == null)
            return;
        var eye = rig.Head.position;
        float eyeHand = RealScale.Real(Vector3.Distance(hand.position, eye));
        float eyeItem = RealScale.Real(
            Vector3.Distance(HeldItemPoints.Nearest(item, hand, left, eye), eye)
        );
        float eyeBody = RealScale.Real(Vector3.Distance(item.Center(), eye));
        float mouthGap = ItemGestures.AtMouth(item)
            ? HeldGestures.OwnMouthGap(hand, left, HeldGestures.OwnMouth(rig.Head))
            : float.PositiveInfinity;
        bool mouth = PhysicalInteraction.PrimaryAtMouth;
        bool face = HeldGestures.AtFace;
        bool other = GestureRequests.PrimaryHeld && !face;
        bool trigger = PhysicalInteraction.PrimaryDown;
        var use = ItemGestures.UseOf(item);
        // The read's own reach: an edge-held book's runs to its middle, beside or in front of the hand. The eat's:
        // big food goes by its edge (#258).
        float handEyes =
            use == UseGesture.Read
                ? HeldGestures.ReadHandToEyes(rig, left, item)
                : HeldGestures.EatHandToEyes(
                    rig,
                    hand,
                    left,
                    item,
                    HeldGestures.OwnMouth(rig.Head)
                );
        bool reach = HeadUseReach.HandReaches(use, handEyes, false);
        sweepGesture.Mouth |= mouth;
        sweepGesture.Face |= face;
        sweepGesture.Other |= other;
        sweepGesture.Trigger |= trigger;
        sweepGesture.MouthZone |= mouthGap <= SweepMouthRadius && reach;
        sweepGesture.FaceZone |= HeldGestures.FaceContact && reach;
        sweepGesture.BodyZone |= HeldGestures.AtBody && HeldGestures.HandAtBody;
        sweepGesture.FaceBox |= HeldGestures.FaceContact;
        sweepGesture.BodyBox |= HeldGestures.AtBody;
        sweepGesture.MouthGap = Mathf.Min(sweepGesture.MouthGap, mouthGap);
        sweepGesture.FaceGap = Mathf.Min(sweepGesture.FaceGap, HeldGestures.FaceDistance);
        sweepGesture.EyeHand = Mathf.Min(sweepGesture.EyeHand, eyeHand);
        sweepGesture.EyeItem = Mathf.Min(sweepGesture.EyeItem, eyeItem);
        sweepGesture.AirRun = c.data.isGrounded ? 0f : sweepGesture.AirRun + Time.unscaledDeltaTime;
        sweepGesture.AirMax = Mathf.Max(sweepGesture.AirMax, sweepGesture.AirRun);
        int key =
            (mouth ? 1 : 0)
            | (face ? 2 : 0)
            | (other ? 4 : 0)
            | (trigger ? 8 : 0)
            | (HeldGestures.FaceContact ? 16 : 0)
            | (HeldGestures.AtBody ? 32 : 0)
            | (input.usePrimaryIsPressed ? 64 : 0)
            | (left ? 128 : 0)
            | (item.GetInstanceID() << 8);
        if (key == sweepGestureKey && Time.frameCount - sweepGestureLogged < 30)
            return;
        sweepGestureKey = key;
        sweepGestureLogged = Time.frameCount;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.504 trace f{Time.frameCount} {item.name} {(left ? "left" : "right")} {ItemGestures.Use}: eye to hand {eyeHand:0.000} m, to the drawn item {eyeItem:0.000}, to the physics item {eyeBody:0.000}; mouth gap {mouthGap:0.000} (at mouth {mouth}); face spot {HeldGestures.FaceDistance:0.000} of reach {HeldGestures.FaceReach:0.000} (contact {HeldGestures.FaceContact}, dwell {HeldGestures.FaceDwellFraction:0.00}, on {face}); body gap {HeldGestures.BodyGap:0.000} (contact {HeldGestures.AtBody}, other request {other}); hand {handEyes:0.000} m (reaches {reach}); trigger {trigger}; use pressed {input.usePrimaryIsPressed} (blocked), cast {item.castProgress:0.00}; rig x{RealScale.Of:0.000}"
            )
        );
    }

    struct SweepRow
    {
        public string Item;
        public SweepHold Right;
        public SweepHold Left;
        public bool HasLeft;
        public float Score => HasLeft ? Mathf.Max(Right.V.Score, Left.V.Score) : Right.V.Score;
        public string Lead => HasLeft && Left.V.Score > Right.V.Score ? Left.V.Lead : Right.V.Lead;
        public HoldClass Class =>
            HasLeft && Left.V.Class > Right.V.Class ? Left.V.Class : Right.V.Class;
    }

    /// <summary>vr.504: named left planes that broke a rule the rule's own planes keep.</summary>
    readonly List<string> sweepNamedProblems = new();

    /// <summary>vr.504: moved grips (GripMove) the forearm guard refused, so the game's grip stays.</summary>
    readonly List<string> sweepDroppedGrips = new();

    /// <summary>vr.504: items whose left hold mirrors across another plane at the drawn size than at game size.</summary>
    readonly List<string> sweepPlaneMismatch = new();

    /// <summary>vr.504: items whose drawn-surface table entry does not match the game (ItemHoldInfo.SurfaceMismatch).</summary>
    readonly List<string> sweepSurfaceMismatch = new();

    /// <summary>vr.504: holds of table items where some reading fell back on the colliders (listed, not failed).</summary>
    readonly List<string> sweepSurfaceFallbacks = new();

    IEnumerator HoldSweepStep()
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        if (!VRSession.Active || driver == null)
        {
            stepSkip = "flat play or no pose driver";
            yield break;
        }
        if (!AvatarConfig.Instance.RetargetItems)
        {
            stepSkip = "Avatar.RetargetItems off: the game's own hold, not PeakXR's";
            yield break;
        }
        // One neutral pose for every item: each fist low before the chest on its own side, the fingers ahead and the
        // thumb up, so the grip's tube stands upright, within the arm's reach (no weld shift, vr.352).
        HeadFrame(out var head, out var forward, out var right);
        var turn = HandLook(forward, Vector3.up);
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            HoldTurn(left, turn);
            yield return MoveTrack(
                left,
                head + forward * 0.35f + Vector3.down * 0.35f + right * (left ? -0.18f : 0.18f),
                0.4f
            );
        }
        yield return Wait(0.5f);
        // The body's stance under the head moves both elbows and so every forearm depth (#221): read it once. The
        // offsets are level world vectors, the heading tracking space: turned into the world by the rig first.
        var stanceRig = VRRig.Instance;
        if (stanceRig != null)
        {
            var worldForward = Flat(stanceRig.Origin.TransformDirection(forward));
            var worldRight = Flat(stanceRig.Origin.TransformDirection(right));
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] vr.504 stance: lean-offset f{Vector3.Dot(Rig.RigDriver.LeanOffset, worldForward):0.000} r{Vector3.Dot(Rig.RigDriver.LeanOffset, worldRight):0.000}, body-view f{Vector3.Dot(Rig.RigDriver.BodyFromView, worldForward):0.000} r{Vector3.Dot(Rig.RigDriver.BodyFromView, worldRight):0.000}, head off body {Locomotion.LocomotionInput.HeadOffBody:0.000} m"
                )
            );
        }

        var rows = new List<SweepRow>();
        var lost = new List<string>();
        var skipped = new List<string>();
        var atRest = new List<string>();
        var inZone = new List<string>();
        var outOfReach = new List<string>();
        var offGround = new List<string>();
        string died = null;
        var home = c.Center;
        bool recentreHelps = true;
        var only = SweepOnly();
        string unmatched = SweepUnmatched(only);
        var viewWatch = new SweepViewWatch();
        StartCoroutine(WatchSweepView(viewWatch));
        OnRestore(() => viewWatch.On = false);
        // Nothing the resting hold asks for reaches the game; what asked is read and listed (atRest).
        SelfTestInputPatch.BlockUse = true;
        sweepSampling = true;
        ItemHoldInfo.LogDrawnPlanes = true;
        // Every item fitted and timed here, also those an earlier step fitted.
        ItemHoldInfo.ForgetFits();
        (ItemHoldInfo.FitCount, ItemHoldInfo.FitMilliseconds, ItemHoldInfo.FitMillisecondsMax) = (
            0,
            0f,
            0f
        );
        sweepNamedProblems.Clear();
        sweepDroppedGrips.Clear();
        sweepPlaneMismatch.Clear();
        sweepSurfaceMismatch.Clear();
        sweepSurfaceFallbacks.Clear();
        var info = new ItemHoldInfo();
        var components = new HashSet<string>(StringComparer.Ordinal);
        var all = new List<Item>(SandboxActions.Items);
        foreach (var prefab in all)
        {
            if (prefab != null && only != null && !only.Contains(SweepFileName(prefab.name)))
                continue;
            string why = SweepSkip(prefab, components);
            if (why != null)
            {
                skipped.Add($"{prefab.name} ({why})");
                continue;
            }
            string itemName = prefab.name;
            viewWatch.Item = itemName;
            // Once a recentre has not brought the body back, no more are tried: each costs four seconds.
            if (recentreHelps && Locomotion.LocomotionInput.HeadOffBody > SweepHeadOffBody)
            {
                float was = Locomotion.LocomotionInput.HeadOffBody;
                yield return SettleRecenter(VRRig.Instance);
                recentreHelps = Locomotion.LocomotionInput.HeadOffBody <= SweepHeadOffBody;
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.504 recentred before {itemName}: head off body {was:0.000} -> {Locomotion.LocomotionInput.HeadOffBody:0.000} m"
                    )
                );
            }
            yield return Guard(
                SweepItem(
                    c,
                    driver,
                    prefab,
                    info,
                    rows,
                    lost,
                    skipped,
                    atRest,
                    inZone,
                    outOfReach,
                    offGround
                ),
                Now + SweepItemBudget,
                e => lost.Add($"{itemName}: {(e == null ? "over its time" : e.Message)}")
            );
            if (HeldItem() != null)
                yield return Guard(SweepRelease(c), Now + 5f, _ => { });
            // Thrown or pushed away (the holder flew 55 m during the EggRaven's left hold in run 3, cause not found;
            // the Checkpoint Flag's left hold throws it 2 m): back to where the sweep stands, so the next items are
            // read on a still body.
            if (c != null && Vector3.Distance(c.Center, home) > SweepHomeRadius)
            {
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.504 body {Vector3.Distance(c.Center, home):0.0} m from its place after {itemName}: warped back"
                    )
                );
                yield return SettleWarp(c, home);
                yield return SettleRecenter(VRRig.Instance);
                recentreHelps = true;
            }
            // A dead or downed holder holds nothing: every later reading would be of an item lying far away.
            if (c == null || c.data.dead || c.data.passedOut || c.data.fullyPassedOut)
            {
                died = itemName;
                break;
            }
        }
        SelfTestInputPatch.BlockUse = false;
        sweepSampling = false;
        ItemHoldInfo.LogDrawnPlanes = false;
        FreeTurn(true);
        FreeTurn(false);

        rows.Sort((a, b) => b.Score.CompareTo(a.Score));
        int fail = 0,
            game = 0;
        var worst = new List<string>();
        // The player's handedness must not change how an item sits: the left hold mirrors the right.
        var unlike = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            string differs = row.HasLeft ? HoldSweep.Unlike(row.Right.R, row.Left.R) : null;
            if (differs != null)
                unlike.Add($"{row.Item}: {differs}");
            fail += row.Class == HoldClass.Fail ? 1 : 0;
            game += row.Class == HoldClass.Game ? 1 : 0;
            string line = F(
                $"{row.Item} {row.Class} score {row.Score:0.0} ({row.Lead}): R {row.Right.Brief}{(row.HasLeft ? " | L " + row.Left.Brief : "")}"
            );
            Plugin.Log.LogInfo(F($"[selftest] vr.504 rank {i + 1}: {line}"));
            if (row.Class == HoldClass.Fail && worst.Count < SweepWorst)
                worst.Add(line);
        }
        Plugin.Log.LogInfo(
            "[selftest] vr.504 not held: "
                + (skipped.Count > 0 ? string.Join("; ", skipped) : "none")
        );
        Plugin.Log.LogInfo(
            "[selftest] vr.504 use asked for at rest: "
                + (atRest.Count > 0 ? string.Join("; ", atRest) : "none")
        );
        // Not a failure: a rest here would start the use, so a hand that moves once and rests here again starts it.
        // Big food measured by its edge (#258) lands here from the chest-high hold: its edge at the lips decides.
        Plugin.Log.LogInfo(
            F($"[selftest] vr.504 in a use zone at rest ({inZone.Count}): ")
                + (inZone.Count > 0 ? string.Join("; ", inZone) : "none")
        );
        // Listed, not failed: the #229 holds, the drawn box in a zone from a hand the hand rule stops.
        Plugin.Log.LogInfo(
            F($"[selftest] vr.504 box in a use zone, hand out of reach ({outOfReach.Count}): ")
                + (outOfReach.Count > 0 ? string.Join("; ", outOfReach) : "none")
        );
        Plugin.Log.LogInfo(
            F($"[selftest] vr.504 off the ground ({offGround.Count}): ")
                + (offGround.Count > 0 ? string.Join("; ", offGround) : "none")
        );
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.504 left-hold fits: {ItemHoldInfo.FitCount}, {ItemHoldInfo.FitMilliseconds:0.0} ms in all, longest {ItemHoldInfo.FitMillisecondsMax:0.00} ms ({ItemHoldInfo.FitLongest})"
            )
        );
        // A fit or walk slice over budget is timed again three times on a fresh copy at rest: a one-off stall in a
        // single step (the first walk's JIT, a preempted frame) lands on a different item each run (#221).
        var retimed = new List<string>();
        var overMedian = new List<string>();
        foreach (var (slow, first) in new List<(string, float)>(ItemHoldInfo.OverBudgetItems))
        {
            var prefab = FindItem(all, slow);
            var world =
                prefab != null && string.Equals(prefab.name, slow, StringComparison.Ordinal)
                    ? SpawnTestItem(prefab.name, HandSpot(false))
                    : null;
            var at = new float[3];
            for (int n = 0; n < at.Length; n++)
            {
                yield return WaitFor(() => world == null || info.Bind(world) && info.FitReady, 2f);
                at[n] = world != null && info.Bind(world) ? info.Retime() : float.NaN;
                yield return null;
            }
            // The first reading stays next to the median, so a cold cost that creeps up stays visible.
            string reading = F(
                $"{slow} first {first:0.00} ms, median {HoldSweep.Median(at[0], at[1], at[2]):0.00} ms ({at[0]:0.00}, {at[1]:0.00}, {at[2]:0.00})"
            );
            retimed.Add(reading);
            if (HoldSweep.RetimedOverBudget(at[0], at[1], at[2]))
                overMedian.Add(reading);
            Discard(world);
        }
        Plugin.Log.LogInfo(
            F($"[selftest] vr.504 over budget, timed again ({retimed.Count}): ")
                + (retimed.Count > 0 ? string.Join("; ", retimed) : "none")
        );
        viewWatch.On = false;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.504 view step: largest {viewWatch.Most:0.0000} m in a frame (at {viewWatch.MostItem ?? "none"}), {viewWatch.Over} frames over {StanceJudges.I1FrameStep:0.0000} m; logged, not judged: vr.319's I1 judges a standing equip's step"
            )
        );
        Plugin.Log.LogInfo(
            F($"[selftest] vr.504 left hold unlike the right ({unlike.Count}): ")
                + (unlike.Count > 0 ? string.Join("; ", unlike) : "none")
        );
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.504 drawn surface table does not match ({sweepSurfaceMismatch.Count}): "
            ) + (sweepSurfaceMismatch.Count > 0 ? string.Join("; ", sweepSurfaceMismatch) : "none")
        );
        // A note, never a failure: a part with no spheres showed while held, so that frame read the colliders (#261).
        Plugin.Log.LogInfo(
            F(
                $"[selftest] vr.504 note: table items read on the colliders this frame ({sweepSurfaceFallbacks.Count}): "
            )
                + (
                    sweepSurfaceFallbacks.Count > 0
                        ? string.Join("; ", sweepSurfaceFallbacks)
                        : "none"
                )
        );
        Plugin.Settings.TryGetEntry<float>("Interaction", "HeldItemScale", out var drawn);
        string tally = F(
            $"at held-item scale x{(drawn != null ? drawn.Value : AvatarConfig.DefaultHeldItemScale):0.00}: {rows.Count} items held: {fail} fail, {game} as the game itself holds them (off the hand, across the fist or into the forearm), {rows.Count - fail - game} ok; {skipped.Count} not held (see the 'not held' line), {lost.Count} lost, {atRest.Count} hold(s) asked for the item's use at rest (see the 'use asked for at rest' line), {offGround.Count} hold(s) left the ground, {unlike.Count} left hold(s) unlike the right"
        );
        if (retimed.Count > 0)
            tally += "; over the fit budget once, timed again: " + string.Join("; ", retimed);
        if (
            fail > 0
            || lost.Count > 0
            || atRest.Count > 0
            || offGround.Count > 0
            || unlike.Count > 0
            || sweepNamedProblems.Count > 0
            || sweepDroppedGrips.Count > 0
            || sweepPlaneMismatch.Count > 0
            || sweepSurfaceMismatch.Count > 0
            || overMedian.Count > 0
            || died != null
            || unmatched != null
        )
            Fail(
                (unmatched != null ? unmatched + "; " : "")
                    + (
                        died != null
                            ? $"the holder died or passed out at {died}, the sweep stopped; "
                            : ""
                    )
                    + tally
                    + (worst.Count > 0 ? "; worst: " + string.Join("; ", worst) : "")
                    + (lost.Count > 0 ? "; lost: " + string.Join("; ", lost) : "")
                    + (atRest.Count > 0 ? "; use at rest: " + string.Join("; ", atRest) : "")
                    + (
                        offGround.Count > 0
                            ? "; off the ground: " + string.Join("; ", offGround)
                            : ""
                    )
                    + (
                        unlike.Count > 0
                            ? "; left unlike the right: " + string.Join("; ", unlike)
                            : ""
                    )
                    + (
                        sweepNamedProblems.Count > 0
                            ? "; a named left plane breaks a rule: "
                                + string.Join("; ", sweepNamedProblems)
                            : ""
                    )
                    + (
                        sweepPlaneMismatch.Count > 0
                            ? "; left plane differs between the drawn size and game size: "
                                + string.Join("; ", sweepPlaneMismatch)
                            : ""
                    )
                    + (
                        sweepSurfaceMismatch.Count > 0
                            ? "; drawn surface table does not match the game: "
                                + string.Join("; ", sweepSurfaceMismatch)
                                + " (mise run surfaces)"
                            : ""
                    )
                    + (
                        sweepDroppedGrips.Count > 0
                            ? "; a moved or chosen grip the forearm guard dropped: "
                                + string.Join("; ", sweepDroppedGrips)
                            : ""
                    )
                    + (
                        overMedian.Count > 0
                            ? "; left-hold fits or main-line walking over their budget (HoldSweep.FitBudgetMs) on the median of three re-timings: "
                                + string.Join("; ", overMedian)
                            : ""
                    )
            );
        else
            stepNote = tally;
    }

    /// <summary>Why <paramref name="prefab"/> is not held, or null: what the item room leaves off its tables
    /// (<see cref="ItemShelf.SkipReason"/>: previews, props, creatures), what acts on its own once spawned (the
    /// beehive's swarm, <see cref="ItemShelf.GoesOff"/>), and an item with no grip of the game's to judge against.</summary>
    static string SweepSkip(Item prefab, HashSet<string> components)
    {
        if (prefab == null)
            return "missing";
        if (!prefab.TryGetComponent<PhotonView>(out _))
            return "no PhotonView, cannot be spawned";
        // Player.AddItem puts a pack in the backpack slot (Player.cs:118-124) and Backpack.Interact opens its wheel
        // (Backpack.cs:32-35): a give leaves it on the ground before the hips, where it pushes the body.
        if (prefab is Backpack)
            return "a pack: worn on the back, a give never puts it in the hand";
        components.Clear();
        foreach (var component in prefab.GetComponentsInChildren<Component>(true))
            if (component != null)
                components.Add(component.GetType().Name);
        return ItemShelf.SkipReason(prefab.name, components)
            ?? ItemShelf.GoesOff(components)
            ?? (
                prefab.transform.Find("Hand_R") == null && prefab.transform.Find("Hand_L") == null
                    ? "no Hand_R or Hand_L: the game authors no hold"
                    : null
            );
    }

    /// <summary>One item: given, judged in the right hand, moved to the left and judged again, let go. Records a lost
    /// item instead of failing the step, so one cannot stop the sweep, and a hold that lifted its holder off the ground
    /// for more than <see cref="SweepAirborne"/> in <paramref name="offGround"/>.</summary>
    IEnumerator SweepItem(
        Character c,
        AvatarPoseDriver driver,
        Item prefab,
        ItemHoldInfo info,
        List<SweepRow> rows,
        List<string> lost,
        List<string> skipped,
        List<string> atRest,
        List<string> inZone,
        List<string> outOfReach,
        List<string> offGround
    )
    {
        var givenAt = c.Center;
        if (!SandboxActions.GiveItem(prefab))
        {
            lost.Add($"{prefab.name}: {SandboxActions.LastMessage}");
            yield break;
        }
        yield return WaitFor(() => Holding(prefab), 5f);
        // As in GiveAndHold: one Update for PhysicalInteraction.TrackHeldItem to pick the holding hand.
        yield return null;
        var item = HeldItem();
        if (item != null && item.itemID != prefab.itemID)
        {
            // Mandrake_Hidden is a Mandrake once pulled up, which the sweep holds under its own name.
            skipped.Add($"{prefab.name} (in the hand it is {item.name.Replace("(Clone)", "")})");
            yield return SweepRelease(c);
            yield break;
        }
        if (item == null)
        {
            lost.Add($"{prefab.name}: not in hand 5 s after the give");
            // What was given lies before the hips and would push the body off its head.
            ClearAround(c);
            yield break;
        }
        spawned.Add(item.gameObject);
        var row = new SweepRow { Item = prefab.name };
        var endOfFrame = new WaitForEndOfFrame();
        bool left = false;
        // Also for a hold voided as lost: a thrown body was off the ground, and the count said 0 (#230).
        void Airborne()
        {
            if (sweepGesture.AirMax > SweepAirborne)
                offGround.Add(
                    F(
                        $"{prefab.name} {(left ? "left" : "right")}: off the ground {sweepGesture.AirMax:0.00} s"
                    )
                );
        }
        for (int h = 0; h < 2; h++)
        {
            left = h == 1;
            LocalHold.ItemInLeftHand = left;
            LocalHold.TwoHand = false;
            // The sweep's pass to the left hand moves no hand: an arrival there, like the give.
            if (left)
                PhysicalInteraction.ItemArrived(true);
            SweepGestureReset();
            yield return Wait(SweepSettle);
            // Nothing solid to measure the fist against (EarlyWorm: its drawn body has no collider, in the game's own
            // hold too): no levitation or forearm clause can be read, so it is listed, not ranked. Read once the
            // equip has settled: a just-given item's colliders are not solid yet.
            if (!left && item != null && HeldItem() == item)
            {
                ItemSolidGap(item, item.transform.position, out int solids);
                if (solids == 0)
                {
                    skipped.Add($"{prefab.name} (no solid collider to measure the hand against)");
                    break;
                }
            }
            // A stick's main line is walked over the frames after its fit (ItemHoldInfo.MainWalk): the hold, its second
            // hand's line and spot are read with the fit and the line in.
            bool stick = GripAlong.TryGet(prefab.name, out _);
            yield return WaitFor(
                () =>
                    item == null
                    || !info.Bind(item)
                    || ((!stick || info.FitReady) && !info.MainLinePending),
                SweepWalkWait
            );
            if (stick && item != null && (!info.FitReady || info.MainLinePending))
                lost.Add(
                    F(
                        $"{prefab.name}: {(info.FitReady ? "main line still walking" : "no fit")} {SweepWalkWait:0} s after the settle"
                    )
                );
            if (item == null || HeldItem() != item || !info.Bind(item))
            {
                lost.Add($"{prefab.name} left the {(left ? "left" : "right")} hand");
                Airborne();
                break;
            }
            // Read at the end of a frame, once the drawn hand is on its grip and the item on its pose (#121).
            float from = Now;
            int settleFrames = 0,
                groundFrames = 0,
                worldFrames = 0;
            do
            {
                yield return endOfFrame;
                // The swinging wing can be off the ground in the one frame read (#230): count the frames it rested.
                if (item != null)
                {
                    settleFrames++;
                    if (SweepGrounded(driver, item, out bool world))
                        groundFrames++;
                    if (world)
                        worldFrames++;
                }
            } while (
                item != null && Now - from < SweepLand && !SweepLanded(c, driver, item, info, left)
            );
            if (item == null)
            {
                lost.Add($"{prefab.name} left the {(left ? "left" : "right")} hand");
                Airborne();
                break;
            }
            // A body thrown from where it stood at the give holds nothing where the hands are: no reading, the item is
            // lost. From the give, not from the sweep's start: a warp back lands a few decimetres off.
            if (Vector3.Distance(c.Center, givenAt) > SweepHomeRadius)
            {
                lost.Add(
                    F(
                        $"{prefab.name}: the body was thrown {Vector3.Distance(c.Center, givenAt):0.0} m during the {(left ? "left" : "right")} hold"
                    )
                );
                Airborne();
                break;
            }
            var hold = SweepRead(
                c,
                driver,
                item,
                info,
                left,
                Now - from,
                groundFrames,
                worldFrames,
                settleFrames,
                // The left hold's game baselines are the right hold's: the game's own hold is a right one.
                left && row.Right.Brief != null
                    ? row.Right.R
                    : null,
                out var mid,
                out var fist
            );
            Plugin.Log.LogInfo(
                F($"[selftest] vr.504 {prefab.name} {(left ? "left" : "right")}: {hold.Brief}")
            );
            // The table no longer matches the game's item: its readings fall back on the colliders (#261).
            if (!left && info.SurfaceMismatch != null)
                sweepSurfaceMismatch.Add($"{prefab.name}: {info.SurfaceMismatch}");
            if (hold.Fallback != null)
                sweepSurfaceFallbacks.Add(
                    $"{prefab.name} {(left ? "left" : "right")}: {hold.Fallback}"
                );
            if (sweepGesture.Any)
                atRest.Add($"{prefab.name} {(left ? "left" : "right")}: {sweepGesture.Text}");
            if (sweepGesture.InZone)
                inZone.Add(
                    $"{prefab.name} {(left ? "left" : "right")}: {sweepGesture.Zones(false)}"
                );
            else if (sweepGesture.BoxZone)
                outOfReach.Add(
                    $"{prefab.name} {(left ? "left" : "right")}: {sweepGesture.Zones(true)}"
                );
            Airborne();
            if (left)
            {
                row.Left = hold;
                row.HasLeft = true;
                // A named plane that breaks the far end or the forearm limit (ItemHoldInfo.LeftNamedProblem): a game
                // update moved the item off its listed plane.
                string named = info.LeftNamedProblem;
                if (named != null)
                    sweepNamedProblems.Add($"{prefab.name}: {named}");
            }
            else
                row.Right = hold;
            // A grip move the guard refused leaves the game's grip in place, which no other clause sees.
            info.MovedGrip(out _, out _, out bool moveDropped);
            if (moveDropped)
                sweepDroppedGrips.Add($"{prefab.name} {(left ? "left" : "right")}: move");
            // A peer draws the item at game size, where the forearm sits deeper: the same grips must hold there.
            if (!left && info.DropsAtGameSize(out bool moveDropped1) && moveDropped1)
                sweepDroppedGrips.Add($"{prefab.name} at game size: move");
            // The holder (drawn smaller) and a peer (game size) must mirror the left hold across one plane, whichever
            // size fits first: both orders from a forgotten plane.
            if (left && info.PlaneOrderHolds(out bool samePlane, out string planes) && !samePlane)
                sweepPlaneMismatch.Add($"{prefab.name}: {planes}");
            // One close shot a hand: the right always, the left where it is no plain mirror or did not pass, and both
            // in a run filtered to named items (-peakxr-sweep-items), for the side-by-side symmetry check.
            if (
                !left
                || info.LeftPlaneUsed != LeftPlane.Origin
                || hold.V.Class != HoldClass.Ok
                || SweepOnly() != null
            )
                yield return ShotAt(
                    $"vr-504-{SweepFileName(prefab.name)}-{(left ? "left" : "right")}",
                    Vector3.Lerp(fist, mid, 0.5f),
                    FrameDistance(item, info)
                );
        }
        // A hold read before the item was lost still ranks.
        if (row.Right.Brief != null)
            rows.Add(row);
        yield return SweepRelease(c);
        if (!heldReleased)
            lost.Add($"{prefab.name} stayed in hand: {heldReleaseNote}");
    }

    /// <summary>Most a pose error the ground explains may be, metres: past it the hold is judged whatever it stands on.</summary>
    const float SweepGroundedPose = 0.15f;

    static readonly RaycastHit[] GroundHits = new RaycastHit[8];

    /// <summary>The ground holds <paramref name="item"/> up off its pose: the lowest point of one of its solid colliders
    /// stands on terrain or a map prop (the surface from 0.03 m above that point, so sunk at most that far, to 0.02 m
    /// under it, and never one of the item's own colliders), and with the item on its pose
    /// (<paramref name="pos"/>, <paramref name="rot"/>) that point would lie more than 0.01 m under the surface.</summary>
    static bool RestsOnMap(Item item, Vector3 pos, Quaternion rot)
    {
        foreach (var col in item.colliders)
        {
            // ClosestPoint needs a convex shape.
            if (
                col == null
                || !col.enabled
                || col.isTrigger
                || col is MeshCollider { convex: false }
            )
                continue;
            var low = col.ClosestPoint(col.bounds.center + Vector3.down * 20f);
            // Posed rigidly: a long item turns about the welded hand, so its tip moves more than its pivot.
            var t = item.transform;
            var posedLow = pos + rot * (Quaternion.Inverse(t.rotation) * (low - t.position));
            int n = Physics.RaycastNonAlloc(
                low + Vector3.up * 0.03f,
                Vector3.down,
                GroundHits,
                0.05f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            );
            for (int i = 0; i < n; i++)
            {
                if (
                    !GroundHits[i].collider.transform.IsChildOf(item.transform)
                    && GroundHits[i].point.y - posedLow.y > 0.01f
                )
                    return true;
            }
        }
        return false;
    }

    /// <summary>This frame the ground holds the item up off a pose target within <see cref="SweepGroundedPose"/>
    /// (<see cref="RestsOnMap"/>); <paramref name="world"/>: the weld's own probe found the world, not a body, holding it
    /// there (<see cref="AvatarPoseDriver.HeldBackByWorld"/>). The probe sweeps the item's box toward its place, so it
    /// sees a wing on a sloped beach that the lowest point's 2 cm ray misses (gl-110-3: 0 of its settle frames).</summary>
    static bool SweepGrounded(AvatarPoseDriver driver, Item item, out bool world)
    {
        world = false;
        if (
            !driver.HeldTarget(out var pos, out var rot)
            || Vector3.Distance(item.transform.position, pos) > SweepGroundedPose
        )
            return false;
        world = driver.HeldBackByWorld;
        return RestsOnMap(item, pos, rot);
    }

    /// <summary>How high the lowest point of <paramref name="item"/>'s solid convex colliders hangs over the terrain or
    /// map right under it, metres (NaN with none over it within 1 m): what <see cref="RestsOnMap"/>'s 2 cm ray needs
    /// to be near 0.</summary>
    static float LowestOverGround(Item item)
    {
        float least = float.NaN;
        foreach (var col in item.colliders)
        {
            if (
                col == null
                || !col.enabled
                || col.isTrigger
                || col is MeshCollider { convex: false }
            )
                continue;
            var low = col.ClosestPoint(col.bounds.center + Vector3.down * 20f);
            int n = Physics.RaycastNonAlloc(
                low + Vector3.up * 0.5f,
                Vector3.down,
                GroundHits,
                1.5f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            );
            for (int i = 0; i < n; i++)
                if (!GroundHits[i].collider.transform.IsChildOf(item.transform))
                {
                    float over = low.y - GroundHits[i].point.y;
                    if (float.IsNaN(least) || Mathf.Abs(over) < Mathf.Abs(least))
                        least = over;
                }
        }
        return least;
    }

    static bool SweepLanded(
        Character c,
        AvatarPoseDriver driver,
        Item item,
        ItemHoldInfo info,
        bool left
    ) =>
        Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, item, info, left))
            <= HoldSweep.MaxHandOff
        // No pose target (the game's own weld carries it): the hand on its grip is all there is to wait for.
        && (
            !driver.HeldTarget(out var pos, out _)
            || Vector3.Distance(item.transform.position, pos) <= HoldSweep.MaxPoseError
        );

    /// <summary>
    /// Reads one hold as drawn. The fist is where the drawn hand closes on its controller's grip (DrawnHands.Pose at
    /// <see cref="DrawnHands.Factor"/>), taken from the drawn bone, never from the hold's own grip, which would read 0 by
    /// construction. Points on the drawn item map back to game size (<see cref="HeldItemScale.FromVisual"/>) for the
    /// drawn surface the hold reads (ItemHoldInfo.SurfaceGapWorld: the table, the colliders without a matching entry),
    /// and their gaps scale back to the drawn size. The colliders' own numbers stay in the log.
    /// </summary>
    static SweepHold SweepRead(
        Character c,
        AvatarPoseDriver driver,
        Item item,
        ItemHoldInfo info,
        bool left,
        float landed,
        int groundFrames,
        int worldFrames,
        int settleFrames,
        HoldReading? right,
        out Vector3 middle,
        out Vector3 fist
    )
    {
        var t = item.transform;
        float s = HeldItemScale.Factor(item);
        var rig = driver.HandRigOf(left);
        var rightRig = driver.HandRigOf(false);
        var vr = VRRig.Instance;
        var r = new HoldReading
        {
            Gap = float.PositiveInfinity,
            GameGap = float.NaN,
            ForearmDepth = float.NaN,
            Axis = float.NaN,
            GameAxis = float.NaN,
            PoseError = float.NaN,
            HandLag = float.NaN,
            SecondGap = float.NaN,
            GameSecondGap = float.NaN,
            Wrist = float.NaN,
            Facing = float.NaN,
            ThroughPalmOut = float.NaN,
        };
        // A book's middle is its open spread's centre, rigid to the hand (ItemHoldInfo.Middle).
        var mid = info.Middle(left);
        middle = t.TransformPoint(mid);
        if (vr != null)
            HeldItemPoints.World(item, vr.Hand(left), left, mid, out middle);
        // The item's front (ItemFront) against the way to the eyes: the side the player sees, compared across the hands
        // (HoldSweep.Unlike, #254: Amulet_Clone's face in the right hand, its profile in the left).
        if (info.HasFront && vr != null && vr.Head != null)
            r.Facing = Vector3.Dot(
                t.TransformDirection(info.Front).normalized,
                (vr.Head.position - middle).normalized
            );
        fist = middle;
        if (
            rig == null
            || rightRig == null
            || !DrawnArm(c, left, out var upper, out var fore, out var hand)
        )
            return Judged(r, "no drawn arm or hand rig");
        // Every gap reads the drawn surface as the hold does; a table item's reading that fell back keeps its reason.
        string offTable = null;
        float SurfaceGap(Vector3 world, out Vector3 nearest)
        {
            float g = info.SurfaceGapWorld(world, out nearest, out bool onTable);
            if (!onTable)
                offTable ??= info.SurfaceFallback;
            return g;
        }
        // A point of the item frame (game size) off the drawn surface as drawn: the item shrinks by sc about pivot and
        // the hand does not, so the point maps out from the pivot and the gap scales back.
        float DrawnGap(Vector3 local, Vector3 pivot, float sc) =>
            SurfaceGap(t.TransformPoint(pivot + (local - pivot) / sc), out _) * sc;
        var tip = DrawnHands.DrawnBone(hand.transform);
        var elbow = DrawnHands.DrawnBone(fore.transform);
        rig.ControllerToBone(out var lp, out var lr);
        fist = tip.position - tip.rotation * (Quaternion.Inverse(lr) * lp) * DrawnHands.Factor;
        // Diagnostics only (#254: ScoutsHonor's drawn hand bone turned about a fixed fist and its elbow moved run to
        // run): the drawn bone off the controller's, and the drawn elbow off the shoulder-hand line in the body frame.
        var ctrl = vr != null ? vr.Hand(left) : null;
        float handTurn =
            ctrl != null ? Quaternion.Angle(tip.rotation, ctrl.rotation * lr) : float.NaN;
        var shoulder = DrawnHands.DrawnBone(upper.transform).position;
        var elbowOff =
            Quaternion.Inverse(TickFacing(c)) * (elbow.position - (shoulder + tip.position) * 0.5f);

        // Levitation: the drawn fist off the drawn item, against the game's own fist: where the controller's origin
        // sits in the game's right hold, Hand_R on the hand bone, before any front or barrel turn. The game's preview
        // hand is no baseline: its bounds centre lies on the forearm, 0.14 m behind the wrist (hold-points.md).
        var fistGame = HeldItemScale.FromVisual(item, fist);
        r.Gap = SurfaceGap(fistGame, out var near) * s;
        float colliderGap = ItemSolidGap(item, fistGame, out int solid, out var colliderNear) * s;
        if (solid == 0)
            r.Gap = float.PositiveInfinity;
        // The game baselines are drawn about the game's own Hand_R, so a close-in shift (GripFit) cannot move them.
        var pivotR = info.GripRight != null ? info.GripRight.localPosition : info.HoldPivot(false);
        var gameFist = info.GripRight != null ? FistOnGrip(t, info.GripRight, rightRig) : pivotR;
        r.GameGap = DrawnGap(gameFist, pivotR, s);
        r.HandOff = Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, item, info, left));

        // The forearm's centre line, elbow toward the wrist, against the item; also with that arm, as
        // it lies against its hand bone now but without the bend PeakXR draws it with (DrawnHands.Bend), in the game's
        // own hold (the bone on Hand_R, unturned).
        float radius = ForearmRadius(fore);
        var gripR = info.GripRight;
        var gripRot =
            gripR != null ? Quaternion.Inverse(t.rotation) * gripR.rotation : Quaternion.identity;
        // A left arm mirrored in its grip onto the right hand: the two arms lie up to 2 cm off each other's mirror image
        // as the body happens to stand, which against the right arm's depth failed the chalk and a chess bishop.
        var armOnHand =
            Quaternion.Inverse(tip.rotation)
            * (DrawnHands.UnbentElbow(left, elbow.position) - tip.position);
        if (left)
        {
            rightRig.ControllerToBone(out _, out var rightTurn);
            var inGrip = lr * armOnHand;
            armOnHand = Quaternion.Inverse(rightTurn) * new Vector3(-inGrip.x, inGrip.y, inGrip.z);
        }
        float clear = float.PositiveInfinity,
            gameClear = float.PositiveInfinity,
            colliderClear = float.PositiveInfinity;
        for (int i = 0; i <= 8; i++)
        {
            // The game hold's offset is the drawn one (v): DrawnGap maps it to game size itself.
            float along = SweepForearmShare * i / 8f;
            var v = Vector3.Lerp(elbow.position, tip.position, along);
            var p = HeldItemScale.FromVisual(item, v);
            clear = Mathf.Min(clear, SurfaceGap(p, out _) * s);
            colliderClear = Mathf.Min(colliderClear, ItemSolidGap(item, p, out _) * s);
            if (gripR != null)
                gameClear = Mathf.Min(
                    gameClear,
                    DrawnGap(gripR.localPosition + gripRot * (armOnHand * (1f - along)), pivotR, s)
                );
        }
        if (!float.IsInfinity(clear))
            r.ForearmDepth = radius - clear;
        r.GameForearmDepth = float.IsInfinity(gameClear) ? float.NaN : radius - gameClear;
        var wristGame = HeldItemScale.FromVisual(item, tip.position);
        float wrist = SurfaceGap(wristGame, out _) * s;
        float colliderWrist = ItemSolidGap(item, wristGame, out _) * s;
        r.Wrist = wrist;
        string thin = info.IsBook
            ? ""
            : ThinItemRead(item, info, rig, left, right, tip.position, fist, gameFist, s, ref r);

        // A stick's long axis against the fist's tube (the grip's +Z), and in the game's own right hold: Hand_R on the
        // hand bone, unturned (AvatarPoseDriver.ItemInController before the front and barrel turns, ArmDiag's preRot).
        var grip = info.GripRight != null ? info.GripRight : info.GripLeft;
        var stick = HoldSweep.StickAxis((info.BoundsMax - info.BoundsMin).N()).U();
        if (stick != Vector3.zero && !info.Barrel && grip != null)
        {
            var tube = tip.rotation * Quaternion.Inverse(lr) * Vector3.forward;
            r.Axis = HoldSweep.LineAngle((t.rotation * stick).N(), tube.N());
            rightRig.ControllerToBone(out var rp, out var rr);
            GripMath.ItemInHand(
                grip.localPosition.N(),
                (Quaternion.Inverse(t.rotation) * grip.rotation).N(),
                rp.N(),
                rr.N(),
                out _,
                out var preRot
            );
            r.GameAxis = HoldSweep.LineAngle(
                (preRot.U() * stick).N(),
                System.Numerics.Vector3.UnitZ
            );
        }

        // The weld gate's own measure, so it judges what the weld judges; NaN while the game's own weld carries it.
        if (driver.HeldTarget(out var pos, out var rot))
        {
            r.PoseError = Vector3.Distance(t.position, pos);
            r.HandLag = Mathf.Max(0f, driver.HeldHandLag);
            // An item long enough to stand on the ground at the neutral pose is held off its pose by the ground, as
            // it should be: the Glider's 3 m wing at rig x1.03 read 0.06-0.10 m off with its tip on the terrain
            // (#230). Its pose is noted, not judged, up to 0.15 m and only where the pose lies under the ground, or the
            // weld's own probe found the world holding it back, in this frame or one of its settle (the wing swings and
            // lifts off between); the hand's lag still is.
            if (
                r.PoseError <= SweepGroundedPose
                && (
                    groundFrames > 0
                    || worldFrames > 0
                    || RestsOnMap(item, pos, rot)
                    || driver.HeldBackByWorld
                )
            )
            {
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.504 {item.name} {(left ? "left" : "right")}: its lowest point rests on the ground ({groundFrames} of {settleFrames} settle frames), the world holds it back ({worldFrames}), lowest point {LowestOverGround(item):0.000} m over the ground, {r.PoseError:0.000} m off its controller pose not judged"
                    )
                );
                r.PoseError = float.NaN;
            }
            else if (groundFrames > 0 || worldFrames > 0)
                Plugin.Log.LogInfo(
                    F(
                        $"[selftest] vr.504 {item.name} {(left ? "left" : "right")}: on the ground in {groundFrames} and held back by the world in {worldFrames} of {settleFrames} settle frames, lowest point {LowestOverGround(item):0.000} m over the ground, but {r.PoseError:0.000} m off its controller pose is judged"
                    )
                );
        }
        float poseAngle = Quaternion.Angle(t.rotation, rot);

        // The second hand's fist on its grip (the left hand bone there, as the game's left IK puts it): on the hold's
        // effective second grip (its point and rotation, which GripMove may take from a mirrored Hand_R), and on the
        // game's own Hand_L in its right hold. A rightHandOnly item offers no second grip (vanilla never joins a left
        // hand to it), so both stay NaN.
        var leftRig = driver.HandRigOf(true);
        if (info.HasSecondGrip && leftRig != null)
        {
            // The second bone sits on its grip as drawn (AvatarPoseDriver.JoinTwoHand), so the grip itself is the pivot.
            if (info.GripLeft != null)
                r.GameSecondGap = DrawnGap(
                    FistOnGrip(t, info.GripLeft, leftRig),
                    info.GripLeft.localPosition,
                    s
                );
            if (info.IsBook)
            {
                // A book's free hand takes its own edge as authored, in its own rig: no point of it mirrors.
                var freeRig = driver.HandRigOf(!left);
                var edge = info.BookPoint(BookHold.Edge, !left);
                if (freeRig != null)
                    r.SecondGap = DrawnGap(
                        FistOnGrip(edge, info.BookRotFor(BookHold.Edge, !left), freeRig),
                        edge,
                        s
                    );
            }
            else
            {
                var effL = info.SecondGripLocal;
                var second = FistOnGrip(effL, info.SecondGripRotLocal, leftRig);
                r.SecondGap = DrawnGap(
                    info.HoldLocal(second, left, primaryGrip: false),
                    info.HoldLocal(effL, left, primaryGrip: false),
                    s
                );
            }
        }
        // The game's fists as the right hold read them: the passport shrinks about the hand that holds it
        // (HeldPassport), so in the left hand the game's right-hold points lie off its shrunk surface (its left hold
        // read game gap 0.261 and game second 0.020 against the right hold's 0.033 and 0.250). The same numbers for
        // every other item, whose surface does not move.
        if (left && right.HasValue)
        {
            r.GameGap = right.Value.GameGap;
            r.GameSecondGap = right.Value.GameSecondGap;
            // Its own arm judges a left hold of any item whose surface stays put.
            if (HeldPassport.Shrunk(item))
                r.GameForearmDepth = right.Value.GameForearmDepth;
        }
        float spacing =
            info.GripLeft != null && info.GripRight != null
                ? Vector3.Distance(info.GripLeft.localPosition, info.GripRight.localPosition)
                : float.NaN;

        // The drawn box too: an item read on its colliders (no matching table entry) can stand off what is drawn
        // (item-grab-shapes.csv), a box gap of 0 is inconclusive and the shot decides.
        float box =
            vr != null
                ? Vector3.Distance(fist, HeldItemPoints.Nearest(item, vr.Hand(left), left, fist))
                : float.NaN;
        var fistLocal = t.InverseTransformPoint(HeldItemScale.FromVisual(item, fist));
        var nearLocal = t.InverseTransformPoint(near);
        var colliderLocal = t.InverseTransformPoint(colliderNear);
        bool fellBack = offTable != null && info.SurfaceSource == ItemSurface.TableSource;
        // A book's grip is its chosen live edge or tray for this hand, as authored (ItemHoldInfo.BookPoint).
        var eff = info.IsBook
            ? info.BookPoint(info.Choice == 1 ? BookHold.Tray : BookHold.Edge, left)
            : info.GripLocal;
        var gameR = info.GripRight != null ? info.GripRight.localPosition : Vector3.zero;
        float shiftL = info.HasSecondGrip ? info.LeftGripShift.magnitude : float.NaN;
        string moved =
            info.MovedGrip(out var moveAt, out float moveTurn, out bool moveDropped)
                ? F($"({moveAt.x:0.000}, {moveAt.y:0.000}, {moveAt.z:0.000}) turn {moveTurn:0} deg")
            : moveDropped ? "dropped"
            : "none";
        if (!driver.HeldGuard(left, out float share, out float slide, out float modelDepth))
            share = slide = modelDepth = float.NaN;
        bool hasLine = info.SecondLineHold(left, out var lineA, out var lineB, out bool foreLine);
        float line = hasLine ? Vector3.Distance(lineA, lineB) : float.NaN;
        string lineKind =
            !hasLine ? "none"
            : foreLine ? "fore"
            : line > 0f ? "walked"
            : "point";
        var read = Judged(
            r,
            F(
                $"surface {info.SurfaceSource}{(fellBack ? ", colliders this frame: " + offTable : "")}; collider gap {colliderGap:0.000} m, forearm depth {radius - colliderClear:0.000}, wrist {colliderWrist:0.000}, nearest ({colliderLocal.x:0.000}, {colliderLocal.y:0.000}, {colliderLocal.z:0.000}); head off body {Locomotion.LocomotionInput.HeadOffBody:0.000} m, box {box:0.000} m, wrist {wrist:0.000} m, forearm r {radius:0.000}, pose {poseAngle:0} deg, second spacing {spacing:0.000} m (min {TwoHandPose.MinSpacing:0.00}), {info.Profile}, front {info.HasFront}, barrel {info.Barrel}, plane {info.LeftPlaneUsed}, x{s:0.00}, landed {landed:0.00} s; fist in item ({fistLocal.x:0.000}, {fistLocal.y:0.000}, {fistLocal.z:0.000}), nearest surface ({nearLocal.x:0.000}, {nearLocal.y:0.000}, {nearLocal.z:0.000}), grip eff ({eff.x:0.000}, {eff.y:0.000}, {eff.z:0.000}), game Hand_R{(info.GripRight != null ? F($" ({gameR.x:0.000}, {gameR.y:0.000}, {gameR.z:0.000})") : " none")}, shift R {info.RightShift.magnitude:0.000} L {shiftL:0.000}, turn share {share:0.00}, slide {slide:0.000} m, model depth {modelDepth:0.000}, line {lineKind} {line:0.000} m ({lineA.x:0.000}, {lineA.y:0.000}, {lineA.z:0.000}) to ({lineB.x:0.000}, {lineB.y:0.000}, {lineB.z:0.000}), rho {item.rightHandOnly}, planes out at x{LeftPlaneCache.DecideScale:0.00} {info.LeftPlanesOut}, plane depth {info.LeftPlaneDepth:0.000}, move {moved}, second grip {info.SecondKind}; hand turn {handTurn:0.0} deg, elbow f {elbowOff.z:0.000} r {elbowOff.x:0.000} u {elbowOff.y:0.000} m off the shoulder-hand line, {ForearmContact(item, fore, hand)}{thin}"
            )
        );
        read.Fallback = fellBack ? offTable : null;
        return read;
    }

    /// <summary>
    /// Reads whether a thin item passes through the drawn palm (Core <see cref="HoldSweep.ThroughPalm"/>, #286) into
    /// <paramref name="r"/>, and returns its diagnostics for the detail line: the signed offsets, drawn metres, of the
    /// wrist, the fist, the palm centre and the thumb, index and middle tips from the item's mid-plane along its thin
    /// axis, and the crossing's distance outside its edge; empty for an item that is not thin. The box is the drawn
    /// meshes' bounds (ItemHoldInfo.BoundsMin/Max, in the item frame as InverseTransformPoint gives it), cached per item
    /// type at the first Bind, which HeldPassport runs before it shrinks: so it is at game size, and the drawn points map
    /// back to game size through the held-item scale and the passport's shrink. An item with no drawn bounds has them
    /// equal, and the rule skips it. The right hold also reads the game's own (the hand bone on Hand_R, the fist on
    /// it, at game size); the left takes the right's, as its other baselines do.
    /// </summary>
    static string ThinItemRead(
        Item item,
        ItemHoldInfo info,
        HandRig rig,
        bool left,
        HoldReading? right,
        Vector3 wrist,
        Vector3 fist,
        Vector3 gameFist,
        float s,
        ref HoldReading r
    )
    {
        var t = item.transform;
        var lo = info.BoundsMin;
        var hi = info.BoundsMax;
        HeldPassport.ShrinkOf(item, out var pivot, out float sc);
        float drawn = s * sc;
        r.ThroughPalm = HoldSweep.ThroughPalm(
            lo.N(),
            hi.N(),
            Local(wrist).N(),
            Local(fist).N(),
            drawn,
            DrawnHands.Factor,
            out r.ThroughPalmOut
        );
        var gripR = info.GripRight;
        r.GameThroughPalm = left
            ? right?.GameThroughPalm ?? false
            : gripR != null
                && HoldSweep.ThroughPalm(
                    lo.N(),
                    hi.N(),
                    gripR.localPosition.N(),
                    gameFist.N(),
                    1f,
                    1f,
                    out _
                );
        int k = HoldSweep.ThinAxis(lo.N(), hi.N());
        if (k < 0)
            return "";
        float mid = (lo[k] + hi[k]) * 0.5f;
        var sb = new StringBuilder(
            F($"; thin axis {"xyz"[k]} from the mid-plane: wrist {Off(wrist)}, fist {Off(fist)}")
        );
        var knuckle = rig.Joint(2, 0);
        sb.Append(", palm ")
            .Append(
                knuckle != null ? Off((wrist + DrawnHands.DrawnBone(knuckle).position) * 0.5f) : "-"
            );
        string[] names = { "thumb", "index", "middle" };
        for (int f = 0; f < names.Length; f++)
        {
            var j = rig.Joint(f, 2);
            if (j == null)
            {
                sb.Append(", ").Append(names[f]).Append(" -");
                continue;
            }
            // The drawn proxies have no children: the tip bone's offset comes from the real joint, through the proxy
            // (its rotation and drawn scale), as HandRig.IndexTip reads it.
            var d = DrawnHands.DrawnBone(j);
            bool hasEnd = j.childCount > 0;
            var end = hasEnd ? d.TransformPoint(j.GetChild(0).localPosition) : d.position;
            sb.Append(", ")
                .Append(names[f])
                .Append(hasEnd ? " tip " : " distal joint ")
                .Append(Off(end));
        }
        sb.Append(
            F(
                $" m; palm crossing {(float.IsNaN(r.ThroughPalmOut) ? "-" : F($"{r.ThroughPalmOut:0.000} m"))} off the edge"
            )
        );
        return sb.ToString();

        // A drawn world point in the item frame at game size.
        Vector3 Local(Vector3 world) =>
            pivot + (t.InverseTransformPoint(HeldItemScale.FromVisual(item, world)) - pivot) / sc;

        string Off(Vector3 world) => F($"{(Local(world)[k] - mid) * drawn:0.000}");
    }

    /// <summary>Whether the held item's solid colliders overlap the forearm's or hand's ragdoll colliders, the deepest
    /// overlap, and whether physics ignores those pairs (all pairs when none overlap): a diagnostic for a drawn arm
    /// that moves run to run about a fixed fist (#254, ScoutsHonor). Read as ArmDiag's arm-chain contact does, plus
    /// the held item's excluded layers (Item.cs:724-727).</summary>
    static string ForearmContact(Item item, Bodypart fore, Bodypart hand)
    {
        float deepest = 0f;
        bool overlap = false,
            allIgnored = true,
            overlapIgnored = true;
        if (item.colliders != null)
            foreach (var part in new[] { fore, hand })
            foreach (var own in part.GetComponentsInChildren<Collider>())
            {
                if (!own.enabled || own.isTrigger || own.attachedRigidbody != part.Rig)
                    continue;
                foreach (var col in item.colliders)
                {
                    if (
                        col == null
                        || !col.enabled
                        || col.isTrigger
                        || !col.gameObject.activeInHierarchy
                    )
                        continue;
                    bool ignored =
                        Physics.GetIgnoreCollision(own, col)
                        || Physics.GetIgnoreLayerCollision(
                            own.gameObject.layer,
                            col.gameObject.layer
                        )
                        || Excludes(own, col)
                        || Excludes(col, own);
                    allIgnored &= ignored;
                    if (
                        !Physics.ComputePenetration(
                            own,
                            own.transform.position,
                            own.transform.rotation,
                            col,
                            col.transform.position,
                            col.transform.rotation,
                            out _,
                            out float depth
                        )
                    )
                        continue;
                    overlap = true;
                    overlapIgnored &= ignored;
                    deepest = Mathf.Max(deepest, depth);
                }
            }
        return F(
            $"forearm contact {(overlap ? F($"yes {deepest:0.000} m") : "no")} (ignored {((overlap ? overlapIgnored : allIgnored) ? "yes" : "no")})"
        );
    }

    /// <summary>Whether <paramref name="a"/>'s or its rigidbody's excluded layers hold <paramref name="b"/>'s layer.</summary>
    static bool Excludes(Collider a, Collider b)
    {
        int mask = a.excludeLayers;
        if (a.attachedRigidbody != null)
            mask |= a.attachedRigidbody.excludeLayers;
        return (mask & (1 << b.gameObject.layer)) != 0;
    }

    static SweepHold Judged(HoldReading r, string extra)
    {
        var v = HoldSweep.Judge(r);
        return new SweepHold
        {
            R = r,
            V = v,
            Brief = F(
                $"{v.Class} score {v.Score:0.0} ({v.Lead}) gap {r.Gap:0.000} m (game {r.GameGap:0.000}), hand off grip {r.HandOff:0.000}, forearm depth {r.ForearmDepth:0.000} (game {r.GameForearmDepth:0.000}), axis {r.Axis:0} deg (game {r.GameAxis:0}), off pose {r.PoseError:0.000} m, hand lag {r.HandLag:0.000}, second {r.SecondGap:0.000} (game {r.GameSecondGap:0.000}){(v.Reason.Length > 0 ? ": " + v.Reason : "")}; {extra}"
            ),
        };
    }

    /// <summary>Where a hand closes on <paramref name="grip"/> (item frame): the controller origin of
    /// <paramref name="rig"/> with its hand bone on the grip, as AvatarPoseDriver.ItemInController puts it before any
    /// turn.</summary>
    static Vector3 FistOnGrip(Transform item, Transform grip, HandRig rig) =>
        FistOnGrip(grip.localPosition, Quaternion.Inverse(item.rotation) * grip.rotation, rig);

    /// <summary>Where a hand closes on a grip at <paramref name="gripPos"/> with <paramref name="gripRot"/> (item
    /// frame): an effective grip's rotation is the game's unless GripMove turns it.</summary>
    static Vector3 FistOnGrip(Vector3 gripPos, Quaternion gripRot, HandRig rig)
    {
        rig.ControllerToBone(out var lp, out var lr);
        GripMath.ItemInHand(gripPos.N(), gripRot.N(), lp.N(), lr.N(), out var pos, out var rot);
        return Quaternion.Inverse(rot.U()) * -pos.U();
    }

    /// <summary>The ragdoll forearm's capsule radius, metres, at its scale: 0.100, as thick as the drawn forearm's skin
    /// (0.101 median off the bone line in the scout's bind pose, hold-points.md).</summary>
    static float ForearmRadius(Bodypart fore)
    {
        float best = 0f;
        foreach (var col in fore.GetComponentsInChildren<CapsuleCollider>())
        {
            if (col.attachedRigidbody != fore.Rig)
                continue;
            var scale = col.transform.lossyScale;
            best = Mathf.Max(best, col.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z)));
        }
        return best > 0f ? best : SweepForearmFallback;
    }

    /// <summary>The <see cref="SweepItemsFlag"/> names, or null for every item.</summary>
    static HashSet<string> SweepOnly()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, SweepItemsFlag);
        return i >= 0 && i + 1 < args.Length
            ? new HashSet<string>(args[i + 1].Split(','), StringComparer.OrdinalIgnoreCase)
            : null;
    }

    /// <summary>The names in <paramref name="only"/> that no item in the game's list carries, as a fail note, or null: a
    /// run on <c>C_King</c> for <c>C-King</c> left the item out and said nothing.</summary>
    static string SweepUnmatched(HashSet<string> only)
    {
        if (only == null)
            return null;
        var missing = new HashSet<string>(only, only.Comparer);
        foreach (var prefab in SandboxActions.Items)
            if (prefab != null)
                missing.Remove(SweepFileName(prefab.name));
        return missing.Count > 0
            ? $"{SweepItemsFlag} names no item: '{string.Join("', '", missing)}' (spelled as the shots are, C-King for C_King)"
            : null;
    }

    /// <summary>An item name as a shot file name: letters and digits, the rest as dashes.</summary>
    static string SweepFileName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char ch in name)
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        return sb.ToString();
    }

    /// <summary>vr.504: the view's largest level step in one frame while items are given, held and passed (the equip's
    /// snaps included, #392), and the item it came at. Placements and the detached view are left out.</summary>
    sealed class SweepViewWatch
    {
        public bool On = true;
        public string Item;
        public float Most;
        public string MostItem;
        public int Over;
    }

    static IEnumerator WatchSweepView(SweepViewWatch w)
    {
        var end = new WaitForEndOfFrame();
        while (w.On)
        {
            yield return end;
            var s = RigDriver.LastViewStep;
            if (s.Frame != Time.frameCount || s.Snap || s.Chasing || w.Item == null)
                continue;
            float step = new Vector2(s.Anchor.x, s.Anchor.z).magnitude;
            if (step > StanceJudges.I1FrameStep)
                w.Over++;
            if (step > w.Most)
            {
                w.Most = step;
                w.MostItem = w.Item;
            }
        }
    }
}
