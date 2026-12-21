using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Render;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.611</c> (#220): the post effects VR turns off stay off. The state clause reads every volume profile and lens
/// flare RenderDriver handles (RenderDriver.DisableIn, DisableComfortEffects); the eye clause turns each opt-in effect
/// on and off again and requires the eye image to come back, so a setting that only flips a flag cannot pass.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Longer than RenderDriver's debounce (RenderDriver.QualityDelay, 0.4 s) before a toggle lands.</summary>
    private const float PostFxSettleSeconds = 0.8f;

    IEnumerator PostFxOffStep()
    {
        if (!EyesReady(out var cam, out var display))
            yield break;
        yield return EyesSettled();
        if (!stepOk)
            yield break;

        var fails = new List<string>();
        PostFxStateProblems(fails);
        string avatar = HideAvatarFromReads();
        FreezeWorld();
        yield return Frames(3);

        var first = new EyeImages(2);
        var second = new EyeImages(2);
        yield return ReadEyes(cam, display, first);
        // As far apart as the two off reads below: what drifts with time frozen (black sand's glitter, b65) reads the same.
        yield return Wait(2f * PostFxSettleSeconds);
        yield return Frames(6);
        yield return ReadEyes(cam, display, second);
        string problem = ReadsProblem(first, second);
        if (problem != null)
        {
            Fail("noise read: " + problem);
            yield break;
        }
        var floor = new float[2];
        for (int eye = 0; eye < 2; eye++)
            floor[eye] = Mathf.Max(
                0.5f,
                2f * EyeImageMatch.Rms(EyeLuma(first, eye), EyeLuma(second, eye))
            );
        var notes = new List<string>
        {
            avatar,
            F($"floor L {floor[0]:0.00} R {floor[1]:0.00} of 255"),
        };

        var keys = new[]
        {
            RenderFixesFeature.EdgeDetection,
            RenderFixesFeature.AmbientOcclusion,
            RenderFixesFeature.LensFlare,
        };
        int judged = 0;
        foreach (var key in keys)
        {
            var reads = new EyeImages[3];
            yield return PostFxReads(cam, display, key, reads);
            string setting = key.Definition.Key;
            problem = ReadsProblem(reads);
            if (problem != null)
            {
                fails.Add($"{setting}: {problem}");
                continue;
            }
            var on = new float[2];
            var back = new float[2];
            bool shown = false;
            for (int eye = 0; eye < 2; eye++)
            {
                var a = EyeLuma(reads[0], eye);
                on[eye] = EyeImageMatch.Rms(a, EyeLuma(reads[1], eye));
                back[eye] = EyeImageMatch.Rms(a, EyeLuma(reads[2], eye));
                shown |= on[eye] > Mathf.Max(2f, 3f * floor[eye]);
                if (back[eye] > floor[eye])
                    fails.Add(
                        F(
                            $"{setting} off did not take its effect out of the {(eye == 0 ? "left" : "right")} eye image (A/C rms {back[eye]:0.00}, floor {floor[eye]:0.00})"
                        )
                    );
            }
            if (!shown)
                notes.Add($"{setting} draws nothing visible here: off not judged");
            else
            {
                judged++;
                notes.Add(
                    F(
                        $"{setting} on L {on[0]:0.00} R {on[1]:0.00}, off back to L {back[0]:0.00} R {back[1]:0.00}"
                    )
                );
            }
        }
        // The toggles turned Render.LensFlare on and off again: the flares must be disabled once more. Only problems
        // the first pass did not already list.
        var after = new List<string>();
        PostFxStateProblems(after);
        foreach (var p in after)
            if (!fails.Contains(p))
                fails.Add("after the toggles: " + p);
        if (judged == 0)
            notes.Add("no post effect showed in this view");

        stepNote = string.Join("; ", notes);
        if (fails.Count > 0)
            Fail(string.Join("; ", fails));
    }

    /// <summary>Reads both eyes with <paramref name="key"/> off (A), on (B) and off again (C), into
    /// <paramref name="reads"/>. The setting goes back through <see cref="OnRestore"/>.</summary>
    IEnumerator PostFxReads(
        Camera cam,
        XRDisplaySubsystem display,
        ConfigEntry<bool> key,
        EyeImages[] reads
    )
    {
        bool was = key.Value;
        OnRestore(() => key.Value = was);
        for (int i = 0; i < reads.Length; i++)
        {
            key.Value = i == 1;
            yield return Wait(PostFxSettleSeconds);
            yield return Frames(3);
            reads[i] = new EyeImages(2);
            yield return ReadEyes(cam, display, reads[i]);
        }
    }

    /// <summary>Adds a fail per volume component or lens flare VR keeps off that is on (RenderDriver.DisableIn,
    /// DisableComfortEffects), and one when the title's bloom cut outlived the title.</summary>
    static void PostFxStateProblems(List<string> fails)
    {
        if (RenderDriver.HoldsBloomOff)
            fails.Add("the title's bloom cut is still on past the title (#435)");
        bool flaresOff = !RenderFixesFeature.LensFlare.Value;
        foreach (
            var volume in Object.FindObjectsByType<Volume>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
        {
            PostFxProfileProblems(volume, volume.sharedProfile, flaresOff, fails);
            // The profile getter would instantiate a copy: read it only when one exists.
            if (volume.HasInstantiatedProfile())
                PostFxProfileProblems(volume, volume.profile, flaresOff, fails);
        }
        if (!flaresOff)
            return;
        foreach (
            var flare in Object.FindObjectsByType<LensFlareComponentSRP>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            )
        )
            if (flare.enabled)
                fails.Add($"lens flare {flare.name} is enabled with Render.LensFlare off");
    }

    /// <summary>Vignette is spelled out: the runner's own Vignette() method hides the URP type.</summary>
    static void PostFxProfileProblems(
        Volume volume,
        VolumeProfile profile,
        bool flaresOff,
        List<string> fails
    )
    {
        if (profile == null)
            return;
        foreach (var c in profile.components)
            if (
                c != null
                && c.active
                && (
                    c
                        is MotionBlur
                            or LensDistortion
                            or ChromaticAberration
                            or DepthOfField
                            or FilmGrain
                            or UnityEngine.Rendering.Universal.Vignette
                    || (c is ScreenSpaceLensFlare && flaresOff)
                )
            )
                fails.Add($"volume {volume.name}: {c.GetType().Name} is active");
    }
}
