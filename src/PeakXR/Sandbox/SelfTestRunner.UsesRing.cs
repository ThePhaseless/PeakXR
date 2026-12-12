using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>ui.07: an item's fuel and uses drawn as rings in VR (#256).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary><see cref="BeltContrast"/> with the hands aside (as vr.634's rest case): the hand steps' resting
    /// forearms lie over the outer cells, which fade there and went unread (#337).</summary>
    IEnumerator BeltContrastAside(List<string> fails, List<string> notes)
    {
        yield return HandsAside();
        yield return WaitFor(
            () =>
            {
                for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
                    if (SlotGhosts.Cover(i) < 1f)
                        return false;
                return true;
            },
            2f
        );
        BeltContrast(fails, notes);
    }

    /// <summary>The belt as drawn reads on bright sand at least as well as before the game's look: each game cell's
    /// outline against its backing (colours read back from the materials, Core <see cref="SlotCell"/>) and the uses
    /// rings' dark edge against white, and no cell's corners cross its uses ring's band. The alphas are judged without
    /// the cover fade (<see cref="SlotGhosts.Cover"/>), which is about a hand in front, not the cell's look. Adds a
    /// note, and a fail for each slot or edge that does not read, for a cell not drawn and for one a hand, arm or held
    /// item covers (only a note in hold mode, where the hands are a person's).</summary>
    static void BeltContrast(List<string> fails, List<string> notes)
    {
        float old = SlotCell.OldRingContrast(SlotCell.BrightGround);
        for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
        {
            if (SlotGhosts.CellCrossesUses(i, out float reach, out float hole))
                fails.Add(
                    F(
                        $"belt cell {i} reaches {reach:0.0000} m from its centre, past its uses ring's {hole:0.0000} m hole"
                    )
                );
            if (!SlotGhosts.CellDrawn(i, out var frame, out var backing))
            {
                fails.Add($"belt cell {i} not drawn as the game cell: contrast not checked");
                continue;
            }
            float cover = SlotGhosts.Cover(i);
            // Below the floor the material's alpha can lag the cover (Pose skips a colour change under ~1e-5).
            if (cover < BeltCoveredMax)
            {
                (SelfTestFeature.Hold ? notes : fails).Add(
                    F(
                        $"belt cell {i} covered by {SlotGhosts.CoveredBy(i)} (cover {cover:0.00}): contrast not checked"
                    )
                );
                continue;
            }
            float outline = frame.a / cover;
            float under = backing.a / cover;
            float ratio = SlotCell.StrokeContrast(
                Contrast.Luminance(new System.Numerics.Vector3(frame.r, frame.g, frame.b)),
                outline,
                under,
                SlotCell.BrightGround
            );
            notes.Add(
                F(
                    $"cell {i}: outline a {outline:0.00} over backing a {under:0.00}, {ratio:0.00}:1 on sand (old ring {old:0.00}:1, cover {cover:0.00})"
                )
            );
            if (ratio < old)
                fails.Add(
                    F(
                        $"belt cell {i} reads {ratio:0.00}:1 on sand, under the old ring's {old:0.00}:1"
                    )
                );
        }
        var edge = UI.Common.UsesRingView.DrawnEdge;
        float edgeRatio = Contrast.Ratio(
            Contrast.Luminance(new System.Numerics.Vector3(edge.r, edge.g, edge.b)),
            1f
        );
        notes.Add(F($"uses ring edge {edgeRatio:0.0}:1 against white"));
        if (edgeRatio < 3f)
            fails.Add(F($"the uses ring's edge reads {edgeRatio:0.0}:1 against white, under 3:1"));
    }

    /// <summary>The old fuel arc's size, degrees: the new held ring must be about three times it.</summary>
    const float OldFuelDegrees = 2.6f;

    /// <summary>
    /// ui.07: a Lantern held in the natural hold, left hand then right, at 40%, 0% and full: the ring by the hand reads
    /// that value, about <see cref="HeldGauges.FuelDegrees"/> across as the eye sees it (at least three times the old
    /// arc), on the hand's inner side and clear of every shown button label's plate. Then the belt with a Lantern at
    /// 40%, an Apple and Bandages: each slot's ring matches the game's own hidden hotbar cell (its fuel bar shown or
    /// not, and its fill, InventoryItemUI.TrySetFuel, A/InventoryItemUI.cs:159-181), and no ring reaches a
    /// neighbour's. Then a worn Jetpack at 50% (only with nothing worn already): with the stamina bar on the wrist and
    /// then at the top of view, its ring reads what the game's backpack cell does and sits just past the bar frame's
    /// left end; it goes when the pack comes off.
    /// </summary>
    IEnumerator UsesRingStep()
    {
        var s = SpatialFeature.Settings;
        if (s == null || !s.HeldItemGauges.Value)
        {
            stepSkip = "UI.HeldItemGauges is off";
            yield break;
        }
        var c = Character.localCharacter;
        var lantern = FindItem(SandboxActions.Items, "Lantern");
        var apple = FindItem(SandboxActions.Items, "Apple");
        var bandages = FindItem(SandboxActions.Items, "Bandages");
        var jetpack = FindItem(SandboxActions.Items, "Jetpack");
        if (lantern == null || apple == null || bandages == null || jetpack == null)
        {
            stepSkip = "Lantern, Apple, Bandages or Jetpack missing from the database";
            yield break;
        }
        var rig = VRRig.Instance;
        var gui = GUIManager.instance;
        // The label clearance needs the labels shown, as a player who uses them has them.
        if (!s.ButtonLabels.Value)
        {
            s.ButtonLabels.Value = true;
            OnRestore(() => s.ButtonLabels.Value = false);
        }
        var fails = new List<string>();
        var notes = new List<string>();

        EmptyHotbar(c);
        foreach (bool left in new[] { true, false })
        {
            string hand = left ? "left" : "right";
            yield return GiveAndHold(lantern);
            if (!stepOk)
                yield break;
            LocalHold.ItemInLeftHand = left;
            LocalHold.TwoHand = false;
            yield return Wait(0.8f);
            yield return HoldNaturally(left);
            LookAtPoint(rig.Hand(left).position);
            var held = HeldItem();
            var lamp = held != null ? held.GetComponent<Lantern>() : null;
            if (held == null || held.data == null || lamp == null)
            {
                Fail($"no lantern in the {hand} hand");
                yield break;
            }
            foreach (float level in new[] { 0.4f, 0f, 1f })
            {
                SetUses(held.data, level, lamp.startingFuel);
                yield return Wait(0.5f);
                var gauges = SpatialRuntime.Gauges;
                string at = $"{hand} {level:0%}";
                if (gauges == null || !gauges.FuelDrawn(out var root, out float value))
                {
                    fails.Add($"{at}: no ring by the hand");
                    continue;
                }
                var eye = rig.Head.position;
                var handPos = rig.Hand(left).position;
                var toRing = root.position - eye;
                float degrees =
                    2f * Mathf.Atan2(root.lossyScale.x * 0.5f, toRing.magnitude) * Mathf.Rad2Deg;
                // Inner side as seen: toward the viewer's right of a left hand, left of a right hand.
                var viewRight = Vector3.Cross(Vector3.up, handPos - eye).normalized;
                float side = Vector3.Dot(root.position - handPos, viewRight);
                bool inner = left ? side > 0f : side < 0f;
                string clash = LabelClash(eye, root.position, degrees * 0.5f, out int labels);
                notes.Add(
                    F(
                        $"{at}: value {value:0.00}, {degrees:0.0} deg across, {side:+0.00;-0.00} m to the view right of the hand, {labels} label(s) checked{(clash != null ? ", " + clash : "")}"
                    )
                );
                if (Mathf.Abs(value - level) > 0.01f)
                    fails.Add(F($"{at}: ring reads {value:0.00}"));
                if (degrees < 2.8f * OldFuelDegrees || degrees > HeldGauges.FuelDegrees * 1.2f)
                    fails.Add(F($"{at}: ring {degrees:0.0} deg across"));
                if (!inner)
                    fails.Add($"{at}: ring on the hand's outer side, where the labels go");
                if (labels == 0)
                    fails.Add($"{at}: no button label shown to check the ring against");
                if (clash != null)
                    fails.Add($"{at}: {clash}");
            }
            yield return ShotAt($"ui-07-held-{hand}", rig.Hand(left).position);
            yield return ReleaseHeld();
            EmptyHotbar(c);
        }

        // The belt, judged against the game's own hotbar cells, which it keeps driving while hidden.
        foreach (var item in new[] { lantern, apple, bandages })
        {
            if (!c.player.AddItem(item.itemID, null, out var slot) || slot == null)
            {
                Fail($"no free slot for the {item.name}");
                yield break;
            }
            if (item == lantern)
                SetUses(slot.data, 0.4f, item.GetComponent<Lantern>().startingFuel);
            else if (item.totalUses > 0)
                SetUses(slot.data, 1f, 0f);
        }
        yield return Wait(0.5f);
        var inv = BodyInventory.Instance;
        if (!SlotGhosts.Showing)
            notes.Add(
                "belt not drawn (Inventory.SlotGhosts or BodySlots off): belt rings not checked"
            );
        else
        {
            Transform last = null;
            for (int i = 0; i < inv.Count; i++)
            {
                int game = inv.Slot(i).GameSlot;
                if (
                    game >= BodySlotLayout.MaxHotbar
                    || gui.items == null
                    || game >= gui.items.Length
                )
                    continue;
                var cell = gui.items[game];
                var itemSlot = c.player.GetItemSlot((byte)game);
                string what =
                    itemSlot != null && !itemSlot.IsEmpty() ? itemSlot.prefab.name : "empty";
                float want =
                    cell.fuelBar != null && cell.fuelBar.activeSelf
                        ? cell.fuelBarFill.fillAmount
                        : -1f;
                var ring = SlotGhosts.UsesDrawn(i, out float value);
                string shown = ring != null ? F($"{value:0.00}") : "none";
                notes.Add(F($"slot {game} {what}: ring {shown} (hotbar bar {want:0.00})"));
                if (
                    (ring != null) != (want >= 0f)
                    || (ring != null && Mathf.Abs(value - want) > 0.01f)
                )
                    fails.Add(F($"slot {game} {what}: ring {shown}, the hotbar's bar {want:0.00}"));
                var ghost = SlotGhosts.Drawn(i);
                if (ghost == null)
                    continue;
                // Rings as drawn, hover included; a millimetre of tolerance.
                if (
                    last != null
                    && Vector3.Distance(last.position, ghost.position)
                        < (ghost.lossyScale.x + last.lossyScale.x) * SlotCell.UsesSize * 0.5f
                            - 0.001f
                )
                    fails.Add($"slot {game}'s ring reaches its neighbour's");
                last = ghost;
            }
            yield return BeltContrastAside(fails, notes);
            var middle = SlotGhosts.Drawn(1);
            if (middle != null)
                yield return ShotAt("ui-07-belt", middle.position);
        }
        EmptyHotbar(c);

        // A worn Jetpack at 50%, by the stamina bar wherever it is drawn.
        if (!c.player.backpackSlot.IsEmpty())
        {
            notes.Add(
                $"a {c.player.backpackSlot.backpackType} is already worn: the pack ring not checked"
            );
            Conclude(fails, notes);
            yield break;
        }
        if (!c.player.AddItem(jetpack.itemID, null, out var pack) || pack == null)
        {
            Fail("the Jetpack did not go on the back: " + SandboxActions.LastMessage);
            yield break;
        }
        OnRestore(() => c.player.EmptySlot(Optionable<byte>.Some(3)));
        SetUses(pack.data, 0.5f, 100f);
        var cfg = UI.World.UIWorldFeature.Settings;
        if (cfg == null || cfg.Hud.Value != UI.World.HudMode.Wrist)
            notes.Add("UI.HUD.HudMode is not Wrist: the pack ring checked by the bar where it is");
        var view = cfg != null ? cfg.StaminaView.Value : UI.World.StaminaView.Wrist;
        if (cfg != null)
            OnRestore(() => cfg.StaminaView.Value = view);
        foreach (var where in new[] { UI.World.StaminaView.Wrist, UI.World.StaminaView.TopOfView })
        {
            if (cfg != null)
                cfg.StaminaView.Value = where;
            bool wrist =
                cfg != null
                && cfg.Hud.Value == UI.World.HudMode.Wrist
                && where == UI.World.StaminaView.Wrist;
            if (wrist)
            {
                bool wl = cfg.WristLeft;
                yield return MoveTo(
                    wl,
                    () => rig.Head.position + Flat(rig.Head.forward) * 0.35f + Vector3.up * 0.05f,
                    0.5f
                );
                var away = Flat(Script(wl).Position - VRInput.HeadPosition);
                Script(wl).Rotation = HandLook(
                    Vector3.up,
                    Vector3.Cross(away * (wl ? -1f : 1f), Vector3.up)
                );
            }
            yield return Wait(1f);
            float want =
                gui.backpack != null
                && gui.backpack.fuelBar != null
                && gui.backpack.fuelBar.activeSelf
                    ? gui.backpack.fuelBarFill.fillAmount
                    : -1f;
            var gauges = SpatialRuntime.Gauges;
            if (gauges == null || !gauges.PackDrawn(out var root, out float value, out var frame))
            {
                fails.Add(F($"{where}: no jetpack ring (the backpack cell's bar {want:0.00})"));
                continue;
            }
            var corners = new Vector3[4];
            frame.GetWorldCorners(corners);
            var leftEnd = (corners[0] + corners[1]) * 0.5f;
            var right = (corners[3] - corners[0]).normalized;
            float radius = root.lossyScale.x * 0.5f;
            // Past the left end, toward the bar's own left, and no farther than a ring from it.
            float clear = -Vector3.Dot(root.position - leftEnd, right) - radius;
            float off = Vector3.Distance(root.position, leftEnd) - radius;
            float eye = Vector3.Distance(root.position, rig.Head.position);
            float degrees = 2f * Mathf.Atan2(radius, eye) * Mathf.Rad2Deg;
            notes.Add(
                F(
                    $"{where}: jetpack ring {value:0.00} (backpack cell {want:0.00}), {degrees:0.0} deg across, {clear * 100f:0.0} cm clear of the bar's left end"
                )
            );
            if (want < 0f || Mathf.Abs(value - want) > 0.01f)
                fails.Add(
                    F($"{where}: jetpack ring reads {value:0.00}, the backpack cell {want:0.00}")
                );
            if (clear < 0f)
                fails.Add(F($"{where}: jetpack ring overlaps the bar by {-clear * 100f:0.0} cm"));
            if (degrees < HeldGauges.PackMinDegrees * 0.95f)
                fails.Add(
                    F(
                        $"{where}: jetpack ring {degrees:0.0} deg across, under {HeldGauges.PackMinDegrees:0.0}"
                    )
                );
            if (off > radius * 2f)
                fails.Add(F($"{where}: jetpack ring {off * 100f:0.0} cm from the bar's end"));
            yield return ShotAt($"ui-07-pack-{where}", root.position);
        }
        c.player.EmptySlot(Optionable<byte>.Some(3));
        yield return Wait(0.3f);
        if (SpatialRuntime.Gauges != null && SpatialRuntime.Gauges.PackDrawn(out _, out _, out _))
            fails.Add("the jetpack ring stayed after the pack came off");
        Conclude(fails, notes);
    }

    /// <summary>The first shown button label whose plate comes within <paramref name="radiusDegrees"/> of
    /// <paramref name="centre"/> as seen from <paramref name="eye"/>, or null; <paramref name="checkedCount"/> counts
    /// the shown plates.</summary>
    static string LabelClash(Vector3 eye, Vector3 centre, float radiusDegrees, out int checkedCount)
    {
        checkedCount = 0;
        var dir = centre - eye;
        foreach (ItemPrompt prompt in System.Enum.GetValues(typeof(ItemPrompt)))
        {
            if (
                !ButtonLabels.TryParts(prompt, out _, out var plate)
                || !plate.gameObject.activeInHierarchy
            )
                continue;
            checkedCount++;
            var rt = plate.rectTransform;
            // Where the eye's line to the ring crosses the plate's plane, clamped into the plate.
            var plane = new Plane(rt.forward, rt.position);
            if (!plane.Raycast(new Ray(eye, dir), out float t))
                continue;
            var local = (Vector2)rt.InverseTransformPoint(eye + dir.normalized * t);
            var r = rt.rect;
            local.x = Mathf.Clamp(local.x, r.xMin, r.xMax);
            local.y = Mathf.Clamp(local.y, r.yMin, r.yMax);
            float off = Vector3.Angle(dir, rt.TransformPoint(local) - eye);
            if (off < radiusDegrees)
                return F($"{prompt} label {off:0.0} deg from the ring's centre");
        }
        return null;
    }
}
