using System;
using PeakXR.Framework;

namespace PeakXR.Avatar;

/// <summary>
/// <c>avatar.local</c>: tracked arms, head and fingers for any character with a fresh <see cref="AvatarPose"/>
/// (the local VR player and modded remote players), held items in the real hand, and the VR player's own body
/// visible. Installed in flat play too, because flat modded clients render remote VR players with the same
/// driver; the local-only parts check <see cref="VR.VRSession.Active"/>, and the local-only objects and render
/// hooks are created on the first <see cref="VR.VRSession.Started"/>, so a flat launch never creates them.
/// </summary>
public sealed class AvatarFeature : Feature
{
    public override string Id => "avatar.local";

    public override bool VROnly => false;

    protected internal override void Install()
    {
        AvatarConfig.Bind(Plugin.Settings);
        AvatarPatches.Resolve();
        Patch(typeof(AvatarPatches.ConfigureIK));
        Patch(typeof(AvatarPatches.HandleIK));
        Patch(typeof(AvatarPatches.SaveAdditional));
        Patch(typeof(AvatarPatches.HoldForward));
        Patch(typeof(AvatarPatches.HoldUp));
        Patch(typeof(AvatarPatches.AttachItem));
        Patch(typeof(AvatarPatches.UnAttachItem));
        Patch(typeof(AvatarPatches.HoldItem));
        Patch(typeof(AvatarPatches.ItemWalkForce));
        Patch(typeof(AvatarPatches.ArmWalkForce));
        // A cosmetic fix must not roll back the arms and body when the game renames its target.
        try
        {
            Patch(typeof(AvatarPatches.BasketballDribble));
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"[avatar.local] basketball dribble patch skipped: {e.GetBaseException().Message}"
            );
        }
        Patch(typeof(AvatarPatches.ItemDrag));
        Patch(typeof(AvatarPatches.HideBody));
        Patch(typeof(AvatarPatches.LevelLook));
        Patch(typeof(AvatarPatches.BodyFacing));
        Patch(typeof(AvatarPatches.PivotKeepsPose));
        Patch(typeof(AvatarPatches.FloorLean));
        Patch(typeof(AvatarPatches.ShowBodyWhenDetached));
        Patch(typeof(AvatarPatches.CharacterStart));
        Patch(typeof(AvatarPatches.FixedIdle));
        Patch(typeof(AvatarPatches.ArmGround));
        VR.VRSession.Started -= AvatarPatches.FixedIdle.Send;
        VR.VRSession.Started += AvatarPatches.FixedIdle.Send;
        VR.VRSession.Started -= OnStarted;
        VR.VRSession.Started += OnStarted;
        if (VR.VRSession.Active)
            OnStarted();
    }

    // Each call is safe to repeat on a later Started: ReachGhost keeps one instance, the render hooks unsubscribe
    // first, and AddToLocal skips components already there.
    private static void OnStarted()
    {
        ReachGhost.Create();
        HeldItemScale.Install();
        OwnHead.Install();
        AvatarPatches.CharacterStart.AddToLocal();
        // The drawn-surface table the hold fit reads (#261), parsed now rather than on the first held item.
        ItemSurface.Warm();
    }
}
