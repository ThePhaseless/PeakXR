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
        // The held item's ignore pairs with its holder's body and the map end with the driver (#393 review).
        EndEquipState();
        EndPassBody();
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
        var idle = AvatarPatches.AnimIdle;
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

    /// <summary>How far the player's own eye, looking level, stands off the pose's head (world, level), from the writer
    /// of the local pose; null while the view is off the body and on a friend's copy, which is not told. The pose's head
    /// rides the scout's hip and the hands ride the view, 0.05-0.09 m apart at rest: the mass centre the view follows
    /// off the hip, the learned eye and the view hold (#351).</summary>
    internal Vector3? EyeOffHead;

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

    /// <summary>Half the side (m) of a cull box on the hip that holds the hands wherever the arms can put them. The
    /// prefab's scout, at its 0.331 scale: hip to shoulder 0.58, arm 0.60, hand to fingertips 0.21, and the authored
    /// box's centre 0.08 off the hip.</summary>
    private const float CullHalf = 1.5f;

    /// <summary>The meshes that draw a friend's arms, with the game's own cull boxes.</summary>
    private (SkinnedMeshRenderer Skin, Bounds Box)[] cullBoxes;
    private bool cullWide;

    /// <summary>
    /// Widens the cull box of a friend's body to <see cref="CullHalf"/> while its VR pose moves the arms, and gives the
    /// game's back when the pose stops: a friend in flat play keeps the vanilla box. That one is the T-pose's: 1.08 m to
    /// each side, but 0.38 m ahead of the hip and 0.85 m above it, so a tracked arm held out ahead or overhead was
    /// dropped while the body stood outside the view (#363; the local player's: <see cref="DrawnHands"/>, #355). A fixed
    /// box rather than <c>updateWhenOffscreen</c>, which would skin every VR friend every frame, wherever they are. A
    /// mesh swap (an outfit, CharacterCustomization.cs:288; a skeleton, CustomizationRefs.cs:82-104) leaves
    /// <c>localBounds</c> alone.
    /// </summary>
    private void HoldCullBoxes(Character c)
    {
        bool wide = HasFreshPose && c != null && !c.IsLocal;
        if (wide == cullWide)
            return;
        cullWide = wide;
        cullBoxes ??= ArmMeshes(c);
        foreach (var (skin, box) in cullBoxes)
        {
            if (skin == null || skin.rootBone == null)
                continue;
            var held = box;
            // The centre stays: light probes are read there.
            if (wide)
                held.extents = Vector3.Max(
                    box.extents,
                    Vector3.one * (CullHalf / skin.rootBone.lossyScale.x)
                );
            skin.localBounds = held;
        }
    }

    private static (SkinnedMeshRenderer Skin, Bounds Box)[] ArmMeshes(Character c)
    {
        var refs = c.refs.customization.refs;
        var found = new List<(SkinnedMeshRenderer, Bounds)>();
        foreach (
            var renderer in new[] { refs.mainRenderer, refs.skeletonRenderer, refs.chickenRenderer }
        )
        {
            if (renderer is SkinnedMeshRenderer skin && skin != null)
                found.Add((skin, skin.localBounds));
        }
        return found.ToArray();
    }
}
