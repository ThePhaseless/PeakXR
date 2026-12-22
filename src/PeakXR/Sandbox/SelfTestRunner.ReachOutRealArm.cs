using System.Collections;
using System.Text;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>dummy.vr.451: the reach-out over a lip as a player's arm does it (#451), with the left hand; vr.420 poses the
/// right one on the rule's own shoulder line.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Thumb, index, middle, ring, pinky as the session's Steam Frame grips read: the index out (pointing),
    /// the rest closed.</summary>
    static readonly float[] CurlsPointGrip = { 0f, 0f, 1f, 1f, 1f };

    /// <summary>
    /// dummy.vr.451-reach-out-real-arm's reach from vr.420's lip, the right hand parked throughout: (1) the left arm hangs at
    /// the side, its palm level toward the dummy climbing below: arm, palm and stretch all fit the rule and only the
    /// hanging-arm gate stops it, for 1 s (mutant: <see cref="PalmReach.Hangs"/> returning false); (2) the open hand 0.55 m
    /// from the eye, 10 degrees beside the eye's line to the dummy, the palm 60 degrees off, no grip, reaches within 0.5 s
    /// and catches within 1 s; (3) 3 s through two clenches with the session's Steam Frame curls must not let the dummy go
    /// while it needs help; (4) the palm turned away ends the reach. A dummy that left the face before the catch is staged
    /// again.
    /// </summary>
    IEnumerator RealArmReach(Character c, Character host)
    {
        string ledgeNote = stepNote;
        try
        {
            // The dummy's warp onto the face may still run (its registration wait): a step that ends first warps it
            // again over it (BringHostBack), which the game warns breaks things.
            yield return WaitFor(() => !host.warping, 3f);
            if (LedgeHostGone(c, host))
                yield break;
            float grab = c.data.sinceGrabFriend;

            var eye = VRRig.Instance.Head.position;
            LookAtPoint(
                eye + Quaternion.AngleAxis(-45f, Vector3.up) * Flat(host.Center - eye) * 3f,
                exact: true
            );
            yield return Wait(0.5f);
            yield return ReachOutNoReach(
                true,
                host,
                "arm hanging at the side",
                () => RealArmHang(host),
                1f,
                also: () =>
                {
                    ReachOutRead(true, host, out _, out _, out _, out _, out bool hangs);
                    return hangs ? null : "staging: the arm does not read as hanging";
                }
            );
            if (c.data.sinceGrabFriend >= grab && LedgeHostGone(c, host))
                yield break;
            if (!stepOk)
                yield break;

            yield return ReachOutPark();
            yield return ReachOutLook(NearestPart(host, true));
            float palmOff = 60f;
            void Pose()
            {
                LookAtPoint(NearestPart(host, true));
                var to = ReachOutDirection(true, NearestPart(host, true));
                HoldTurn(true, PalmTurn(true, to, PitchedDown(to, palmOff)));
                SetHand(true, RealArmPose(host, 0.55f, -10f));
            }
            // Before the reach: rock beside the hand is normal at a lip and must not stop it.
            string busy = "?";
            int frame = 0;
            void FirstPose()
            {
                if (++frame == 3)
                    busy = PhysicalInteraction.HandBusy(c, true, out var probe)
                        ? $"busy ({probe})"
                        : $"free ({probe})";
                Pose();
            }
            yield return ReachOutCatches(true, host, FirstPose, 1f);
            if (!stepOk)
            {
                failNote += F($"; hand {busy}; {LedgeHostState(c, host)}");
                if (c.data.sinceGrabFriend >= grab)
                    LedgeHostGone(c, host);
                yield break;
            }

            var trace = new StringBuilder();
            yield return ReachOutKeeps(
                true,
                host,
                "#451 let go",
                Pose,
                3f,
                new[] { (0.3f, 0.8f), (1.3f, 1.8f) },
                CurlsPointGrip,
                trace
            );
            if (!stepOk)
                yield break;
            bool wasReaching = c.data.isReaching;
            palmOff = 180f;
            yield return Posed(Pose, () => !c.data.isReaching, 0.5f);
            if (c.data.isReaching)
            {
                Fail(
                    "the reach went on 0.5 s after the palm was turned away: " + ReachOutState(true)
                );
                yield break;
            }
            stepNote = F(
                $"{ledgeNote}; left arm hanging: no reach; hand 0.55 m from the eye, {busy}, no grip: reached in {reachOutStarted:0.00} s, caught;{trace} palm turned away: over (reaching before {wasReaching})"
            );
            yield return ReachOutPark();
        }
        finally
        {
            ReachOutTidy();
        }
    }

    /// <summary>The left arm hanging under the live head, fingers down, the palm toward the dummy and 10 degrees down: with
    /// the look 45 degrees left of it that is near the thigh, and as level as a hanging palm gets
    /// (<see cref="PalmReach.HangPalmDegrees"/>).</summary>
    void RealArmHang(Character host)
    {
        var right = Vector3.Cross(Vector3.up, Flat(VRInput.HeadRotation * Vector3.forward));
        var hand = VRInput.HeadPosition - right * 0.25f + Vector3.down * 0.85f;
        var to = Flat(VRRig.Instance.Origin.InverseTransformPoint(host.Center) - hand);
        HoldTurn(true, PalmTurn(true, Vector3.down, PitchedDown(to, 10f)));
        SetHand(true, hand);
    }

    /// <summary>The left hand <paramref name="d"/> m from the eye, along the eye's line to the dummy's nearest hand turned
    /// <paramref name="yaw"/> degrees to the right, in tracking space.</summary>
    static Vector3 RealArmPose(Character host, float d, float yaw)
    {
        var rig = VRRig.Instance;
        var eye = rig.Head.position;
        var dir = (NearestPart(host, true) - eye).normalized;
        return rig.Origin.InverseTransformPoint(
            eye + Quaternion.AngleAxis(yaw, Vector3.up) * dir * d
        );
    }
}
