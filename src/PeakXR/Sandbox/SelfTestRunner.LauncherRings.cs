using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.597b: which PeakXR ring a host saw "next to the hook" that never changed (#447), on the two hook
/// launchers in each state the item passed through.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The launchers vr.597b walks, exact names: the session's ChainShooter, then the RescueHook.</summary>
    static readonly string[] LauncherRingItems = { "ChainShooter", "RescueHook" };

    /// <summary>
    /// vr.597b: each launcher on the ground 1.2 m ahead, aimed at by the open right hand, held in the right hand, the
    /// free left hand open 0.25 m under its second-grip line's middle for 1 s, stowed on the belt (the game's put-away,
    /// <c>EquipSlot(None)</c>), then held in the left hand. Each phase logs and shoots every ring drawn. Red when
    /// (A) a fuel or uses ring (HeldGauges, SlotGhosts) is drawn on a held or stowed item with <c>totalUses</c> 0 or 1,
    /// which can only read full until the game destroys it (Item.cs:463-467, Action_ReduceUses.cs:27-30), or
    /// (B) the second-grip ring is drawn the whole second under the barrel without its exact label
    /// (<see cref="SecondGripRing.Label"/>) on at least 90 % of the frames and on the last one. No ring there, or one
    /// under full strength after the second, is a setup that did not hold. With the label up, a first refusal must take
    /// it and the ring's label must come back (<see cref="LabelBackAfterRefusal"/>). The ground and aimed phases are
    /// recorded only. <c>UI.HeldItemGauges</c>, <c>UI.ActionHints</c> and <c>UI.FirstTimeRefusalLabels</c> are logged as
    /// found and turned on, <c>UI.ActionHintText</c> off, so only a label that forces its text can show (all put back
    /// after). The held phases give the item (<see cref="GiveAndHold"/>): neither ring reads how it came to
    /// the hand.
    /// </summary>
    IEnumerator LauncherRingsStep()
    {
        var c = Character.localCharacter;
        var gauges = SpatialFeature.Settings?.HeldItemGauges;
        var hints = AffordanceFeature.ActionHints;
        var hintText = AffordanceFeature.ActionHintText;
        var firstLabels = AffordanceFeature.FirstTimeRefusalLabels;
        if (
            c == null
            || gauges == null
            || hints == null
            || hintText == null
            || firstLabels == null
            || !Affordance.Enabled
        )
        {
            Fail("setup did not hold: no local character, ui.spatial or ui.affordance");
            yield break;
        }
        string settings = F(
            $"UI.HeldItemGauges {gauges.Value}, UI.ActionHints {hints.Value} as found, both on for the step; UI.ActionHintText {hintText.Value}, UI.FirstTimeRefusalLabels {firstLabels.Value} as found, off and on for the step; Interaction.RequireTwoHands {Interact.InteractConfig.Instance.RequireTwoHandsEntry?.Value.ToString() ?? "not bound"}, left as found"
        );
        Plugin.Log.LogInfo("[selftest] vr.597b " + settings);
        bool wasGauges = gauges.Value;
        bool wasHints = hints.Value;
        bool wasHintText = hintText.Value;
        bool wasFirstLabels = firstLabels.Value;
        ulong wasSeen = AffordanceRuntime.Seen;
        OnRestore(() =>
        {
            gauges.Value = wasGauges;
            hints.Value = wasHints;
            hintText.Value = wasHintText;
            firstLabels.Value = wasFirstLabels;
            AffordanceRuntime.Seen = wasSeen;
            Script(false).StickTouch = false;
        });
        gauges.Value = true;
        hints.Value = true;
        hintText.Value = false;
        firstLabels.Value = true;
        // Every red: "reproduced (A|B): ...", "setup did not hold: ...", or "<launcher> under: ..." when the label did
        // not go to a refusal or did not come back.
        var reproduced = new List<string>();
        var notes = new List<string> { settings };
        SnapshotItems();
        foreach (var launcher in LauncherRingItems)
        {
            // Exact: a missing item must not resolve to its variant (RescueHook_Infinite).
            var pick = FindItem(SandboxActions.Items, launcher);
            if (pick == null || !string.Equals(pick.name, launcher, StringComparison.Ordinal))
            {
                reproduced.Add("setup did not hold: " + launcher + " not in the database");
                continue;
            }
            EmptyHotbar(c);
            yield return LauncherRingPass(pick, reproduced, notes);
            if (!stepOk)
            {
                // A helper's own failure (a give that never reached the hand) is a setup failure, after what was found.
                failNote =
                    string.Join("; ", reproduced)
                    + (reproduced.Count > 0 ? "; " : "")
                    + "setup did not hold: "
                    + failNote
                    + " | "
                    + string.Join("; ", notes);
                yield break;
            }
            yield return ReleaseHeld();
            SweepNewItems();
            EmptyHotbar(c);
        }
        // The reproductions first, then the rest: each red says which it is.
        var fails = reproduced.FindAll(f => f.StartsWith("reproduced", StringComparison.Ordinal));
        fails.AddRange(
            reproduced.FindAll(f => !f.StartsWith("reproduced", StringComparison.Ordinal))
        );
        Conclude(fails, notes);
    }

    IEnumerator LauncherRingPass(Item pick, List<string> found, List<string> notes)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        string launcher = pick.name;
        string shot = "vr-597b-" + launcher + "-";
        bool a = false;
        bool b = false;

        // Ground and aimed, recorded only (C): a cue on the launcher before it is in this player's hand.
        yield return GripTo(false, 0f, 0.1f);
        yield return GripTo(true, 0f, 0.1f);
        // The spot is read after the turn: FaceOpenGround turns the rig.
        bool open = FaceOpenGround(c, rig);
        var spot = GroundAhead(1.2f);
        if (!open || !SandboxActions.SpawnItemAt(pick, spot))
            notes.Add(
                launcher + ": ground and aimed not recorded (no open ground ahead or no spawn)"
            );
        else
        {
            var go = SandboxActions.LastSpawned;
            spawned.Add(go);
            var world = go != null ? go.GetComponent<Item>() : null;
            yield return RestWithinReach(world, spot, 0.9f, 1.5f, 1.2f);
            if (world != null)
            {
                LookAtPoint(CentreOf(world));
                yield return Wait(0.5f);
                notes.Add(RingLine(launcher, "ground", Fuel(), ""));
                yield return ShotAt(shot + "ground", CentreOf(world));
                // The thumb resting, as vr.602 aims: no thumbs-up or ping-aim pose.
                Script(false).StickTouch = true;
                HandBesideHead(false);
                yield return AimFor(
                    rig,
                    false,
                    () => CentreOf(world),
                    0.6f,
                    () => ArmedItem(false) == world
                );
                notes.Add(RingLine(launcher, "aimed", Fuel(), ", armed " + ArmedId(false)));
                yield return ShotAt(shot + "aimed", CentreOf(world));
                Script(false).StickTouch = false;
            }
            // The staged copy goes: a launcher left in front can take a reaching hand (vr.597).
            SweepNewItems();
        }

        // Held in the right hand, the left resting aside.
        yield return GiveAndHold(pick, false);
        if (!stepOk)
            yield break;
        LocalHold.ItemInLeftHand = false;
        LocalHold.TwoHand = false;
        HeadFrame(out var head, out var forward, out var right);
        var rest = head - right * 0.35f - forward * 0.1f + Vector3.down * 0.7f;
        yield return MoveTrack(true, rest, 0.3f);
        yield return HeldRings(launcher, "held-R", false, found, notes, () => a = true);
        var held = HeldItem();

        // Under: the free hand open 0.25 m below the second-grip line's middle, held 1 s.
        var info = new ItemHoldInfo();
        if (held == null || !info.Bind(held) || !info.SecondLineWorld(false, out _, out _))
            found.Add(
                F($"setup did not hold: {launcher} under: no second-grip line in the right hand")
            );
        else
        {
            Vector3 Mid()
            {
                info.SecondLineWorld(false, out var la, out var lb);
                return (la + lb) * 0.5f;
            }
            LookAtPoint(Mid());
            yield return MoveTo(true, () => Mid() + Vector3.down * 0.25f, 0.3f);
            // The fade first, as vr.14c waits for it: the second is judged from the ring's first frame.
            yield return WaitFor(() => AffordanceRuntime.GripRingDrawn(true, out _, out _), 1f);
            bool ringAll = true;
            float minAlpha = 1f;
            string label = null;
            int frames = 0,
                labelFrames = 0;
            for (float end = Now + 1f; Now < end; )
            {
                SetHand(true, rig.Origin.InverseTransformPoint(Mid() + Vector3.down * 0.25f));
                yield return null;
                bool ring = AffordanceRuntime.GripRingDrawn(true, out _, out float alpha);
                ringAll &= ring;
                minAlpha = Mathf.Min(minAlpha, ring ? alpha : 0f);
                frames++;
                string text = LabelNow();
                if (text == SecondGripRing.Label)
                    labelFrames++;
                else if (label == null && !string.IsNullOrEmpty(text))
                    label = text;
            }
            bool labelAtEnd = LabelNow() == SecondGripRing.Label;
            float gap = Vector3.Distance(rig.Hand(true).position, Mid());
            AffordanceRuntime.GripRingDrawn(true, out _, out float endAlpha);
            string at = F(
                $", hand {gap:0.00} m from the line's middle, ring the whole second {ringAll} (min alpha {minAlpha:0.00}, end {endAlpha:0.00}), label '{SecondGripRing.Label}' on {labelFrames}/{frames} frames and at the end {labelAtEnd}, other text '{label ?? "none"}'"
            );
            notes.Add(RingLine(launcher, "under", Fuel(), at));
            bool labelled = false;
            if (
                gap < 0.2f
                || gap > 0.3f
                || HeldItem() != held
                || LocalHold.TwoHand
                || Script(true).Grip > 0f
            )
                found.Add(
                    F(
                        $"setup did not hold: {launcher} under: hand {gap:0.00} m from the line's middle (0.20-0.30), same item {HeldItem() == held}, joined {LocalHold.TwoHand}, grip {Script(true).Grip:0.00}"
                    )
                );
            else if (!ringAll && endAlpha > 0f)
                found.Add(
                    F(
                        $"setup did not hold: {launcher} under: the ring came and went in the second{at}"
                    )
                );
            else if (endAlpha <= 0f)
                found.Add(
                    F(
                        $"setup did not hold: {launcher} under: no second-grip ring with the open hand under the barrel{at}"
                    )
                );
            else if (endAlpha < 0.99f)
                found.Add(
                    F(
                        $"setup did not hold: {launcher} under: the second-grip ring not at full strength after 1 s{at}"
                    )
                );
            else if (!labelAtEnd || labelFrames < 0.9f * frames)
            {
                b = true;
                found.Add(
                    F(
                        $"reproduced (B): {launcher}: the second-grip ring drawn 1 s with no '{SecondGripRing.Label}' label{at}"
                    )
                );
            }
            else
                labelled = true;
            // The picture first: it shows the ring with its label, before a refusal takes the label.
            yield return ShotAt(shot + "under", Mid());
            if (labelled)
                yield return LabelBackAfterRefusal(launcher, Mid, found, notes);
        }
        yield return MoveTrack(true, rest, 0.3f);

        // Belt: the game's own put-away into the selected hotbar slot, as climbing stows it.
        var selected = c.refs.items.currentSelectedSlot;
        var inv = BodyInventory.Instance;
        int cell = -1;
        for (int i = 0; selected.IsSome && inv.Valid && i < inv.Count; i++)
            if (inv.Slot(i).GameSlot == selected.Value)
                cell = i;
        if (held == null || !held.UIData.canPocket || cell < 0 || !SlotGhosts.Showing)
            found.Add(
                F(
                    $"setup did not hold: {launcher} belt: can pocket {held != null && held.UIData.canPocket}, body slot {cell}, belt drawn {SlotGhosts.Showing}"
                )
            );
        else
        {
            byte game = selected.Value;
            c.refs.items.EquipSlot(Optionable<byte>.None);
            yield return WaitFor(() => HeldItem() == null, 2f);
            yield return WaitFor(() => c.refs.items.currentSelectedSlot.IsNone, 1f);
            yield return Wait(0.5f);
            var slot = c.player.GetItemSlot(game);
            if (
                HeldItem() != null
                || slot == null
                || slot.IsEmpty()
                || slot.prefab.itemID != pick.itemID
            )
                found.Add(
                    F($"setup did not hold: {launcher} belt: not stowed in hotbar slot {game}")
                );
            else
            {
                var ghost = SlotGhosts.Drawn(cell);
                if (ghost != null)
                    LookAtPoint(ghost.position);
                yield return Wait(0.3f);
                // SlotGhosts hides the ring under a menu or the laser: no proof it would not draw.
                bool drawn = SlotGhosts.UsesDrawn(cell, out float value) != null;
                string data = UsesData(slot.prefab, slot.data);
                notes.Add(RingLine(launcher, "belt", (drawn, value), data));
                if (UsesRingView.MenuOpen)
                    found.Add($"setup did not hold: {launcher} belt: a menu or the laser was up");
                else if (
                    JudgeUses(launcher, "belt", drawn, value, slot.prefab.totalUses, data, found)
                )
                    a = true;
                if (ghost != null)
                    yield return ShotAt(shot + "belt", ghost.position);
            }
        }

        // Held in the left hand: the mirrored hold. ReleaseHeld also clears a launcher a failed belt phase left in hand.
        yield return ReleaseHeld();
        SweepNewItems();
        yield return GiveAndHold(pick, true);
        if (!stepOk)
            yield break;
        LocalHold.ItemInLeftHand = true;
        LocalHold.TwoHand = false;
        HeadFrame(out head, out forward, out right);
        yield return MoveTrack(
            false,
            head + right * 0.35f - forward * 0.1f + Vector3.down * 0.7f,
            0.3f
        );
        yield return HeldRings(launcher, "held-L", true, found, notes, () => a = true);
        notes.Add(
            $"{launcher}: A {(a ? "reproduced" : "not reproduced")}, B {(b ? "reproduced" : "not reproduced")}"
        );
    }

    /// <summary>vr.597b, after the label verdict: the one label goes to a refusal whose text shows and comes back to the
    /// second-grip ring once that refusal has faded (#447). A first Locked refusal at the free left hand, as vr.220
    /// fires it at the right; the hand stays under the barrel throughout.</summary>
    IEnumerator LabelBackAfterRefusal(
        string launcher,
        Func<Vector3> mid,
        List<string> found,
        List<string> notes
    )
    {
        const DenyReason reason = DenyReason.Locked;
        var rig = VRRig.Instance;
        string want = DenyText.Label(reason);
        // Unseen again for each launcher: the first pass marks it seen.
        AffordanceRuntime.Seen &= ~(1ul << (int)reason);
        Affordance.ResetGate();
        if (!Affordance.DenyKeptAtHand(true, reason))
        {
            found.Add($"setup did not hold: {launcher} under: the Locked refusal was not accepted");
            yield break;
        }
        float fired = Now;
        string text = null;
        bool took = false;
        while (!took && Now - fired < 0.5f)
        {
            SetHand(true, rig.Origin.InverseTransformPoint(mid() + Vector3.down * 0.25f));
            yield return null;
            text = LabelNow();
            took = text != null && text.StartsWith(want, StringComparison.Ordinal);
        }
        if (!took)
        {
            found.Add(
                $"{launcher} under: a first Locked refusal with the second-grip label up showed '{text ?? "none"}' for 0.5 s, not '{want}': the ring kept the label from a refusal (#447)"
            );
            yield break;
        }
        float tookAfter = Now - fired;
        bool back = false;
        while (!back && Now - fired < DenyFade.Duration + 0.5f)
        {
            SetHand(true, rig.Origin.InverseTransformPoint(mid() + Vector3.down * 0.25f));
            yield return null;
            text = LabelNow();
            back = text == SecondGripRing.Label;
        }
        if (!back)
            found.Add(
                F(
                    $"{launcher} under: the second-grip label was not back {DenyFade.Duration + 0.5f:0.0} s after the refusal (label '{text ?? "none"}', ring drawn {AffordanceRuntime.GripRingDrawn(true, out _, out _)})"
                )
            );
        else
            notes.Add(
                F(
                    $"{launcher} under: a first Locked refusal took the label after {tookAfter:0.00} s, the second-grip label was back {Now - fired:0.00} s after it"
                )
            );
    }

    /// <summary>The held phase: the item in the natural hold, the eyes on the hand, every ring and the item's uses read;
    /// rule A judged (<see cref="JudgeUses"/>), <paramref name="tripped"/> called when it trips.</summary>
    IEnumerator HeldRings(
        string launcher,
        string phase,
        bool left,
        List<string> found,
        List<string> notes,
        Action tripped
    )
    {
        var rig = VRRig.Instance;
        yield return Wait(0.8f);
        yield return GripTo(!left, 0f, 0.05f);
        yield return GripTo(left, 1f, 0.1f);
        yield return HoldNaturally(left);
        LookAtPoint(rig.Hand(left).position);
        yield return Wait(0.5f);
        var held = HeldItem();
        if (held == null || held.data == null || held.UIData == null)
        {
            found.Add($"setup did not hold: {launcher} {phase}: not in hand");
            yield break;
        }
        var fuel = Fuel();
        // A ring hidden by a menu or the laser (HeldGauges.Tick) is no proof it would not draw.
        string data =
            UsesData(held, held.data)
            + F(
                $", menu or laser up {UsesRingView.MenuOpen}, other hand {Vector3.Distance(rig.Hand(true).position, rig.Hand(false).position):0.00} m off"
            );
        notes.Add(RingLine(launcher, phase, fuel, data));
        if (UsesRingView.MenuOpen)
            found.Add($"setup did not hold: {launcher} {phase}: a menu or the laser was up");
        else if (JudgeUses(launcher, phase, fuel.Drawn, fuel.Value, held.totalUses, data, found))
            tripped();
        yield return ShotAt($"vr-597b-{launcher}-{phase}", rig.Hand(left).position);
    }

    /// <summary>Rule A: a uses ring on an item of 0 or 1 uses can only read full (Item.cs:463-467 sets it to 1, and
    /// the one use destroys the item). Unlimited items (-1) are out: their ring follows some other value.</summary>
    static bool JudgeUses(
        string launcher,
        string phase,
        bool drawn,
        float value,
        int totalUses,
        string data,
        List<string> found
    )
    {
        if (!drawn || totalUses < 0 || totalUses > 1)
            return false;
        found.Add(
            F(
                $"reproduced (A): {launcher} {phase}: a uses ring reading {value:0.00} on an item of {totalUses} use(s){data}"
            )
        );
        return true;
    }

    /// <summary>The held fuel ring now (HeldGauges), drawn and its value.</summary>
    static (bool Drawn, float Value) Fuel()
    {
        var gauges = SpatialRuntime.Gauges;
        float value = -1f;
        bool drawn = gauges != null && gauges.FuelDrawn(out _, out value);
        return (drawn, value);
    }

    /// <summary>The item's uses as the rings read them; TryGetDataEntry, as HeldGauges does, so the read adds no
    /// entry (GetData would, and a new UseRemainingPercentage entry draws a ring).</summary>
    static string UsesData(Item prefab, ItemInstanceData data)
    {
        string uses =
            data.TryGetDataEntry<OptionableIntItemData>(DataEntryKey.ItemUses, out var u)
            && u.HasData
                ? F($"{u.Value}")
                : "none";
        string left = data.TryGetDataEntry<FloatItemData>(
            DataEntryKey.UseRemainingPercentage,
            out var f
        )
            ? F($"{f.Value:0.00}")
            : "none";
        return F(
            $", totalUses {prefab.totalUses}, ItemUses {uses}, UseRemainingPercentage {left}, hideFuel {prefab.UIData.hideFuel}"
        );
    }

    /// <summary>Logs and returns one phase's line: the fuel ring, both second-grip rings, the target prompt's hold ring,
    /// the shown button labels and the affordance label.</summary>
    static string RingLine(
        string launcher,
        string phase,
        (bool Drawn, float Value) fuel,
        string extra
    )
    {
        var rig = VRRig.Instance;
        static string Grip(bool left) =>
            AffordanceRuntime.GripRingDrawn(left, out _, out float alpha)
                ? F($"{alpha:0.00}")
                : "off";
        // Radius 0: no clash can match, only the shown plates are counted.
        LabelClash(rig.Head.position, rig.Head.position + rig.Head.forward, 0f, out int labels);
        string hint = AffordanceRuntime.LabelShown ? AffordanceRuntime.LabelText : null;
        string line = F(
            $"{launcher} {phase}: fuel ring {fuel.Drawn}/{(fuel.Drawn ? F($"{fuel.Value:0.00}") : "none")}, grip ring L/R {Grip(true)}/{Grip(false)}, hold ring {TargetPrompt.Drawn(PromptVerb.Hold)}, labels {labels}, hint '{hint ?? "none"}'{extra}"
        );
        Plugin.Log.LogInfo("[selftest] vr.597b " + line);
        return line;
    }
}
