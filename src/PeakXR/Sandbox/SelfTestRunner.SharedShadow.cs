using System;
using System.Collections;
using System.Text;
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
            false,
            true,
            null,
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

    /// <summary>vr.473 (#6): <see cref="LeanPrepass.Mode.DepthOnly"/> trades the depth-normal prepass for a depth-only
    /// one; see <see cref="SamePictureStep"/>. FAIL when a depth-normal prepass still runs (the note names the passes
    /// asking for normals), no depth-only one does, or an eye has no early depth. The note also gives
    /// <see cref="LeanPrepass.Mode.NoPrepass"/>'s distance from the off read, which does not fail. Then a decal projector,
    /// switched on far below the map, must bring the decal passes and the prepass back, and switched off must let them go
    /// (#308: a spider's shadow warns of the spider).</summary>
    IEnumerator LeanPrepassStep()
    {
        int kept0 = 0;
        int trimmed0 = 0;
        int normals0 = 0;
        int depths0 = 0;
        string offInputs = null;
        LeanPrepass.ListRequesters = true;
        yield return SamePictureStep(
            LeanPrepass.Setting,
            LeanPrepass.Mode.Off,
            LeanPrepass.Mode.DepthOnly,
            LeanPrepass.Mode.NoPrepass,
            LeanPrepass.Available,
            "vr-473",
            () =>
            {
                kept0 = LeanPrepass.DecalsKept;
                trimmed0 = LeanPrepass.FogTrimmed;
                normals0 = LeanPrepass.NormalPrepasses;
                depths0 = LeanPrepass.DepthPrepasses;
                offInputs = LeanPrepass.Requesters;
                LeanPrepass.ListRequesters = true;
            },
            () =>
            {
                int normals = LeanPrepass.NormalPrepasses - normals0;
                int depths = LeanPrepass.DepthPrepasses - depths0;
                var eyes = EyeMatrixFeature.Eyes;
                string note =
                    $"off: {offInputs}; on: {LeanPrepass.Requesters}, decals kept out {LeanPrepass.DecalsKept - kept0} (live {LeanPrepass.LiveDecals}), fog trimmed {LeanPrepass.FogTrimmed - trimmed0}, depth-normal prepasses {normals}, depth-only {depths}, early depth L {eyes[0].EarlyDepth} R {eyes[1].EarlyDepth}; HBAO feature {HbaoFeature()}";
                string failure =
                    normals > 0 ? $"{normals} depth-normal prepasses still ran"
                    : depths == 0
                        ? "no depth-only prepass ran, so the opaques would read stale depth"
                    : !eyes[0].EarlyDepth || !eyes[1].EarlyDepth
                        ? "an eye had no early depth copy, so its transparents would read stale depth"
                    : null;
                return (note, failure, null);
            }
        );
        if (!stepOk || stepSkip != null)
            yield break;

        var was = LeanPrepass.Setting.Value;
        var decal = new GameObject("PeakXR vr.473 decal");
        decal.transform.position = new Vector3(0f, -10000f, 0f);
        OnRestore(() =>
        {
            if (decal != null)
                UnityEngine.Object.Destroy(decal);
            LeanPrepass.Setting.Value = was;
        });
        LeanPrepass.Setting.Value = LeanPrepass.Mode.DepthOnly;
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

    /// <summary>vr.476 (#6): <see cref="IdlePasses"/> keeps the Scary pass out of the eyes while its strength is 0; see
    /// <see cref="SamePictureStep"/>. FAIL when it was never kept out. Then, with the switch on, the material's
    /// strength at <see cref="IdlePass.ScaryThreshold"/> must let the pass back through, and back at 0 keep it out.</summary>
    IEnumerator IdlePassesStep()
    {
        int kept0 = 0;
        yield return SamePictureStep(
            IdlePasses.Setting,
            false,
            true,
            null,
            IdlePasses.Available,
            "vr-476",
            () => kept0 = IdlePasses.ScaryKept,
            () =>
            {
                int kept = IdlePasses.ScaryKept - kept0;
                return (
                    $"Scary pass kept out of {kept} eye passes",
                    kept == 0
                        ? "the Scary pass was never kept out (strength not 0, or no such feature)"
                        : null,
                    null
                );
            }
        );
        if (!stepOk || stepSkip != null || IdlePasses.ScaryMaterial == null)
            yield break;
        var material = IdlePasses.ScaryMaterial;
        var id = Shader.PropertyToID("_Strength");
        float strength = material.GetFloat(id);
        var was = IdlePasses.Setting.Value;
        OnRestore(() =>
        {
            if (material != null)
                material.SetFloat(id, strength);
            IdlePasses.Setting.Value = was;
        });
        IdlePasses.Setting.Value = true;
        material.SetFloat(id, IdlePass.ScaryThreshold);
        int drawn0 = IdlePasses.ScaryDrawn;
        yield return Frames(4);
        int drawn = IdlePasses.ScaryDrawn - drawn0;
        material.SetFloat(id, strength);
        int kept1 = IdlePasses.ScaryKept;
        yield return Frames(4);
        int keptAgain = IdlePasses.ScaryKept - kept1;
        IdlePasses.Setting.Value = was;
        stepNote +=
            $"; at strength {IdlePass.ScaryThreshold} it drew {drawn} times, back at {strength} kept out {keptAgain}";
        if (drawn == 0)
            Fail("the Scary pass stayed out at its threshold strength");
        else if (keptAgain == 0)
            Fail("the Scary pass was not kept out again at strength 0");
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

    /// <summary>Off reads taken, past the first two, while the frozen view still moves (#6: b52's vr.472 compared
    /// against a 7 of 255 floor right after the freeze).</summary>
    const int SamePictureStillReads = 6;

    /// <summary>Off-on-off cycles taken again when the view moved around the on read, so nothing was judged (b57 d1:
    /// the beach's screen-edge vignette changed by 3.5 between two off reads while the on read matched by 0.33).</summary>
    const int SamePictureRetries = 2;

    /// <summary>
    /// A render switch that must leave the picture as it was (Core <see cref="SamePicture"/>). Once the view settles,
    /// with the world frozen and the avatar hidden, the eyes are read at <paramref name="off"/> until two reads in a row
    /// agree within <see cref="SamePicture.StillLimit"/> (FAIL with both saved if they never do), then once at
    /// <paramref name="on"/> and once at <paramref name="off"/> again: the on read is judged against the off read before
    /// it, whole eye and per tile, and the off read after it says how far the view moved meanwhile.
    /// <paramref name="begin"/> runs as the on read starts and <paramref name="engaged"/> after it: the note, a failure
    /// (the switch did not engage) or a skip reason. A non-null <paramref name="measured"/> gets one more read whose
    /// distance only goes into the note. The switch goes back to what it was.
    /// </summary>
    IEnumerator SamePictureStep<T>(
        ConfigEntry<T> setting,
        T off,
        T on,
        object measured,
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
        var was = setting.Value;
        OnRestore(() => setting.Value = was);
        setting.Value = off;
        // Settle before the freeze: the eye model's first stand only lands while time runs (b51: vr.472 and vr.473 gave
        // up at 25 s with the world frozen).
        yield return EyesSettled();
        if (!stepOk)
            yield break;
        string avatar = HideAvatarFromReads();
        FreezeWorld();

        for (int retries = 0; ; retries++)
        {
            var before = new EyeImages(2);
            var offRead = new EyeImages(2);
            yield return ReadEyes(cam, display, before);
            yield return ReadEyes(cam, display, offRead);
            int extraReads = 0;
            while (
                ReadsProblem(before, offRead) == null
                && !StillPair(before, offRead)
                && extraReads < SamePictureStillReads
            )
            {
                before = offRead;
                offRead = new EyeImages(2);
                yield return ReadEyes(cam, display, offRead);
                extraReads++;
            }
            string problem = ReadsProblem(before, offRead);
            if (problem != null)
            {
                Fail("read with the switch off: " + problem);
                yield break;
            }
            if (!StillPair(before, offRead))
            {
                Fail(
                    F(
                        $"{SamePicture.NotStill}: {extraReads + 2} off reads, the last two L {EyeImageMatch.Rms(EyeLuma(before, 0), EyeLuma(offRead, 0)):0.00} R {EyeImageMatch.Rms(EyeLuma(before, 1), EyeLuma(offRead, 1)):0.00} of 255 apart"
                    )
                );
                SavePair(before, shot + "-still-a");
                SavePair(offRead, shot + "-still-b");
                yield break;
            }

            setting.Value = on;
            yield return Frames(3);
            begin();
            var onRead = new EyeImages(2);
            yield return ReadEyes(cam, display, onRead);
            var (note, failure, skip) = engaged();
            setting.Value = off;
            yield return Frames(3);
            var after = new EyeImages(2);
            yield return ReadEyes(cam, display, after);
            string also = "";
            if (measured is T value && onRead.Problem == null && skip == null)
            {
                setting.Value = value;
                yield return Frames(3);
                var extra = new EyeImages(2);
                yield return ReadEyes(cam, display, extra);
                also =
                    extra.Problem != null
                        ? $"; {value}: {extra.Problem}"
                        : $"; {value} against off L {EyeImageMatch.Rms(EyeLuma(offRead, 0), EyeLuma(extra, 0)):0.00} R {EyeImageMatch.Rms(EyeLuma(offRead, 1), EyeLuma(extra, 1)):0.00} of 255";
            }
            setting.Value = was;
            problem = ReadsProblem(offRead, onRead, after);
            if (problem != null)
            {
                Fail("read with the switch on or after it: " + problem);
                yield break;
            }
            if (skip != null)
            {
                stepSkip = skip;
                yield break;
            }
            int w = offRead.Width / EyeLumaStep;
            int h = offRead.Height / EyeLumaStep;
            var verdicts = new string[2];
            var text = new StringBuilder();
            for (int eye = 0; eye < 2; eye++)
            {
                var reading = EyeImageMatch.ReadSwap(
                    EyeLuma(onRead, eye),
                    EyeLuma(offRead, eye),
                    EyeLuma(after, eye),
                    w,
                    h,
                    0f,
                    0f
                );
                verdicts[eye] = SamePicture.Judge(reading);
                text.Append(eye == 0 ? "L " : ", R ")
                    .Append(
                        F(
                            $"{reading.Rms:0.00} (tile {reading.WorstTile:0.00}, {reading.TilesPastNoise} past noise; off before/after {reading.StillRms:0.00})"
                        )
                    );
            }
            if (
                (SamePicture.Unjudged(verdicts[0]) || SamePicture.Unjudged(verdicts[1]))
                // A change one eye or engaged() already proved fails now; only a cycle with nothing judged runs again.
                && (verdicts[0] == null || SamePicture.Unjudged(verdicts[0]))
                && (verdicts[1] == null || SamePicture.Unjudged(verdicts[1]))
                && failure == null
                && retries < SamePictureRetries
            )
            {
                setting.Value = off;
                yield return Frames(3);
                continue;
            }
            stepNote = F(
                $"{avatar}; {extraReads + 2} off reads to still; {on} against off {text} of 255{also}; {note}; {retries} cycle(s) taken again after the view moved"
            );
            if (failure != null)
                Fail(failure);
            string changed = verdicts[0] != null ? "L: " + verdicts[0] : null;
            if (verdicts[1] != null)
                changed = (changed != null ? changed + "; " : "") + "R: " + verdicts[1];
            if (changed != null)
            {
                Fail($"{setting.Definition.Key}: {changed}");
                SavePair(offRead, shot + "-off");
                SavePair(onRead, shot + "-on");
                SavePair(after, shot + "-after");
            }
            yield break;
        }
    }

    /// <summary>Two reads of the frozen view that agree in both eyes (<see cref="SamePicture.Still"/>).</summary>
    static bool StillPair(EyeImages a, EyeImages b) =>
        SamePicture.Still(EyeImageMatch.Rms(EyeLuma(a, 0), EyeLuma(b, 0)))
        && SamePicture.Still(EyeImageMatch.Rms(EyeLuma(a, 1), EyeLuma(b, 1)));
}
