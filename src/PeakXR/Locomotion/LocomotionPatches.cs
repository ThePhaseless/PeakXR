using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.VR;

namespace PeakXR.Locomotion;

/// <summary>Harmony patches of <see cref="LocomotionFeature"/>. All act on the local VR player only.</summary>
internal static class LocomotionPatches
{
    /// <summary>
    /// CharacterMovement.sprintToggleEnabled (CharacterMovement.cs:112, private): the game's sprint latch, flipped on
    /// the ground at :259-262 and cleared when not sprinting at :270, :278 (same lines in 3.0.1). Since 3.1.0 the game
    /// flips it only under its own Sprint input Toggle, so <see cref="LocomotionInput"/> flips it for SprintMode Toggle.
    /// </summary>
    internal static AccessTools.FieldRef<CharacterMovement, bool> SprintToggleEnabled;

    /// <summary>
    /// CharacterInput.Sample(bool) (CharacterInput.cs:212, internal): the game's once-per-frame input sampling,
    /// called from CharacterMovement.Update (CharacterMovement.cs:198) before CameraLook, TryToJump,
    /// SetMovementState and CalculateWorldMovementDir read the fields in the same frame. Normal priority, so it
    /// runs before interact.physical's low-priority postfix, which adds its climb input on top.
    /// </summary>
    [HarmonyPatch]
    internal static class Sample
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterInput), "Sample", new[] { typeof(bool) });

        private static void Postfix(CharacterInput __instance, bool playerMovementActive)
        {
            try
            {
                if (!VRSession.Active)
                    return;
                var c = Character.localCharacter;
                if (c != null && c.input == __instance)
                    LocomotionInput.Apply(c, __instance, playerMovementActive);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<LocomotionFeature>(e);
            }
        }
    }

    /// <summary>
    /// CharacterSyncer.GetDataToWrite() (CharacterSyncer.cs:32-55, public override): the owner's sync data, read once
    /// per write by PhotonBinaryStreamSerializer.cs:30, its only caller. It copies <c>input.movementInput</c> (:38),
    /// which CharacterSyncData.Serialize keeps as one sign bit per axis past 0.01 (CharacterSyncData.cs:68-83) and
    /// Deserialize turns back into ±1 (:121-139); the copy writes that into its input (CharacterSyncer.cs:106) and its
    /// animator strides at full gait (CharacterAnimations.cs:185-196). While a stance push slides (#50), this sends the
    /// input without the stance's share, so peers' copies slide by the hip sync, as a pushed body does in vanilla.
    /// </summary>
    [HarmonyPatch]
    internal static class SyncInput
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterSyncer), nameof(CharacterSyncer.GetDataToWrite));

        private static void Postfix(CharacterSyncer __instance, ref CharacterSyncData __result)
        {
            try
            {
                if (
                    VRSession.Active
                    && __instance == LocomotionInput.LocalSyncer
                    && LocomotionInput.SlideSync(out var sent)
                )
                    __result.movementInput = sent;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<LocomotionFeature>(e);
            }
        }
    }

    /// <summary>
    /// Character.AddForce(Vector3, float, float) (Character.cs:1439, internal): the game's whole-body push, used by
    /// AOE blasts, waterfalls, tornadoes, move zones, launches, knockback collisions, Bing Bong and lava
    /// (AOE.cs:172, WaterfallPusher.cs:32, Tornado.cs:301, PlayerMoveZone.cs:44, CollisionModifier.cs:79). Marks an
    /// outside force on the local body, which the stance walk never walks back. A force of no size moves nothing, and
    /// the climb's own forces are the player's (<see cref="Climbing"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class Push
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(Character),
                "AddForce",
                new[] { typeof(UnityEngine.Vector3), typeof(float), typeof(float) }
            );

        private static void Prefix(Character __instance, UnityEngine.Vector3 move)
        {
            if (
                __instance == Character.localCharacter
                && UnityEngine.Vector3.SqrMagnitude(move) > 1e-6f
                && !Climbing(__instance)
            )
                LocomotionInput.MarkOutside(contact: false);
        }
    }

    /// <summary>
    /// Character.RPCA_AddForceAtPosition(Vector3, Vector3, float) (Character.cs:460, [PunRPC]): impulses from wind
    /// (WindChillZone.cs:250), mobs, bonks, arrows, axes and rollers (Beetle.cs:27, ArrowShooter.cs:128,
    /// SwingingAxe.cs:161). Marks an outside force on the local body, as <see cref="Push"/>. A storm sends this every
    /// physics step in bounds, with zero force in shelter (WindChillZone.cs:175, :240-250): that is no force (#140).
    /// </summary>
    [HarmonyPatch]
    internal static class Impulse
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(Character),
                nameof(Character.RPCA_AddForceAtPosition),
                new[] { typeof(UnityEngine.Vector3), typeof(UnityEngine.Vector3), typeof(float) }
            );

        private static void Prefix(Character __instance, UnityEngine.Vector3 force)
        {
            if (
                __instance == Character.localCharacter
                && UnityEngine.Vector3.SqrMagnitude(force) > 1e-6f
                && !Climbing(__instance)
            )
                LocomotionInput.MarkOutside(contact: false);
        }
    }

    /// <summary>
    /// The body climbs a wall, rope or vine (<c>CharacterData.isClimbingAnything</c>, CharacterData.cs:406) or hangs on
    /// a handle (<c>currentClimbHandle</c>, :221). The climb pulls the body with the same <c>AddForce</c>
    /// (CharacterClimbing.cs:236, :290, CharacterRopeHandling.cs:125, CharacterVineClimbing.cs:151): the player's own
    /// climbing, not an outside force, so it marks nothing and a top-out walks from the first standing frame (#168).
    /// Carrying and anti-gravity still mark.
    /// </summary>
    private static bool Climbing(Character c) =>
        c.data.isClimbingAnything || c.data.currentClimbHandle != null;

    /// <summary>
    /// CharacterInput.HotbarKeyWasPressed(int) (CharacterInput.cs:186): reads the Hotbar actions directly, so the
    /// backpack slot (Player.cs:47, slot 3) is selected by answering true for that key once after the backpack
    /// press. CharacterItems.DoSwitching (CharacterItems.cs:729) then equips it through vanilla code.
    /// </summary>
    [HarmonyPatch]
    internal static class HotbarKey
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterInput), "HotbarKeyWasPressed", new[] { typeof(int) });

        private static void Postfix(CharacterInput __instance, int key, ref bool __result)
        {
            if (!__result && VRSession.Active && LocomotionInput.IsBackpackSlot(key))
                __result = LocomotionInput.ConsumeBackpack(__instance);
        }
    }
}
