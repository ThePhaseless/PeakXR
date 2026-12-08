using System.Collections.Generic;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// Applies an <see cref="AvatarPose"/> to a character's arms, head and fingers through the game's IK.
/// Attached to any character that has a tracked pose (the local VR player, or a remote peer that
/// sends poses). Writers call <see cref="SetPose"/>; the driver applies it during the character's
/// IK pass and falls back to vanilla animation when the pose goes stale.
/// </summary>
public partial class AvatarPoseDriver : MonoBehaviour
{
    /// <summary>Seconds without a new pose before the driver hands control back to vanilla animation.</summary>
    public const float StaleAfter = 0.5f;

    public Character Character { get; private set; }
    public AvatarPose Pose { get; private set; }
    public float LastPoseTime { get; private set; } = float.NegativeInfinity;

    public bool HasFreshPose => Time.time - LastPoseTime < StaleAfter;

    /// <summary>
    /// While true the arms (and the held item's frame) follow the game's animation instead of the tracked hands;
    /// head look and fingers still apply. Set by the emote feature for full-body emotes.
    /// </summary>
    public bool ArmsSuspended { get; set; }

    /// <summary>Drivers by character, so the per-tick IK and hold patches skip a native component lookup for
    /// every character (most never have a driver).</summary>
    private static readonly Dictionary<Character, AvatarPoseDriver> ByCharacter = new();

    public static AvatarPoseDriver For(Character character)
    {
        var driver = Of(character);
        if (driver == null)
        {
            driver = character.gameObject.AddComponent<AvatarPoseDriver>();
            driver.Character = character;
            ByCharacter[character] = driver;
        }
        return driver;
    }

    /// <summary>The character's driver, or null when it has none.</summary>
    public static AvatarPoseDriver Of(Character character) =>
        (object)character != null && ByCharacter.TryGetValue(character, out var d) && d != null
            ? d
            : null;

    private void OnDestroy()
    {
        // A reference check on purpose: the character may already be destroyed with this GameObject, and its
        // entry must still go.
        if ((object)Character != null)
        {
            ByCharacter.Remove(Character);
            // A character destroyed mid-fuse (latched fuse, player left, level change) never reaches RocketRide unlit.
            RocketLitSince.Remove(Character);
        }
    }

    /// <summary>The game's <c>holdingItemIdleIndex</c> while <see cref="HoldOwnIdle"/> overrides it, -1 otherwise.</summary>
    private int itemIdleWas = -1;

    private static bool idleMissingLogged;

    /// <summary>
    /// Keeps a VR player's character on its own idle while it holds an item. The game plays
    /// <c>holdingItemIdleIndex</c> (2, decomp CharacterAnimations.cs:29) whenever an item is held (:255). In vr.314
    /// own idle 7 had the eyes 0.257 m forward against 0.168 m with an item, and the
    /// view stays on the calibrated eyes, so the drawn eyes sat 0.09 m behind it with the head still. The arms are on
    /// IK, so the item idle adds nothing in VR. A copy with a fresh pose is a VR player (NetPoseSync sends only in
    /// VR and the stream accepts only <c>VrActive</c> poses), and its sent head sits on its own idle's eyes: on idle 2
    /// the copy would lean about 0.07 m (mp-check I14 on <c>snap-item</c>). Never for a flat player: a local flat
    /// session, or a copy whose poses stop, gets the game's value back. Not during a worn rocket's ride
    /// (<see cref="RocketRide"/>): the arms are let go to the game's hold, and the own idle held the standing body
    /// frozen 3-4 deg more leaned than flat's swaying 1-5 (rig b15, #250). The eye calibration takes no sample then
    /// (the halt restarts <c>HeadingStillSeconds</c>, RigDriver.cs:806).
    /// </summary>
    private void HoldOwnIdle()
    {
        var c = Owner;
        var anim = c != null ? c.refs.animations : null;
        if (anim == null)
            return;
        // A worn rocket's ride lets the arms go to the game's hold, so the body stands as flat play's does (#250).
        bool vr = (c.IsLocal ? PeakXR.VR.VRSession.Active : HasFreshPose) && !RocketRide(c);
        var idle = Rig.CameraPatches.AnimIdle;
        if (idle == null)
        {
            if (vr && !idleMissingLogged)
            {
                idleMissingLogged = true;
                Plugin.Log.LogWarning(
                    "[avatar] item idle hold has no CharacterAnimations._idle (renamed?); a held item plays the game's item idle"
                );
            }
            return;
        }
        if (vr)
        {
            if (itemIdleWas < 0)
                itemIdleWas = anim.holdingItemIdleIndex;
            anim.holdingItemIdleIndex = idle(anim);
        }
        else if (itemIdleWas >= 0)
        {
            anim.holdingItemIdleIndex = itemIdleWas;
            itemIdleWas = -1;
        }
    }

    /// <summary>The physical hip the world-space <see cref="Pose"/> was built against, if its writer gave one.</summary>
    internal Vector3? PoseHip { get; private set; }

    /// <summary>The look yaw the writer built <see cref="Pose"/> on, NaN when it gave none. The wire frames the pose with
    /// it (<see cref="Core.PoseFrame"/>): NetPoseSync sends one Update after the build, and a snap in between would turn
    /// the copy by the snap.</summary>
    internal float PoseLookYaw { get; private set; } = float.NaN;

    /// <summary>The body heading the writer built <see cref="Pose"/> on, NaN when it gave none (see
    /// <see cref="PoseLookYaw"/>).</summary>
    internal float PoseHeading { get; private set; } = float.NaN;

    /// <param name="pose">The tracked pose, world space.</param>
    /// <param name="builtOnHip">The physical hip the writer built <paramref name="pose"/> against (its frame's), so
    /// the IK pass maps it onto the animated hip from the same point: a body moving between the writer's frame and
    /// the physics step otherwise reads as a lean (run 12, vr.395: 0.05-0.1 m at 2.5 m/s, the spine bent 7.8 degrees
    /// walking with the stick). Null uses the hip at the physics step.</param>
    /// <param name="lookYaw">The look yaw <paramref name="pose"/> was built on (<see cref="PoseLookYaw"/>).</param>
    /// <param name="heading">The body heading <paramref name="pose"/> was built on (<see cref="PoseHeading"/>).</param>
    public void SetPose(
        in AvatarPose pose,
        Vector3? builtOnHip = null,
        float lookYaw = float.NaN,
        float heading = float.NaN
    )
    {
        Pose = pose;
        // The chosen grip reaches this driver's hold only through its pose: a peer's cannot be derived.
        hold.SetPoseChoice(pose.GripChoice);
        PoseHip = builtOnHip;
        PoseLookYaw = lookYaw;
        PoseHeading = heading;
        LastPoseTime = Time.time;
    }

    /// <summary>Moves the <paramref name="left"/> hand of <see cref="Pose"/> to a newer tracked pose (world space,
    /// the same frame as the build), if the pose has that hand. The rest stays as built: the hip, look and heading
    /// still frame it, and <see cref="LastPoseTime"/> stays the build's, so a pose whose builds stop still goes stale
    /// (<see cref="SetPose"/> would keep it fresh forever).</summary>
    internal void MoveHand(bool left, Vector3 position, Quaternion rotation)
    {
        var pose = Pose;
        if (left && pose.HasLeftHand)
        {
            pose.LeftHandPosition = position;
            pose.LeftHandRotation = rotation;
        }
        else if (!left && pose.HasRightHand)
        {
            pose.RightHandPosition = position;
            pose.RightHandRotation = rotation;
        }
        else
            return;
        Pose = pose;
    }
}
