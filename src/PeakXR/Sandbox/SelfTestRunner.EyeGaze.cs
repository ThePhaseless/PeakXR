using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Eyes;
using PeakXR.Framework;
using PeakXR.Net;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.632-eye-gaze</c> (#303): scripted eye gaze end to end on one client. (0) With a rig driver, the
/// tracker's own gaze against the angle sent (<see cref="SentGaze"/>). (a) The own scout: a scripted gaze in
/// <see cref="VRInput"/> moves its pupils (<c>_EyePosition</c>) toward turn A, then B, on the signs PlayerEyeLook
/// itself uses (PlayerEyeLook.cs:89-93), judged against the prefab's own XMax/YMax/lookSmoothing so no scale is
/// hard-coded. (b1) The ride the real serializer builds carries that gaze. (b2) That packet, re-sequenced and fed
/// through <see cref="NetPoseSync.FeedLoopbackForTest"/>, drives the same scout down the postfix's remote branch
/// (the real remotes lookup, Resolve and <see cref="NetPoseSync.TryGetGaze"/>) to A while the scripted gaze says B,
/// so a wrongly routed own branch shows. (c) Both holds hand back to the game after <see cref="EyeGaze.HoldSeconds"/>
/// and a blink shorter than that keeps the gaze; the next ride carries none.
/// </summary>
internal sealed partial class SelfTestRunner
{
    static readonly int GazeEyeProperty = Shader.PropertyToID("_EyePosition");

    /// <summary>Up 10, right 20 degrees from the head's forward.</summary>
    static readonly Quaternion GazeTurnA = Quaternion.Euler(-10f, 20f, 0f);

    /// <summary>Down 10, left 20: every axis opposite <see cref="GazeTurnA"/>.</summary>
    static readonly Quaternion GazeTurnB = Quaternion.Euler(10f, -20f, 0f);

    /// <summary>The scripted gaze <see cref="EyeGazeCheck"/> writes into <see cref="VRInput"/> each frame.</summary>
    bool gazeOn;
    Quaternion gazeTurn = Quaternion.identity;

    IEnumerator EyeGazeCheck()
    {
        if (!FeatureManager.IsActive<EyeGazeFeature>())
        {
            stepSkip =
                $"avatar.eyes not active: {FeatureManager.Get<EyeGazeFeature>()?.FailureReason ?? "no reason"}";
            yield break;
        }
        if (
            NetPoseFeature.SendPose is not { Value: true }
            || NetPoseFeature.SendEyeGaze is not { Value: true }
            || NetPoseFeature.ShowRemotePoses is not { Value: true }
        )
        {
            stepSkip =
                "net.pose not installed, or Multiplayer.SendPose, SendEyeGaze or ShowRemotePoses off";
            yield break;
        }
        if (!PoseRide.Ready)
        {
            stepSkip = "pose ride not ready (vr.600-pose-ride reports why)";
            yield break;
        }
        if (PhotonNetwork.InRoom && NetPoseSync.RideView != null)
        {
            stepSkip = "a live pose ride is running (in a room with a ride peer); run it offline";
            yield break;
        }

        Character c = null;
        float end = Now + 8f;
        while (Now < end)
        {
            c = Character.localCharacter;
            if (
                c != null
                && VRInput.HeadTracked
                && c.TryGetComponent<AvatarPoseDriver>(out var driver)
                && driver.HasFreshPose
                && AvatarPoseDriver.ArmsTracked(c)
            )
                break;
            c = null;
            yield return null;
        }
        if (c == null)
        {
            Fail("no local character with a tracked head, tracked arms and a fresh pose in 8 s");
            yield break;
        }
        var look = c.GetComponentInChildren<PlayerEyeLook>();
        Renderer eye = null;
        if (look != null)
            eye = Array.Find(look.eyeRenderers ?? Array.Empty<Renderer>(), r => r != null);
        if (look == null || !look.isActiveAndEnabled || eye == null)
        {
            Fail("the local scout has no enabled PlayerEyeLook with an eye renderer");
            yield break;
        }
        float ls = look.lookSmoothing;
        if (!(ls > 0f))
        {
            stepSkip = F($"PlayerEyeLook.lookSmoothing {ls}: the game's eyes do not move either");
            yield break;
        }
        var scale = new Vector2(look.XMax, look.YMax);
        float settle = Mathf.Clamp(4f / ls, 0.5f, 3f);
        float residual = Mathf.Exp(-ls * settle);
        var notes = new List<string>
        {
            F(
                $"XMax {scale.x}, YMax {scale.y}, lookSmoothing {ls}, settle {settle:0.00} s (residual {residual:0.000})"
            ),
        };
        for (int i = 0; i < 2; i++)
        {
            if (Mathf.Abs(scale[i]) <= 1e-4f)
                notes.Add($"{(i == 0 ? "XMax" : "YMax")} near zero: that axis is not sign-checked");
        }

        var view = c.photonView;
        var setWrite = AccessTools.Method(
            typeof(PhotonStream),
            "SetWriteStream",
            new[] { typeof(List<object>), typeof(int) }
        );
        if (view == null || setWrite == null)
        {
            Fail("no character view or PhotonStream.SetWriteStream");
            yield break;
        }
        var info = new PhotonMessageInfo(PhotonNetwork.LocalPlayer, 0, view);

        var prev = VRInput.TestOverride;
        Action gazeOverride = () =>
        {
            prev?.Invoke();
            VRInput.GazeTracked = gazeOn;
            VRInput.GazeRotation = VRInput.HeadRotation * gazeTurn;
        };
        var saved = NetPoseSync.RideView;
        int sentBefore = NetPoseSync.RideSent;
        var buf = new byte[128];
        // One ride as the syncer writes it. From the write to the read-back, no yield: Update rewrites RideView.
        PosePacket? Ride()
        {
            NetPoseSync.RideView = view;
            var list = SerializeOnce(view, setWrite, info);
            NetPoseSync.RideView = saved;
            return
                list.Count == 6
                && list[5] is byte[] sent
                && PoseCodec.Decode(sent, sent.Length, out var packet)
                ? packet
                : null;
        }
        try
        {
            // (0) The eye tracker's own gaze, before the script takes over.
            NetPoseSync.GazeForTest = true;
            yield return SentGaze(eye, scale, settle, residual, Ride, notes);
            NetPoseSync.GazeForTest = false;

            VRInput.TestOverride = gazeOverride;

            // (a) Own scout: scripted gaze -> VRInput -> Core -> own branch -> _EyePosition.
            gazeTurn = GazeTurnA;
            gazeOn = true;
            int own0 = EyeLookPatch.OwnWrites;
            var from = EyeAt(eye);
            yield return Wait(settle);
            var atA = EyeAt(eye);
            JudgeEye("own A", atA, ExpectEye(GazeTurnA, scale), from, residual);
            if (EyeLookPatch.OwnWrites == own0)
                Fail("own scout: the eye-look postfix never wrote with a scripted gaze");
            gazeTurn = GazeTurnB;
            yield return Wait(settle);
            var atB = EyeAt(eye);
            JudgeEye("own B", atB, ExpectEye(GazeTurnB, scale), atA, residual);
            for (int i = 0; i < 2; i++)
            {
                if (Mathf.Abs(scale[i]) > 1e-4f && Mathf.Sign(atA[i]) == Mathf.Sign(atB[i]))
                    Fail(
                        F(
                            $"own scout: eye {(i == 0 ? "x" : "y")} kept its sign from A ({atA[i]:0.0000}) to B ({atB[i]:0.0000})"
                        )
                    );
            }
            notes.Add(
                F($"own A ({atA.x:0.0000}, {atA.y:0.0000}), B ({atB.x:0.0000}, {atB.y:0.0000})")
            );

            // (b1) The ride carries the gaze. From the write to the read-back, no yield: Update rewrites RideView.
            gazeTurn = GazeTurnA;
            NetPoseSync.GazeForTest = true;
            yield return Wait(0.3f);
            NetPoseSync.RideView = view;
            var list = SerializeOnce(view, setWrite, info);
            NetPoseSync.RideView = saved;
            if (
                list.Count != 6
                || list[5] is not byte[] blob
                || !PoseCodec.Decode(blob, blob.Length, out var pa)
            )
            {
                Fail($"ride write: {list.Count} items, want 6 with a pose blob that decodes");
                yield break;
            }
            if (
                !pa.HasGaze
                || !EyeGaze.TryHeadLocal(
                    VRInput.HeadRotation.N(),
                    VRInput.GazeRotation.N(),
                    out var sent
                )
                || System.Numerics.Vector2.Distance(pa.Gaze, sent) > 0.02f
            )
                Fail(
                    F(
                        $"ride gaze: HasGaze {pa.HasGaze}, ({pa.Gaze.X:0.000}, {pa.Gaze.Y:0.000}), want the scripted A head-local"
                    )
                );
            notes.Add(F($"ride {blob.Length} B, gaze ({pa.Gaze.X:0.000}, {pa.Gaze.Y:0.000})"));

            // (b2) Loopback: the ride's packet down the real remote branch. The scripted gaze says B, the packet A.
            gazeTurn = GazeTurnB;
            var resolved = FirstPlayerScout(view.OwnerActorNr);
            string who =
                resolved == c
                    ? ""
                    : $" (Resolve picks {(resolved != null ? resolved.name : "none")}, not {c.name})";
            EyeLookPatch.LocalAsRemoteForTest = true;
            int own1 = EyeLookPatch.OwnWrites;
            int remote1 = EyeLookPatch.RemoteWrites;
            from = EyeAt(eye);
            int refused = 0;
            int feeds = 0;
            float feedEnd = Now + settle + 0.2f;
            while (Now < feedEnd)
            {
                pa.Sequence++;
                int n = PoseCodec.Encode(pa, buf);
                if (!NetPoseSync.FeedLoopbackForTest(c, buf, n))
                {
                    if (feeds == 0)
                    {
                        Fail("loopback: the first fed packet was refused" + who);
                        yield break;
                    }
                    refused++;
                }
                feeds++;
                yield return Wait(0.1f);
            }
            var atLoop = EyeAt(eye);
            var wantLoop = EyeGaze.PupilTarget(pa.Gaze, scale.x, scale.y);
            JudgeEye("loopback" + who, atLoop, new Vector2(wantLoop.X, wantLoop.Y), from, residual);
            if (EyeLookPatch.RemoteWrites == remote1)
                Fail("loopback: the remote branch never wrote" + who);
            if (EyeLookPatch.OwnWrites != own1)
                Fail("loopback: the own branch wrote while the scout was routed as remote");
            notes.Add(
                F(
                    $"loopback ({atLoop.x:0.0000}, {atLoop.y:0.0000}) after {feeds} feeds, {refused} refused"
                )
            );

            // (c) Hand-back. Remote: no packet for 0.7 s, so the loopback's gaze is stale.
            yield return Wait(0.7f);
            int remote2 = EyeLookPatch.RemoteWrites;
            yield return Wait(0.3f);
            if (EyeLookPatch.RemoteWrites != remote2)
                Fail("hand-back: the remote branch still writes 0.7 s after the last packet");
            // Own: tracked again, then lost. A loss under HoldSeconds holds the gaze, a longer one hands back.
            EyeLookPatch.LocalAsRemoteForTest = false;
            yield return Wait(0.2f);
            gazeOn = false;
            int own2 = EyeLookPatch.OwnWrites;
            yield return Wait(0.25f);
            if (EyeLookPatch.OwnWrites == own2)
                Fail(
                    "hand-back: the own gaze dropped at once on a 0.25 s loss; it should hold 0.5 s"
                );
            yield return Wait(0.45f);
            int own3 = EyeLookPatch.OwnWrites;
            yield return Wait(0.3f);
            if (EyeLookPatch.OwnWrites != own3)
                Fail("hand-back: the own branch still writes 0.7 s after the gaze was lost");

            // With the tracker lost, the next ride carries no gaze. The gate sends on its keepalive: one retry.
            yield return Wait(0.3f);
            NetPoseSync.RideView = view;
            var after = SerializeOnce(view, setWrite, info);
            NetPoseSync.RideView = saved;
            if (after.Count != 6)
            {
                yield return Wait(0.3f);
                NetPoseSync.RideView = view;
                after = SerializeOnce(view, setWrite, info);
                NetPoseSync.RideView = saved;
            }
            if (
                after.Count != 6
                || after[5] is not byte[] tail
                || !PoseCodec.Decode(tail, tail.Length, out var lost)
            )
                Fail($"hand-back ride: {after.Count} items, want 6 with a pose blob that decodes");
            else if (lost.HasGaze)
                Fail("hand-back ride: still carries gaze with the tracker lost");
        }
        finally
        {
            EyeLookPatch.LocalAsRemoteForTest = false;
            NetPoseSync.EndLoopbackForTest(c);
            NetPoseSync.GazeForTest = false;
            NetPoseSync.RideView = saved;
            // The hand-built rides went nowhere: an MP run's sentRide counts only rides PUN sent.
            NetPoseSync.RideSent = sentBefore;
            gazeOn = false;
            if (VRInput.TestOverride == gazeOverride)
                VRInput.TestOverride = prev;
            VRInput.GazeTracked = false;
            // Here too on a red's early exit, so its note keeps the prefab's scale and what each part saw.
            stepNote = string.Join("; ", notes);
        }
        RecordOnly(
            "own scout, hand-built PUN stream and a loopback remote; a real second client is the MP check"
        );
    }

    static Vector2 EyeAt(Renderer eye)
    {
        var v = eye.material.GetVector(GazeEyeProperty);
        return new Vector2(v.x, v.y);
    }

    /// <summary>The pupil offset a gaze turned <paramref name="turn"/> from the head should settle at.</summary>
    static Vector2 ExpectEye(Quaternion turn, Vector2 scale)
    {
        EyeGaze.TryHeadLocal(System.Numerics.Quaternion.Identity, turn.N(), out var g);
        var t = EyeGaze.PupilTarget(g, scale.x, scale.y);
        return new Vector2(t.X, t.Y);
    }

    /// <summary>Per axis: within 15% (plus 0.005 and what the easing leaves of the distance from
    /// <paramref name="from"/>) of <paramref name="want"/>, and on its side wherever it is not ~0.</summary>
    void JudgeEye(string what, Vector2 at, Vector2 want, Vector2 from, float residual)
    {
        for (int i = 0; i < 2; i++)
        {
            string axis = i == 0 ? "x" : "y";
            float tol =
                0.15f * Mathf.Abs(want[i]) + 0.005f + residual * Mathf.Abs(from[i] - want[i]);
            if (Mathf.Abs(at[i] - want[i]) > tol)
                Fail(
                    F(
                        $"{what}: eye {axis} {at[i]:0.0000}, want {want[i]:0.0000} within {tol:0.0000}"
                    )
                );
            if (Mathf.Abs(want[i]) > 0.01f && Mathf.Sign(at[i]) != Mathf.Sign(want[i]))
                Fail(
                    F($"{what}: eye {axis} {at[i]:0.0000} on the wrong side, want {want[i]:0.0000}")
                );
        }
    }

    /// <summary>The character NetPoseSync.Resolve picks for <paramref name="actor"/> (its first match), to name a
    /// setup clash in a loopback failure.</summary>
    static Character FirstPlayerScout(int actor)
    {
        foreach (var ch in Character.AllCharacters)
        {
            if (
                ch != null
                && ch.IsPlayerControlled
                && ch.gameObject.activeInHierarchy
                && ch.photonView.OwnerActorNr == actor
            )
                return ch;
        }
        return null;
    }
}
