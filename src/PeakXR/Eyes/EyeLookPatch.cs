using System.Reflection;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Net;
using PeakXR.VR;
using UnityEngine;
using NVector2 = System.Numerics.Vector2;

namespace PeakXR.Eyes;

/// <summary>
/// PlayerEyeLook.Update (PlayerEyeLook.cs:60, private) runs on every scout on every client and eases the private
/// eyePos (:47) toward a look-at or look-direction target, then writes it to each eyeRenderers (:23) material's
/// _EyePosition (:111-115). While a scout has fresh gaze, the postfix redoes that last step toward the gaze instead,
/// from the eyePos the prefix saved, with the game's own lookSmoothing (:19) and XMax/YMax (:40, :43). The result
/// stays in the game's eyePos, so when gaze goes stale the game eases on from there: no state of ours, no jump.
/// localCharacter (:45) is the component's own scout (Start, :55-58). Remote scouts take their owner's gaze through
/// <see cref="NetPoseSync.TryGetGaze"/>, which admits only player-controlled characters (Character.IsPlayerControlled,
/// Character.cs:195), so bots, zombies and the Scoutmaster keep the game's eyes. lookAngleMax (:27) is only logged.
/// </summary>
[HarmonyPatch]
internal static class EyeLookPatch
{
    private static readonly int EyePosition = Shader.PropertyToID("_EyePosition");

    /// <summary>Self-test counters: postfix writes on the own scout and on remote scouts.</summary>
    internal static int OwnWrites,
        RemoteWrites;

    /// <summary>Self-test only: the local scout takes the remote branch (the vr.632 loopback).</summary>
    internal static bool LocalAsRemoteForTest { get; set; }

    /// <summary>The own scout's last gaze, held through a blink like a remote's.</summary>
#pragma warning disable S3459 // set in place through GazeHold.Set, which Sonar does not count as an assignment
    private static GazeHold own;
#pragma warning restore S3459

    private static bool loggedScale;

    private static MethodBase TargetMethod() => GameMember.Method(typeof(PlayerEyeLook), "Update");

    private static void Prefix(Vector2 ___eyePos, out Vector2 __state) => __state = ___eyePos;

    private static void Postfix(
        PlayerEyeLook __instance,
        Character ___localCharacter,
        ref Vector2 ___eyePos,
        Vector2 __state
    )
    {
        // Runs for every scout on every client: a throw here must not reach the game's frame.
        try
        {
            var c = ___localCharacter;
            if (c == null)
                return;
            double now = Time.realtimeSinceStartupAsDouble;
            bool mine = c == Character.localCharacter && !LocalAsRemoteForTest;
            NVector2 g = default;
            bool has;
            if (mine)
            {
                has = false;
                if (VRSession.Active && NetPoseFeature.SendEyeGaze is { Value: true })
                {
                    if (
                        VRInput.GazeTracked
                        && VRInput.HeadTracked
                        && EyeGaze.TryHeadLocal(
                            VRInput.HeadRotation.N(),
                            VRInput.GazeRotation.N(),
                            out var fresh
                        )
                    )
                        own.Set(fresh, now);
                    has = own.TryGet(now, out g);
                }
            }
            else
                has = NetPoseSync.TryGetGaze(c, now, out g);
            if (!has)
                return;

            var t = EyeGaze.PupilTarget(g, __instance.XMax, __instance.YMax);
            ___eyePos = Vector2.Lerp(
                __state,
                new Vector2(t.X, t.Y),
                Time.deltaTime * __instance.lookSmoothing
            );
            var renderers = __instance.eyeRenderers;
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].material.SetVector(EyePosition, ___eyePos);
            }
            if (mine)
                OwnWrites++;
            else
                RemoteWrites++;
            if (!loggedScale)
            {
                loggedScale = true;
                Plugin.Log.LogInfo(
                    $"[avatar.eyes] gaze drives the eyes: XMax {__instance.XMax}, YMax {__instance.YMax}, "
                        + $"lookSmoothing {__instance.lookSmoothing}, lookAngleMax {__instance.lookAngleMax}"
                );
            }
        }
        catch (System.Exception e)
        {
            PatchGuard.Fail<EyeGazeFeature>(e);
        }
    }
}
