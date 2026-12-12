using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Eyes;
using PeakXR.Framework;
using PeakXR.Net;
using PeakXR.VR;
using Vector2 = System.Numerics.Vector2;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.632-peer-gaze</c> (#303): the eye gaze on a second client. A holds <see cref="GazeTurnA"/>, then its mirror
/// image <see cref="GazeTurnB"/>, each long enough for several of B's samples, and names them in the checkpoint's
/// <c>gazes</c> as <c>[Unix from, to, right, up]</c>, the head-local direction the pose ride carries
/// (<see cref="EyeGaze.TryHeadLocal"/>). A modded B samples the pupil offset it draws on A's copy and the limits of that
/// copy's eyes, and mp-check compares them; a vanilla B draws the game's own look. A judges only that its own
/// pupils took the gaze; that the ride carried it shows on B.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How long (s) each gaze is held: the observer samples every 0.5 s.</summary>
    const float PeerGazeHold = 3f;

    IEnumerator MpPeerGaze()
    {
        if (
            !FeatureManager.IsActive<EyeGazeFeature>()
            || NetPoseFeature.SendPose is not { Value: true }
            || NetPoseFeature.SendEyeGaze is not { Value: true }
        )
        {
            SetupSkip("avatar.eyes not active, or Multiplayer.SendPose or SendEyeGaze off");
            yield break;
        }
        var held = VRInput.TestOverride;
        Action gazeOverride = () =>
        {
            held?.Invoke();
            VRInput.GazeTracked = gazeOn;
            VRInput.GazeRotation = VRInput.HeadRotation * gazeTurn;
        };
        int own = EyeLookPatch.OwnWrites;
        var gazes = new List<string>();
        try
        {
            VRInput.TestOverride = gazeOverride;
            gazeOn = true;
            foreach (var turn in new[] { GazeTurnA, GazeTurnB })
            {
                gazeTurn = turn;
                EyeGaze.TryHeadLocal(System.Numerics.Quaternion.Identity, turn.N(), out Vector2 to);
                double from = Unix;
                yield return Wait(PeerGazeHold);
                gazes.Add(F($"[{from:0.###},{Unix:0.###},{to.X:0.####},{to.Y:0.####}]"));
            }
        }
        finally
        {
            gazeOn = false;
            VRInput.GazeTracked = false;
            if (VRInput.TestOverride == gazeOverride)
                VRInput.TestOverride = held;
        }
        cpExtra["gazes"] = "[" + string.Join(",", gazes) + "]";
        if (EyeLookPatch.OwnWrites == own)
            Fail("A's own pupils never took the scripted gaze");
        else
            stepNote = "two gazes held, right and up, then left and down";
    }
}
