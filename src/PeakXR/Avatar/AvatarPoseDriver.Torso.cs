using PeakXR.Core;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// The upper torso's twist over the hips. The local VR ragdoll stands on the hips (<see cref="BodyTurn.Hips"/>, H:
/// <c>rigCreator</c>'s rotation, set by <see cref="AvatarPatches.BodyFacing"/>), while the chest (<see cref="BodyTurn.Heading"/>,
/// T) follows the hands; a change of T alone writes no pose. So the animated spine (<see cref="spine"/>, Mid) yaws by
/// the counted twist T - H about its own joint, before the lean and the arm IK, and the ragdoll follows it like any
/// animation (<c>SaveAnimationData</c>, CharacterRagdoll.cs:170-174). The head is not restored, so it starts at T,
/// the frame <see cref="BodyTurn.HeadOnNeck"/> turns it from.
/// <para>The scout's eyes sit at the front of a big head: its neck point (the eyes less the player's neck offset, what
/// the stance keeps the tracked neck on) stands 0.24 m ahead of the upright spine (vr.303), so the yaw swings it
/// <c>2·0.24·sin(twist/2)</c> round the hips, 0.17 m at 40 degrees, and the shoulders with it, while the player's view
/// turns in place (vr.45b-eyes-twist, #183). The feet stay (<see cref="BodyPivot.HeldTwist"/>), so the spine takes it:
/// the lean bends back by <see cref="twistBack"/>, about 10 degrees at <see cref="BodyTurn.TwistLimit"/>, and its leg
/// shift keeps the mass centre the stance stands on.
/// With the lean closed (the setting, untracked arms) the swing stays.</para>
/// Peers and flat players get no twist.
/// </summary>
public partial class AvatarPoseDriver
{
    /// <summary>Degrees of twist the spine took this tick: the counted twist while the model runs, else easing back to
    /// 0 at <see cref="BodyTurn.TorsoRate"/>, so a halt does not snap the chest round.</summary>
    private float torsoTwist;

    /// <summary>What the lean's target stands back by for this tick's twist (<see cref="BodyLean.TwistBack"/>, level,
    /// animated pose; <see cref="ApplyLean"/>), taken up at <see cref="BodyLean.TwistBackRate"/>, let go at
    /// <see cref="BodyLean.TwistReleaseRate"/>, and kept while
    /// the hips catch up under move input (<see cref="BodyLean.TwistHeld"/>). Zero without a
    /// twist.</summary>
    private Vector3 twistBack;

    /// <summary>This tick's swing of the neck point round the spine under the twist (level, animated pose), before any
    /// lean.</summary>
    private Vector3 twistSwing;

    /// <summary>How much of <see cref="twistSwing"/> the lean left this tick (level): all of it with the lean closed,
    /// the rest of it under the tilt cap, about none with empty hands. The chest's slots sit off the hips' neck by it
    /// (<see cref="Rig.RigDriver.ChestFromView"/>).</summary>
    internal Vector3 TwistSwingLeft { get; private set; }

    /// <summary>The counted rig yaw <see cref="twistBack"/> was last turned to, NaN before the first.</summary>
    private float twistRigYaw = float.NaN;

    /// <summary>How much of the twist's lean the target still stands back by (m). Read by the self-test.</summary>
    internal float TwistLean => twistBack.magnitude;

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
        var want = Vector3.zero;
        twistSwing = Vector3.zero;
        if (spine != null && torsoTwist != 0f && head != null && haveEyeInHead)
        {
            var forward = bodyFrame.forward;
            forward.y = 0f;
            var rig = PeakXR.VR.VRRig.Instance;
            // HeadNeck.Offset.Z is negative: the neck behind the eyes.
            var neck =
                head.transform.TransformPoint(eyeInHead)
                + forward.normalized * (HeadNeck.Offset.Z * (rig != null ? rig.Scale : 1f));
            var pivot = spine.transform.position;
            var back = BodyLean.TwistBack(
                new System.Numerics.Vector2(neck.x, neck.z),
                new System.Numerics.Vector2(pivot.x, pivot.z),
                torsoTwist
            );
            want = new Vector3(back.X, 0f, back.Y);
            var swing = BodyPivot.TurnAbout(
                new System.Numerics.Vector2(neck.x, neck.z),
                new System.Numerics.Vector2(pivot.x, pivot.z),
                torsoTwist
            );
            twistSwing = new Vector3(swing.X, 0f, swing.Y);
        }
        // A snap or smooth turn turns the body under a lean that is kept or easing: it turns with the rig. The hips'
        // own catch-up does not turn it, or keeping it would move the shoulders it is kept for.
        float rigYaw = Owner.IsLocal ? AvatarPatches.BodyFacing.CountedRigYaw : float.NaN;
        if (!float.IsNaN(rigYaw) && !float.IsNaN(twistRigYaw))
            twistBack =
                Quaternion.AngleAxis(Mathf.DeltaAngle(twistRigYaw, rigYaw), Vector3.up) * twistBack;
        twistRigYaw = rigYaw;
        var held = BodyLean.TwistHeld(
            new System.Numerics.Vector2(twistBack.x, twistBack.z),
            new System.Numerics.Vector2(want.x, want.z),
            Owner.IsLocal && AvatarPatches.BodyFacing.CatchingUp,
            tickDt
        );
        twistBack = new Vector3(held.X, 0f, held.Y);
        if (spine == null || torsoTwist == 0f)
            return;
        spine.transform.rotation =
            Quaternion.AngleAxis(torsoTwist, Vector3.up) * spine.transform.rotation;
    }
}
