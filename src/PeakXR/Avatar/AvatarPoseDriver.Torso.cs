using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// The upper torso's twist over the hips. The local VR ragdoll stands on the hips (<see cref="BodyTurn.Hips"/>, H:
/// <c>rigCreator</c>'s rotation, set by <see cref="AvatarPatches.BodyFacing"/>), while the chest (<see cref="BodyTurn.Heading"/>,
/// T) follows the hands; a change of T alone writes no pose. So the animated spine (<see cref="spine"/>, Mid) yaws by
/// the counted twist T - H about its own joint, before the lean and the arm IK, and the ragdoll follows it like any
/// animation (<c>SaveAnimationData</c>, CharacterRagdoll.cs:170-174). The head is not restored, so it starts at T,
/// the frame <see cref="BodyTurn.HeadOnNeck"/> turns it from. The stance holds the twist's neck chord out of its debt
/// (<see cref="BodyPivot.HeldTwist"/>), so the lean does not close it: under a held twist the drawn eyes sit
/// <c>2E·sin(twist/2)</c> off the tracked head, 0.11 m at 40 degrees (vr.45b-eyes-twist records it). Peers and flat
/// players get no twist.
/// </summary>
public partial class AvatarPoseDriver
{
    /// <summary>Degrees of twist the spine took this tick: the counted twist while the model runs, else easing back to
    /// 0 at <see cref="BodyTurn.TorsoRate"/>, so a halt does not snap the chest round.</summary>
    private float torsoTwist;

    /// <summary>Yaws the animated spine by <see cref="AvatarPatches.BodyFacing.Twist"/> for the local VR body (the
    /// physics step's own values), and fades the last twist out otherwise. Runs in <c>OnConfigureIK</c> right before
    /// <see cref="ApplyLean"/>.</summary>
    private void ApplyTorsoTwist()
    {
        float target =
            Owner.IsLocal && PeakXR.VR.VRSession.Active
                ? AvatarPatches.BodyFacing.Twist
                : float.NaN;
        torsoTwist = float.IsNaN(target)
            ? Mathf.MoveTowards(torsoTwist, 0f, BodyTurn.TorsoRate * tickDt)
            : target;
        if (spine != null && torsoTwist != 0f)
            spine.transform.rotation =
                Quaternion.AngleAxis(torsoTwist, Vector3.up) * spine.transform.rotation;
    }
}
