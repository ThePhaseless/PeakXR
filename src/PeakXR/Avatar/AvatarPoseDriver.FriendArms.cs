using System.Collections.Generic;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// Draws a VR friend's upper arms rolled after their forearms (<see cref="UpperArmProxy"/>, #388), as
/// <see cref="DrawnHands"/> draws the player's own. Only while the copy has a fresh VR pose: a friend in flat play keeps
/// the game's own bones.
/// </summary>
public partial class AvatarPoseDriver
{
    private (SkinnedMeshRenderer Skin, Transform[] Real, Transform[] Drawn)[] friendSkins;
    private UpperArmProxy friendUpperL;
    private UpperArmProxy friendUpperR;
    private bool friendArmsOn;

    /// <summary>The self-test (vr.503) draws the local player as a friend's copy; <see cref="DrawnHands"/> lets go of
    /// the meshes first and takes them back after.</summary>
    internal bool DrawnAsFriend { get; set; }

    /// <summary>The drawn <paramref name="left"/> upper arm of a friend's copy, null while it draws the game's bones.
    /// Read by the self-test.</summary>
    internal Transform FriendUpper(bool left) =>
        friendArmsOn ? (left ? friendUpperL : friendUpperR).Root : null;

    private void DrawFriendArms(Character c)
    {
        bool arms =
            rigReady
            && c != null
            && upperL != null
            && upperR != null
            && forearmL != null
            && forearmR != null;
        bool live = arms && HasFreshPose && (!c.IsLocal || (DrawnAsFriend && !DrawnHands.Drawn));
        // A pose that stops (a friend passed out) eases the roll off before the game's bones are back.
        bool on =
            live
            || (
                arms
                && friendArmsOn
                && !c.IsLocal
                && (friendUpperL.Rolled != 0f || friendUpperR.Rolled != 0f)
            );
        if (on != friendArmsOn)
        {
            if (on && friendSkins == null)
                BuildFriendArms(c);
            friendArmsOn = on;
            foreach (var (skin, real, drawn) in friendSkins)
            {
                if (skin != null)
                    skin.bones = on ? drawn : real;
            }
        }
        if (!on)
            return;
        Roll(friendUpperL, true, forearmL);
        Roll(friendUpperR, false, forearmR);

        void Roll(UpperArmProxy upper, bool left, Transform fore)
        {
            upper.Root.localRotation = Quaternion.identity;
            upper.Roll(this, left, fore, live);
        }
    }

    private void BuildFriendArms(Character c)
    {
        var skins = c.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var bones = System.Array.ConvertAll(skins, static s => s.bones);
        var proxyOf = new Dictionary<Transform, Transform>();
        friendUpperL = Proxy(upperL, forearmL);
        friendUpperR = Proxy(upperR, forearmR);
        friendSkins = new (SkinnedMeshRenderer, Transform[], Transform[])[skins.Length];
        for (int i = 0; i < skins.Length; i++)
            friendSkins[i] = (skins[i], bones[i], UpperArmProxy.Swapped(bones[i], proxyOf));

        // Under the real arm, so it goes where the arm goes and is destroyed with it.
        UpperArmProxy Proxy(Transform upper, Transform fore)
        {
            var root = new GameObject("PeakXR.Drawn." + upper.name)
            {
                hideFlags = HideFlags.HideAndDontSave,
            }.transform;
            root.SetParent(upper, false);
            return new UpperArmProxy(root, upper, fore, bones, proxyOf);
        }
    }
}
