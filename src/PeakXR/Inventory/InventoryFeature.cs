using System;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.VR;

namespace PeakXR.Inventory;

/// <summary>
/// <c>inventory.vr</c>: body-anchored hotbar (hips, chest, shoulders) with grip draw and release holster, the worn
/// backpack over either shoulder or at its own belt slot (stash; with <c>Inventory.PackPanel</c> taken into one hand, held beside an item and
/// put back on, <see cref="PackHold"/>), the game's own backpack wheel drawn in the world (<see cref="PackPanel"/>, a
/// hand's laser on a slice takes, puts, fuels and wears) and hand-lock haptics when the game refuses a switch. In VR the hotbar is drawn on the body and the game's 2D hotbar
/// is hidden. Every switch goes through the game's hotbar input, so
/// vanilla gates, <c>EquipSlot</c> and its RPCs apply. Hotbar buttons keep working as the fallback.
/// </summary>
public sealed class InventoryFeature : Feature
{
    public override string Id => "inventory.vr";

    // After interact.physical (10): grips reach the extension through its GripHooks.
    public override int Order => 20;

    protected internal override void Install()
    {
        InventoryConfig.Bind(Plugin.Settings);
        BodyInventory.LockedFromSwitching = GameMember.Delegate<Func<CharacterItems, bool>>(
            typeof(CharacterItems),
            "get_lockedFromSwitching"
        );
        BodyInventory.CanDoInput = GameMember.Delegate<Func<Character, bool>>(
            typeof(Character),
            "CanDoInput"
        );
        Patch(typeof(InventoryPatches.Sample));
        Patch(typeof(InventoryPatches.SelectSlot));
        Patch(typeof(InventoryPatches.PackPassOutDrop));
        Patch(typeof(InventoryPatches.GroundPackPickup));
        Patch(typeof(InventoryPatches.FriendPackCast));
        Patch(typeof(InventoryPatches.PickupText));
        // First: a release with the laser on a pocket row puts there before a belt holster, and a free hand's grip on
        // a filled row takes before anything else at the shoulder or belt.
        GripHooks.Register(PackPanel.Instance);
        // Before the body slots: a free hand's grip at the pack's places takes it into the hand, and a held pack's
        // release there or over the item slots puts it back on before the slots' own stow.
        GripHooks.Register(PackHold.Instance);
        GripHooks.Register(BodyInventory.Instance);
        // The 2D hotbar comes back as soon as VR stops; the Sample postfix only runs in VR.
        VRSession.Stopped += HotbarHider.Restore;
        // Nothing a hand carried carries over: the pack stays worn.
        VRSession.Stopped += PackHold.Instance.End;
        VRSession.Stopped += PackPanel.Instance.Reset;
        // Last: a throw above leaves the feature failed and its patches undone, so the pack paths stay vanilla.
        PackHold.Installed = true;
    }
}
