using System;
using System.Collections;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Render;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>vr.472 (#6): <see cref="SharedShadowMap"/> draws the sun's shadow map once for both eyes; see
    /// <see cref="SamePictureStep"/>. SKIP with Render.SharedEyeCulling off or when no frame drew sun shadows in both
    /// eyes here.</summary>
    IEnumerator SharedShadowMapStep()
    {
        if (!RenderFixesFeature.SharedEyeCulling.Value || !EyeCulling.Active)
        {
            stepSkip = RenderFixesFeature.SharedEyeCulling.Value
                ? $"shared eye culling is not running ({EyeCulling.Problem})"
                : "Render.SharedEyeCulling is off";
            yield break;
        }
        var share = SharedShadowMap.Share;
        int reused0 = 0;
        int drawn0 = 0;
        yield return SamePictureStep(
            SharedShadowMap.Setting,
            SharedShadowMap.Available,
            "vr-472",
            () =>
            {
                reused0 = share.Reused;
                drawn0 = share.Drawn;
            },
            () =>
            {
                int reused = share.Reused - reused0;
                int drawn = share.Drawn - drawn0;
                if (reused + drawn == 0)
                    return (null, null, "no frame drew sun shadows in both eyes here");
                string note =
                    $"{reused} of {reused + drawn} second-eye passes reused the map{(drawn > 0 ? $" (last drawn: {share.LastMiss})" : "")}";
                return (
                    note,
                    reused == 0 ? "the second eye never reused the first eye's map" : null,
                    null
                );
            }
        );
    }

    /// <summary>vr.473 (#6): <see cref="LeanPrepass"/> drops the depth-normal prepass and still copies each eye's
    /// depth before its transparents; see <see cref="SamePictureStep"/>. FAIL when a prepass still runs (the note names
    /// the passes asking for normals) or an eye has no early depth copy. Then a decal projector, switched on far below the
    /// map, must bring the decal passes and the prepass back, and switched off must let them go (#308: a spider's shadow
    /// warns of the spider).</summary>
    IEnumerator LeanPrepassStep()
    {
        int kept0 = 0;
        int trimmed0 = 0;
        int normals0 = 0;
        string offInputs = null;
        LeanPrepass.ListRequesters = true;
        yield return SamePictureStep(
            LeanPrepass.Setting,
            LeanPrepass.Available,
            "vr-473",
            () =>
            {
                kept0 = LeanPrepass.DecalsKept;
                trimmed0 = LeanPrepass.FogTrimmed;
                normals0 = LeanPrepass.NormalPrepasses;
                offInputs = LeanPrepass.Requesters;
                LeanPrepass.ListRequesters = true;
            },
            () =>
            {
                int normals = LeanPrepass.NormalPrepasses - normals0;
                var eyes = EyeMatrixFeature.Eyes;
                string note =
                    $"off: {offInputs}; on: {LeanPrepass.Requesters}, decals kept out {LeanPrepass.DecalsKept - kept0} (live {LeanPrepass.LiveDecals}), fog trimmed {LeanPrepass.FogTrimmed - trimmed0}, depth-normal prepasses {normals}, early depth L {eyes[0].EarlyDepth} R {eyes[1].EarlyDepth}; HBAO feature {HbaoFeature()}";
                string failure =
                    normals > 0 ? $"{normals} depth-normal prepasses still ran"
                    : !eyes[0].EarlyDepth || !eyes[1].EarlyDepth
                        ? "an eye had no early depth copy, so its transparents would read stale depth"
                    : null;
                return (note, failure, null);
            }
        );
        if (!stepOk || stepSkip != null)
            yield break;

        bool was = LeanPrepass.Setting.Value;
        var decal = new GameObject("PeakXR vr.473 decal");
        decal.transform.position = new Vector3(0f, -10000f, 0f);
        OnRestore(() =>
        {
            if (decal != null)
                UnityEngine.Object.Destroy(decal);
            LeanPrepass.Setting.Value = was;
        });
        LeanPrepass.Setting.Value = true;
        yield return Frames(3);
        int drawn0 = LeanPrepass.DecalsDrawn;
        int normals1 = LeanPrepass.NormalPrepasses;
        decal.AddComponent<DecalProjector>();
        yield return Frames(5);
        int drawn = LeanPrepass.DecalsDrawn - drawn0;
        int back = LeanPrepass.NormalPrepasses - normals1;
        UnityEngine.Object.Destroy(decal);
        yield return Frames(3);
        int kept1 = LeanPrepass.DecalsKept;
        yield return Frames(5);
        int keptAgain = LeanPrepass.DecalsKept - kept1;
        LeanPrepass.Setting.Value = was;
        stepNote +=
            $"; a live decal projector let the decal passes through {drawn} times with {back} depth-normal prepasses, and once gone they were kept out {keptAgain} times";
        if (drawn == 0 || back == 0)
            Fail("a live decal projector did not bring the decal passes and their prepass back");
        else if (keptAgain == 0)
            Fail("the decal passes stayed after the projector went");
    }

    /// <summary>The shipped URP_Renderer's HBAO feature: on, off or absent.</summary>
    static string HbaoFeature()
    {
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
            return "absent";
        foreach (var data in urp.rendererDataList)
        {
            if (data == null)
                continue;
            foreach (var feature in data.rendererFeatures)
                if (feature != null && feature.GetType().Name == "HBAORendererFeature")
                    return feature.isActive ? "on" : "off";
        }
        return "absent";
    }

    /// <summary>
    /// A render switch that must leave the picture as it was. With the world frozen and the avatar hidden, two reads
    /// with the switch off give each eye's noise floor (twice their luma RMS, at least 0.5 of 255); one read with it on
    /// must sit within that floor of the second. <paramref name="begin"/> runs as the read with the switch on starts and
    /// <paramref name="engaged"/> after it: the note, a failure (the switch did not engage) or a skip reason. The switch
    /// goes back to what it was.
    /// </summary>
    IEnumerator SamePictureStep(
        ConfigEntry<bool> setting,
        bool available,
        string shot,
        Action begin,
        Func<(string Note, string Failure, string Skip)> engaged
    )
    {
        if (!EyesReady(out var cam, out var display))
            yield break;
        if (!available)
        {
            Fail(
                $"{setting.Definition.Key}'s patches did not install (see the render.fixes warning)"
            );
            yield break;
        }
        bool was = setting.Value;
        OnRestore(() => setting.Value = was);
        setting.Value = false;
        string avatar = HideAvatarFromReads();
        FreezeWorld();
        yield return EyesSettled();
        if (!stepOk)
            yield break;

        var first = new EyeImages(2);
        var second = new EyeImages(2);
        yield return ReadEyes(cam, display, first);
        yield return ReadEyes(cam, display, second);
        string problem = ReadsProblem(first, second);
        if (problem != null)
        {
            Fail("read with the switch off: " + problem);
            yield break;
        }
        var floor = new float[2];
        for (int eye = 0; eye < 2; eye++)
            floor[eye] = Mathf.Max(
                0.5f,
                2f * EyeImageMatch.Rms(EyeLuma(first, eye), EyeLuma(second, eye))
            );

        setting.Value = true;
        yield return Frames(3);
        begin();
        var on = new EyeImages(2);
        yield return ReadEyes(cam, display, on);
        var (note, failure, skip) = engaged();
        setting.Value = was;
        if (on.Problem != null)
        {
            Fail("read with the switch on: " + on.Problem);
            yield break;
        }
        if (skip != null)
        {
            stepSkip = skip;
            yield break;
        }
        float left = EyeImageMatch.Rms(EyeLuma(second, 0), EyeLuma(on, 0));
        float right = EyeImageMatch.Rms(EyeLuma(second, 1), EyeLuma(on, 1));
        stepNote = F(
            $"{avatar}; floor L {floor[0]:0.00} R {floor[1]:0.00}, on against off L {left:0.00} R {right:0.00} of 255; {note}"
        );
        if (failure != null)
            Fail(failure);
        if (left > floor[0] || right > floor[1])
        {
            Fail($"{setting.Definition.Key} changed the picture");
            SavePair(second, shot + "-off");
            SavePair(on, shot + "-on");
        }
    }
}
