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
    /// <summary>The old fuel arc's size, degrees: the new held ring must be about three times it.</summary>
    const float OldFuelDegrees = 2.6f;

    /// <summary>
    /// ui.07: a Lantern held in the natural hold, left hand then right, at 40%, 0% and full: at 40% and 0% the ring by
    /// the hand is drawn with that value, about <see cref="HeldGauges.FuelDegrees"/> across as the eye sees it (at
    /// least three times the old arc), on the hand's inner side and clear of every shown button label's plate; full,
    /// it is hidden (Core <see cref="UsesRing.ShowHeld"/>). Then the belt with a Lantern at 40%, an Apple and Bandages:
    /// each slot's ring follows the hotbar's rule (<see cref="UsesRing.Shown"/>) and no ring reaches a neighbour's.
    /// Then a worn Jetpack at 50%: its ring on the wrist reads 0.5, past the status bar's end (wrist HUD only).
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
                bool drawn = gauges != null && gauges.FuelDrawn(out _, out _);
                string at = $"{hand} {level:0%}";
                if (!UsesRing.ShowHeld(level))
                {
                    if (drawn)
                        fails.Add($"{at}: a ring by the hand at full");
                    continue;
                }
                if (!drawn)
                {
                    fails.Add($"{at}: no ring by the hand");
                    continue;
                }
                gauges.FuelDrawn(out var root, out float value);
                var eye = rig.Head.position;
                var handPos = rig.Hand(left).position;
                var toRing = root.position - eye;
                float degrees =
                    2f * Mathf.Atan2(root.lossyScale.x * 0.5f, toRing.magnitude) * Mathf.Rad2Deg;
                // Inner side as seen: toward the viewer's right of a left hand, left of a right hand.
                var toHand = handPos - eye;
                var viewRight = Vector3.Cross(Vector3.up, toHand).normalized;
                float side = Vector3.Dot(root.position - handPos, viewRight);
                bool inner = left ? side > 0f : side < 0f;
                string clash = LabelClash(eye, root.position, degrees * 0.5f);
                notes.Add(
                    F(
                        $"{at}: value {value:0.00}, {degrees:0.0} deg across, {side:+0.00;-0.00} m to the view right of the hand{(clash != null ? ", " + clash : "")}"
                    )
                );
                if (Mathf.Abs(value - level) > 0.01f)
                    fails.Add(F($"{at}: ring reads {value:0.00}"));
                if (degrees < 2.8f * OldFuelDegrees || degrees > HeldGauges.FuelDegrees * 1.2f)
                    fails.Add(F($"{at}: ring {degrees:0.0} deg across"));
                if (!inner)
                    fails.Add($"{at}: ring on the hand's outer side, where the labels go");
                if (clash != null)
                    fails.Add($"{at}: {clash}");
            }
            yield return ShotAt($"ui-07-held-{hand}", rig.Hand(left).position);
            yield return ReleaseHeld();
            EmptyHotbar(c);
        }

        // The belt: the hotbar's rule per slot, and room between neighbours.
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
            Vector3? last = null;
            float lastSize = 0f;
            for (int i = 0; i < inv.Count; i++)
            {
                int game = inv.Slot(i).GameSlot;
                if (game >= BodySlotLayout.MaxHotbar)
                    continue;
                var itemSlot = c.player.GetItemSlot((byte)game);
                var prefab = itemSlot != null && !itemSlot.IsEmpty() ? itemSlot.prefab : null;
                float want =
                    prefab != null
                        ? UsesRing.Shown(
                            itemSlot.data.TryGetDataEntry<FloatItemData>(
                                DataEntryKey.UseRemainingPercentage,
                                out var entry
                            ),
                            prefab.UIData.hideFuel,
                            entry != null ? entry.Value : 0f
                        )
                        : -1f;
                var ring = SlotGhosts.UsesDrawn(i, out float value);
                string what = prefab != null ? prefab.name : "empty";
                notes.Add(
                    F(
                        $"slot {game} {what}: ring {(ring != null ? value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "none")} (hotbar {want:0.00})"
                    )
                );
                if (
                    (ring != null) != (want >= 0f)
                    || (ring != null && Mathf.Abs(value - want) > 0.01f)
                )
                    fails.Add(
                        F(
                            $"slot {game} {what}: ring {(ring != null ? value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "none")}, hotbar shows {want:0.00}"
                        )
                    );
                var ghost = SlotGhosts.Drawn(i);
                if (ghost == null)
                    continue;
                float size = ghost.lossyScale.x * SlotGhosts.UsesSize;
                if (
                    last.HasValue
                    && Vector3.Distance(last.Value, ghost.position) < (size + lastSize) * 0.5f
                )
                    fails.Add($"slot {game}'s ring reaches its neighbour's");
                last = ghost.position;
                lastSize = size;
            }
            var middle = SlotGhosts.Drawn(1);
            if (middle != null)
                yield return ShotAt("ui-07-belt", middle.position);
        }
        EmptyHotbar(c);

        // A worn Jetpack at 50% on the wrist.
        if (!c.player.AddItem(jetpack.itemID, null, out var pack) || pack == null)
        {
            Fail("the Jetpack did not go on the back: " + SandboxActions.LastMessage);
            yield break;
        }
        OnRestore(() => c.player.EmptySlot(Optionable<byte>.Some(3)));
        SetUses(pack.data, 0.5f, 100f);
        var cfg = UI.World.UIWorldFeature.Settings;
        // The status bar on the wrist, as ui.05: a player's TopOfView leaves the wrist without it.
        if (cfg != null)
        {
            var view = cfg.StaminaView.Value;
            cfg.StaminaView.Value = UI.World.StaminaView.Wrist;
            OnRestore(() => cfg.StaminaView.Value = view);
        }
        if (cfg == null || cfg.Hud.Value != UI.World.HudMode.Wrist)
            notes.Add("UI.HUD.HudMode is not Wrist: the pack ring not checked");
        else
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
            LookAtPoint(UI.World.HudSplit.WristPosition);
            yield return Wait(1f);
            var wrist = SpatialRuntime.Wrist;
            if (wrist == null || !wrist.PackDrawn(out var root, out float value))
                fails.Add("no jetpack ring on the wrist");
            else
            {
                var centre = UI.World.HudSplit.WristPosition;
                var rot = UI.World.HudSplit.WristRotation;
                float along = Mathf.Abs(Vector3.Dot(root.position - centre, rot * Vector3.right));
                float clear =
                    along - root.lossyScale.x * 0.5f - UI.World.HudSplit.WristWidthMeters * 0.5f;
                float eye = Vector3.Distance(root.position, rig.Head.position);
                float degrees = 2f * Mathf.Atan2(root.lossyScale.x * 0.5f, eye) * Mathf.Rad2Deg;
                notes.Add(
                    F(
                        $"jetpack ring {value:0.00}, {degrees:0.0} deg across, {clear * 100f:0.0} cm past the bar's end"
                    )
                );
                if (Mathf.Abs(value - 0.5f) > 0.01f)
                    fails.Add(F($"jetpack ring reads {value:0.00}"));
                if (clear < 0f)
                    fails.Add(F($"jetpack ring overlaps the bar by {-clear * 100f:0.0} cm"));
                if (degrees < WristExtras.PackDegrees * 0.8f)
                    fails.Add(F($"jetpack ring {degrees:0.0} deg across"));
                yield return ShotAt("ui-07-wrist", centre);
            }
        }
        c.player.EmptySlot(Optionable<byte>.Some(3));
        yield return Wait(0.3f);
        if (SpatialRuntime.Wrist != null && SpatialRuntime.Wrist.PackDrawn(out _, out _))
            fails.Add("the jetpack ring stayed after the pack came off");
        Conclude(fails, notes);
    }

    /// <summary>The first shown button label whose plate comes within <paramref name="radiusDegrees"/> of
    /// <paramref name="centre"/> as seen from <paramref name="eye"/>, or null.</summary>
    static string LabelClash(Vector3 eye, Vector3 centre, float radiusDegrees)
    {
        var dir = centre - eye;
        foreach (ItemPrompt prompt in System.Enum.GetValues(typeof(ItemPrompt)))
        {
            if (
                !ButtonLabels.TryParts(prompt, out _, out var plate)
                || !plate.gameObject.activeInHierarchy
            )
                continue;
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
