using System.Collections;
using System.Collections.Generic;
using PeakXR.UI.Menu;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Nothing may depend on the room (#52): the title's floor without floor tracking or lying down (#343,
/// <c>vr.343</c>).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Title setup for the steps here: the menu up, the hands low so the laser and the fingers are off it, and
    /// the head scripted where it is, looking level. Null <see cref="stepSkip"/> and a step still ok mean go on.</summary>
    IEnumerator TitleHead()
    {
        var stage = TitleStage.Instance;
        if (stage == null || !stage.Active || UIWorldFeature.Settings == null)
        {
            stepSkip = "UI.TitleOnBeach is off";
            yield break;
        }
        yield return TitleMenuUp();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return HandsAside();
        ScriptHead(VRInput.HeadPosition, LevelNow());
    }

    /// <summary>Puts the headset and the hands back as they were, also after a failure.</summary>
    void EndJumps()
    {
        ReleaseHead();
        EndHands();
        VRRig.Instance.Recenter();
    }

    /// <summary>
    /// vr.343 (#343): where the title's ground stands under the head. Without floor tracking the tracking origin is at
    /// the head's start, so a head at 0.1 m stands a standing eye height (1.65 m) over the beach. With floor tracking a
    /// head at 0.2 m known to be worn (a player lying down) has the screen at its eyes, 0.5 m up; with nothing to say it
    /// is worn the layout stays the old one, the screen at 0.5 m and the headset at its real 0.2 m.
    /// </summary>
    IEnumerator TitleFloorCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the head is a person's";
            yield break;
        }
        yield return TitleHead();
        if (!stepOk || stepSkip != null)
            yield break;
        bool floorWas = XRRuntimeInfo.FloorTracking;
        var follow = UIWorldFeature.Settings.MenuFollow;
        var followWas = follow.Value;
        var fails = new List<string>();
        var notes = new List<string>();
        bool? worn = null;
        XRBootstrapDriver.SelfTestPresence = () => worn;
        try
        {
            follow.Value = MenuFollowMode.Fixed;
            yield return FloorCase("no floor tracking", false, 0.1f, 1.65f, 1.65f, fails, notes);
            yield return FloorCase(
                "lying down, not known worn",
                true,
                0.2f,
                0.2f,
                0.5f,
                fails,
                notes
            );
            worn = true;
            yield return Wait(0.1f);
            yield return FloorCase("lying down, worn", true, 0.2f, 0.5f, 0.5f, fails, notes);
            worn = null;
            yield return Wait(0.1f);
        }
        finally
        {
            XRBootstrapDriver.SelfTestPresence = null;
            XRRuntimeInfo.FloorTracking = floorWas;
            follow.Value = followWas;
            EndJumps();
        }
        Conclude(fails, notes);
    }

    IEnumerator FloorCase(
        string what,
        bool floorTracking,
        float headY,
        float wantHead,
        float wantEye,
        List<string> fails,
        List<string> notes
    )
    {
        var rig = VRRig.Instance;
        var stage = TitleStage.Instance;
        XRRuntimeInfo.FloorTracking = floorTracking;
        ScriptHead(new Vector3(headAt.x, headY, headAt.z), headTurn);
        yield return Wait(0.1f);
        rig.Recenter();
        yield return Wait(0.3f);
        float head = rig.Head.position.y - stage.Feet.y;
        float eye = stage.Eye.y - stage.Feet.y;
        var note = F(
            $"{what}, headset at {headY:0.0} m: the eyes {head:0.00} m and the screen {eye:0.00} m over the beach"
        );
        notes.Add(note);
        if (Mathf.Abs(head - wantHead) > 0.02f || Mathf.Abs(eye - wantEye) > 0.02f)
            fails.Add(F($"{note}, want {wantHead:0.00} and {wantEye:0.00}"));
    }
}
