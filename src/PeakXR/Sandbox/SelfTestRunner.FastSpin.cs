using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary><c>vr.45e-fast-spin</c>.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The half turn's length (s), eased: faster than vr.45b's 0.6, which the chest keeps up with.</summary>
    const float SpinSeconds = 0.4f;

    /// <summary>Both hands level from the neck (m): barely out, where they say least about the chest.</summary>
    const float SpinHands = 0.4f;

    /// <summary>The chest's normal range of the look (degrees), as vr.45b's hold asserts it.</summary>
    const float SpinRange = 6f;

    /// <summary>The longest the chest may take into that range after the spin (s): Core reads 1.1-1.3 here, and 1.5 with
    /// the hands at 25 degrees, which always came back.</summary>
    const float SpinBack = 1.6f;

    /// <summary>The fastest the chest may turn on its way back (degrees/s): what vr.45b's ordinary half turn does to
    /// it.</summary>
    const float SpinRate = 470f;

    /// <summary>
    /// <c>vr.45e-fast-spin</c> (#183): both hands out 0.4 m from the neck at 37 and 50 degrees either side, then head and
    /// hands turn 180 degrees about the neck in 0.4 s, each way. The chest falls 75 degrees behind and comes round to the
    /// look by itself, with no snap; it used to stay there until a hand or the stick moved.
    /// </summary>
    IEnumerator FastSpinStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null || rig == null)
        {
            Fail("no pose driver or rig");
            yield break;
        }
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no clear 1.3 m to turn in in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.8f);
        var watch = new TorsoWatch(c);
        bodyRestore = () =>
        {
            ReleaseHead();
            watch.On = false;
        };
        StartCoroutine(WatchTorso(watch));
        var fails = new List<string>();
        var notes = new List<string>();
        foreach (float aside in new[] { 37f, 50f })
        foreach (float to in new[] { 180f, -180f })
        {
            string at = F($"{to:0} with the hands at {aside:0}");
            // Every spin starts untwisted under the look: a short stick push is not standing, so both headings catch up.
            LocomotionInput.TestPush(new Vector2(0f, 0.3f), 0.15f);
            yield return Wait(1f);
            yield return RecenterHead(rig);
            tcHome = CaseHome(rig);
            tcLevel = LevelNow();
            var inv = Quaternion.Inverse(tcLevel);
            var now = HandsNow();
            tcRestLocal = (
                inv * (TcAt(-aside, SpinHands, 0.35f) - tcHome),
                inv * now.LeftTurn,
                inv * (TcAt(aside, SpinHands, 0.35f) - tcHome),
                inv * now.RightTurn
            );
            TorsoHome(rig);
            yield return Wait(1f);
            float Off() =>
                Mathf.Abs(Mathf.DeltaAngle(TorsoWatch.T, RigDriver.LookHeading(c, float.NaN)));
            float start = Off();
            if (!(start <= 1f))
            {
                fails.Add(F($"{at}: the chest {start:0.0} deg off the look before the spin"));
                continue;
            }
            Plugin.Log.LogInfo("[selftest] vr.45e " + at + ": " + TorsoHandsLine());
            watch.Begin();
            yield return TcHeadTo(to, 0f, SpinSeconds, turnHands: true);
            float end = Now;
            float behind = Off();
            float back = 0f;
            float rate = 0f;
            float last = TorsoWatch.T;
            var tick = new WaitForFixedUpdate();
            while (Now - end < 4f)
            {
                yield return tick;
                // A halted model reads NaN and fails the bounds.
                if (!(Off() <= SpinRange))
                    back = Now - end;
                // The spin's last pose reaches the model a frame or two late.
                if (Now - end > 0.06f)
                    rate = Mathf.Max(
                        rate,
                        Mathf.Abs(Mathf.DeltaAngle(last, TorsoWatch.T)) / Time.fixedDeltaTime
                    );
                last = TorsoWatch.T;
            }
            float off = Off();
            string line = F(
                $"{at}: the chest {behind:0.0} deg off the look as the spin ends (at most {watch.LookOffMost:0.0}), within {SpinRange:0} after {back:0.00} s, {off:0.0} off after 4 s, at most {rate:0} deg/s on the way; {watch.Slots()}"
            );
            bool ok = off <= SpinRange && back <= SpinBack && rate <= SpinRate;
            Plugin.Log.LogInfo("[selftest] vr.45e " + (ok ? "PASS " : "FAIL ") + line);
            (ok ? notes : fails).Add(line);
            if (aside == 37f && to > 0f)
                yield return Witness("C1-chest-after-fast-spin");
            yield return TcHeadTo(0f, 0f, 2f, turnHands: true);
            ReleaseHead();
        }
        watch.On = false;
        Conclude(fails, notes);
    }
}
