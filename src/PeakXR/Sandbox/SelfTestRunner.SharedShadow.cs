using System;
using System.Collections;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Render;
using UnityEngine;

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

    /// <summary>vr.473 (#6): <see cref="IdleAoPass"/> keeps the switched-off HBAO pass out of the eyes, which drops the
    /// depth-normal prepass; see <see cref="SamePictureStep"/>. The note says whether the prepass went. SKIP with
    /// Render.AmbientOcclusion on.</summary>
    IEnumerator IdleAoPassStep()
    {
        if (RenderFixesFeature.AmbientOcclusion.Value)
        {
            stepSkip = "Render.AmbientOcclusion is on";
            yield break;
        }
        int skipped0 = 0;
        yield return SamePictureStep(
            IdleAoPass.Setting,
            IdleAoPass.Available,
            "vr-473",
            () => skipped0 = IdleAoPass.Skipped,
            () =>
            {
                int skipped = IdleAoPass.Skipped - skipped0;
                var eyes = EyeMatrixFeature.Eyes;
                string note =
                    $"pass kept out {skipped} times, depth-normal prepass L {eyes[0].NormalsPrepass} R {eyes[1].NormalsPrepass}";
                return (note, skipped == 0 ? "the pass was never kept out" : null, null);
            }
        );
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
