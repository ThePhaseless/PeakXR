using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>Harmony patches of <see cref="AvatarFeature"/>. Each only acts on characters whose
/// <see cref="AvatarPoseDriver"/> has a fresh pose; everyone else keeps vanilla behaviour.</summary>
internal static class AvatarPatches
{
    private static AccessTools.FieldRef<CharacterAnimations, Character> animationsCharacter;
    private static AccessTools.FieldRef<CharacterRagdoll, Character> ragdollCharacter;
    private static AccessTools.FieldRef<CharacterItems, Character> itemsCharacter;
    private static AccessTools.FieldRef<HideTheBody, Character> hideCharacter;
    private static AccessTools.FieldRef<HideTheBody, bool> hideShowing;
    private static System.Action<HideTheBody, bool> hideToggle;

    /// <summary><c>CharacterMovement.maxAngle</c> (CharacterMovement.cs:132, private): the walkable slope limit.</summary>
    internal static AccessTools.FieldRef<CharacterMovement, float> MaxAngle;

    /// <summary><c>CharacterMovement.groundSamples</c> (CharacterMovement.cs:134, private): the walkable samples
    /// EvaluateGroundChecks stands on (:722-760).</summary>
    private static AccessTools.FieldRef<
        CharacterMovement,
        List<CharacterMovement.PlayerGroundSample>
    > groundSamples;

    /// <summary><c>CharacterMovement.groundSamples_All</c> (:136, private): every contact sample, which IsLodged
    /// (:763-793) grounds on when no walkable one is left.</summary>
    private static AccessTools.FieldRef<
        CharacterMovement,
        List<CharacterMovement.PlayerGroundSample>
    > groundSamplesAll;

    /// <summary><c>CharacterData.grabbedPlayer</c> and <c>grabbingPlayer</c> (CharacterData.cs:256, :258, internal), set
    /// by <c>CharacterGrabbing.RPCA_GrabAttach</c> (CharacterGrabbing.cs:55-69): a grab either way closes the pivot.</summary>
    private static AccessTools.FieldRef<CharacterData, Character> grabbedPlayer;
    private static AccessTools.FieldRef<CharacterData, Character> grabbingPlayer;

    /// <summary>A part's animated target as <c>Bodypart.SaveAnimationData</c> last saved it (Bodypart.cs:35-39, :126-136,
    /// private): its offset from the hip and its world rotation's axes. The rigid turn poses the legs by their change.</summary>
    private static AccessTools.FieldRef<Bodypart, Vector3> partOffset;
    private static AccessTools.FieldRef<Bodypart, Vector3> partForward;
    private static AccessTools.FieldRef<Bodypart, Vector3> partUp;

    /// <summary><c>Bodypart.character</c> (Bodypart.cs:15, private): whose ragdoll a part belongs to.</summary>
    private static AccessTools.FieldRef<Bodypart, Character> partCharacter;

    /// <summary>CharacterAnimations._idle (CharacterAnimations.cs:27, private; set at :458), the idle pose. Read by
    /// <see cref="AvatarPoseDriver"/>'s own-idle hold, which sets <c>holdingItemIdleIndex</c> to it, and by the eye
    /// sample's trace line (#123: the first eye sample reads 0.21 m or 0.113 m between runs). Resolved here and not in
    /// rig.camera, which a flat client does not install: there a VR friend's copy kept the game's item idle and bent 10
    /// to 18 degrees for it (#346).</summary>
    internal static AccessTools.FieldRef<CharacterAnimations, int> AnimIdle;

    public static void Resolve()
    {
        partCharacter = GameMember.Field<Bodypart, Character>("character");
        partOffset = GameMember.Field<Bodypart, Vector3>("targetOffsetRelativeToHip");
        partForward = GameMember.Field<Bodypart, Vector3>("targetForward");
        partUp = GameMember.Field<Bodypart, Vector3>("targetUp");
        MaxAngle = GameMember.Field<CharacterMovement, float>("maxAngle");
        groundSamples = GameMember.Field<
            CharacterMovement,
            List<CharacterMovement.PlayerGroundSample>
        >("groundSamples");
        groundSamplesAll = GameMember.Field<
            CharacterMovement,
            List<CharacterMovement.PlayerGroundSample>
        >("groundSamples_All");
        grabbedPlayer = GameMember.Field<CharacterData, Character>("grabbedPlayer");
        grabbingPlayer = GameMember.Field<CharacterData, Character>("grabbingPlayer");
        AvatarPoseDriver.VanillaAttach = GameMember.Method(typeof(CharacterItems), "AttachItem");
        animationsCharacter = GameMember.Field<CharacterAnimations, Character>("character");
        ragdollCharacter = GameMember.Field<CharacterRagdoll, Character>("character");
        itemsCharacter = GameMember.Field<CharacterItems, Character>("character");
        hideCharacter = GameMember.Field<HideTheBody, Character>("character");
        hideShowing = GameMember.Field<HideTheBody, bool>("isShowing");
        hideToggle = GameMember.Delegate<System.Action<HideTheBody, bool>>(
            typeof(HideTheBody),
            "Toggle",
            new[] { typeof(bool) }
        );
        // A rename must not roll the body back: the trace drops its field, and the item-idle hold logs once and stays off.
        try
        {
            AnimIdle = GameMember.Field<CharacterAnimations, int>("_idle");
        }
        catch (System.MissingFieldException)
        {
            AnimIdle = null;
        }
    }

    /// <summary>Whether <paramref name="hide"/> shows the whole body, head included (HideTheBody.isShowing,
    /// HideTheBody.cs:27). Read by the self-test (vr.33).</summary>
    internal static bool BodyShowing(HideTheBody hide) => hideShowing(hide);

    private static AvatarPoseDriver Driver(Character c) =>
        AvatarPoseDriver.Of(c) is { HasFreshPose: true } d ? d : null;

