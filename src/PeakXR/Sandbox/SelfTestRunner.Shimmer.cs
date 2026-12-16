using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.508-shadow-shimmer</c>: why the sun's shadow edges shimmer in VR. Two readings, each with the day clock stopped
/// and running. The cascade trace follows one world point through the shadow atlas
/// (<see cref="RenderPatches.EyeShadowCascades.Samples"/>): the part of a texel it moves from frame to frame, whole
/// texels left out, says whether the shadow map is cut along the same texels as the frame before. The eye reads then
/// score what that does to the picture with the head still: how much a pixel on a shadow's border changes without
/// getting anywhere (Core <see cref="ShimmerScore"/>), against the rest of the picture.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string ShimmerId = "vr.508-shadow-shimmer";
    const int ShimmerReads = 16;
    const int ShimmerLumaStep = 2;
    const int ShimmerTraceFrames = 60;

    /// <summary>Under this share of a texel a frame the shadow map creeps; a map cut anew each frame reads 0.25.</summary>
    const float ShimmerSteadyStep = 0.1f;

    IEnumerator ShadowShimmerStep()
    {
        if (filter == null || !filter.Matches(ShimmerId))
        {
            stepSkip =
                $"runs only when chosen by name ({SelfTestFeature.OnlyFlag} ...,{ShimmerId}): it takes a minute";
            yield break;
        }
        if (!EyesReady(out var cam, out var display))
            yield break;
        var clock = DayNightManager.instance;
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        var rig = VRRig.Instance;
        if (clock == null || urp == null || !RenderFixesFeature.SharedEyeCulling.Value)
        {
            stepSkip = "no day clock, no URP asset or Render.SharedEyeCulling off";
            yield break;
        }
        string gameShadow = null;
        yield return GameShadowDistanceClause(urp, note => gameShadow = note);
        float dayLength = clock.dayLengthInMinutes;
        float hour = clock.timeOfDay;
        bool steady = RenderFixesFeature.SteadyShadows.Value;
        float distance = RenderFixesFeature.ShadowDistance.Value;
        int cascades = urp.shadowCascadeCount;
        OnRestore(() =>
        {
            RenderPatches.EyeShadowCascades.Recording = false;
            EyeCulling.HoldShape = true;
            clock.dayLengthInMinutes = dayLength;
            clock.setTimeOfDay(hour);
            RenderFixesFeature.SteadyShadows.Value = steady;
            RenderFixesFeature.SharedEyeCulling.Value = true;
            RenderFixesFeature.ShadowDistance.Value = distance;
            urp.shadowCascadeCount = cascades;
        });
        string avatar = HideAvatarFromReads();
        var head = rig.Head.position;
        RenderPatches.EyeShadowCascades.ProbePoint = head + rig.Head.forward * 3f;
        void Reset(bool sunRuns, bool anchored)
        {
            RenderFixesFeature.SteadyShadows.Value = anchored;
            EyeCulling.HoldShape = true;
            RenderFixesFeature.SharedEyeCulling.Value = true;
            RenderFixesFeature.ShadowDistance.Value = distance;
            urp.shadowCascadeCount = cascades;
            clock.dayLengthInMinutes = sunRuns ? dayLength : 1e9f;
            clock.setTimeOfDay(PerfHour);
        }
        PerfLog(
            F(
                $"shimmer start: head {head} is {head.magnitude:0} m from the world's origin; sun {clock.sun.transform.forward}, a day lasts {dayLength:0.#} min; shadows {urp.shadowDistance:0} m, {cascades} cascades, map {urp.mainLightShadowmapResolution}, soft {urp.supportsSoftShadows}; MSAA {urp.msaaSampleCount}; {avatar}"
            )
        );

        // 1. The cascade trace: a turning or sliding head under a stopped sun, then a still head under the running sun.
        float worstSteady = 0f;
        var traces = new (
            string Name,
            bool SunRuns,
            float Yaw,
            float Slide,
            bool Steady,
            bool Shared
        )[]
        {
            (
                "sun stopped, head turning 0.3 deg a frame, shape unheld",
                false,
                0.3f,
                0f,
                false,
                true
            ),
            (
                "sun stopped, head turning 0.01 deg a frame, shape unheld",
                false,
                0.01f,
                0f,
                false,
                true
            ),
            (
                "sun stopped, head sliding 7 mm a frame, shape unheld",
                false,
                0f,
                0.007f,
                false,
                true
            ),
            (
                "sun stopped, head turning 0.3 deg a frame, own culling",
                false,
                0.3f,
                0f,
                false,
                false
            ),
            ("sun stopped, head turning 0.3 deg a frame", false, 0.3f, 0f, false, true),
            ("sun stopped, head turning 0.01 deg a frame", false, 0.01f, 0f, false, true),
            ("sun stopped, head sliding 7 mm a frame", false, 0f, 0.007f, false, true),
            ("sun running, head still", true, 0f, 0f, false, true),
            ("sun stopped, head turning 0.3 deg a frame, steady", false, 0.3f, 0f, true, true),
            ("sun running, head still, steady", true, 0f, 0f, true, true),
            // SunShadowAnchor follows the head in whole texels, so neither 1.5 m nor a sprint or fall's 15 m re-cuts.
            ("sun stopped, head sliding 25 mm a frame, steady", false, 0f, 0.025f, true, true),
            ("sun stopped, head sliding 250 mm a frame, steady", false, 0f, 0.25f, true, true),
        };
        foreach (var t in traces)
        {
            Reset(t.SunRuns, t.Steady);
            RenderFixesFeature.SharedEyeCulling.Value = t.Shared;
            bool unheld = t.Name.EndsWith("unheld", StringComparison.Ordinal);
            EyeCulling.HoldShape = !unheld;
            yield return Wait(0.5f);
            yield return CascadeTrace(t.Name, t.Yaw, t.Slide);
            if (t.Shared && !unheld && (t.Steady || !t.SunRuns))
                worstSteady = Mathf.Max(worstSteady, shimmerTraceStep);
        }

        // 2. The picture. The mask: where the shadows-on read is darker than the shadows-off one.
        Reset(false, true);
        yield return Wait(1f);
        var on = new EyeImages(2);
        yield return ReadEyes(cam, display, on);
        RenderFixesFeature.ShadowDistance.Value = 0f;
        yield return Wait(1f);
        var off = new EyeImages(2);
        yield return ReadEyes(cam, display, off);
        if (ReadsProblem(on, off) is { } problem)
        {
            Fail($"mask reads: {problem}");
            yield break;
        }
        int w = on.Width / ShimmerLumaStep;
        int h = on.Height / ShimmerLumaStep;
        var edge = ShimmerScore.EdgeMask(ShimmerLuma(on), ShimmerLuma(off), w, h, 8f, 3);
        SaveEye(on, "shimmer-shadows-on-left");
        SaveEye(off, "shimmer-shadows-off-left");

        // "Tremor": before each read the head turns to another angle within 0.002 degrees, a fiftieth of a pixel, as a worn
        // headset never holds still. The first variant has none and takes what moves by itself out of the mask.
        var variants = new (string Name, bool SunRuns, bool Steady, bool Tremor, Action Apply)[]
        {
            ("still-sun-stopped", false, false, false, null),
            ("tremor-sun-stopped-unheld", false, false, true, () => EyeCulling.HoldShape = false),
            ("tremor-sun-stopped", false, false, true, null),
            (
                "tremor-sun-stopped-unheld-again",
                false,
                false,
                true,
                () => EyeCulling.HoldShape = false
            ),
            ("tremor-sun-stopped-again", false, false, true, null),
            (
                "tremor-sun-stopped-unheld-steady",
                false,
                true,
                true,
                () => EyeCulling.HoldShape = false
            ),
            (
                "tremor-sun-stopped-own-culling",
                false,
                false,
                true,
                () => RenderFixesFeature.SharedEyeCulling.Value = false
            ),
            ("tremor-sun-running-unheld", true, false, true, () => EyeCulling.HoldShape = false),
            ("tremor-sun-running", true, false, true, null),
            ("tremor-sun-running-steady", true, true, true, null),
            ("still-sun-running", true, false, false, null),
            ("still-sun-running-steady", true, true, false, null),
            ("still-sun-running-again", true, false, false, null),
            ("still-sun-running-steady-again", true, true, false, null),
            (
                "still-sun-running-steady-4-cascades",
                true,
                true,
                false,
                () => urp.shadowCascadeCount = 4
            ),
            (
                "still-sun-running-steady-30m",
                true,
                true,
                false,
                () => RenderFixesFeature.ShadowDistance.Value = 30f
            ),
        };
        foreach (var v in variants)
        {
            Reset(v.SunRuns, v.Steady);
            RenderPatches.SunShadowAnchor.AnchorAt(rig.Head.position);
            v.Apply?.Invoke();
            yield return Wait(1f);
            var frames = new List<float[]>(ShimmerReads);
            float began = Time.unscaledTime;
            int frame = Time.frameCount;
            float yaw = 0f;
            string bad = null;
            for (int i = 0; i < ShimmerReads && bad == null; i++)
            {
                if (v.Tremor)
                {
                    rig.RotateYaw(ShimmerTremor[i] - yaw);
                    yaw = ShimmerTremor[i];
                }
                var read = new EyeImages(2);
                yield return ReadEyes(cam, display, read);
                bad = ReadsProblem(on, read);
                if (bad != null)
                    break;
                frames.Add(ShimmerLuma(read));
                if (i == 0)
                    SaveEye(read, $"shimmer-{v.Name}-first-left");
            }
            rig.RotateYaw(-yaw);
            if (bad != null)
            {
                Fail($"{v.Name}: {bad}");
                yield break;
            }
            var wasted = ShimmerScore.Wasted(frames);
            if (v.Name == "still-sun-stopped")
            {
                int borders = 0;
                int kept = 0;
                for (int i = 0; i < edge.Length; i++)
                {
                    if (!edge[i])
                        continue;
                    borders++;
                    edge[i] = wasted[i] < 0.5f;
                    if (edge[i])
                        kept++;
                }
                PerfLog(
                    F(
                        $"shimmer mask: {borders} of {edge.Length} pixels ({w}x{h}) lie within 3 of a shadow border; {kept} of them hold still by themselves (under 0.5 luma a read) and are scored"
                    )
                );
            }
            var (onEdge, elsewhere) = ShimmerScore.Flicker(wasted, edge);
            // The ground at the feet: the picture's lower third, where a shadow map sliding under lit sand shows as a
            // crawling pattern.
            double ground = 0;
            int third = h / 3;
            int firstRow = ShotWriter.TopRowFirst ? h - third : 0;
            for (int i = firstRow * w; i < (firstRow + third) * w; i++)
                ground += wasted[i];
            ground /= third * w;
            SaveShimmerMap(wasted, w, h, $"shimmer-{v.Name}-map");
            PerfLog(
                F(
                    $"shimmer picture {v.Name}: luma of 255 a read that a pixel moves without getting anywhere, still shadow borders {onEdge:0.000}, the rest {elsewhere:0.000}, the ground in the lower third {ground:0.000}; {ShimmerReads} reads in {Time.unscaledTime - began:0.00} s over {Time.frameCount - frame} frames; shadows {urp.shadowDistance:0} m, {urp.shadowCascadeCount} cascades, shared culling {EyeCulling.Active}"
                )
            );
        }
        stepNote = F(
            $"{gameShadow}; under a turning or sliding head and under the running sun the shadow map moves at most {worstSteady:0.000} of a texel a frame"
        );
        if (worstSteady > ShimmerSteadyStep)
            Fail(
                F(
                    $"a moving head or the running sun moves the shadow map {worstSteady:0.000} of a texel a frame (over {ShimmerSteadyStep}): shadows are cut along new texels every frame"
                )
            );
    }

    /// <summary>
    /// #404 F42: the game's own Shadow Distance changed during VR (its SetValue, as its menu does) skips its ApplyValue
    /// and moves the cap's base instead (RenderDriver.OnGameShadowDistance): the base takes the game's distance at
    /// once and URP follows after the quality delay (the cap raised out of the way). Low (75 m) unless the setting is
    /// Low already, then Medium (150 m); the game's value is put back before the traces read the shadows.
    /// </summary>
    IEnumerator GameShadowDistanceClause(UniversalRenderPipelineAsset urp, Action<string> note)
    {
        var handler = SettingsHandler.Instance;
        var game = handler != null ? handler.GetSetting<ShadowDistanceSettings>() : null;
        if (game == null)
        {
            Fail("no game Shadow Distance setting to change");
            note("game Shadow Distance not judged");
            yield break;
        }
        var was = game.Value;
        var pick =
            was == ShadowDistanceSettings.ShadowDistanceQuality.Low
                ? ShadowDistanceSettings.ShadowDistanceQuality.Medium
                : ShadowDistanceSettings.ShadowDistanceQuality.Low;
        float want = pick == ShadowDistanceSettings.ShadowDistanceQuality.Low ? 75f : 150f;
        // The cap (60 m by default) above both values, or URP reads the cap whatever the game says.
        float cap = RenderFixesFeature.ShadowDistance.Value;
        float urpBefore = urp.shadowDistance;
        OnRestore(() =>
        {
            game.SetValue(was, handler, false);
            RenderFixesFeature.ShadowDistance.Value = cap;
        });
        RenderFixesFeature.ShadowDistance.Value = 200f;
        game.SetValue(pick, handler, false);
        float based = SavedShadowDistance();
        yield return WaitFor(() => Mathf.Approximately(urp.shadowDistance, want), 2f);
        float urpGot = urp.shadowDistance;
        game.SetValue(was, handler, false);
        RenderFixesFeature.ShadowDistance.Value = cap;
        // Past the 0.4 s quality delay, so the traces below read the shadows as they were.
        yield return Wait(1f);
        string text = F(
            $"game Shadow Distance {was} to {pick}: base {based:0} m (want {want:0}), URP {urpGot:0} m (want {want:0}, cap raised to 200 m), back to {was}: URP {urp.shadowDistance:0} m"
        );
        PerfLog("shimmer " + text);
        note(text);
        if (!Mathf.Approximately(based, want))
            Fail("the game's Shadow Distance did not move the cap's base: " + text);
        else if (!Mathf.Approximately(urpGot, want))
            Fail("URP did not follow the game's Shadow Distance: " + text);
        else if (!Mathf.Approximately(urp.shadowDistance, urpBefore))
            Fail($"URP's shadow distance did not come back to {urpBefore:0} m: " + text);
    }

    /// <summary>RenderDriver's private base for the shadow cap (the game's distance before the cap).</summary>
    static float SavedShadowDistance() =>
        HarmonyLib.AccessTools.FieldRefAccess<RenderDriver, float>("savedShadowDistance")(
            HarmonyLib.AccessTools.StaticFieldRefAccess<RenderDriver, RenderDriver>("instance")
        );

    /// <summary>Head yaw per read in degrees, the same for every variant.</summary>
    static readonly float[] ShimmerTremor =
    [
        0.0013f,
        -0.0007f,
        0.0019f,
        -0.0016f,
        0.0004f,
        -0.0011f,
        0.0008f,
        -0.0020f,
        0.0016f,
        -0.0003f,
        0.0011f,
        -0.0014f,
        0.0001f,
        -0.0018f,
        0.0006f,
        -0.0009f,
    ];

    /// <summary>The larger cascade's mean sub-texel step of the last <see cref="CascadeTrace"/>.</summary>
    float shimmerTraceStep;

    /// <summary>Records <see cref="ShimmerTraceFrames"/> frames of the sun's cascades while the rig turns or slides, and
    /// writes per cascade the sphere radius' range and the probe point's step through the atlas from frame to frame
    /// with whole texels taken out: 0 is a map cut along the same texels, 0.25 one cut anew each frame.</summary>
    IEnumerator CascadeTrace(string name, float yawPerFrame, float slidePerFrame)
    {
        var rig = VRRig.Instance;
        var samples = RenderPatches.EyeShadowCascades.Samples;
        samples.Clear();
        var start = rig.Head.position;
        bool overridden = rig.OriginOverride;
        RenderPatches.EyeShadowCascades.Recording = true;
        float turned = 0f;
        for (int i = 0; i < ShimmerTraceFrames; i++)
        {
            if (yawPerFrame != 0f)
            {
                rig.RotateYaw(yawPerFrame);
                turned += yawPerFrame;
            }
            if (slidePerFrame != 0f)
            {
                // The camera feature re-places the origin every frame unless told to leave it.
                rig.OriginOverride = true;
                rig.Origin.position += rig.Origin.right * slidePerFrame;
            }
            yield return null;
        }
        RenderPatches.EyeShadowCascades.Recording = false;
        float moved = Vector3.Distance(start, rig.Head.position);
        if (turned != 0f)
            rig.RotateYaw(-turned);
        if (slidePerFrame != 0f)
        {
            rig.Origin.position -= rig.Origin.right * (slidePerFrame * ShimmerTraceFrames);
            rig.OriginOverride = overridden;
            if (moved < 0.5f * slidePerFrame * ShimmerTraceFrames)
                Fail(
                    F(
                        $"{name}: the head moved {moved:0.000} m of {slidePerFrame * ShimmerTraceFrames:0.000}"
                    )
                );
        }
        var line = new StringBuilder();
        shimmerTraceStep = 0f;
        for (int c = 0; c < EyeCascadeMatch.MaxCascades; c++)
        {
            int n = 0;
            int last = -1;
            float px = 0f,
                py = 0f,
                sum = 0f,
                max = 0f,
                rMin = float.MaxValue,
                rMax = 0f;
            var first = new StringBuilder();
            foreach (var s in samples)
            {
                // Both eyes fit the same cascades (vr.470): the frame's first cull stands for it.
                if (s.Cascade != c || s.Frame == last)
                    continue;
                rMin = Mathf.Min(rMin, s.Radius);
                rMax = Mathf.Max(rMax, s.Radius);
                if (last >= 0)
                {
                    float dx = s.X - px;
                    float dy = s.Y - py;
                    float step = Mathf.Max(
                        Mathf.Abs(dx - Mathf.Round(dx)),
                        Mathf.Abs(dy - Mathf.Round(dy))
                    );
                    sum += step;
                    max = Mathf.Max(max, step);
                    n++;
                    if (n <= 6)
                        first.Append(F($" {dx:0.00}/{dy:0.00}"));
                }
                last = s.Frame;
                px = s.X;
                py = s.Y;
            }
            if (n == 0)
                continue;
            shimmerTraceStep = Mathf.Max(shimmerTraceStep, sum / n);
            line.Append(
                F(
                    $" cascade {c}: radius {rMin:0.0000} to {rMax:0.0000} m, texel {2f * rMax / Mathf.Max(1f, samples[0].Radius > 0f ? CascadeResolution() : 1f) * 100f:0.0} cm, sub-texel step mean {sum / n:0.000} max {max:0.000} over {n} frames, first steps in texels{first};"
                )
            );
        }
        PerfLog(F($"shimmer trace {name} (head moved {moved:0.000} m):{line}"));
    }

    static float CascadeResolution()
    {
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp == null)
            return 1f;
        // URP halves the map for 2 to 4 cascades (ShadowUtils.GetMaxTileResolutionInAtlas).
        return urp.shadowCascadeCount > 1
            ? urp.mainLightShadowmapResolution / 2f
            : urp.mainLightShadowmapResolution;
    }

    static float[] ShimmerLuma(EyeImages image) =>
        EyeImageMatch.Luma(image.Pixels[0], image.Width, image.Height, ShimmerLumaStep);

    /// <summary>The per-pixel score as a grey picture, 4 of luma a read to white.</summary>
    void SaveShimmerMap(float[] wasted, int w, int h, string shot)
    {
        var pixels = new byte[w * h * 4];
        for (int i = 0; i < wasted.Length; i++)
        {
            byte v = (byte)Mathf.Clamp(wasted[i] * 64f, 0f, 255f);
            pixels[i * 4] = v;
            pixels[i * 4 + 1] = v;
            pixels[i * 4 + 2] = v;
            pixels[i * 4 + 3] = 255;
        }
        if (ShotWriter.TopRowFirst)
            ShotImage.FlipRows(pixels, w, h);
        File.WriteAllBytes(
            Path.Combine(shotDir, SelfTestReport.SafeName(shot) + ".png"),
            ImageConversion.EncodeArrayToPNG(
                pixels,
                GraphicsFormat.R8G8B8A8_UNorm,
                (uint)w,
                (uint)h
            )
        );
    }
}
