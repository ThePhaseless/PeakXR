using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary><c>vr.45d-straight-again</c>.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The most the spine may bend under a player who stands straight (degrees): 0.03 m of lean, what a body
    /// still settling over its feet drifts. A leftover that bends reads 7 degrees at 0.05 m and 19 at 0.125 (#384).</summary>
    const float MaxStraightBend = 4f;

    /// <summary>The least leftover (real m) a case judges: a smaller one bends little even unkept.</summary>
    const float MinLeftover = 0.06f;

    /// <summary>
    /// <c>vr.45d-straight-again</c> (#384): whatever a step left between the head and the body, a player who stands
    /// straight again has a straight body. The stance walk is set to stop 0.12 m short after one push, so the step back
    /// after a 0.3 m lean always leaves something. Judged where the head stands straight: after that step, and after a
    /// look 60 degrees down and a 0.1 m lean back over the body, each back to the same spot. Then, with the walk as it
    /// ships, a step whose view is placed on the body while it walks and whose head goes on 0.1 m, as a player who is
    /// still standing up when the placement comes.
    /// </summary>
    IEnumerator StraightAgainStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null || rig == null)
        {
            Fail("no pose driver or rig");
            yield break;
        }
        if (LocomotionConfig.LeanRadiusSetting == null)
        {
            stepSkip = "player.locomotion missing: the body does not walk by itself";
            yield break;
        }
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no clear 1.3 m to step in in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.8f);
        yield return RecenterHead(rig);
        var walk = LocomotionInput.StanceWalkForTrace;
        float stop = walk.Stop;
        int pushes = walk.MaxPushes;
        void AsShipped()
        {
            walk.Stop = stop;
            walk.MaxPushes = pushes;
        }
        bodyRestore = () =>
        {
            AsShipped();
            ReleaseHead();
        };
        var fails = new List<string>();
        var notes = new List<string>();
        int judged = 0;
        void Judge(string after)
        {
            float left = LevelOf(RigDriver.StanceDebt) / rig.Scale;
            string line = F($"{after}: {left:0.000} m left, bend {driver.LeanDegrees:0.0} deg");
            if (left < MinLeftover)
            {
                notes.Add(line + " (too little to judge)");
                return;
            }
            judged++;
            (driver.LeanDegrees <= MaxStraightBend ? notes : fails).Add(line);
        }

        var home = CaseHome(rig);
        var level = LevelNow();
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        walk.Stop = 0.12f * rig.Scale;
        walk.MaxPushes = 1;
        var lean = Lean(forward, 0.3f);
        yield return MoveHead(home, level, hands, Vector3.zero, lean, 0.6f);
        yield return StanceSettle();
        yield return MoveHead(home, level, hands, lean, Vector3.zero, 0.6f);
        yield return StanceSettle();
        Judge("the step back");
        yield return Witness("C1-straight-after-step");
        yield return PitchHead(home, level, 0f, 60f, 0.6f);
        yield return StanceSettle();
        yield return PitchHead(home, level, 60f, 0f, 0.6f);
        yield return StanceSettle();
        Judge("a look down");
        var over = -Flat(rig.Origin.InverseTransformVector(RigDriver.StanceDebt)) * 0.1f;
        yield return MoveHead(home, level, hands, Vector3.zero, over, 0.5f);
        yield return Wait(1f);
        yield return MoveHead(home, level, hands, over, Vector3.zero, 0.5f);
        yield return StanceSettle();
        Judge("a lean over the body");

        AsShipped();
        ReleaseHead();
        yield return RecenterHead(rig);
        home = CaseHome(rig);
        level = LevelNow();
        forward = level * Vector3.forward;
        hands = HandsNow();
        var step = forward * 0.4f;
        yield return MoveHead(home, level, hands, Vector3.zero, step, 0.4f);
        yield return WaitFor(() => LocomotionInput.StancePushing, 1f);
        if (!LocomotionInput.StancePushing)
            fails.Add("the placed step: no push within 1 s of a 0.4 m head step");
        yield return Wait(0.1f);
        RigDriver.RequestPlacement(cut: false);
        yield return null;
        yield return MoveHead(home, level, hands, step, forward * 0.5f, 0.2f);
        yield return StanceSettle();
        Judge("a view placed during the step");
        yield return Witness("C2-straight-after-placement");
        if (judged == 0)
            fails.Add("no step left enough to judge");
        Conclude(fails, notes);
    }
}