    /// <summary>CharacterAnimations.ConfigureIK (CharacterAnimations.cs:390): runs in the physics tick right after
    /// the animated pose is evaluated (CharacterRagdoll.cs:170), for local and remote characters. Every driver, fresh
    /// or stale: a stale pose hands the lean, legs and fingers back to vanilla there.</summary>
    [HarmonyPatch]
    internal static class ConfigureIK
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterAnimations), "ConfigureIK");

        private static void Postfix(CharacterAnimations __instance)
        {
            try
            {
                var d = AvatarPoseDriver.Of(animationsCharacter(__instance));
                if (d != null)
                    d.OnConfigureIK();
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>CharacterAnimations.HandleIK (CharacterAnimations.cs:339, private): sets rig and arm IK weights
    /// from Update and LateUpdate.</summary>
    [HarmonyPatch]
    internal static class HandleIK
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterAnimations), "HandleIK");

        private static void Postfix(CharacterAnimations __instance)
        {
            try
            {
                var d = Driver(animationsCharacter(__instance));
                if (d != null)
                    d.OnHandleIK();
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>CharacterRagdoll.SaveAdditionalTransformPositions (CharacterRagdoll.cs:212, private): writes
    /// animationItemTransform, the frame that GetItemHoldPos and GetItemPosLeft/Right read. It runs right after the
    /// parts save this step's animated pose (CharacterRagdoll.cs:171-175), which <see cref="Pivot.PoseLegs"/> needs.</summary>
    [HarmonyPatch]
    internal static class SaveAdditional
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterRagdoll), "SaveAdditionalTransformPositions");

        private static void Postfix(CharacterRagdoll __instance)
        {
            try
            {
                var d = Driver(ragdollCharacter(__instance));
                if (d != null)
                    d.OnSaveAdditional();
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
            // On its own: a throw in the held item's frame must not leave a snap's legs unposed, nor the other way.
            try
            {
                var c = ragdollCharacter(__instance);
                if (c != null && c.IsLocal)
                    Pivot.PoseLegs(c);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>CharacterItems.GetItemHoldForward (CharacterItems.cs:701, private): hold torque target.</summary>
    [HarmonyPatch]
    internal static class HoldForward
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "GetItemHoldForward");

        private static void Postfix(CharacterItems __instance, ref Vector3 __result)
        {
            try
            {
                var c = itemsCharacter(__instance);
                var d = Driver(c);
                if (d != null && d.ItemFrameOverridden)
                    __result = c.refs.animationItemTransform.forward;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>CharacterItems.GetItemHoldUp (CharacterItems.cs:696, private): hold torque target.</summary>
    [HarmonyPatch]
    internal static class HoldUp
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "GetItemHoldUp");

        private static void Postfix(CharacterItems __instance, ref Vector3 __result)
        {
            try
            {
                var c = itemsCharacter(__instance);
                var d = Driver(c);
                if (d != null && d.ItemFrameOverridden)
                    __result = c.refs.animationItemTransform.up;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>CharacterItems.AttachItem (CharacterItems.cs:641, private): vanilla welds both hands to the item.
    /// Tracked characters weld only the holding hand so the other hand stays free.</summary>
    [HarmonyPatch]
    internal static class AttachItem
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "AttachItem");

        private static bool Prefix(CharacterItems __instance, Item item)
        {
            try
            {
                var d = Driver(itemsCharacter(__instance));
                return d == null || !d.AttachAtEquip(item);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
                return true;
            }
        }
    }

    /// <summary>CharacterItems.HoldItem (CharacterItems.cs:170, private): the held item's spring toward its hold
    /// point, every physics tick. A local held item the ragdoll arm cannot bring to the controller follows it free of
    /// the hand instead (<see cref="AvatarPoseDriver.FollowHeld"/>). Every driver, fresh or stale: once the pose goes
    /// stale FollowHeld re-welds a free item.</summary>
    [HarmonyPatch]
    internal static class HoldItem
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "HoldItem");

        private static bool Prefix(CharacterItems __instance, Item item)
        {
            try
            {
                var d = AvatarPoseDriver.Of(itemsCharacter(__instance));
                return d == null || !d.FollowHeld(item);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
                return true;
            }
        }
    }

    /// <summary>The held item rides a tracked hand this tick (welded or carried free by <see cref="AvatarPoseDriver.FollowHeld"/>):
    /// set by the ragdoll's pass (CharacterRagdoll.cs:155-176, execution order -99) before CharacterMovement's.</summary>
    private static bool HandCarried(CharacterItems items, out Character c)
    {
        c = itemsCharacter(items);
        return Driver(c) is { ItemFrameOverridden: true } && c.data.currentItem != null;
    }

    /// <summary>CharacterItems.AddMovementForce (CharacterItems.cs:835, internal), from CharacterMovement.FixedUpdate
    /// (CharacterMovement.cs:311): the walk pushes the held item on its own, 5 kg at about 27 m/s^2. Welded, that push
    /// lands on the hand whenever the body cannot keep pace (a wall, the walk's ramp): it held the hand 0.3 m off its
    /// controller and let the weld go each time the player walked into a wall (vr run of e7b3cd9). A hand-carried item
    /// moves with the hand instead; local physics only, held items are not synced (ItemPhysicsSyncer.cs:55).</summary>
    [HarmonyPatch]
    internal static class ItemWalkForce
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "AddMovementForce");

        private static bool Prefix(CharacterItems __instance)
        {
            try
            {
                return !HandCarried(__instance, out _);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
                return true;
            }
        }
    }

    /// <summary>Bodypart.AddMovementForce (Bodypart.cs:291-297, internal), from CharacterMovement.FixedUpdate
    /// (CharacterMovement.cs:321-331): the walk accelerates every ragdoll part, the arms included. A stance push moves the
    /// body under controllers that stay still, so that force dragged the controller-driven arm ends, and the item welded
    /// to the main hand, off their controllers: 0.11 m on a 0.15 m step, up to 0.23 m with the turn (#269). A stick walk
    /// carries the rig with the body and keeps the force. Local physics only.</summary>
    [HarmonyPatch]
    internal static class ArmWalkForce
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Bodypart), "AddMovementForce");

        private static bool Prefix(Bodypart __instance)
        {
            try
            {
                return !(
                    Rig.RigDriver.StanceWalking
                    && ArmEnd(__instance.partType)
                    && partCharacter(__instance) is { IsLocal: true }
                );
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
                return true;
            }
        }

        /// <summary>The parts the controllers drive; the upper arms stay with the torso, as the lean has them.</summary>
        private static bool ArmEnd(BodypartType t) =>
            t
                is BodypartType.Elbow_L
                    or BodypartType.Elbow_R
                    or BodypartType.Hand_L
                    or BodypartType.Hand_R
                    or BodypartType.Finger_L
                    or BodypartType.Finger_R;
    }

    /// <summary>Basketball.Update (Basketball.cs:36-46) sets the private <c>dribbling</c> (:26) while the holder walks;
    /// its DribbleRoutine (:53-85) then drags the drawn ball to the floor (:78) and moves <c>defaultPos.y</c> (:79)
    /// while the tracked hand stays at the controller (#210). The coroutine resumes after <c>Update</c>, so clearing the
    /// flag here stops new dribble cycles. Edge: the routine reads the flag only between cycles (:57-83), so a cycle
    /// already under way when the hand carry starts (or one started in a frame where the carry was briefly off)
    /// finishes, up to about 1 s. Registered behind its own guard: a game rename of <c>Update</c> or <c>dribbling</c>
    /// logs one warning and keeps the vanilla dribble. Peers on vanilla clients still run their own routine.</summary>
    [HarmonyPatch]
    internal static class BasketballDribble
    {
        private static MethodBase TargetMethod() => GameMember.Method(typeof(Basketball), "Update");

        private static void Postfix(Basketball __instance, ref bool ___dribbling)
        {
            try
            {
                var item = __instance.item;
                if (
                    item != null
                    && item.itemState == ItemState.Held
                    && item.holderCharacter != null
                    && HandCarried(item.holderCharacter.refs.items, out _)
                )
                    ___dribbling = false;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>CharacterItems.AddDrag (CharacterItems.cs:840, internal), from CharacterMovement.cs:312 and :354:
    /// without the walk's push a hand-carried item's own drag would hold it back on the hand at walking speed, so it
    /// damps only the item's motion against the body (<see cref="ItemFollow.BodyDrag"/>).</summary>
    [HarmonyPatch]
    internal static class ItemDrag
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "AddDrag");

        private static bool Prefix(CharacterItems __instance, float drag, float factor)
        {
            try
            {
                if (!HandCarried(__instance, out var c) || c.refs.hip == null)
                    return true;
                float d = factor != 1f ? Mathf.Lerp(1f, drag, factor) : drag;
                var item = c.data.currentItem.rig;
                var hip = c.refs.hip.Rig;
                item.linearVelocity = ItemFollow
                    .BodyDrag(item.linearVelocity.N(), hip.linearVelocity.N(), d)
                    .U();
                item.angularVelocity = ItemFollow
                    .BodyDrag(item.angularVelocity.N(), hip.angularVelocity.N(), d)
                    .U();
                return false;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
                return true;
            }
        }
    }

    /// <summary>CharacterItems.UnAttachItem (CharacterItems.cs:665, private): remove our single-hand weld too.</summary>
    [HarmonyPatch]
    internal static class UnAttachItem
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterItems), "UnAttachItem");

        private static void Postfix(CharacterItems __instance)
        {
            try
            {
                var d = AvatarPoseDriver.Of(itemsCharacter(__instance));
                if (d != null)
                {
                    d.DestroyItemJoint();
                    d.EndPassBody();
                    d.EndEquipState();
                    d.ResetWeldGate();
                }
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>Item.RPC_SetThrownData (Item.cs:1451), sent to every client right after a drop spawns
    /// (CharacterItems.cs:426): the item passes its VR dropper's body (<see cref="AvatarPoseDriver.BeginDropPass"/>,
    /// #354).</summary>
    [HarmonyPatch]
    internal static class DropStart
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(Item),
                "RPC_SetThrownData",
                new[] { typeof(int), typeof(float) }
            );

        private static void Postfix(Item __instance, int characterID)
        {
            try
            {
                var view = Photon.Pun.PhotonNetwork.GetPhotonView(characterID);
                if (view != null && view.TryGetComponent<Character>(out var dropper))
                    AvatarPoseDriver.BeginDropPass(__instance, dropper);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>GameUtils.UpdateCollisionIgnores (GameUtils.cs:121, private, every FixedUpdate): after its timer may
    /// have turned a drop's collisions with its dropper back on (#354).</summary>
    [HarmonyPatch]
    internal static class DropIgnores
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(GameUtils), "UpdateCollisionIgnores");

        private static void Postfix()
        {
            try
            {
                AvatarPoseDriver.KeepDropPasses();
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>HideTheBody.Toggle (HideTheBody.cs:57, private): first-person body hiding via the shader's
    /// <c>_VertexGhost</c>. In VR, show the body (arms) and keep the head, face and hats out of the eyes.</summary>
    [HarmonyPatch]
    internal static class HideBody
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(HideTheBody), "Toggle");

        private static void Postfix(HideTheBody __instance, bool show)
        {
            try
            {
                var c = hideCharacter(__instance);
                if (c == null || !c.IsLocal)
                    return;
                var mode = AvatarConfig.Instance.OwnBody;
                bool vanilla = string.Equals(
                    mode,
                    AvatarConfig.ShowVanilla,
                    System.StringComparison.Ordinal
                );
                bool all = string.Equals(
                    mode,
                    AvatarConfig.ShowAll,
                    System.StringComparison.Ordinal
                );
                // The ghost hides only red-painted vertices within 1 m of the camera measured flat (BodyGhost), and the
                // face cards' shader has no ghost at all (GD/Face Cards), so the eyes, face and hat brims stayed drawn
                // whenever the head was not exactly round the eye (looking down, a lean): the eyes skip the head, face
                // and hats while the view is in the head (OwnHead). Anything else gives back what OwnHead hid, and only
                // that, so flat play keeps the game's own head.
                OwnHead.Set(__instance, !show && VRSession.Active && !vanilla && !all);
                if (show || !VRSession.Active || vanilla)
                    return;

                __instance.SetShowing(__instance.body, 0f);
                for (int i = 0; i < __instance.costumes.Length; i++)
                    __instance.SetShowing(__instance.costumes[i], 0f);
                if (__instance.sash != null)
                    __instance.SetShowing(__instance.sash, 0f);
                if (__instance.medal != null)
                    __instance.SetShowing(__instance.medal, 0f);
                // The visible body casts its own shadow now; the shadow-only copy would double it.
                if (__instance.shadowCaster != null)
                    __instance.shadowCaster.SetActive(false);
                // The hats cast their own shadow as well (OwnHead), so their shadow-only copy would double it too.
                if (__instance.shadowCasterHat != null)
                    __instance.shadowCasterHat.SetActive(false);

                if (!all)
                    return;
                __instance.SetShowing(__instance.headRend, 0f);
                foreach (var r in __instance.face.GetComponentsInChildren<Renderer>())
                    __instance.SetShowing(r, 0f);
                foreach (var hat in __instance.refs.playerHats)
                    __instance.SetShowing(hat, 0f);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>
    /// CharacterAnimations.Update (CharacterAnimations.cs:160, private) feeds the animator's <c>Look Y</c> from the
    /// look pitch (:200-206), which bows the head and upper body down and forward when looking down. In VR the
    /// headset pitches the view itself: the bow only moved the local avatar's head and chest in front of and under the
    /// eyes (your own head and hat in view, the body ahead of you). The local VR body stays level on foot and leans
    /// only with the real head (<see cref="AvatarPoseDriver"/>'s lean). A remote copy with a fresh pose stays level too,
    /// on any receiver, in VR or flat (#169 F5), when its head will take the pose's whole pitch
    /// (<see cref="AvatarPoseDriver.LookLevelled"/>): the receiver's <c>Avatar.HeadLook</c> is on and the pose carries
    /// a head. Otherwise, and for climbing, ragdolled and vanilla characters, the game's bow keeps showing the pitch.
    /// </summary>
    [HarmonyPatch]
    internal static class LevelLook
    {
        private static readonly int LookY = Animator.StringToHash("Look Y");

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterAnimations), "Update");

        private static void Postfix(CharacterAnimations __instance)
        {
            try
            {
                var c = animationsCharacter(__instance);
                var d = AvatarPoseDriver.Of(c);
                if (d == null)
                    return;
                // The local body levels in VR with the view on it; a copy levels wherever it is watched, but only when its
                // head bone puts the pitch back (AvatarPoseDriver.OnConfigureIK), or it would never look up or down.
                d.LookLevelled =
                    d.HasFreshPose
                    && Rig.RigDriver.Upright(c)
                    && (
                        c.IsLocal
                            ? VRSession.Active && Rig.RigDriver.ViewOnBody
                            : AvatarConfig.Instance.HeadLook && d.Pose.HasHead && d.HeadReady
                    );
                var animator = c.refs.animator;
                if (d.LookLevelled && animator != null)
                    animator.SetFloat(LookY, 0f);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>
    /// Character.SetRotation (Character.cs:1569, from CharacterRagdoll.RotateCharacter, CharacterRagdoll.cs:201-205)
    /// stands the whole animated pose on the look each physics step, which swings the feet across the ground on every
    /// glance. The local VR body stands on <see cref="BodyTurn"/>'s hips (<see cref="BodyTurn.Hips"/>, H) instead,
    /// whatever turns the head; the chest (<see cref="BodyTurn.Heading"/>, T) follows the hands, the neck limits it,
    /// and a look down at the body holds it (<see cref="LookDownLock"/>, read by <see cref="LookDownSense"/>). The
    /// animated spine twists by T - H (<c>AvatarPoseDriver</c>). Only the look's branch is replaced
    /// (Character.cs:1583-1586): a carrier, rope or wall keeps the game's, and a climb, a carry, water or a ragdoll out
    /// of control halts the model. Peers turn this body to the synced look as vanilla does (their own
    /// CharacterRagdoll, on <c>lookValues</c>).
    /// <para>The pivot keeps the body where each turn puts it. A rig turn carries the body round the head by its eye
    /// term and the debt up to the band; a hips change turns it about its own neck under a still head. The chest
    /// turning alone moves no piece, so a glance leaves the feet in place: the stance takes its neck's chord out of the
    /// debt (<see cref="BodyPivot.HeldTwist"/>). So no turn makes a debt or swings the body on idle legs. The shift
    /// waits in <see cref="PivotQueue"/> and lands at most <see cref="BodyPivot.MaxPiece"/> a step, sloped along the
    /// game's ground normal (<c>data.groundNormal</c>), through <c>CharacterRagdoll.MoveAllRigsInDirection</c> (CharacterRagdoll.cs:272-285), with the held item moved as
    /// <c>WarpPlayer</c> moves it (Character.cs:1959-1975), collisions on. The ledge guard and a sweep refuse a piece;
    /// a closed gate refuses the whole shift.</para>
    /// <para>On the step the rig turns, with the gate open, the ragdoll and the held item also turn rigidly by that
    /// turn about their level mass centre; on a step the hips turn on their own, only the hip and the legs turn, about
    /// theirs (<see cref="Pivot.Apply"/>). A change of the chest alone writes no pose: the spine's twist shows it. The parts' targets sit relative to the
    /// physical hip (Character.cs:1403-1407), so without the turn their follow (Bodypart.cs:175-205) would swing the
    /// legs and arms onto the turned pose after it, lifting the feet and carrying the root off its pieces (vr.300,
    /// vr.311). The turn writes the rigidbodies' pose directly, so the same step's follow forces read it; with
    /// <c>MovePosition</c> they would pull every part along the chord a second time. A stick walk keeps the gate open,
    /// so a snap while walking still pivots (vr.309).</para>
    /// <para>All of it runs once per <c>Time.fixedTime</c>: <c>CharacterItems.Equip</c> runs the ragdoll's
    /// <c>FixedUpdate</c> by hand in a tick that already ran (CharacterItems.cs:606, :619), and that second call only
    /// re-applies the heading.</para>
    /// <para>A rig yaw written after the look (a coroutine's snap, a write in LateUpdate) reaches the look only at the
    /// next look write, so the look is turned by it here (<see cref="BodyTurn.LookAt"/>); Character.SetRotation
    /// (Character.cs:1569-1586) would otherwise stand the body on last frame's look. A rig-yaw write that is no player
    /// turn goes through <see cref="Pivot.Rebase"/>, and a placement drops what is queued (<see cref="Pivot.DropQueued"/>).</para>
    /// </summary>
    [HarmonyPatch]
    internal static class BodyFacing
    {
        private static BodyTurn Turn => Pivot.Turn;
        private static readonly LookDownLock Lock = new();
        private static float steppedAt = float.NaN;
        private static float headingChangedAt = float.NegativeInfinity;

        /// <summary>The local body's chest heading (degrees, <see cref="BodyTurn.Heading"/>, T: the frame of the eyes and
        /// the pose stream; the pivot's pieces follow the hips), NaN while it keeps to the look. A rig turn since the last physics
        /// step counts: the next step stands on it, and the eye the pose starts from has to turn with it now, or a 45
        /// degree snap reads as a 17 degree lean (vr.300; <see cref="BodyLean.StepEye"/>).</summary>
        internal static float Heading => Turn.HeadingAt(RigYaw());

        /// <summary>The rig yaw the last physics step counted (<see cref="BodyTurn.RigYaw"/>): the stance's provisional
        /// pivot carries the turn since.</summary>
        internal static float CountedRigYaw => Turn.RigYaw;

        /// <summary>The hips' heading (degrees, <see cref="BodyTurn.Hips"/>) the last physics step stood the ragdoll on,
        /// NaN while the body keeps to the look: the feet, the legs and the floor lean stand on it, and a rig turn the
        /// next step has not counted is not in it, as the parts have not taken it yet.</summary>
        internal static float StepHips => Turn.Hips;

        /// <summary>The chest's twist over the hips (degrees, <see cref="BodyTurn.Twist"/>), NaN while off.</summary>
        internal static float Twist => Turn.Twist;

        /// <summary>The last physics step closed a twist while the body was not just standing (the catch-up at
        /// <see cref="BodyTurn.CatchUpRate"/>, <see cref="BodyTurn.ClosingTwist"/>): the twist's lean waits it out
        /// (<see cref="BodyLean.TwistHeld"/>).</summary>
        internal static bool CatchingUp { get; private set; }

        /// <summary>The rig turn the last physics step counted (degrees): a player's snap or smooth turn. A recenter's
        /// rebase is none (<see cref="BodyTurn.RebaseRig"/>), so the body, and the twist's lean kept on it, stay.</summary>
        internal static float StepRigTurn { get; private set; }

        /// <summary>The body's pivot piece the last physics step took off the queue (level world x, z; m), before the
        /// ledge guard or a sweep could refuse it; zero on a step that halted. Read by the self-test's walk-turn trace
        /// (#265).</summary>
        internal static System.Numerics.Vector2 StepPiece { get; private set; }

        /// <summary>The held item's share of <see cref="StepPiece"/> (<see cref="PivotQueue.PendingItem"/>).</summary>
        internal static System.Numerics.Vector2 StepItemPiece { get; private set; }

        /// <summary>The hips' own turn the last physics step asked the lower body for (degrees), zero on a step that
        /// halted, snapped or had the gate shut. Read by the self-test's walk-turn trace (#265).</summary>
        internal static float StepLowerDegrees { get; private set; }

        /// <summary>The look-down lock holds the chest (<see cref="LookDownLock"/>).</summary>
        internal static bool LookDownLocked => Lock.Locked;

        /// <summary>The lock's last refusal (<see cref="LookDownLock.Why"/>), null while locked.</summary>
        internal static string LookDownWhy => Lock.Why;

        /// <summary>The last head ray's level distance to the ground (world metres), NaN before a cast.</summary>
        internal static float LookDownGround => LookDownSense.Ground;

        /// <summary>The last head ray's drop below the feet plane (world metres), NaN before a cast.</summary>
        internal static float LookDownDrop => LookDownSense.Drop;

        /// <summary>The eye's height over the feet plane (world metres) at the last step.</summary>
        internal static float LookDownEye => LookDownSense.Eye;

        /// <summary><c>Time.unscaledTime</c> of the last physics step that changed the hips without a pose write for
        /// that cause (a rig turn the rigid turn did not write, an own hips change the lower turn did not write: a
        /// closed gate, vanilla motion, a sweep's refusal, a snap step): the game swings the parts to
        /// <see cref="StepHips"/> over the next steps, so until then they do not stand on it (I4's reading).</summary>
        internal static float UnturnedAt { get; private set; } = float.NegativeInfinity;

        /// <summary>P queued, not yet applied (level world metres).</summary>
        internal static Vector3 Pending => Pivot.Level(Pivot.Queue.Pending);

        /// <summary>Every piece applied so far (level world metres, cumulative): the ledger books it.</summary>
        internal static Vector3 Applied => Pivot.Level(Pivot.Queue.Applied);

        /// <summary><see cref="Applied"/> plus the rigid turns' shift of the parts-only mass centre
        /// (<see cref="Pivot.TurnShift"/>): what <see cref="BodyHold.Shift"/> moves the hold's anchor by. This step's
        /// piece counts at once: the mass centre the hold sums later in the same <c>CharacterRagdoll.FixedUpdate</c>
        /// already holds it, for a <c>MovePosition</c> piece as for a direct-written turn. Handed over a step late, the
        /// hold read every piece as 0.05 m of offset, pushed back at its cap, and after a re-anchor on that speed took
        /// the last piece twice: the body crept one last piece on (vr.300: 0.03 m after a 45 degree snap, #205).</summary>
        internal static System.Numerics.Vector2 Landed => Pivot.Queue.Applied + Pivot.TurnShift;

        /// <summary><c>Time.time</c> of the last applied piece, rigid turn or lower turn: the feet moved (the shove's and the
        /// vertical rate's "a piece within 0.1 s").</summary>
        internal static float LastPieceAt { get; private set; } = float.NegativeInfinity;

        /// <summary>The pivot's gate at the last physics step: with it closed, the stance's provisional pivot is not
        /// queued, as the step will refuse it.</summary>
        internal static bool GateOpen { get; private set; }

        /// <summary>Seconds both headings have stood still (no rig, chest or hips turn), for the eye model's samples.</summary>
        internal static float HeadingStillSeconds => Time.time - headingChangedAt;

        /// <summary>No heading this step: the body keeps to the look, the look-down lock ends, and the pivot refuses
        /// what it still owed.</summary>
        private static void Halt()
        {
            Turn.Reset();
            CatchingUp = false;
            if (Lock.Locked)
                Pivot.LogLock(false, "halt");
            Lock.Reset();
            LookDownSense.Reset();
            headingChangedAt = Time.time;
            GateOpen = false;
            Pivot.Stop(Time.fixedTime);
        }

        private static float RigYaw()
        {
            var rig = VRRig.Instance;
            return rig != null && rig.Origin != null ? rig.Origin.eulerAngles.y : Turn.RigYaw;
        }

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(Character), "SetRotation");

        private static void Postfix(Character __instance)
        {
            // Inside CharacterRagdoll.RotateCharacter: a throw skips the animation's evaluation and ResetRotation
            // (CharacterRagdoll.cs:165-178) on every physics step, a frozen body. The look's own rotation stands then.
            try
            {
                var c = __instance;
                if (!c.IsLocal)
                    return;
                float now = Time.fixedTime;
                // A step that halts before it counts a rig turn counted none; one that halts after it (water) keeps it.
                if (now != steppedAt)
                {
                    StepRigTurn = 0f;
                    StepPiece = default;
                    StepItemPiece = default;
                    StepLowerDegrees = 0f;
                }
                if (now == steppedAt)
                {
                    if (!float.IsNaN(Turn.Hips))
                        c.refs.rigCreator.transform.rotation = Quaternion.Euler(0f, Turn.Hips, 0f);
                    return;
                }
                steppedAt = now;
                float rigTurn = Turn.TurnRig(RigYaw());
                StepRigTurn = rigTurn;
                var d = c.data;
                // The model's halts: what the game stands the body on itself (a carrier, rope or wall,
                // Character.cs:1571-1582), a climb of any kind, being carried (CharacterData.cs:266) and a ragdoll
                // out of control (CharacterData.cs:304, :394); a worn rocket lit or firing: the arms are let go and the
                // game stands the body on the look (Character.cs:1583-1586), so the flight starts from flat play's body,
                // not the hands' chest (#250).
                if (
                    !VRSession.Active
                    || !Rig.RigDriver.ViewOnBody
                    || Driver(c) == null
                    || d.carrier != null
                    || d.isCarried
                    || d.isRopeClimbing
                    || d.isClimbing
                    || d.isClimbingAnything
                    || AvatarPoseDriver.RocketRide(c)
                    || !d.fullyConscious
                    || d.currentRagdollControll < 0.9f
                )
                {
                    Halt();
                    return;
                }
                // An outside force or a shove moves the body, not its feet against it: a glance stays out of it as
                // ever. A one-tick ground drop (CharacterMovement.cs:757) is GateInputs' ground grace (#169 F8).
                var inputs = AvatarPoseDriver.GateInputs(c);
                // In water the game swims the body along the look.
                if (!(inputs.WaterBlend >= HoldGate.DryBlend))
                {
                    Halt();
                    return;
                }
                inputs.Outside = false;
                inputs.Shove = false;
                float before = Turn.Heading;
                float hipsBefore = Turn.Hips;
                bool free = HoldGate.Free(inputs);
                // A room-scale step under two hands keeps the chest on the hands: squared to the head it swung the
                // held item's hands off their controllers (#269).
                bool turnFree = HoldGate.TurnFree(
                    inputs,
                    Rig.RigDriver.StanceWalking && LocalHold.TwoHand
                );
                bool wasLocked = Lock.Locked;
                Lock.Update(LookDownSense.Read(c, free, wasLocked));
                if (Lock.Locked != wasLocked)
                    Pivot.LogLock(Lock.Locked, Lock.Why);
                var inventory = Inventory.BodyInventory.Instance;
                var social = Social.SocialHands.Instance;
                Turn.Update(
                    new TurnInputs
                    {
                        Look = Pivot.LookYaw(d.lookDirection_Flat, RigYaw()),
                        Free = turnFree,
                        RigTurn = rigTurn,
                        Frozen =
                            inventory.HoldsChest(true)
                            || inventory.HoldsChest(false)
                            || social.HoldsChest(c, true)
                            || social.HoldsChest(c, false),
                        LookDown = Lock.Locked,
                        TwoHand = LocalHold.TwoHand,
                        Left = Pivot.Hand(true, RigYaw()),
                        Right = Pivot.Hand(false, RigYaw()),
                    },
                    Time.fixedDeltaTime
                );
                // A NaN look on the first step leaves no heading: the game's own rotation stands.
                if (float.IsNaN(Turn.Heading))
                {
                    headingChangedAt = Time.time;
                    GateOpen = false;
                    Pivot.Stop(now);
                    return;
                }
                if (
                    float.IsNaN(before)
                    || Mathf.Abs(Mathf.DeltaAngle(before, Turn.Heading)) > 0.01f
                    || Mathf.Abs(Mathf.DeltaAngle(hipsBefore, Turn.Hips)) > 0.01f
                )
                    headingChangedAt = Time.time;
                GateOpen = Pivot.Gate(c) == null;
                // A snap during a stance push queues its pivot; its settle lets the pieces land (vr.300: a queue held
                // through the settle landed 0.35 m at 2.5 m/s). The pieces follow the hips (H, the feet): the chest's
                // own turn queues nothing, the stance holds its neck's chord out of the debt (BodyPivot.HeldTwist).
                Pivot.Queue.Step(
                    now,
                    Pivot.Shift(rigTurn, hipsBefore, Turn.Hips),
                    Pivot.ItemShift(rigTurn, hipsBefore, Turn.Hips),
                    GateOpen,
                    Locomotion.LocomotionInput.StancePushing,
                    out var piece,
                    out var itemPiece
                );
                // A rig turn turns the whole ragdoll with it on this step; the hips' own change turns only the lower
                // body (closed gate: the game's swing as ever). A slide, bounce or steep slope is vanilla motion, so
                // the game swings the body there too. A snap step leaves the hips' own change to the game, so the
                // legs booked for PoseLegs match the saved pose.
                bool open = GateOpen && !float.IsNaN(before) && !Pivot.VanillaMotion(inputs);
                bool snap = BodyPivot.PosesLegs(rigTurn);
                float hipsOwn = float.IsNaN(before)
                    ? 0f
                    : Mathf.DeltaAngle(hipsBefore + rigTurn, Turn.Hips);
                CatchingUp = BodyTurn.ClosingTwist(turnFree, Mathf.DeltaAngle(hipsBefore, before));
                float rigDegrees = open && Mathf.Abs(rigTurn) >= 0.01f ? rigTurn : 0f;
                float lowerDegrees = open && !snap && Mathf.Abs(hipsOwn) >= 0.01f ? hipsOwn : 0f;
                StepPiece = piece;
                StepItemPiece = itemPiece;
                StepLowerDegrees = lowerDegrees;
                bool rigid = false;
                bool lower = false;
                if (
                    (
                        piece != System.Numerics.Vector2.Zero
                        || itemPiece != System.Numerics.Vector2.Zero
                        || rigDegrees != 0f
                        || lowerDegrees != 0f
                    )
                    && Pivot.Apply(
                        c,
                        piece,
                        itemPiece,
                        now,
                        rigDegrees,
                        lowerDegrees,
                        snap,
                        out rigid,
                        out lower
                    )
                )
                    LastPieceAt = Time.time;
                if (rigid || lower)
                    Pivot.TurnLean(c, hipsBefore, Turn.Hips);
                if (
                    !float.IsNaN(before)
                    && (
                        (Mathf.Abs(rigTurn) >= 0.01f && !rigid)
                        || (Mathf.Abs(hipsOwn) >= 0.01f && !lower)
                    )
                )
                    UnturnedAt = Time.unscaledTime;
                c.refs.rigCreator.transform.rotation = Quaternion.Euler(0f, Turn.Hips, 0f);
                if (Time.unscaledTime < Rig.RigDriver.TraceEveryStepUntil)
                    Pivot.TraceLegs(c, rigDegrees + lowerDegrees);
            }
            catch (System.Exception e)
            {
                Halt();
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary><see cref="BodyFacing"/>'s pivot: its queue, gate, ledge guard rays, sweep and the
    /// pieces it lands. Out of the patch class, whose every method the Harmony analyzer reads as a patch.</summary>
    internal static class Pivot
    {
        internal static readonly PivotQueue Queue = new();

        /// <summary><see cref="BodyFacing"/>'s heading, here so a rig-yaw write outside the patch can rebase it.</summary>
        internal static readonly BodyTurn Turn = new();
        private static readonly RaycastHit[] SweepHits = new RaycastHit[32];

        /// <summary>The rig capsules <see cref="Swept"/> casts and their parts, filled per piece by
        /// <see cref="BodyShapes.Every"/>.</summary>
        private static readonly BodyShape[] ShapeBuf = new BodyShape[32];

        private static readonly BodypartType[] PartBuf = new BodypartType[32];

        /// <summary>The last piece sweep's hits per rig capsule, for the <c>pivot-ground</c> trace (#196).</summary>
        private static readonly System.Text.StringBuilder SweepTrace = new();

        /// <summary>How far behind the body each rig capsule's piece cast starts: a part already pressed into a wall
        /// starts inside it, and start overlaps were not counted as in the way (vr.309-wall).</summary>
        private const float SweepBackoff = 0.05f;
        private static float pieceRefusalLoggedAt = float.NegativeInfinity;
        private static int pieceRefusalsUnlogged;
        private static float turnRefusalLoggedAt = float.NegativeInfinity;
        private static int turnRefusalsUnlogged;
        private static float strayLoggedAt = float.NegativeInfinity;
        private static float looseLoggedAt = float.NegativeInfinity;

        // shortcut: the rig capsules are found once per character; a ragdoll rebuild skips destroyed ones and misses new ones until the character changes, rebuild here if rigs ever rebuild mid-life.
        private static Character shapesOf;
        private static BodyShapes shapes;

        internal static Vector3 Level(System.Numerics.Vector2 v) => new(v.X, 0f, v.Y);

        /// <summary>A rig-yaw write that is no player turn: the heading stays where it is in the world and nothing is
        /// queued (<see cref="BodyTurn.RebaseRig"/>).</summary>
        internal static void Rebase(float before, float after) => Turn.RebaseRig(before, after);

        /// <summary>A placement puts the view on the body where it stands: a shift still queued would only make a debt.</summary>
        internal static void DropQueued() => Queue.Clear();

        /// <summary>No heading: the body keeps to the look, and whatever the pivot still owed goes to its refused total.</summary>
        internal static void Stop(float now) =>
            Queue.Step(now, System.Numerics.Vector2.Zero, false, false, out _);

        /// <summary>This step's shift from the last stance's root, head and debt, the same ones its
        /// provisional pivot read, so the queued shift equals that provisional one and the debt does not move: the rig
        /// turn and the hips' own change (<see cref="BodyPivot.StepShift"/>), nothing for the chest alone.</summary>
        internal static System.Numerics.Vector2 Shift(float rigTurn, float hipsBefore, float hips)
        {
            var b = Rig.RigDriver.Pivot;
            return b.Valid
                ? BodyPivot.StepShift(
                    rigTurn,
                    hipsBefore,
                    hips,
                    b.Root,
                    b.Head,
                    b.Debt,
                    b.Start,
                    b.EyeLessNeck,
                    b.Reach
                )
                : System.Numerics.Vector2.Zero;
        }

        /// <summary>The held item's part of <see cref="Shift"/>: the rig turn's alone (<see cref="BodyPivot.ItemStepShift"/>),
        /// as the controllers turned with the rig and stayed through the hips' own change (<see cref="PivotQueue.PendingItem"/>).</summary>
        internal static System.Numerics.Vector2 ItemShift(
            float rigTurn,
            float hipsBefore,
            float hips
        )
        {
            var b = Rig.RigDriver.Pivot;
            return b.Valid
                ? BodyPivot.ItemStepShift(
                    rigTurn,
                    hipsBefore,
                    hips,
                    b.Root,
                    b.Head,
                    b.Debt,
                    b.Start
                )
                : System.Numerics.Vector2.Zero;
        }

        /// <summary>The pivot's gate, or null when it is open: a grab either way
        /// (<c>data.grabJoint</c>, CharacterData.cs:164, and the grab pair), a stuck part (<c>Character.IsStuck</c>,
        /// Character.cs:2205-2212), a warp (<c>timeLastWarped</c>, Character.cs:282, set at :1948) and a carry
        /// (CharacterData.cs:240-266) among the rest. A stick walk keeps it open: a snap while walking lands as pieces the
        /// ledger books, so the walk still brings the body under the head (vr.309).</summary>
        internal static string Gate(Character c)
        {
            var d = c.data;
            if (!Rig.RigDriver.EyesSampled)
                return "no eye model";
            if (
                !Rig.RigDriver.Upright(c)
                || d.isClimbingAnything
                || Interact.PhysicalInteraction.Mantling
            )
                return "not upright";
            if (!(d.isGrounded || d.sinceGrounded < 0.25f))
                return "airborne";
            if (!d.fullyConscious || d.currentRagdollControll < 0.9f)
                return "control";
            if (c.warping || Time.time - c.timeLastWarped < 1f)
                return "warp";
            if (Locomotion.LocomotionInput.PivotHeldOff)
                return "outside";
            if (d.grabJoint != null || grabbedPlayer(d) != null || grabbingPlayer(d) != null)
                return "grab";
            if (c.IsStuck())
                return "stuck";
            if (
                d.isCarried
                || d.carrier != null
                || d.carrierCondor != null
                || d.carriedPlayer != null
            )
                return "carry";
            return null;
        }

        /// <summary>The rigid turns' cumulative level shift of the parts-only mass centre, which
        /// <see cref="BodyHold"/> holds: the turn keeps the parts-plus-item centre, so the parts' own centre moves when
        /// an item is welded. A lower turn keeps the lower parts' own centre, so it adds nothing.</summary>
        internal static System.Numerics.Vector2 TurnShift { get; private set; }

        /// <summary>Physics steps the rigid turn (a rig turn's) wrote the pose on: the self-test's turn counts, which
        /// <see cref="TurnShift"/> cannot give, as it moves only with a welded item.</summary>
        internal static int RigidTurns { get; private set; }

        /// <summary>Physics steps the lower turn (<see cref="TurnLower"/>, the hips' own change) wrote the pose on.</summary>
        internal static int LowerTurns { get; private set; }

        /// <summary>The look (world-yaw degrees) for <see cref="BodyTurn"/>: the game's flat look
        /// (<c>data.lookDirection_Flat</c>, CharacterData.cs:82, the one <c>Character.SetRotation</c> stands the body on,
        /// Character.cs:1583-1586) turned by a rig yaw written since (<see cref="BodyTurn.LookAt"/>), so
        /// <c>LookOverride</c>'s scripted pulls still apply. Only with the flat look gone, the tracked head's yaw (the
        /// back-of-head fallback, #189); with neither, NaN and the headings hold.</summary>
        internal static float LookYaw(Vector3 flat, float rigYaw)
        {
            if (flat.sqrMagnitude >= 1e-4f)
                return BodyTurn.LookAt(
                    Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg,
                    Look.LookPatches.LookRigYaw,
                    rigYaw
                );
            return VRInput.HeadTracked
                ? BodySlotLayout.HeadYawDeg(VRInput.HeadRotation.N()) + rigYaw
                : float.NaN;
        }

        /// <summary>One hand for <see cref="TorsoAxis"/>: its level offset from the player's neck, turned from tracking
        /// space into world yaw by the rig's yaw (real metres), and its height over the eyes. A hand the world holds
        /// (a climb, rope, vine, handle or carry grip, <see cref="Interact.PhysicalInteraction.WorldGripHolds"/>) is
        /// busy; a second hand on the held item is not, as it goes where the chest faces.</summary>
        internal static TorsoHand Hand(bool left, float rigYaw)
        {
            ref var state = ref VRInput.Hand(left);
            var neck = HeadNeck
                .Point(VRInput.HeadPosition.N(), VRInput.HeadRotation.N(), HeadNeck.Offset, 1f)
                .U();
            var offset = Quaternion.Euler(0f, rigYaw, 0f) * (state.Position - neck);
            return new TorsoHand
            {
                Tracked = state.Tracked,
                Busy =
                    Interact.PhysicalInteraction.WorldGripHolds(left)
                    && Interact.PhysicalInteraction.HandAction(left) != GripPressAction.SecondHand,
                Level = new System.Numerics.Vector2(offset.x, offset.z),
                Rise = state.Position.y - VRInput.HeadPosition.y,
            };
        }

        /// <summary>The look-down lock's line, only when it changes.</summary>
        internal static void LogLock(bool on, string why) =>
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] look-down lock {(on ? "on" : "off")} ({why ?? "-"}) pitch {BodySlotLayout.HeadPitchDeg(VRInput.HeadRotation.N()):0.0} aim {LookDownSense.AimPitch:0.0} ground {LookDownSense.Ground:0.00} drop {LookDownSense.Drop:0.00} eye {LookDownSense.Eye:0.00}"
                )
            );

        private static readonly int LeanForward = Animator.StringToHash("Floor Lean Forward");
        private static readonly int LeanRight = Animator.StringToHash("Floor Lean Right");
        private static Animator leanOf;
        private static bool hasLean;

        /// <summary>The rigid and the lower turn's share of the game's floor lean: the two animator values move with the hips on
        /// the step it turns (<see cref="BodyPivot.LeanTurn"/>), before that step's pose is evaluated and saved
        /// (CharacterRagdoll.cs:167-174). The game eases them over 0.2 s (CharacterAnimations.cs:253-254), so after a
        /// snap on a slope the parts stood on the new facing while their targets and <c>targetHeadHeight</c>
        /// (CharacterRagdoll.cs:213-218) still held the old one's: the body rose 0.05-0.08 m toward the old pose and
        /// came down as the values arrived (vr.315's slab, #195). <see cref="FloorLean"/> feeds the game the same
        /// heading, so its easing finds them where it aims. Past 0.2 s off the ground the game and
        /// <see cref="FloorLean"/> hold their aim where it was, so a turn in the last 0.05 s of the gate's ground
        /// grace leaves the values with it. Without both values (a renamed parameter) the game's easing stands, with
        /// one warning.</summary>
        internal static void TurnLean(Character c, float before, float heading)
        {
            var d = c.data;
            var animator = c.refs.animator;
            if (d.sinceGrounded >= 0.2f || !HasLean(animator))
                return;
            var lean = BodyPivot.LeanTurn(
                new System.Numerics.Vector2(
                    animator.GetFloat(LeanRight),
                    animator.GetFloat(LeanForward)
                ),
                d.groundNormal.N(),
                before,
                heading
            );
            animator.SetFloat(LeanRight, lean.X);
            animator.SetFloat(LeanForward, lean.Y);
        }

        // Looked up once per animator: Animator.parameters allocates.
        private static bool HasLean(Animator animator)
        {
            if (animator == null)
                return false;
            if (animator == leanOf)
                return hasLean;
            leanOf = animator;
            hasLean = HasFloat(animator, LeanForward) && HasFloat(animator, LeanRight);
            if (!hasLean)
                Plugin.Log.LogWarning(
                    "[avatar.local] the animator has no floor lean values: a turn on a slope keeps the game's 0.2 s lean"
                );
            return hasLean;
        }

        private static bool HasFloat(Animator animator, int hash)
        {
            foreach (var p in animator.parameters)
            {
                if (p.nameHash == hash && p.type == AnimatorControllerParameterType.Float)
                    return true;
            }
            return false;
        }

        /// <summary>The cumulative chord the ledge guard and the sweep refused (world level x, z): the stance walk
        /// rests on it, as the body cannot stand where the turn would have put it.</summary>
        internal static System.Numerics.Vector2 PlaceRefused { get; private set; }

        /// <summary>The game moves the body itself (<see cref="HoldGate.Why"/>'s water, slide, bounce or slope, read
        /// past move input and the gates <see cref="Gate"/> already covers, so its 0.25 s ground grace reads no
        /// "airborne" first): the rigid turn stays out, as vanilla never turns momentum on a look.</summary>
        internal static bool VanillaMotion(HoldInputs inputs)
        {
            inputs.MoveInput = false;
            inputs.Grounded = true;
            inputs.Upright = true;
            inputs.Carried = false;
            inputs.Warping = false;
            return HoldGate.Why(inputs) is "water" or "slide" or "bounce" or "slope";
        }

        /// <summary>One step's piece, the rig turn <paramref name="rigDegrees"/> and the hips' own change
        /// <paramref name="lowerDegrees"/>, in one write per body. While grounded, the piece and the turns' heights
        /// follow the game's ground normal (<c>data.groundNormal</c>), which the ledge guard also judges drops against:
        /// each foot keeps its own height on that plane, the rest of the turned parts take the hip's, and on a snap the
        /// legs take the new facing's shape (<see cref="TurnHeights"/>, <see cref="PoseLegs"/>). The ledge guard or the
        /// sweep refuses the piece and leaves the turns. The rig turn rotates every part and the held item rigidly
        /// about their level mass centre, so the root stays and the legs need not swing onto the turned pose (vr.300,
        /// vr.311): the controllers turned with the rig, so the hands and the item go along. The hips' own change turns
        /// only the hip and the legs about their own level mass centre (<see cref="TurnLower"/>), so the upper body
        /// stays on its controllers and its twist; it runs after the rigid turn, about the post-turn centre, and not on
        /// a snap's step, whose legs <see cref="PoseLegs"/> poses from the saved pose. A rig turn its hands' or item's
        /// sweep refuses also refuses the step's piece and the queue, which become rest: landed through
        /// <c>MoveAllRigsInDirection</c>, the piece would go into the wall, and the ledger would then drop what the body
        /// did not show (vr.309d: 0.166 m dropped, 0.149 m walked off by the stick share); the lower turn still runs,
        /// as it moves nothing a controller holds. A queue held for a stance push lands no piece, so it is left as it
        /// is. While <c>RigDriver.TraceEveryStepUntil</c> is live, each call logs a <c>pivot-ground</c> line with the
        /// game's normal, the guard's hits, the heights the piece and the rigid turn give the feet, and the piece
        /// sweep's hits per rig capsule (#196).</summary>
        /// <param name="snap">The rig snapped on this step (<see cref="BodyPivot.PosesLegs"/>): on a slope the legs
        /// take the new facing's shape, and the lower turn is skipped.</param>
        /// <param name="rigid">The rigid turn wrote the pose on this step, the piece with it.</param>
        /// <param name="lower">The lower turn wrote the pose on this step.</param>
        /// <returns>Whether anything moved: the piece landed or the body turned.</returns>
        internal static bool Apply(
            Character c,
            System.Numerics.Vector2 piece,
            System.Numerics.Vector2 itemPiece,
            float now,
            float rigDegrees,
            float lowerDegrees,
            bool snap,
            out bool rigid,
            out bool lower
        )
        {
            var d = c.data;
            var game = d.groundNormal.N();
            bool grounded = d.isGrounded || d.sinceGrounded < HoldGate.GroundGrace;
            bool landed = piece != System.Numerics.Vector2.Zero;
            bool trace = Time.unscaledTime < Rig.RigDriver.TraceEveryStepUntil;
            var feet = FeetMid(c);
            float maxAngle = MaxAngleOf(c);
            var move = new Vector3(piece.X, grounded ? BodyPivot.SlopeY(piece, game) : 0f, piece.Y);
            bool guarded = landed;
            var hits = landed ? LedgeRays(feet, piece, maxAngle) : default;
            string why = null;
            sweepParts = -1;
            if (landed && !LedgeGuard.CanStand(feet.N(), game, piece, hits, maxAngle, out why))
            {
                StanceCounters.CountLedgeRefusal();
                // Named only when the line is logged, as for the sweep below (#240: a slope refusal on a 40 deg slab).
                if (Time.time - pieceRefusalLoggedAt >= 0.5f)
                    why += CornerText(feet, piece, maxAngle, hits);
            }
            else if (landed && Swept(c, move, maxAngle, trace))
            {
                // Named only when the line is logged: a refusal against a wall repeats every physics step.
                why =
                    Time.time - pieceRefusalLoggedAt < 0.5f
                        ? "the sweep hit something"
                        : "the " + blockerPart + "'s sweep hit " + BlockerText(SweepBackoff, true);
                StanceCounters.CountSweepRefusal();
            }
            string sweep = trace ? SweepText() : null;
            if (why != null)
            {
                var refused0 = Queue.Refused;
                Queue.Refuse();
                PlaceRefused += Queue.Refused - refused0;
                LogRefusal(
                    "piece",
                    why,
                    piece.Length(),
                    "m",
                    ref pieceRefusalsUnlogged,
                    ref pieceRefusalLoggedAt
                );
                landed = false;
            }
            if (!landed)
                move = Vector3.zero;
            // The item takes the rig turns' share only: its place is its controller's, which the hips' own change does
            // not move (PivotQueue.PendingItem). With no hips' change queued it is the whole piece. Its queue can
            // outlast the body's (a catch-up against the turn), so it lands on its own piece unless the step was
            // refused (#265).
            var itemMove =
                why == null
                    ? new Vector3(
                        itemPiece.X,
                        grounded ? BodyPivot.SlopeY(itemPiece, game) : 0f,
                        itemPiece.Y
                    )
                    : Vector3.zero;
            var item = d.currentItem != null ? d.currentItem.rig : null;
            // TurnBody writes the turned pose straight to body.position, so the trace reads the feet before it.
            var footL = new Vector3(float.NaN, float.NaN, float.NaN);
            var footR = footL;
            if (trace && rigDegrees != 0f)
            {
                var partDict = c.refs.ragdoll.partDict;
                if (partDict.TryGetValue(BodypartType.Foot_L, out var fl) && fl != null)
                    footL = fl.Rig.position;
                if (partDict.TryGetValue(BodypartType.Foot_R, out var fr) && fr != null)
                    footR = fr.Rig.position;
            }
            bool sweepHit = false;
            var turnCentre = new System.Numerics.Vector2(float.NaN, float.NaN);
            rigid =
                rigDegrees != 0f
                && TurnRigid(
                    c,
                    item,
                    move,
                    itemMove,
                    rigDegrees,
                    game,
                    grounded,
                    snap,
                    out sweepHit,
                    out turnCentre
                );
            if (rigid)
                RigidTurns++;
            if (sweepHit && landed)
            {
                var refused0 = Queue.Refused;
                Queue.Refuse();
                var refusedNow = Queue.Refused - refused0;
                PlaceRefused += refusedNow;
                // TurnRigid already counted this as a turn refusal.
                // Named only when the line is logged, as for the piece sweep above.
                LogRefusal(
                    "piece",
                    Time.time - pieceRefusalLoggedAt < 0.5f
                        ? "the turn's hand or item sweep hit something"
                        : "the turn's hand or item sweep hit " + BlockerText(0f, false),
                    refusedNow.Length(),
                    "m",
                    ref pieceRefusalsUnlogged,
                    ref pieceRefusalLoggedAt
                );
                landed = false;
                move = Vector3.zero;
                itemMove = Vector3.zero;
            }
            else if (sweepHit && itemMove != Vector3.zero)
            {
                // The body's queue is empty: the item's rest goes with the refused turn, with no body share to book.
                Queue.Refuse();
                itemMove = Vector3.zero;
            }
            // The PoseLegs booking of a snap lives in TurnHeights' state, which the lower turn's own call resets.
            lower =
                lowerDegrees != 0f
                && !snap
                && TurnLower(
                    c,
                    item,
                    rigid ? Vector3.zero : move,
                    rigid ? Vector3.zero : itemMove,
                    lowerDegrees,
                    game,
                    grounded
                );
            if (lower)
                LowerTurns++;
            if (trace)
            {
                string guard = guarded
                    ? System.FormattableString.Invariant(
                        $"guard centre-y {HitY(hits.Centre):0.000} half-y {HitY(hits.Half):0.000}"
                    )
                    : "guard -";
                string turnY = rigid
                    ? System.FormattableString.Invariant(
                        $"turn-y game L {TurnY(footL, turnCentre, rigDegrees, game, grounded):0.0000} R {TurnY(footR, turnCentre, rigDegrees, game, grounded):0.0000}"
                    )
                    : "turn-y -";
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[avatar.local] pivot-ground t{Time.unscaledTime:0.000} fixed {Time.fixedTime:0.000} frame {Time.frameCount} piece ({piece.X:0.000},{piece.Y:0.000}) deg {rigDegrees:0.00} lower {lowerDegrees:0.00} grounded {grounded} landed {landed} turned {rigid} lowered {lower} game-normal ({game.X:0.000},{game.Y:0.000},{game.Z:0.000}) tilt {Tilt(game):0.0} feet-y {feet.y:0.000} {guard} piece-y game {BodyPivot.SlopeY(piece, game):0.0000} {turnY} floor-lean {LeanText(c)} {sweep}"
                    )
                );
            }
            if (!rigid && !lower)
            {
                if (landed)
                    c.refs.ragdoll.MoveAllRigsInDirection(move);
                if (item != null && itemMove != Vector3.zero)
                {
                    if (item.isKinematic)
                        item.transform.position += itemMove;
                    else
                        item.MovePosition(item.position + itemMove);
                }
            }
            if (landed)
                StanceCounters.CountPiece(now);
            // The item's piece alone moves no body part, so it is no piece for LastPieceAt.
            return landed || rigid || lower;
        }

        /// <summary>The rigid turn plus <paramref name="move"/>, per body as <c>MoveAllRigsInDirection</c> moves it
        /// (CharacterRagdoll.cs:272-285; <c>partList</c> holds its <c>rigidbodies</c>, CharacterRagdoll.cs:16, :115),
        /// written straight to its pose (<see cref="TurnBody"/>), with its velocities turned about the mass centre's, so
        /// the body keeps its momentum. The parts' targets sit relative to the physical hip (Character.cs:1403-1407),
        /// which the parts' follow (Bodypart.cs:175-205) then finds already turned: the same step's follow forces read
        /// the pose <c>ResetTransform</c> sets from <c>rig.position</c> (CharacterRagdoll.cs:155-182,
        /// Bodypart.cs:125-141, :193-211, CharacterMovement.cs:293-324). With <c>MovePosition</c> the follow pulled
        /// every part along the chord a second time (vr.300: I15 0.015 m at 30 degrees,
        /// 0.03-0.08 m at 90-180, lifts of 0.017-0.119 m).</summary>
        /// <param name="sweepHit">The hands' or the item's sweep refused the turn, so <see cref="Apply"/> refuses the
        /// step's piece with it.</param>
        /// <returns>False when nothing turned: no mass, or the hands or the item would sweep into something, which
        /// leaves the game's swing for this step.</returns>
        private static bool TurnRigid(
            Character c,
            Rigidbody item,
            Vector3 move,
            Vector3 itemMove,
            float degrees,
            System.Numerics.Vector3 groundNormal,
            bool grounded,
            bool snap,
            out bool sweepHit,
            out System.Numerics.Vector2 turnCentre
        )
        {
            sweepHit = false;
            turnCentre = new System.Numerics.Vector2(float.NaN, float.NaN);
            var parts = c.refs.ragdoll.partList;
            var own = Vector3.zero;
            var momentum = Vector3.zero;
            float ownMass = 0f;
            for (int i = 0; i < parts.Count; i++)
            {
                var body = parts[i] != null ? parts[i].Rig : null;
                if (body == null)
                    continue;
                own += body.worldCenterOfMass * body.mass;
                momentum += body.linearVelocity * body.mass;
                ownMass += body.mass;
            }
            var all = own;
            float allMass = ownMass;
            var welded = Rig.RigDriver.WeldedItem(c);
            if (welded != null)
            {
                all += welded.worldCenterOfMass * welded.mass;
                momentum += welded.linearVelocity * welded.mass;
                allMass += welded.mass;
            }
            if (allMass <= 0f)
                return false;
            all /= allMass;
            var vc = momentum / allMass;
            var centre = new System.Numerics.Vector2(all.x, all.z);
            turnCentre = centre;
            var ragdoll = c.refs.ragdoll.partDict;
            TurnHeights(c, centre, degrees, groundNormal, grounded, snap);
            if (
                TurnSwept(PartBody(ragdoll, BodypartType.Hand_L), item, centre, move, degrees)
                || TurnSwept(PartBody(ragdoll, BodypartType.Hand_R), item, centre, move, degrees)
                || TurnSwept(item, item, centre, itemMove, degrees)
            )
            {
                sweepHit = true;
                // Nothing turns, so no leg is posed for it.
                legsTurnedAt = float.NaN;
                StanceCounters.CountTurnRefusal();
                LogRefusal(
                    "turn",
                    Time.time - turnRefusalLoggedAt < 0.5f
                        ? "the hands' or the item's sweep hit something"
                        : "the hands' or the item's sweep hit " + BlockerText(0f, false),
                    degrees,
                    "deg",
                    ref turnRefusalsUnlogged,
                    ref turnRefusalLoggedAt
                );
                return false;
            }
            if (ownMass > 0f)
            {
                own /= ownMass;
                TurnShift += BodyPivot.TurnAbout(
                    new System.Numerics.Vector2(own.x, own.z),
                    centre,
                    degrees
                );
            }
            var q = Quaternion.Euler(0f, degrees, 0f);
            for (int i = 0; i < parts.Count; i++)
            {
                var body = parts[i] != null ? parts[i].Rig : null;
                if (body != null)
                    TurnBody(body, centre, q, vc, move, degrees);
            }
            if (item != null)
                TurnBody(item, centre, q, vc, itemMove, degrees);
            return true;
        }

        /// <summary>The parts the hips' own turn moves (<see cref="TurnLower"/>): the hip, its side parts where the rig
        /// has them, and the legs (BodypartType.cs). Mid and up stay with the controllers.</summary>
        private static readonly BodypartType[] LowerParts =
        {
            BodypartType.Hip,
            BodypartType.Hip_L,
            BodypartType.Hip_R,
            BodypartType.Leg_L,
            BodypartType.Knee_L,
            BodypartType.Foot_L,
            BodypartType.Toe_L,
            BodypartType.Leg_R,
            BodypartType.Knee_R,
            BodypartType.Foot_R,
            BodypartType.Toe_R,
        };

        private static readonly Rigidbody[] LowerBodies = new Rigidbody[LowerParts.Length];

        /// <summary>The hips' own turn (twist overflow while standing, catch-up while not): the hip and the legs turn by
        /// <paramref name="degrees"/> about their own level mass centre, which leaves the whole body's centre (the view
        /// root) where it was, so <see cref="TurnShift"/> gains nothing. The upper body, the hands and the item keep
        /// their pose, so nothing a controller holds moves and no sweep runs; the spine's twist in the animated pose
        /// (<c>AvatarPoseDriver</c>) takes up the rest. The parts' follow (Bodypart.cs:175-211) then reads the turned
        /// legs on the same step, as for the rigid turn. Heights come from <see cref="TurnHeights"/> with no snap, so
        /// no leg is booked for <see cref="PoseLegs"/>: the legs are left to the game's follow. <paramref name="move"/>,
        /// the step's piece when no rigid turn carried it, lands on every part: the lower parts turn and move, the upper
        /// ones only move, written straight to their pose like the turn (no <c>MovePosition</c>). The held item takes
        /// <paramref name="itemMove"/>, the rig turns' share of the piece only, and so stays on its controller (#265).</summary>
        /// <returns>False when the lower parts have no mass.</returns>
        private static bool TurnLower(
            Character c,
            Rigidbody item,
            Vector3 move,
            Vector3 itemMove,
            float degrees,
            System.Numerics.Vector3 groundNormal,
            bool grounded
        )
        {
            var ragdoll = c.refs.ragdoll.partDict;
            var sum = Vector3.zero;
            var momentum = Vector3.zero;
            float mass = 0f;
            for (int i = 0; i < LowerParts.Length; i++)
            {
                var body = PartBody(ragdoll, LowerParts[i]);
                LowerBodies[i] = body;
                if (body == null)
                    continue;
                sum += body.worldCenterOfMass * body.mass;
                momentum += body.linearVelocity * body.mass;
                mass += body.mass;
            }
            if (mass <= 0f)
                return false;
            var at = sum / mass;
            var vc = momentum / mass;
            var centre = new System.Numerics.Vector2(at.x, at.z);
            TurnHeights(c, centre, degrees, groundNormal, grounded, false);
            var q = Quaternion.Euler(0f, degrees, 0f);
            for (int i = 0; i < LowerBodies.Length; i++)
            {
                if (LowerBodies[i] != null)
                    TurnBody(LowerBodies[i], centre, q, vc, move, degrees);
            }
            if (move != Vector3.zero)
            {
                var parts = c.refs.ragdoll.partList;
                for (int i = 0; i < parts.Count; i++)
                {
                    var body = parts[i] != null ? parts[i].Rig : null;
                    if (body != null && System.Array.IndexOf(LowerBodies, body) < 0)
                        MoveBody(body, move);
                }
            }
            // An item-only step (the body's queue already empty) still lands its share here, else it is dequeued and lost.
            // The held item takes only the rig turns' share (itemMove): its place is its controller's, which the hips'
            // own piece does not move. Moved with the body, each 12 degree catch-up step put it 2E sin 6 deg (0.031 m
            // at world scale 0.97, 0.046 m at the measured 1.10, E = BodyPivot's eye less neck) off its
            // controller-held pose, and the walk-turn's gap peaked at 0.08-0.10 m (vr.311-walk-turn, #265). The weld
            // takes the hand's share back to it.
            if (item != null && itemMove != Vector3.zero)
                MoveBody(item, itemMove);
            return true;
        }

        /// <summary>A body's share of the piece only, written to its pose as <see cref="TurnBody"/> writes the turn.</summary>
        private static void MoveBody(Rigidbody body, Vector3 move)
        {
            if (body.isKinematic)
            {
                var t = body.transform;
                t.position += move;
                body.position = t.position;
                return;
            }
            body.position += move;
        }

        private static Rigidbody PartBody(
            System.Collections.Generic.Dictionary<BodypartType, Bodypart> parts,
            BodypartType type
        ) => parts.TryGetValue(type, out var part) && part != null ? part.Rig : null;

        /// <summary>One leg through this step's turn: its parts, their animated targets as the last step saved them
        /// (the rotations already turned), and the height the turn gives its foot.</summary>
        private struct LegTurn
        {
            public Bodypart Thigh;
            public Bodypart Knee;
            public Bodypart Foot;
            public Vector3 ThighOffset;
            public Vector3 KneeOffset;
            public Vector3 FootOffset;
            public Quaternion ThighRot;
            public Quaternion KneeRot;
            public Quaternion FootRot;
            public float FootHeight;
        }

        private static LegTurn legL;
        private static LegTurn legR;
        private static Rigidbody turnFootL;
        private static Rigidbody turnFootR;
        private static float turnHipHeight;
        private static float legsDegrees;
        private static float legsTurnedAt = float.NaN;
        private static Character legsOf;
        private static bool turnOwnHeights;
        private static System.Numerics.Vector3 turnNormal;

        /// <summary>The level shift of the mass centre that the last leg pose made and <see cref="PoseLegs"/> took
        /// back (metres), for the trace.</summary>
        private static System.Numerics.Vector2 poseShift;

        /// <summary>The heights of this step's rigid turn, set before its sweeps and writes. On the ground a foot
        /// keeps its own height on the ground's plane (<see cref="BodyPivot.PartTurn"/>); every other part and the
        /// item take the hip's, so the body above the feet turns as one piece. With each part on its own plane height
        /// a 180 on a 30 degree slope sheared the hands 0.3 m and each foot 0.24 m against its hip, with the leg's
        /// parts still in the old facing's shape, and the joints threw the hip up 0.05 m in one step (#195). Where the
        /// feet's heights differ from the hip's on a <paramref name="snap"/>'s step, the legs are booked for
        /// <see cref="PoseLegs"/>; a smooth or head-follow turn and the body's own catch-up keep these heights and
        /// leave the legs to the game's follow. A body without a whole leg keeps every part on its own plane height.</summary>
        private static void TurnHeights(
            Character c,
            System.Numerics.Vector2 centre,
            float degrees,
            System.Numerics.Vector3 groundNormal,
            bool grounded,
            bool snap
        )
        {
            turnFootL = null;
            turnFootR = null;
            turnHipHeight = 0f;
            turnOwnHeights = false;
            turnNormal = groundNormal;
            legsTurnedAt = float.NaN;
            var hip = c.refs.hip != null ? c.refs.hip.Rig : null;
            if (!grounded || hip == null)
                return;
            turnHipHeight = BodyPivot
                .PartTurn(hip.position.N(), centre, degrees, groundNormal, true)
                .Y;
            var parts = c.refs.ragdoll.partDict;
            var q = Quaternion.Euler(0f, degrees, 0f);
            if (
                !TryLeg(
                    parts,
                    BodypartType.Leg_L,
                    BodypartType.Knee_L,
                    BodypartType.Foot_L,
                    centre,
                    degrees,
                    groundNormal,
                    q,
                    out legL
                )
                || !TryLeg(
                    parts,
                    BodypartType.Leg_R,
                    BodypartType.Knee_R,
                    BodypartType.Foot_R,
                    centre,
                    degrees,
                    groundNormal,
                    q,
                    out legR
                )
            )
            {
                turnOwnHeights = true;
                return;
            }
            turnFootL = legL.Foot.Rig;
            turnFootR = legR.Foot.Rig;
            if (
                !snap
                || (
                    Mathf.Abs(legL.FootHeight - turnHipHeight) < 1e-4f
                    && Mathf.Abs(legR.FootHeight - turnHipHeight) < 1e-4f
                )
            )
                return;
            legsTurnedAt = Time.fixedTime;
            legsDegrees = degrees;
            legsOf = c;
        }

        private static bool TryLeg(
            System.Collections.Generic.Dictionary<BodypartType, Bodypart> parts,
            BodypartType thigh,
            BodypartType knee,
            BodypartType foot,
            System.Numerics.Vector2 centre,
            float degrees,
            System.Numerics.Vector3 groundNormal,
            Quaternion q,
            out LegTurn leg
        )
        {
            leg = default;
            if (
                !parts.TryGetValue(thigh, out leg.Thigh)
                || !parts.TryGetValue(knee, out leg.Knee)
                || !parts.TryGetValue(foot, out leg.Foot)
                || leg.Thigh == null
                || leg.Knee == null
                || leg.Foot == null
                || leg.Thigh.Rig == null
                || leg.Knee.Rig == null
                || leg.Foot.Rig == null
            )
                return false;
            leg.ThighOffset = partOffset(leg.Thigh);
            leg.KneeOffset = partOffset(leg.Knee);
            leg.FootOffset = partOffset(leg.Foot);
            leg.ThighRot = q * PoseRotation(leg.Thigh);
            leg.KneeRot = q * PoseRotation(leg.Knee);
            leg.FootRot = q * PoseRotation(leg.Foot);
            leg.FootHeight = BodyPivot
                .PartTurn(leg.Foot.Rig.position.N(), centre, degrees, groundNormal, true)
                .Y;
            return true;
        }

        /// <summary>A part's animated world rotation as last saved, as <c>Bodypart.SnapToAnim</c> builds it
        /// (Bodypart.cs:160-163); identity before the first save.</summary>
        private static Quaternion PoseRotation(Bodypart part)
        {
            var forward = partForward(part);
            var up = partUp(part);
            return forward != Vector3.zero && up != Vector3.zero
                ? Quaternion.LookRotation(forward, up)
                : Quaternion.identity;
        }

        /// <summary>The second half of a snap on a slope, once this step's animated pose is saved: thigh and knee
        /// move by what the new facing's pose moved them against the hip, the knee also by its share of what is left
        /// between the foot's height on the ground and the pose's (<see cref="BodyPivot.LegJoint"/>), and all three
        /// parts turn by the pose's change of their rotation. The parts' positions are the leg's joints, so the leg
        /// stands in the new facing's shape where the foot was written, within that leftover. The level mass moment
        /// of the six parts' mass centres (the foot's turns with it, though its joint stays) is then taken back from every part and the held item, along the ground
        /// (<see cref="BodyPivot.Recentre"/>; the parts' own centre, as the hold sums it, so a welded item rides
        /// along uncounted): the hold summed the mass centre before this
        /// (<c>AvatarPoseDriver.HoldBody</c>, in the <c>ConfigureIK</c> postfix) and would pull the body back by the
        /// shift on the next step, and the drawn root is that centre (I15 read 0.010 m off the pieces after a 180 on
        /// the 30 degree slab). Nothing on level ground, where the feet take the hip's height, and nothing for a
        /// step that is no snap. Once per turn: the second <c>CharacterRagdoll.FixedUpdate</c> of an equip's tick
        /// (CharacterItems.cs:606, :619) finds nothing booked.</summary>
        internal static void PoseLegs(Character c)
        {
            if (legsTurnedAt != Time.fixedTime || legsOf != c)
                return;
            legsTurnedAt = float.NaN;
            // The parts' mass centres, as the hold and the ledger sum them: a part that only turns (the foot) moves
            // its centre too, which its joint's move does not show.
            var before = LegMoment();
            PoseLeg(legL);
            PoseLeg(legR);
            var moment = LegMoment() - before;
            var parts = c.refs.ragdoll.partList;
            float mass = 0f;
            for (int i = 0; i < parts.Count; i++)
            {
                var body = parts[i] != null ? parts[i].Rig : null;
                // As the offset below: a kinematic part does not take it, so it is not in the centre it keeps.
                if (body != null && !body.isKinematic)
                    mass += body.mass;
            }
            var back = BodyPivot.Recentre(moment, mass);
            poseShift = -back;
            if (back == System.Numerics.Vector2.Zero)
                return;
            var offset = new Vector3(back.X, BodyPivot.SlopeY(back, turnNormal), back.Y);
            for (int i = 0; i < parts.Count; i++)
            {
                var body = parts[i] != null ? parts[i].Rig : null;
                if (body != null && !body.isKinematic)
                    body.position += offset;
            }
            var item = c.data.currentItem != null ? c.data.currentItem.rig : null;
            if (item == null)
                return;
            if (item.isKinematic)
                item.transform.position += offset;
            item.position += offset;
        }

        /// <summary>Both legs' level mass moment (kg m): each part's <c>worldCenterOfMass</c> times its mass, the
        /// parts <see cref="PoseJoint"/> writes.</summary>
        private static System.Numerics.Vector2 LegMoment() =>
            PartMoment(legL.Thigh)
            + PartMoment(legL.Knee)
            + PartMoment(legL.Foot)
            + PartMoment(legR.Thigh)
            + PartMoment(legR.Knee)
            + PartMoment(legR.Foot);

        private static System.Numerics.Vector2 PartMoment(Bodypart part)
        {
            var body = part != null ? part.Rig : null;
            if (body == null || body.isKinematic)
                return System.Numerics.Vector2.Zero;
            var at = body.worldCenterOfMass;
            return new System.Numerics.Vector2(at.x, at.z) * body.mass;
        }

        private static void PoseLeg(in LegTurn leg)
        {
            var thighNow = partOffset(leg.Thigh).N();
            var kneeNow = partOffset(leg.Knee).N();
            var footNow = partOffset(leg.Foot).N();
            var residual = BodyPivot.FootResidual(
                leg.FootHeight,
                turnHipHeight,
                BodyPivot.PoseChange(leg.FootOffset.N(), footNow, legsDegrees)
            );
            PoseJoint(
                leg.Thigh,
                BodyPivot.LegJoint(
                    BodyPivot.PoseChange(leg.ThighOffset.N(), thighNow, legsDegrees),
                    residual,
                    0f
                ),
                leg.ThighRot
            );
            PoseJoint(
                leg.Knee,
                BodyPivot.LegJoint(
                    BodyPivot.PoseChange(leg.KneeOffset.N(), kneeNow, legsDegrees),
                    residual,
                    BodyPivot.KneeShare(thighNow, kneeNow, footNow)
                ),
                leg.KneeRot
            );
            PoseJoint(leg.Foot, System.Numerics.Vector3.Zero, leg.FootRot);
        }

        private static void PoseJoint(
            Bodypart part,
            System.Numerics.Vector3 move,
            Quaternion turnedBefore
        )
        {
            var body = part != null ? part.Rig : null;
            if (body == null || body.isKinematic)
                return;
            body.position += move.U();
            body.rotation = PoseRotation(part) * Quaternion.Inverse(turnedBefore) * body.rotation;
        }

        /// <summary>A body's move for this step's turn: level about <paramref name="centre"/>, at the height
        /// <see cref="TurnHeights"/> set for it.</summary>
        private static Vector3 Turned(
            Rigidbody body,
            Vector3 at,
            System.Numerics.Vector2 centre,
            float degrees
        )
        {
            var level = BodyPivot.TurnAbout(
                new System.Numerics.Vector2(at.x, at.z),
                centre,
                degrees
            );
            float height =
                turnOwnHeights ? BodyPivot.SlopeY(level, turnNormal)
                : body == turnFootL ? legL.FootHeight
                : body == turnFootR ? legR.FootHeight
                : turnHipHeight;
            return new Vector3(level.X, height, level.Y);
        }

        /// <summary>Whether <paramref name="body"/>'s turn chord would put it into something: a sphere cast from its
        /// mass centre along the chord on <c>HelperFunctions.AllPhysicalExceptCharacter</c>, start overlaps, the
        /// held item and a loose item left out, as <see cref="Swept"/> does for the piece. A teleport into a wall would
        /// depenetrate through the weld and the arm joints into the body (a jolt that reads as a shove). A hit leaves
        /// the body unturned and refuses the step's piece and the queue into rest (<see cref="Apply"/>).</summary>
        // shortcut: a 0.05 m sphere at the item's mass centre misses a long item's tip; sweep its colliders if a tip shows.
        private static bool TurnSwept(
            Rigidbody body,
            Rigidbody item,
            System.Numerics.Vector2 centre,
            Vector3 move,
            float degrees
        )
        {
            if (body == null)
                return false;
            var from = body.worldCenterOfMass;
            var chord = Turned(body, body.position, centre, degrees) + move;
            float distance = chord.magnitude;
            if (distance <= 0f)
                return false;
            int count = Physics.SphereCastNonAlloc(
                from,
                0.05f,
                chord / distance,
                SweepHits,
                distance,
                HelperFunctions.AllPhysicalExceptCharacter,
                QueryTriggerInteraction.Ignore
            );
            return Blocks(count, item);
        }

        /// <summary>One body's rigid turn plus <paramref name="move"/>, written to <c>Rigidbody.position</c>/<c>rotation</c>
        /// (and a kinematic body's transform too), not through <c>MovePosition</c>: the same step's follow forces then
        /// read the turned pose, and do not pull the part along the chord again (see <see cref="TurnRigid"/>).</summary>
        private static void TurnBody(
            Rigidbody body,
            System.Numerics.Vector2 centre,
            Quaternion q,
            Vector3 vc,
            Vector3 move,
            float degrees
        )
        {
            if (body.isKinematic)
            {
                var t = body.transform;
                var p = t.position;
                var to = p + Turned(body, p, centre, degrees) + move;
                var rot = q * t.rotation;
                // The transform for same-step readers of the held item's transform, the rigidbody for physics reads
                // before the next sync.
                t.SetPositionAndRotation(to, rot);
                body.position = to;
                body.rotation = rot;
                return;
            }
            // shortcut: a direct write skips the part's Interpolate (RigCreator.cs:100), so a smooth turn may render in
            // physics-step jumps; the judder check is on the headset list. Kept for every turn step, not only a snap's:
            // MovePosition on head and smooth turns (2 degrees a step at 60 Hz) lifted the feet 0.049-0.089 m (I5, vr.45b and
            // vr.300), against 0.033 m with the direct write.
            var at = body.position;
            body.position = at + Turned(body, at, centre, degrees) + move;
            body.rotation = q * body.rotation;
            // Only the motion about the mass centre turns: the body's momentum keeps its way (no veer on a look).
            body.linearVelocity = vc + q * (body.linearVelocity - vc);
            body.angularVelocity = q * body.angularVelocity;
        }

        /// <summary>The midpoint of the feet's rigidbodies, or <c>c.Center</c> without them.</summary>
        private static Vector3 FeetMid(Character c)
        {
            var parts = c.refs.ragdoll.partDict;
            return
                parts.TryGetValue(BodypartType.Foot_L, out var l)
                && parts.TryGetValue(BodypartType.Foot_R, out var r)
                && l != null
                && r != null
                ? (l.Rig.position + r.Rig.position) * 0.5f
                : c.Center;
        }

        /// <summary>The walkable limit the game uses (<see cref="MaxAngle"/>, 50 degrees without it, as
        /// <see cref="AvatarPoseDriver.GateInputs"/> reads it).</summary>
        private static float MaxAngleOf(Character c)
        {
            var movement = c.refs.movement;
            return movement != null && MaxAngle != null ? MaxAngle(movement) : 50f;
        }

        /// <summary>The ledge guard's rays at the shifted feet: the stand point, halfway to it and
        /// the four corners around it.</summary>
        private static LedgeHits LedgeRays(
            Vector3 feet,
            System.Numerics.Vector2 piece,
            float maxAngle
        )
        {
            var (above, length) = LedgeGuard.RayExtent(piece.Length(), maxAngle);
            float top = feet.y + above;
            var level = new System.Numerics.Vector2(feet.x, feet.z);
            var stand = LedgeGuard.StandPoint(level, piece);
            return new LedgeHits(
                Down(stand, top, length),
                Down(level + (stand - level) * 0.5f, top, length),
                Down(LedgeGuard.CornerPoint(stand, 0), top, length),
                Down(LedgeGuard.CornerPoint(stand, 1), top, length),
                Down(LedgeGuard.CornerPoint(stand, 2), top, length),
                Down(LedgeGuard.CornerPoint(stand, 3), top, length)
            );
        }

        private static float HitY(in LedgeHit hit) => hit.Hit ? hit.Point.Y : float.NaN;

        /// <summary>For a ledge refusal's line: the corners' plane tilt and what each corner ray hit, with its height
        /// over the feet, cast again with <see cref="LedgeRays"/>' extent as <see cref="LedgeHit"/> holds no
        /// collider.</summary>
        private static string CornerText(
            Vector3 feet,
            System.Numerics.Vector2 piece,
            float maxAngle,
            in LedgeHits hits
        )
        {
            var (above, length) = LedgeGuard.RayExtent(piece.Length(), maxAngle);
            var stand = LedgeGuard.StandPoint(new System.Numerics.Vector2(feet.x, feet.z), piece);
            var text = new System.Text.StringBuilder(
                LedgeGuard.TryPlane(hits.C0, hits.C1, hits.C2, hits.C3, out var plane)
                    ? System.FormattableString.Invariant(
                        $"; corner plane {Tilt(plane):0.0} deg, corners"
                    )
                    : "; corners"
            );
            for (int i = 0; i < 4; i++)
            {
                var at = LedgeGuard.CornerPoint(stand, i);
                text.Append(
                    Physics.Raycast(
                        new Vector3(at.X, feet.y + above, at.Y),
                        Vector3.down,
                        out var hit,
                        length,
                        HelperFunctions.terrainMapMask,
                        QueryTriggerInteraction.Ignore
                    )
                        ? System.FormattableString.Invariant(
                            $" {hit.collider.name} {hit.point.y - feet.y:0.000} m"
                        )
                        : " miss"
                );
            }
            return text.ToString();
        }

        /// <summary>One <c>pivot-legs</c> line per physics step while tracing, after the step's turn and piece: the
        /// hip and each foot (height, upward speed, and how far its animated target sits over it:
        /// <c>Bodypart.targetOffsetRelativeToHip</c>, Bodypart.cs:39, :130, as the last step saved it), the game's
        /// head height against its target (the sign of <c>Stand</c>, CharacterMovement.cs:711-720), the floor lean
        /// values and the mass centre's level shift that the last leg pose took back. It tells a lift by <c>Stand</c> from one by the legs' targets (#195).</summary>
        internal static void TraceLegs(Character c, float degrees)
        {
            var d = c.data;
            var hip = c.refs.hip != null ? c.refs.hip.Rig : null;
            if (hip == null)
                return;
            var parts = c.refs.ragdoll.partDict;
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] pivot-legs fixed {Time.fixedTime:0.000} deg {degrees:0.00} hip y {hip.position.y:0.000} vy {hip.linearVelocity.y:0.00} {FootText("L", parts, BodypartType.Foot_L, hip)} {FootText("R", parts, BodypartType.Foot_R, hip)} head-height {d.currentHeadHeight:0.000} target {d.targetHeadHeight:0.000} grounded {d.isGrounded} ground-y {d.groundPos.y:0.000} floor-lean {LeanText(c)} pose-shift {poseShift.Length():0.0000}"
                )
            );
        }

        private static string FootText(
            string name,
            System.Collections.Generic.Dictionary<BodypartType, Bodypart> parts,
            BodypartType type,
            Rigidbody hip
        )
        {
            if (!parts.TryGetValue(type, out var part) || part == null || part.Rig == null)
                return name + " -";
            var foot = part.Rig;
            float over = hip.position.y + partOffset(part).y - foot.position.y;
            return System.FormattableString.Invariant(
                $"{name} y {foot.position.y:0.000} vy {foot.linearVelocity.y:0.00} target-over {over:0.000}"
            );
        }

        /// <summary>The animator's floor lean values before this step's turn, for the trace.</summary>
        private static string LeanText(Character c)
        {
            var animator = c.refs.animator;
            return HasLean(animator)
                ? System.FormattableString.Invariant(
                    $"f{animator.GetFloat(LeanForward):0.000} r{animator.GetFloat(LeanRight):0.000}"
                )
                : "-";
        }

        /// <summary>The slope of <paramref name="n"/> from level, in degrees, for the trace.</summary>
        private static float Tilt(System.Numerics.Vector3 n) =>
            Mathf.Acos(Mathf.Clamp(n.Y / n.Length(), -1f, 1f)) * Mathf.Rad2Deg;

        /// <summary>A foot's <see cref="BodyPivot.PartTurn"/> height under <paramref name="n"/>, for the trace; NaN
        /// without the foot or the turn's centre.</summary>
        private static float TurnY(
            Vector3 foot,
            System.Numerics.Vector2 centre,
            float degrees,
            System.Numerics.Vector3 n,
            bool grounded
        ) =>
            float.IsNaN(foot.x) || float.IsNaN(centre.X)
                ? float.NaN
                : BodyPivot.PartTurn(foot.N(), centre, degrees, n, grounded).Y;

        private static LedgeHit Down(System.Numerics.Vector2 at, float top, float length) =>
            Physics.Raycast(
                new Vector3(at.X, top, at.Y),
                Vector3.down,
                out var hit,
                length,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
                ? new LedgeHit(hit.point.N())
                : default;

        /// <summary>The piece sweep (#196): every usable rig capsule of the body (<see cref="BodyShapes.Every"/>:
        /// <c>CharacterRagdoll.partList</c>, CharacterRagdoll.cs:12, with each rig collider under its own bodypart,
        /// RigCreatorCollider.cs:49) at its rigidbody's pose, not its transform's, since the game has turned the rig
        /// root under the transforms at this point (line references at <see cref="BodyShapes.Every"/>), and at its
        /// radius, cast along the piece from <see cref="SweepBackoff"/> behind the body to 0.02 m past the piece on
        /// <c>HelperFunctions.AllPhysicalExceptCharacter</c> (HelperFunctions.cs:23), which leaves out the body's own
        /// parts. A capsule with no axis (the head's) is cast as a sphere. Every part is cast, since a limb reaches a
        /// wall before the head (vr.309d: both elbows at 0.000 m, the head 0.17-0.20 m). A hit refuses only when
        /// <see cref="SweepContact.Ignored"/> keeps it: on the swept shape, above that capsule's own sole, on a surface
        /// steeper than <paramref name="maxAngle"/> (<c>CharacterMovement.maxAngle</c>, CharacterMovement.cs:132) that
        /// faces against the move, so the ground and a far stray hit never refuse. A hit the geometry would keep is
        /// still passed when it is a game item loose on the ground (<see cref="Loose"/>, #287). Start overlaps and the
        /// held item are never in the way. A stray hit is logged at most every 2 s; with <paramref name="trace"/> every
        /// hit goes to <see cref="SweepTrace"/>.</summary>
        private static bool Swept(Character c, Vector3 move, float maxAngle, bool trace)
        {
            float distance = move.magnitude;
            if (distance <= 0f)
                return false;
            if (shapesOf != c)
            {
                shapes = new BodyShapes(c);
                shapesOf = c;
            }
            int n = shapes.Every(ShapeBuf, PartBuf);
            if (n == 0)
                return false;
            var item = c.data.currentItem != null ? c.data.currentItem.rig : null;
            var dir = move / distance;
            float reach = distance + SweepBackoff + 0.02f;
            sweepLength = distance + 0.02f;
            sweepParts = n;
            blocker = -1;
            if (trace)
                SweepTrace.Clear();
            for (int k = 0; k < n; k++)
            {
                var shape = ShapeBuf[k];
                var start = shape.A.U() - dir * SweepBackoff;
                var end = shape.B.U() - dir * SweepBackoff;
                int count =
                    (shape.B - shape.A).LengthSquared() < 1e-8f
                        ? Physics.SphereCastNonAlloc(
                            start,
                            shape.Radius,
                            dir,
                            SweepHits,
                            reach,
                            HelperFunctions.AllPhysicalExceptCharacter,
                            QueryTriggerInteraction.Ignore
                        )
                        : Physics.CapsuleCastNonAlloc(
                            start,
                            end,
                            shape.Radius,
                            dir,
                            SweepHits,
                            reach,
                            HelperFunctions.AllPhysicalExceptCharacter,
                            QueryTriggerInteraction.Ignore
                        );
                if (count == SweepHits.Length)
                {
                    // A full buffer may have dropped the real blocker behind start overlaps: refuse rather than land blind.
                    blockerPart = PartBuf[k];
                    if (trace)
                        SweepTrace.Append("; ").Append(PartBuf[k]).Append(" sweep full");
                    return true;
                }
                for (int i = 0; i < count; i++)
                {
                    var hit = SweepHits[i];
                    string why;
                    float overSole = float.NaN;
                    if (hit.distance <= 0f)
                        why = "inside";
                    else if (item != null && hit.rigidbody == item)
                        why = "item";
                    else
                    {
                        var shift = dir * hit.distance;
                        var a = (start + shift).N();
                        var b = (end + shift).N();
                        overSole = hit.point.y - (Mathf.Min(a.Y, b.Y) - shape.Radius);
                        why = SweepContact.Ignored(
                            a,
                            b,
                            shape.Radius,
                            hit.point.N(),
                            hit.normal.N(),
                            dir.N(),
                            maxAngle
                        );
                        if (why == "stray" && Time.time - strayLoggedAt >= 2f)
                        {
                            strayLoggedAt = Time.time;
                            var p = hit.point;
                            float gap = BodyZones.SegmentDistance(p.N(), a, b) - shape.Radius;
                            Plugin.Log.LogInfo(
                                System.FormattableString.Invariant(
                                    $"[avatar.local] pivot sweep ignored a stray hit: the {PartBuf[k]}'s cast hit {HitName(hit, " on layer ")} at ({p.x:0.00}, {p.y:0.00}, {p.z:0.00}), {gap:0.000} m off the shape, {hit.distance - SweepBackoff:0.000} m along the move"
                                )
                            );
                        }
                        if (why == null && Loose(hit.rigidbody))
                        {
                            why = "loose item";
                            if (Time.time - looseLoggedAt >= 2f)
                            {
                                looseLoggedAt = Time.time;
                                Plugin.Log.LogInfo(
                                    System.FormattableString.Invariant(
                                        $"[avatar.local] pivot sweep passed a loose item that would have refused: the {PartBuf[k]}'s cast hit {HitName(hit, " on layer ")} {hit.distance - SweepBackoff:0.000} m along the move, {overSole:0.00} m over its sole (#287)"
                                    )
                                );
                            }
                        }
                    }
                    if (trace)
                        TraceHit(PartBuf[k], hit, overSole, why);
                    if (why == null)
                    {
                        blocker = i;
                        blockerHit = hit;
                        blockerPart = PartBuf[k];
                        blockerOverSole = overSole;
                        if (trace)
                            SweepTrace.Append("; refused by ").Append(PartBuf[k]);
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>One hit of <see cref="Swept"/> for <see cref="SweepTrace"/>: its part, collider and layer, then
        /// <c>inside</c> for a start overlap, else how far along the move it lies from the body, and past the held
        /// item its normal, its height over that capsule's own sole and why it is ignored (none when it refused).</summary>
        private static void TraceHit(BodypartType part, RaycastHit hit, float overSole, string why)
        {
            SweepTrace.Append("; ").Append(part).Append(' ').Append(HitName(hit, " on "));
            if (hit.distance <= 0f)
            {
                SweepTrace.Append(" inside");
                return;
            }
            SweepTrace.Append(
                System.FormattableString.Invariant($" {hit.distance - SweepBackoff:0.000} m")
            );
            if (why != "item")
            {
                var nrm = hit.normal;
                SweepTrace.Append(
                    System.FormattableString.Invariant(
                        $" n({nrm.x:0.00},{nrm.y:0.00},{nrm.z:0.00}) h{overSole:0.00}"
                    )
                );
            }
            if (why != null)
                SweepTrace.Append(' ').Append(why);
        }

        /// <summary>A hit's collider and its layer, after <paramref name="on"/>.</summary>
        private static string HitName(RaycastHit hit, string on) =>
            hit.collider == null
                ? "?"
                : hit.collider.name + on + LayerMask.LayerToName(hit.collider.gameObject.layer);

        /// <summary>How many rig capsules this step's <see cref="Swept"/> cast, -1 when it cast nothing (no piece, the
        /// ledge guard refused, no rig capsules).</summary>
        private static int sweepParts = -1;

        /// <summary>How far past the body the last piece sweep reached (m): a 0-hit sweep shorter than the gap to a wall
        /// could not have seen it.</summary>
        private static float sweepLength;

        /// <summary>The piece sweep for the <c>pivot-ground</c> trace (#196): how many rig capsules it cast and its
        /// reach past the body, then <see cref="SweepTrace"/>: each capsule's hits (a cast's hits come unordered; a part
        /// with none is not listed), and the part that refused the piece or whose hit buffer filled.</summary>
        private static string SweepText() =>
            sweepParts < 0
                ? "sweep -"
                : System.FormattableString.Invariant(
                    $"sweep {sweepParts} parts over {sweepLength:0.000} m{SweepTrace}"
                );

        /// <summary>Whether the cast's <paramref name="count"/> hits in <see cref="SweepHits"/> hold something in the
        /// way: a hit past the start that is neither the held <paramref name="item"/> nor a loose item. A refusal keeps
        /// the hit as <see cref="blockerHit"/>.</summary>
        private static bool Blocks(int count, Rigidbody item)
        {
            // A full buffer may have dropped the real blocker behind start-overlaps: refuse rather than land blind.
            blocker = -1;
            if (count == SweepHits.Length)
                return true;
            for (int i = 0; i < count; i++)
            {
                var hit = SweepHits[i];
                if (
                    hit.distance > 0f
                    && (item == null || hit.rigidbody != item)
                    && !Loose(hit.rigidbody)
                )
                {
                    blocker = i;
                    blockerHit = hit;
                    return true;
                }
            }
            return false;
        }

        /// <summary>A game item lying loose on the ground (#287): Item sits on its rigidbody's object (Item.cs:525), and
        /// ItemState.Ground makes it non-kinematic (Item.cs:751-754; itemState Item.cs:286). Never touched spawner items
        /// stay kinematic (Spawner.cs:93) and another player's held item is Held, so both still refuse.</summary>
        private static bool Loose(Rigidbody body) =>
            body != null
            && !body.isKinematic
            && body.TryGetComponent<Item>(out var it)
            && it.itemState == ItemState.Ground;

        /// <summary>Which hit made the last <see cref="Blocks"/> or <see cref="Swept"/> refuse, -1 for a full hit
        /// buffer; at 0 or more <see cref="blockerHit"/> holds it.</summary>
        private static int blocker = -1;

        /// <summary>A copy of the hit that last refused, since the turn's sweep reuses <see cref="SweepHits"/>.</summary>
        private static RaycastHit blockerHit;

        /// <summary>The rig capsule's part whose cast last refused a piece in <see cref="Swept"/>.</summary>
        private static BodypartType blockerPart;

        /// <summary>How high over that capsule's own sole the piece's refusing hit lay (m).</summary>
        private static float blockerOverSole;

        /// <summary>What the last refusing sweep hit, for the refusal line (vr.307's slope, #169).
        /// <paramref name="backoff"/> is how far behind the moving part the sweep started, so the distance reads
        /// from the part, signed: a contact inside the backoff reads negative. With <paramref name="detail"/> it adds
        /// the hit's normal, its point and its height over the capsule's own sole (the piece sweep's, #196).</summary>
        private static string BlockerText(float backoff, bool detail)
        {
            if (blocker < 0)
                return "something (a full hit buffer)";
            var hit = blockerHit;
            if (hit.collider == null)
                return "something";
            var text = System.FormattableString.Invariant(
                $"{HitName(hit, " on layer ")} {hit.distance - backoff:0.000} m along the move"
            );
            if (!detail)
                return text;
            var nrm = hit.normal;
            var p = hit.point;
            return text
                + System.FormattableString.Invariant(
                    $", normal ({nrm.x:0.00}, {nrm.y:0.00}, {nrm.z:0.00}), point ({p.x:0.00}, {p.y:0.00}, {p.z:0.00}), {blockerOverSole:0.00} m over its sole"
                );
        }

        /// <summary>A refused piece or turn keeps the body in place, logged at most twice a second per kind with how
        /// many of that kind went since.</summary>
        private static void LogRefusal(
            string what,
            string why,
            float size,
            string unit,
            ref int refusalsUnlogged,
            ref float refusalLoggedAt
        )
        {
            refusalsUnlogged++;
            if (Time.time - refusalLoggedAt < 0.5f)
                return;
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[avatar.local] pivot {what} refused: {why} ({size:0.000} {unit}, {refusalsUnlogged} since the last line)"
                )
            );
            refusalLoggedAt = Time.time;
            refusalsUnlogged = 0;
        }
    }

    /// <summary>
    /// CharacterRagdoll.SnapToAnimation (CharacterRagdoll.cs:184-190) puts every part's mass centre on its animated
    /// target (Bodypart.SnapToAnim, Bodypart.cs:155-169); <c>CharacterItems.Equip</c> runs it on four calls over three
    /// physics steps (CharacterItems.cs:606-607, :619-620). Standing still that moves the parts' centre 0.001-0.018 m.
    /// On the step a rig turn writes the parts, or while its pieces are queued, it moved the centre 0.07-0.10 m a call:
    /// the drawn root jumped 0.16 m on one 0.05 m piece, and the pivot ledger dropped the 0.07-0.08 m it never saw
    /// drawn (vr.315 I15 with an equip, #264). The turn has already written the parts' pose, so the local VR body
    /// skips the re-pose then; the item still attaches where the game puts it (AttachItem, CharacterItems.cs:641-651).
    /// When the snap runs on the local VR body, the postfix tells the body hold it was a teleport (#299), and hands the new
    /// pose to the physics bodies at once: the snap moves only the transforms, and the next step's
    /// <c>CharacterRagdoll.FixedUpdate</c> writes the bodies' own pose back over them before physics syncs them
    /// (<c>Bodypart.ResetTransform</c>, Bodypart.cs:138-141; CharacterRagdoll.cs:178-181). On the rig that lost a snap
    /// whenever the next step came in the same rendered frame (below 60 fps, most of them): the equip carried no arm in
    /// about half of the walks, and they came by their own pull after the view had stopped taking them for a jump
    /// (vr.397, #392).
    /// </summary>
    [HarmonyPatch]
    internal static class PivotKeepsPose
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterRagdoll), "SnapToAnimation");

        private static bool Prefix(CharacterRagdoll __instance, out bool __state)
        {
            __state = false;
            try
            {
                var c = ragdollCharacter(__instance);
                if (c == null || !c.IsLocal || !VRSession.Active)
                    return true;
                __state = BodyFacing.StepRigTurn == 0f && BodyFacing.Pending == Vector3.zero;
                return __state;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
                return true;
            }
        }

        /// <summary>The snap ran on the local VR body: its parts teleported with no velocity, which the body hold must
        /// read as neither travel nor a kick (<see cref="AvatarPoseDriver.PoseSnapped"/>, #299). The bodies take the
        /// teleport now, before the next step can write their old pose back (#392).</summary>
        private static void Postfix(CharacterRagdoll __instance, bool __state)
        {
            if (!__state)
                return;
            try
            {
                Physics.SyncTransforms();
                var d = Driver(ragdollCharacter(__instance));
                if (d != null)
                    d.PoseSnapped();
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>
    /// CharacterAnimations.Update (CharacterAnimations.cs:253-254) leans the pose for the ground's slope along
    /// <c>data.groundedForward</c> and <c>groundedRight</c>, which the look sets (Character.cs:1364-1374) and nothing else
    /// reads. Under <see cref="BodyFacing"/> the slope that counts is along the hips' heading, where the feet stand: on
    /// the look's, a glance on a beach bends the standing body, which rocks 0.05 m out and back over its feet (vr.302).
    /// The heading is the one the last physics step stood the ragdoll on (<see cref="BodyFacing.StepHips"/>):
    /// <see cref="Pivot.TurnLean"/> turns the values on the step that turns the parts, and with a rig turn that step has
    /// not counted the game would ease them toward it first.
    /// </summary>
    [HarmonyPatch]
    internal static class FloorLean
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterAnimations), "Update");

        private static void Prefix(CharacterAnimations __instance)
        {
            try
            {
                var c = animationsCharacter(__instance);
                if (c == null || !c.IsLocal || float.IsNaN(BodyFacing.StepHips))
                    return;
                var d = c.data;
                if (d.sinceGrounded >= 0.2f)
                    return;
                var turn = Quaternion.Euler(0f, BodyFacing.StepHips, 0f);
                // HelperFunctions.GroundDirection (HelperFunctions.cs:213), internal.
                d.groundedForward = -Vector3.Cross(turn * Vector3.left, d.groundNormal);
                d.groundedRight = -Vector3.Cross(turn * Vector3.forward, d.groundNormal);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>HideTheBody.Update (HideTheBody.cs:39-50, private) shows a body only for remote, passed-out or dead
    /// characters. While rig.camera shows the local body from outside (a detached takeover view: tumbling, rocket),
    /// show all of it, head included, as vanilla does for a body seen from outside; when the view returns, vanilla's
    /// Update hides it again through <see cref="HideBody"/>.</summary>
    [HarmonyPatch]
    internal static class ShowBodyWhenDetached
    {
        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(HideTheBody), "Update");

        private static bool Prefix(HideTheBody __instance)
        {
            try
            {
                if (!VRSession.Active || !Rig.RigDriver.ViewDetached)
                    return true;
                var c = hideCharacter(__instance);
                if (c == null || !c.IsLocal)
                    return true;
                if (!hideShowing(__instance))
                    hideToggle(__instance, true);
                return false;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
                return true;
            }
        }
    }

    /// <summary>CharacterCustomization.SetRandomIdle (CharacterCustomization.cs:565-571), run from its Start
    /// (:106-110): while VR is active the local character sends the game's buffered SetCharacterIdle_RPC
    /// (:705-708) with one idle, so its eye model stands on the same pose every spawn and every client plays it.
    /// Start often runs before VR is active, so <see cref="Send"/> also runs once on <see cref="VRSession.Started"/>.
    /// Flat play keeps the game's random idle. Nothing is sent when VR stops: the idle stays until the next
    /// character.</summary>
    [HarmonyPatch]
    internal static class FixedIdle
    {
        /// <summary>vr.314's most upright idle: eyes (0.257, 0.985) of the mass centre in both runs. The item idle
        /// (CharacterAnimations.holdingItemIdleIndex 2, CharacterAnimations.cs:29, :255) sat 0.105-0.111 m off it.</summary>
        internal const int Index = 7;

        private static MethodBase TargetMethod() =>
            GameMember.Method(typeof(CharacterCustomization), "SetRandomIdle");

        private static bool Prefix(CharacterCustomization __instance)
        {
            try
            {
                var c = Character.localCharacter;
                // Active only: flat play keeps the vanilla random idle. A Start that runs before VR is up gets idle 7
                // from Send on VRSession.Started instead.
                if (!VRSession.Active || c == null || c.refs.customization != __instance)
                    return true;
                Send();
                return false;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
                return true;
            }
        }

        /// <summary>How many fixed idles this process sent; the flat self-test expects 0.</summary>
        internal static int Sends;

        /// <summary>The character the buffered idle went out for: each VR restart raises Started again, and every
        /// AllBuffered send stays in the room cache for late joiners to replay.</summary>
        private static Character sentFor;

        internal static void Send()
        {
            try
            {
                var c = Character.localCharacter;
                if (
                    c != null
                    && !ReferenceEquals(c, sentFor)
                    && c.refs.view != null
                    && c.refs.view.IsMine
                )
                {
                    c.refs.view.RPC("SetCharacterIdle_RPC", RpcTarget.AllBuffered, Index);
                    sentFor = c;
                    Sends++;
                }
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }
    }

    /// <summary>
    /// #277: CharacterMovement.OnCollision (CharacterMovement.cs:942-976, called per body-part contact from
    /// Bodypart.cs:244/:253) adds any part's contact as a ground sample when walkable (:972) and always to the lodged
    /// list (:974). EvaluateGroundChecks (:722-760) stands the body on the highest walkable sample, else on IsLodged
    /// (:736-739, :763-793), the highest lodged one; Stand (:711-720) lifts it there. A tracked VR arm resting on a post,
    /// rail or counter then lifts the body. For the local VR player, the postfix removes this call's sample from both
    /// lists when it comes from an arm part more than <see cref="AboveFeet"/> over the lower foot, unless that arm holds
    /// the world (<see cref="Interact.PhysicalInteraction.WorldGripHolds"/>, not as a second hand), a top-out walk runs
    /// (<see cref="Interact.PhysicalInteraction.Mantling"/>, #192), a climb ended under <see cref="MantleWalk.Deadline"/>
    /// ago (sinceClimb, Character.cs:1183-1186, :1274: the game's own walk over the lip), or the body is not in control
    /// (fullyConscious, currentRagdollControll, as Gate). Collide, the rocket RPC and the hip raycast (:929) stay
    /// vanilla. OnCollision, not the one-line AddGroundSample(_All) (:877, :882), which are likely inlined (see
    /// EnvironmentCues.Bounce).
    /// #378: the same contacts push the standing body off (<see cref="Push"/>).
    /// </summary>
    [HarmonyPatch]
    internal static class ArmGround
    {
        /// <summary>What the still world pushed the local arms with in one physics step (N s, level), and that step's
        /// <c>Time.fixedTime</c>: the contacts come after the step's forces.</summary>
        private static Vector3 push;
        private static float pushedAt = float.NegativeInfinity;

        /// <summary>The level impulse the still world gave the local arms in the last physics step, for
        /// <see cref="BodyHold"/>; none from a part that holds the world, as with the ground samples, or from a collider with a
        /// rigidbody, which moves or is pushed.</summary>
        internal static Vector3 Push =>
            Time.fixedTime - pushedAt < 1.5f * Time.fixedDeltaTime ? push : Vector3.zero;

        private static void AddPush(Collision collision)
        {
            if (collision.rigidbody != null || collision.contactCount == 0)
                return;
            if (pushedAt != Time.fixedTime)
                push = Vector3.zero;
            pushedAt = Time.fixedTime;
            var impulse = collision.impulse;
            // Unity gives the pair's impulse either way round; the normal points at this body (the ground's is up).
            if (Vector3.Dot(impulse, collision.GetContact(0).normal) < 0f)
                impulse = -impulse;
            impulse.y = 0f;
            push += impulse;
        }

        /// <summary>Game metres over the lower foot above which an arm sample is neither ground nor lodged; nearer, a
        /// lying or getting-up body still grounds on its arms.</summary>
        internal const float AboveFeet = 0.5f;

        /// <summary>Arm contacts removed so far, for vr.625.</summary>
        internal static int Dropped { get; private set; }

        private static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(CharacterMovement),
                "OnCollision",
                new[] { typeof(Collision), typeof(bool), typeof(Bodypart) }
            );

        /// <summary>Both list counts before the call for a local VR arm part, else -1: the cheap gates, run on every
        /// contact of every character.</summary>
        private static void Prefix(
            CharacterMovement __instance,
            Bodypart bodypart,
            out (int Ground, int All) __state
        )
        {
            __state = (-1, -1);
            try
            {
                if (!VRSession.Active || bodypart == null || !IsArm(bodypart.partType, out _))
                    return;
                var c = Character.localCharacter;
                if (c != null && ReferenceEquals(c.refs.movement, __instance))
                    __state = (groundSamples(__instance).Count, groundSamplesAll(__instance).Count);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }

        private static void Postfix(
            CharacterMovement __instance,
            Collision collision,
            Bodypart bodypart,
            (int Ground, int All) __state
        )
        {
            // Read once into locals: the Harmony analyzer takes a field access on a non-ref __state for a lost write.
            var (groundBefore, allBefore) = __state;
            if (allBefore < 0)
                return;
            try
            {
                IsArm(bodypart.partType, out bool left);
                var c = Character.localCharacter;
                var d = c.data;
                if (
                    Interact.PhysicalInteraction.Mantling
                    || (
                        Interact.PhysicalInteraction.WorldGripHolds(left)
                        && Interact.PhysicalInteraction.HandAction(left)
                            != GripPressAction.SecondHand
                    )
                    || d.sinceClimb < MantleWalk.Deadline
                    || !d.fullyConscious
                    || d.currentRagdollControll < 0.9f
                )
                    return;
                AddPush(collision);
                var all = groundSamplesAll(__instance);
                // The walkable list grows only together with the lodged one (:970-975): no lodged entry, nothing added.
                if (all.Count <= allBefore)
                    return;
                var parts = c.refs.ragdoll.partDict;
                if (
                    !parts.TryGetValue(BodypartType.Foot_L, out var fl)
                    || fl == null
                    || !parts.TryGetValue(BodypartType.Foot_R, out var fr)
                    || fr == null
                )
                    return;
                float feet = Mathf.Min(fl.Rig.position.y, fr.Rig.position.y);
                // The height comes from the lodged list: the walkable one skips a steep contact.
                if (all[all.Count - 1].point.y <= feet + AboveFeet)
                    return;
                // OnCollision adds at most one entry to each list (:972, :974): the last one is this call's.
                all.RemoveAt(all.Count - 1);
                var ground = groundSamples(__instance);
                if (ground.Count > groundBefore)
                    ground.RemoveAt(ground.Count - 1);
                Dropped++;
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }

        private static bool IsArm(BodypartType part, out bool left)
        {
            switch (part)
            {
                case BodypartType.Arm_L:
                case BodypartType.Elbow_L:
                case BodypartType.Hand_L:
                case BodypartType.Finger_L:
                    left = true;
                    return true;
                case BodypartType.Arm_R:
                case BodypartType.Elbow_R:
                case BodypartType.Hand_R:
                case BodypartType.Finger_R:
                    left = false;
                    return true;
                default:
                    left = false;
                    return false;
            }
        }
    }

    /// <summary>Character.Start (Character.cs:496): attach the local pose builder to the local character while VR is
    /// active. A character that started before VR came up gets it from <see cref="AddToLocal"/> on
    /// <see cref="VRSession.Started"/>; flat play never adds it.</summary>
    [HarmonyPatch]
    internal static class CharacterStart
    {
        private static MethodBase TargetMethod() => GameMember.Method(typeof(Character), "Start");

        private static void Postfix(Character __instance)
        {
            try
            {
                if (VRSession.Active && __instance.IsLocal)
                    Add(__instance);
            }
            catch (System.Exception e)
            {
                PatchGuard.Fail<AvatarFeature>(e);
            }
        }

        /// <summary>Adds the pose builder and drawn hands to <see cref="Character.localCharacter"/> when it has none.</summary>
        internal static void AddToLocal()
        {
            var c = Character.localCharacter;
            if (c != null)
                Add(c);
        }

        private static void Add(Character c)
        {
            if (c.GetComponent<LocalAvatar>() == null)
                c.gameObject.AddComponent<LocalAvatar>();
            if (c.GetComponent<DrawnHands>() == null)
                c.gameObject.AddComponent<DrawnHands>();
        }
    }
}
