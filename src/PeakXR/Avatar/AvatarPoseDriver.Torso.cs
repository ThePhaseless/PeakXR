using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// The upper torso's twist over the hips. The local VR ragdoll stands on the hips (<see cref="BodyTurn.Hips"/>, H:
/// <c>rigCreator</c>'s rotation, set by <see cref="AvatarPatches.BodyFacing"/>), while the chest (<see cref="BodyTurn.Heading"/>,
/// T) follows the hands; a change of T alone writes no pose. So the animated spine (<see cref="spine"/>, Mid) turns by
/// the counted twist T - H, before the lean and the arm IK, and the ragdoll follows it like any animation
/// (<c>SaveAnimationData</c>, CharacterRagdoll.cs:170-174). It turns about its own line to the head joint
/// (<see cref="BodyLean.SpineTwist"/>), as a spine does: the neck stays over the hips' neck, where the stance keeps the
/// tracked head (<see cref="BodyPivot.HeldTwist"/>), so the shoulders stay under the view and no foot moves. The head
/// takes the plain yaw, so it starts level at T, the frame <see cref="BodyTurn.HeadOnNeck"/> turns it from. Peers and
/// flat players get no twist.
/// </summary>
public partial class AvatarPoseDriver
{
    /// <summary>Degrees of twist the spine took this tick: the counted twist while the model runs, else easing back to
    /// 0 at <see cref="BodyTurn.TorsoRate"/>, so a halt does not snap the chest round.</summary>
    private float torsoTwist;

    /// <summary>Twists the animated spine by <see cref="AvatarPatches.BodyFacing.Twist"/> for the local VR body (the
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
        if (spine == null || torsoTwist == 0f)
            return;
        var yaw = Quaternion.AngleAxis(torsoTwist, Vector3.up);
        if (head == null || head == spine)
        {
            spine.transform.rotation = yaw * spine.transform.rotation;
            return;
        }
        var headRot = yaw * head.transform.rotation;
        var line = head.transform.position - spine.transform.position;
        spine.transform.rotation =
            BodyLean.SpineTwist(line.N(), torsoTwist, Vector3.up.N()).U()
            * spine.transform.rotation;
        head.transform.rotation = headRot;
    }
}
