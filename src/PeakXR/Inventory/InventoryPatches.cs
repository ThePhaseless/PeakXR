using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Inventory;

/// <summary>Harmony patches of <see cref="InventoryFeature"/>. All act on the local VR player only.</summary>
internal static class InventoryPatches
{
    /// <summary>CharacterInput.Sample(bool) (CharacterInput.cs:212, internal): runs after <c>interact.physical</c>'s
    /// postfix (priority Low), whose grip edges call <see cref="BodyInventory"/> first, so the shoulder grip's held
    /// interact lands in the same frame the wheel opens.</summary>
    [HarmonyPatch]
    internal static class Sample
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterInput), "Sample", new[] { typeof(bool) });

        [HarmonyPriority(Priority.VeryLow)]
        private static void Postfix(CharacterInput __instance)
        {
            try
            {
                var c = Character.localCharacter;
                if (c == null || c.input != __instance || !VRSession.Active)
                    return;
                BodyInventory.Instance.Tick(c, __instance, Time.deltaTime);
                PackHold.Instance.Tick(c);
                PackPanel.Instance.Tick(c);
                SlotGhosts.Ensure();
                PackWheelView.Ensure();
                HotbarHider.Sync(SlotGhosts.Showing);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<InventoryFeature>(e);
            }
        }
    }

    /// <summary>CharacterInput.SelectSlotWasPressed(int) (CharacterInput.cs:176): read by
    /// <c>CharacterItems.DoSwitching</c> (CharacterItems.cs:794) for keys 0-3 after its gates pass. A body-slot draw or
    /// holster reports its key as pressed once, so the switch runs through vanilla <c>EquipSlot</c> and its RPCs.</summary>
    [HarmonyPatch]
    internal static class SelectSlot
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(CharacterInput),
                "SelectSlotWasPressed",
                new[] { typeof(int) }
            );

        private static void Postfix(CharacterInput __instance, int key, ref bool __result)
        {
            if (!__result && VRSession.Active)
                __result = BodyInventory.Instance.ConsumeKey(__instance, key);
        }
    }

    /// <summary>The local VR player with <c>Inventory.PackPanel</c> on: the only one these patches change.</summary>
    private static bool Mine(Character c) =>
        PackHold.PanelOn && c != null && c == Character.localCharacter;

    /// <summary>CharacterItems.DropAllItems(bool) (CharacterItems.cs:309, internal), as a pass-out drops what is held
    /// (includeBackpack false, Character.cs:1061-1064): vanilla drops a held pack there. A pack carried Worn at that
    /// moment (the carry ended and armed it, PackHold) drops from the hand the same way.</summary>
    [HarmonyPatch]
    internal static class PackPassOutDrop
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "DropAllItems", new[] { typeof(bool) });

        private static void Prefix(CharacterItems __instance, bool includeBackpack)
        {
            try
            {
                var c = Character.localCharacter;
                if (includeBackpack || !Mine(c) || __instance != c.refs.items || c.player == null)
                    return;
                var slot = c.player.backpackSlot;
                if (
                    PackHold.Instance.ConsumePassOutDrop()
                    && !slot.IsEmpty()
                    && (slot.prefab == null || slot.prefab.UIData.canDrop)
                )
                    PackHold.DropFromSlot(c, PackHold.Instance.PassOutDropPoint());
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<InventoryFeature>(e);
            }
        }
    }

    /// <summary>Backpack.Interact (Backpack.cs:32-35) opens the pack's wheel. With the panel, a ground pack's interact
    /// is its pickup instead: <c>Wear</c> (:51-54), vanilla <c>Item.Interact</c>, so a grip on it carries it (#253).</summary>
    [HarmonyPatch]
    internal static class GroundPackPickup
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Backpack), "Interact", new[] { typeof(Character) });

        private static bool Prefix(Backpack __instance, Character interactor)
        {
            try
            {
                if (!Mine(interactor))
                    return true;
                __instance.Wear(interactor);
                return false;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<InventoryFeature>(e);
                return true;
            }
        }
    }

    /// <summary>BackpackOnBackVisuals.Interact_CastFinished (BackpackOnBackVisuals.cs:162-172): a friend's worn pack
    /// opens its wheel when the hold finishes (the social hold reaches it, SocialHands). With the panel no HUD wheel opens:
    /// that pack's pointed wheel in the world does (<see cref="PackPanel.OpenFor"/>), or Occupied when it is drawn in their hand on
    /// this client. A rocket pack still lights.</summary>
    [HarmonyPatch]
    internal static class FriendPackCast
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(BackpackOnBackVisuals),
                "Interact_CastFinished",
                new[] { typeof(Character) }
            );

        private static bool Prefix(BackpackOnBackVisuals __instance, Character interactor)
        {
            if (
                !Mine(interactor)
                || __instance.backpackType == BackpackSlot.BackpackType.Rocketpack
            )
                return true;
            try
            {
                PackPanel.Instance.OpenFor(__instance, interactor);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<InventoryFeature>(e);
            }
            return false;
        }
    }

    /// <summary>Backpack.GetInteractionText (Backpack.cs:225-228) says "open". With the panel a ground pack's
    /// interact picks it up, so it says the base pickup text (Item.cs:680-683).</summary>
    [HarmonyPatch]
    internal static class PickupText
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Backpack), "GetInteractionText", System.Type.EmptyTypes);

        private static void Postfix(Backpack __instance, ref string __result)
        {
            try
            {
                if (Mine(Character.localCharacter) && __instance.itemState == ItemState.Ground)
                    __result = LocalizedText.GetText("PICKUP");
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<InventoryFeature>(e);
            }
        }
    }
}
