using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// A drawing-only copy of one upper arm bone and of the sleeve bones the skins hang on it, rolled about the arm's own
/// axis (Core <see cref="ArmTwist.UpperRoll"/>) so the forearm's roll shows along the arm and not as a waist at the
/// elbow's strap (#388). The sleeve bones turn along: every outfit is skinned to them between the shoulder and the
/// elbow, some to them alone. The real bone (ragdoll body, IK, what is sent) is never touched. Used by
/// <see cref="DrawnHands"/> for the own arms and by <see cref="AvatarPoseDriver"/> for a friend's copy.
/// </summary>
internal sealed class UpperArmProxy
{
    public readonly Transform Root;
    private readonly Dictionary<Transform, Transform> proxyOf;
    private readonly List<Transform> sleeve = new();
    private readonly List<Transform> copies = new();

    /// <summary>The roll drawn last frame, radians.</summary>
    public float Rolled { get; private set; }

    /// <param name="root">The upper arm's proxy, posed by the caller.</param>
    /// <param name="upper">The upper arm bone.</param>
    /// <param name="fore">The forearm bone: it and what is under it are not the sleeve's.</param>
    /// <param name="skins">The bones of each skin of the character.</param>
    /// <param name="proxyOf">Gets the proxy of every bone copied here.</param>
    public UpperArmProxy(
        Transform root,
        Transform upper,
        Transform fore,
        Transform[][] skins,
        Dictionary<Transform, Transform> proxyOf
    )
    {
        Root = root;
        this.proxyOf = proxyOf;
        proxyOf[upper] = root;
        foreach (var bones in skins)
        {
            foreach (var b in bones)
            {
                if (b != null && b.IsChildOf(upper) && !b.IsChildOf(fore))
                    _ = Copy(b);
            }
        }
    }

    /// <summary>The proxy of <paramref name="bone"/>, made with any missing ancestor up to the arm, parent first.</summary>
    private Transform Copy(Transform bone)
    {
        if (proxyOf.TryGetValue(bone, out var copy))
            return copy;
        var parent = Copy(bone.parent);
        copy = new GameObject("PeakXR.Drawn." + bone.name)
        {
            hideFlags = HideFlags.HideAndDontSave,
        }.transform;
        copy.SetParent(parent, false);
        copy.localScale = bone.localScale;
        proxyOf[bone] = copy;
        sleeve.Add(bone);
        copies.Add(copy);
        return copy;
    }

    /// <summary>Rolls <see cref="Root"/>, which lies as the real upper arm does, after the drawn
    /// <paramref name="fore"/>arm, and lays the sleeve bones on it as the game has them on the arm.
    /// <paramref name="on"/> false lets go of the roll.</summary>
    public void Roll(AvatarPoseDriver driver, bool left, Transform fore, bool on)
    {
        for (int i = 0; i < copies.Count; i++)
        {
            sleeve[i].GetLocalPositionAndRotation(out var position, out var rotation);
            copies[i].SetLocalPositionAndRotation(position, rotation);
        }
        if (!driver.JointAngles(left, true, Root, fore, out float twist, out float bend))
            return;
        Rolled = ArmTwist.FollowUpper(
            Rolled,
            on ? twist * Mathf.Deg2Rad : 0f,
            bend * Mathf.Deg2Rad,
            Time.deltaTime
        );
        Root.rotation =
            Quaternion.AngleAxis(Rolled * Mathf.Rad2Deg, fore.position - Root.position)
            * Root.rotation;
    }

    /// <summary><paramref name="bones"/> with each bone that has a proxy replaced by it.</summary>
    public static Transform[] Swapped(Transform[] bones, Dictionary<Transform, Transform> proxyOf)
    {
        var drawn = (Transform[])bones.Clone();
        for (int b = 0; b < drawn.Length; b++)
        {
            if (drawn[b] != null && proxyOf.TryGetValue(drawn[b], out var p))
                drawn[b] = p;
        }
        return drawn;
    }
}
