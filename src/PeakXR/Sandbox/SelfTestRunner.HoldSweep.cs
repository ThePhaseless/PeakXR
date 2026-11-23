using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.504-hold-sweep</c>: every holdable item of the game's <c>ItemDatabase</c>, held in the right hand and then the
/// left at one neutral controller pose, judged on how it sits in the drawn hand (Core <see cref="HoldSweep"/>):
/// levitation, the forearm inside it, a stick across the fist, the item off its controller and the second grip. The
/// game's own hold is the baseline, so an item the game itself holds off its hand is listed as such, not failed.
/// docs/research/hold-points.md predicts what it finds.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The weld moves to a new hand once the equip's attach settles (AvatarPoseDriver.AttachSettle).</summary>
    const float SweepSettle = 0.5f;

    /// <summary>Seconds past the settle a hand gets to land on its grip with the item on its pose before it is read
    /// anyway (vr.244's hands landed within 0.03 s in run 21).</summary>
    const float SweepLand = 2f;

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

    struct SweepHold
    {
        public HoldReading R;
        public HoldSweepVerdict V;
        public string Brief;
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

        var rows = new List<SweepRow>();
        var lost = new List<string>();
        var skipped = new List<string>();
        var info = new ItemHoldInfo();
        var components = new HashSet<string>(StringComparer.Ordinal);
        var all = new List<Item>(SandboxActions.Items);
        foreach (var prefab in all)
        {
            string why = SweepSkip(prefab, components);
            if (why != null)
            {
                skipped.Add($"{prefab.name} ({why})");
                continue;
            }
            string itemName = prefab.name;
            yield return Guard(
                SweepItem(c, driver, prefab, info, rows, lost),
                Now + SweepItemBudget,
                e => lost.Add($"{itemName}: {(e == null ? "over its time" : e.Message)}")
            );
            if (HeldItem() != null)
                yield return Guard(ReleaseHeld(), Now + 5f, _ => { });
        }
        FreeTurn(true);
        FreeTurn(false);

        rows.Sort((a, b) => b.Score.CompareTo(a.Score));
        int fail = 0,
            game = 0;
        var worst = new List<string>();
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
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
        string tally = F(
            $"{rows.Count} items held: {fail} fail, {game} as the game itself holds them (off the hand, across the fist or into the forearm), {rows.Count - fail - game} ok; {skipped.Count} not held (see the 'not held' line), {lost.Count} lost"
        );
        if (fail > 0 || lost.Count > 0)
            Fail(
                tally
                    + (worst.Count > 0 ? "; worst: " + string.Join("; ", worst) : "")
                    + (lost.Count > 0 ? "; lost: " + string.Join("; ", lost) : "")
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
    /// item instead of failing the step, so one cannot stop the sweep.</summary>
    IEnumerator SweepItem(
        Character c,
        AvatarPoseDriver driver,
        Item prefab,
        ItemHoldInfo info,
        List<SweepRow> rows,
        List<string> lost
    )
    {
        if (!SandboxActions.GiveItem(prefab))
        {
            lost.Add($"{prefab.name}: {SandboxActions.LastMessage}");
            yield break;
        }
        yield return WaitFor(() => Holding(prefab), 5f);
        // As in GiveAndHold: one Update for PhysicalInteraction.TrackHeldItem to pick the holding hand.
        yield return null;
        var item = HeldItem();
        if (item == null || item.itemID != prefab.itemID)
        {
            lost.Add($"{prefab.name}: not in hand 5 s after the give");
            yield break;
        }
        spawned.Add(item.gameObject);
        var row = new SweepRow { Item = prefab.name };
        var endOfFrame = new WaitForEndOfFrame();
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 1;
            LocalHold.ItemInLeftHand = left;
            LocalHold.TwoHand = false;
            yield return Wait(SweepSettle);
            if (item == null || HeldItem() != item || !info.Bind(item))
            {
                lost.Add($"{prefab.name} left the {(left ? "left" : "right")} hand");
                break;
            }
            // Read at the end of a frame, once the drawn hand is on its grip and the item on its pose (#121).
            float from = Now;
            do yield return endOfFrame;
            while (
                item != null && Now - from < SweepLand && !SweepLanded(c, driver, item, info, left)
            );
            if (item == null)
            {
                lost.Add($"{prefab.name} left the {(left ? "left" : "right")} hand");
                break;
            }
            var hold = SweepRead(
                c,
                driver,
                item,
                info,
                left,
                Now - from,
                // The left hold's forearm baseline is the right hold's: the game's own hold is a right one.
                left && row.Right.Brief != null
                    ? row.Right.R.GameForearmDepth
                    : float.NaN,
                out var mid,
                out var fist
            );
            Plugin.Log.LogInfo(
                F($"[selftest] vr.504 {prefab.name} {(left ? "left" : "right")}: {hold.Brief}")
            );
            if (left)
            {
                row.Left = hold;
                row.HasLeft = true;
            }
            else
                row.Right = hold;
            // One close shot a hand: the right always, the left where it is no plain mirror or did not pass.
            if (!left || info.LeftPlaneUsed != LeftPlane.Origin || hold.V.Class != HoldClass.Ok)
                yield return ShotAt(
                    $"vr-504-{SweepFileName(prefab.name)}-{(left ? "left" : "right")}",
                    Vector3.Lerp(fist, mid, 0.5f),
                    FrameDistance(item, info)
                );
        }
        // A hold read before the item was lost still ranks.
        if (row.Right.Brief != null)
            rows.Add(row);
        yield return ReleaseHeld();
        if (!heldReleased)
            lost.Add($"{prefab.name} stayed in hand: {heldReleaseNote}");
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
        && driver.HeldTarget(out var pos, out _)
        && Vector3.Distance(item.transform.position, pos) <= HoldSweep.MaxPoseError;

    /// <summary>
    /// Reads one hold as drawn. The fist is where the drawn hand closes on its controller's grip (DrawnHands.Pose at
    /// <see cref="DrawnHands.Factor"/>), taken from the drawn bone, never from the hold's own grip, which would read 0 by
    /// construction. Points on the drawn item map back to game size (<see cref="HeldItemScale.FromVisual"/>) for the
    /// colliders, and their gaps scale back to the drawn size.
    /// </summary>
    static SweepHold SweepRead(
        Character c,
        AvatarPoseDriver driver,
        Item item,
        ItemHoldInfo info,
        bool left,
        float landed,
        float gameForearm,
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
            SecondGap = float.NaN,
            GameSecondGap = float.NaN,
        };
        var mid = (info.BoundsMin + info.BoundsMax) * 0.5f;
        middle = t.TransformPoint(mid);
        if (vr != null)
            HeldItemPoints.World(item, vr.Hand(left), left, mid, out middle);
        fist = middle;
        if (
            rig == null
            || rightRig == null
            || !DrawnArm(c, left, out _, out var fore, out var hand)
        )
            return Judged(r, "no drawn arm or hand rig");
        var tip = DrawnHands.DrawnBone(hand.transform);
        var elbow = DrawnHands.DrawnBone(fore.transform);
        rig.ControllerToBone(out var lp, out var lr);
        fist = tip.position - tip.rotation * (Quaternion.Inverse(lr) * lp) * DrawnHands.Factor;

        // Levitation: the drawn fist off the drawn item, against the game's own fist: where the controller's origin
        // sits in the game's right hold, Hand_R on the hand bone, before any front or barrel turn. The game's preview
        // hand is no baseline: its bounds centre lies on the forearm, 0.14 m behind the wrist (hold-points.md).
        r.Gap =
            ItemSolidGap(item, HeldItemScale.FromVisual(item, fist), out int solid, out var near)
            * s;
        if (solid == 0)
            r.Gap = float.PositiveInfinity;
        var pivotR = info.HoldPivot(false);
        var gameFist = info.GripRight != null ? FistOnGrip(t, info.GripRight, rightRig) : pivotR;
        r.GameGap = DrawnGap(item, gameFist, pivotR, s);
        r.HandOff = Vector3.Distance(DrawnHandBone(c, left), HeldGripPoint(c, item, info, left));

        // The forearm's centre line, elbow toward the wrist, against the item; for the right hand also with that arm,
        // as it lies against its hand bone now, in the game's own hold (the bone on Hand_R, unturned).
        float radius = ForearmRadius(fore);
        var gripR = info.GripRight;
        var gripRot =
            gripR != null ? Quaternion.Inverse(t.rotation) * gripR.rotation : Quaternion.identity;
        var boneInv = Quaternion.Inverse(tip.rotation);
        float clear = float.PositiveInfinity,
            gameClear = float.PositiveInfinity;
        for (int i = 0; i <= 8; i++)
        {
            var p = Vector3.Lerp(elbow.position, tip.position, SweepForearmShare * i / 8f);
            clear = Mathf.Min(
                clear,
                ItemSolidGap(item, HeldItemScale.FromVisual(item, p), out _) * s
            );
            if (!left && gripR != null)
                gameClear = Mathf.Min(
                    gameClear,
                    DrawnGap(
                        item,
                        gripR.localPosition + gripRot * (boneInv * (p - tip.position)),
                        pivotR,
                        s
                    )
                );
        }
        if (!float.IsInfinity(clear))
            r.ForearmDepth = radius - clear;
        r.GameForearmDepth =
            left ? gameForearm
            : float.IsInfinity(gameClear) ? float.NaN
            : radius - gameClear;
        float wrist = ItemSolidGap(item, HeldItemScale.FromVisual(item, tip.position), out _) * s;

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

        if (driver.HeldTarget(out var pos, out var rot))
            r.PoseError = Vector3.Distance(t.position, pos);
        float poseAngle = Quaternion.Angle(t.rotation, rot);

        // The second hand's fist on Hand_L (the left hand bone there, as the game's left IK puts it), where this hold
        // has it and where the game's own right hold does.
        var leftRig = driver.HandRigOf(true);
        if (info.GripLeft != null && leftRig != null)
        {
            // The second bone sits on Hand_L as drawn (AvatarPoseDriver.JoinTwoHand), so the grip itself is the pivot.
            var second = FistOnGrip(t, info.GripLeft, leftRig);
            var gripL = info.GripLeft.localPosition;
            r.GameSecondGap = DrawnGap(item, second, gripL, s);
            r.SecondGap = DrawnGap(
                item,
                info.HoldLocal(second, left, primaryGrip: false),
                info.HoldLocal(gripL, left, primaryGrip: false),
                s
            );
        }
        float spacing =
            info.GripLeft != null && info.GripRight != null
                ? Vector3.Distance(info.GripLeft.localPosition, info.GripRight.localPosition)
                : float.NaN;

        // The drawn box too: a collider can stand off what is drawn (item-grab-shapes.csv), a box gap of 0 is
        // inconclusive and the shot decides.
        float box =
            vr != null
                ? Vector3.Distance(fist, HeldItemPoints.Nearest(item, vr.Hand(left), left, fist))
                : float.NaN;
        var fistLocal = t.InverseTransformPoint(HeldItemScale.FromVisual(item, fist));
        var nearLocal = t.InverseTransformPoint(near);
        return Judged(
            r,
            F(
                $"box {box:0.000} m, wrist {wrist:0.000} m, forearm r {radius:0.000}, pose {poseAngle:0} deg, second spacing {spacing:0.000} m (min {TwoHandPose.MinSpacing:0.00}), {info.Profile}, front {info.HasFront}, barrel {info.Barrel}, plane {info.LeftPlaneUsed}, x{s:0.00}, landed {landed:0.00} s; fist in item ({fistLocal.x:0.000}, {fistLocal.y:0.000}, {fistLocal.z:0.000}), nearest collider ({nearLocal.x:0.000}, {nearLocal.y:0.000}, {nearLocal.z:0.000}), Hand_R ({info.GripLocal.x:0.000}, {info.GripLocal.y:0.000}, {info.GripLocal.z:0.000})"
            )
        );
    }

    static SweepHold Judged(HoldReading r, string extra)
    {
        var v = HoldSweep.Judge(r);
        return new SweepHold
        {
            R = r,
            V = v,
            Brief = F(
                $"{v.Class} score {v.Score:0.0} ({v.Lead}) gap {r.Gap:0.000} m (game {r.GameGap:0.000}), hand off grip {r.HandOff:0.000}, forearm depth {r.ForearmDepth:0.000} (game {r.GameForearmDepth:0.000}), axis {r.Axis:0} deg (game {r.GameAxis:0}), off pose {r.PoseError:0.000} m, second {r.SecondGap:0.000} (game {r.GameSecondGap:0.000}){(v.Reason.Length > 0 ? ": " + v.Reason : "")}; {extra}"
            ),
        };
    }

    /// <summary>Where a hand closes on <paramref name="grip"/> (item frame): the controller origin of
    /// <paramref name="rig"/> with its hand bone on the grip, as AvatarPoseDriver.ItemInController puts it before any
    /// turn.</summary>
    static Vector3 FistOnGrip(Transform item, Transform grip, HandRig rig)
    {
        rig.ControllerToBone(out var lp, out var lr);
        GripMath.ItemInHand(
            grip.localPosition.N(),
            (Quaternion.Inverse(item.rotation) * grip.rotation).N(),
            lp.N(),
            lr.N(),
            out var pos,
            out var rot
        );
        return Quaternion.Inverse(rot.U()) * -pos.U();
    }

    /// <summary>A point of the item frame (game size) off the item's colliders as drawn: the item shrinks by
    /// <paramref name="s"/> about <paramref name="pivot"/> and the hand does not, so the point maps out from the pivot
    /// and the gap scales back.</summary>
    static float DrawnGap(Item item, Vector3 local, Vector3 pivot, float s) =>
        ItemSolidGap(item, item.transform.TransformPoint(pivot + (local - pivot) / s), out _) * s;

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

    /// <summary>An item name as a shot file name: letters and digits, the rest as dashes.</summary>
    static string SweepFileName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char ch in name)
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        return sb.ToString();
    }
}
