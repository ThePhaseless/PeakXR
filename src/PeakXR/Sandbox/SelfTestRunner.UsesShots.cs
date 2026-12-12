using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>ui.07b: pictures of an item's fuel and uses in VR, for a before/after comparison (#256).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The fill levels the pictures show, as the share left.</summary>
    static readonly float[] UsesShotLevels = { 1f, 0.4f, 0f };

    /// <summary>
    /// A Lantern held in the natural hold, in the left hand and then the right, at 100%, 40% and 0% fuel; the belt
    /// with a Lantern at 40%, an Apple and Bandages; the wrist raised like a watch with a worn Jetpack at 50%. Each
    /// pose logs <c>ui.07b shot &lt;name&gt;</c>, holds <see cref="GripShotHold"/> s, then takes its own eye shot. It
    /// judges nothing and uses only what every build has, so the same step runs on a build before the change.
    /// The values are written the way the game keeps them: the slot's or item's instance data (Fuel and
    /// UseRemainingPercentage, Lantern.cs:156-172, CharacterBackpackHandler.cs:166-178), and a pocketed item gets
    /// the full entry that Item.Start gives every item with uses (Item.cs:457-468). The lantern stays unlit, so
    /// nothing rewrites them.
    /// </summary>
    IEnumerator UsesShotsStep(string id)
    {
        if (filter == null || !filter.Matches(id))
        {
            stepSkip =
                $"runs only when chosen by name ({SelfTestFeature.OnlyFlag} ...,{id}): pictures for a comparison, it judges nothing";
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
        string note = "";
        IEnumerator Shot(string name, System.Func<Vector3> at)
        {
            yield return Wait(0.8f);
            Plugin.Log.LogInfo($"[selftest] ui.07b shot {name}");
            yield return Wait(GripShotHold);
            yield return ShotAt($"ui-07b-{name}", at());
        }

        EmptyHotbar(c);
        foreach (bool left in new[] { true, false })
        {
            yield return GiveAndHold(lantern);
            if (!stepOk)
                yield break;
            LocalHold.ItemInLeftHand = left;
            LocalHold.TwoHand = false;
            yield return Wait(0.8f);
            yield return HoldNaturally(left);
            var held = HeldItem();
            var lamp = held != null ? held.GetComponent<Lantern>() : null;
            foreach (float level in UsesShotLevels)
            {
                if (held == null || held.data == null)
                    break;
                SetUses(held.data, level, lamp != null ? lamp.startingFuel : 0f);
                LookAtPoint(rig.Hand(left).position);
                yield return Shot(
                    $"held-{Mathf.RoundToInt(level * 100f)}-{(left ? "left" : "right")}",
                    () => rig.Hand(left).position
                );
            }
            yield return ReleaseHeld();
            EmptyHotbar(c);
        }

        // The belt: three pocketed items, as a player carries them.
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
            note += F(
                $"{item.name}: totalUses {item.totalUses}, hideFuel {item.UIData.hideFuel}; "
            );
        }
        // The belt redraws on its next LateUpdate: judge it then, as ui.07 does.
        yield return Wait(0.5f);
        HeadFrame(out var eyes, out var forward, out _);
        System.Func<Vector3> belt = () =>
        {
            var middle = SlotGhosts.Drawn(1);
            return middle != null ? middle.position : eyes + forward * 0.3f + Vector3.down * 0.7f;
        };
        var beltFails = new List<string>();
        var beltNotes = new List<string>();
        yield return BeltContrastAside(beltFails, beltNotes);
        // After it: putting the hands aside ends the glance.
        LookAtPoint(belt());
        if (beltFails.Count > 0)
        {
            Fail(string.Join("; ", beltFails));
            yield break;
        }
        note += string.Join("; ", beltNotes) + "; ";
        yield return Shot("belt", belt);
        EmptyHotbar(c);

        // A worn Jetpack at 50%, the wrist raised like a watch (as ui.05).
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
        bool wristLeft = cfg != null && cfg.WristLeft;
        yield return MoveTo(
            wristLeft,
            () => rig.Head.position + Flat(rig.Head.forward) * 0.35f + Vector3.up * 0.05f,
            0.5f
        );
        var away = Flat(Script(wristLeft).Position - VRInput.HeadPosition);
        Script(wristLeft).Rotation = HandLook(
            Vector3.up,
            Vector3.Cross(away * (wristLeft ? -1f : 1f), Vector3.up)
        );
        LookAtPoint(UI.World.HudSplit.WristPosition);
        yield return Shot("wrist-jetpack-50", () => UI.World.HudSplit.WristPosition);
        note += F($"worn {c.player.backpackSlot.backpackType}, hideFuel {jetpack.UIData.hideFuel}");
        stepNote = note;
    }

    /// <summary>Writes <paramref name="share"/> as the game keeps it: Fuel (when the item has a fuel scale) and the
    /// UseRemainingPercentage the hotbar's fuel bar reads.</summary>
    static void SetUses(ItemInstanceData data, float share, float fuelScale)
    {
        if (fuelScale > 0f)
        {
            if (!data.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var fuel))
                fuel = data.RegisterNewEntry<FloatItemData>(DataEntryKey.Fuel);
            fuel.Value = share * fuelScale;
        }
        if (!data.TryGetDataEntry<FloatItemData>(DataEntryKey.UseRemainingPercentage, out var left))
            left = data.RegisterNewEntry<FloatItemData>(DataEntryKey.UseRemainingPercentage);
        left.Value = share;
    }
}
