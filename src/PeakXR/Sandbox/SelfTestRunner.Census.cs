using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using PeakXR.Render;
using PeakXR.VR;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    const int CensusFrames = 90;

    static readonly string[] CensusCounters =
    {
        "Draw Calls Count",
        "SetPass Calls Count",
        "Batches Count",
        "Shadow Casters Count",
        "Visible Skinned Meshes Count",
        "Render Textures Count",
    };

    /// <summary>
    /// vr.474 (#6): what one VR frame renders, so work done twice or for nobody can be found. Over
    /// <see cref="CensusFrames"/> frames it logs (lines <c>census ...</c>): every camera render per frame, every render
    /// graph each camera pass recorded (<see cref="FrameCensus"/>), Unity's render counters and the managed bytes
    /// allocated per frame; then the renderer features (full-screen materials with their float values), the URP asset's
    /// and the head camera's render flags, the enabled cameras and the root canvases by render mode, and the volume
    /// components active in the head camera's stack. FAIL only when nothing was counted; the rest is for reading.
    /// </summary>
    IEnumerator FrameCensusStep()
    {
        var recorders = new ProfilerRecorder[CensusCounters.Length];
        var sums = new double[CensusCounters.Length];
        for (int i = 0; i < recorders.Length; i++)
            recorders[i] = ProfilerRecorder.StartNew(ProfilerCategory.Render, CensusCounters[i]);
        bool threadBytes = PerfThreadBytesWork();
        bool frameBytes = !threadBytes && PerfFrameBytesWork();
        long bytes0 = threadBytes ? GC.GetAllocatedBytesForCurrentThread() : 0;
        double frameUp = 0;
        int gc0 = GC.CollectionCount(0);
        FrameCensus.Start();
        try
        {
            yield return null;
            for (int f = 0; f < CensusFrames; f++)
            {
                for (int i = 0; i < recorders.Length; i++)
                    if (recorders[i].Valid)
                        sums[i] += recorders[i].LastValue;
                if (frameBytes)
                    frameUp += perfAlloc.LastValue;
                yield return null;
            }
        }
        finally
        {
            FrameCensus.Stop();
            for (int i = 0; i < recorders.Length; i++)
                recorders[i].Dispose();
        }
        double bytes =
            threadBytes ? GC.GetAllocatedBytesForCurrentThread() - bytes0
            : frameBytes ? frameUp
            : -1;

        var line = new StringBuilder();
        foreach (var pair in FrameCensus.Cameras)
            PerfLog(F($"census camera {pair.Key}: {pair.Value / (float)CensusFrames:0.00}/frame"));
        foreach (var pair in FrameCensus.Graphs)
            PerfLog(F($"census graph {pair.Value / (float)CensusFrames:0.00}/frame {pair.Key}"));
        for (int i = 0; i < recorders.Length; i++)
            line.Append(i > 0 ? ", " : "")
                .Append(CensusCounters[i])
                .Append(' ')
                .Append(F($"{sums[i] / CensusFrames:0}"));
        line.Append(
            bytes >= 0
                ? F(
                    $"; managed {bytes / CensusFrames:0} B/frame ({PerfAllocSource()}), gen0 collections {GC.CollectionCount(0) - gc0}"
                )
                : "; managed bytes not countable here"
        );
        PerfLog("census counters " + line);
        PerfLog(
            F(
                $"census cpu per frame: camera passes {FrameCensus.CameraCalls / (float)CensusFrames:0.00} taking {FrameCensus.CameraMs / CensusFrames:0.00} ms, of which context.Cull {FrameCensus.CullCalls / (float)CensusFrames:0.00} calls {FrameCensus.CullMs / CensusFrames:0.00} ms and shadow-caster culling {FrameCensus.ShadowCullCalls / (float)CensusFrames:0.00} calls {FrameCensus.ShadowCullMs / CensusFrames:0.00} ms"
            )
        );
        CensusFeatures();
        CensusFlags();
        CensusCameras();
        CensusVolumes();
        stepNote = F(
            $"{FrameCensus.Cameras.Count} camera passes, {FrameCensus.Graphs.Count} distinct graphs over {CensusFrames} frames; {line}"
        );
        if (FrameCensus.Graphs.Count == 0)
            Fail(
                "no render graph was counted (the census patch did not install or no camera rendered)"
            );
    }

    static void CensusFeatures()
    {
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp)
            return;
        var line = new StringBuilder();
        foreach (var data in urp.rendererDataList)
        {
            if (data == null)
                continue;
            foreach (var feature in data.rendererFeatures)
            {
                if (feature == null)
                    continue;
                line.Clear()
                    .Append(
                        F(
                            $"census feature {data.name}/{feature.name} {feature.GetType().Name} {(feature.isActive ? "on" : "off")}"
                        )
                    );
                if (feature is FullScreenPassRendererFeature full)
                {
                    var m = full.passMaterial;
                    line.Append(
                        F(
                            $" material {(m != null ? m.name : "none")} shader {(m != null && m.shader != null ? m.shader.name : "none")} at {full.injectionPoint} needs {full.requirements} fetch colour {full.fetchColorBuffer}"
                        )
                    );
                    if (m != null && m.shader != null)
                        for (int p = 0; p < m.shader.GetPropertyCount(); p++)
                        {
                            var type = m.shader.GetPropertyType(p);
                            if (type is ShaderPropertyType.Float or ShaderPropertyType.Range)
                                line.Append(' ')
                                    .Append(m.shader.GetPropertyName(p))
                                    .Append('=')
                                    .Append(
                                        F($"{m.GetFloat(m.shader.GetPropertyNameId(p)):0.###}")
                                    );
                        }
                }
                Plugin.Log.LogInfo("[selftest] " + line);
            }
        }
    }

    static void CensusFlags()
    {
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] census urp opaque texture {urp.supportsCameraOpaqueTexture} ({urp.opaqueDownsampling}), depth texture {urp.supportsCameraDepthTexture}, HDR {urp.supportsHDR}, MSAA {urp.msaaSampleCount}, main shadows {urp.supportsMainLightShadows} {urp.mainLightShadowmapResolution} px {urp.shadowCascadeCount} cascades {urp.shadowDistance:0} m, additional lights {urp.additionalLightsRenderingMode} shadows {urp.supportsAdditionalLightShadows}, SRP batcher {urp.useSRPBatcher}, resident drawer occlusion culling {urp.gpuResidentDrawerEnableOcclusionCullingInCameras}"
                )
            );
        var cam = VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
        if (cam == null)
            return;
        var data = cam.GetUniversalAdditionalCameraData();
        Plugin.Log.LogInfo(
            F(
                $"[selftest] census head camera {cam.name}: opaque {data.requiresColorOption}, depth {data.requiresDepthOption}, post {data.renderPostProcessing}, AA {data.antialiasing}, shadows {data.renderShadows}, HDR {cam.allowHDR}, MSAA {cam.allowMSAA}, occlusion culling {cam.useOcclusionCulling}, depth mode {cam.depthTextureMode}, far {cam.farClipPlane:0}, mask {cam.cullingMask:X8}, stack {data.cameraStack?.Count ?? 0}"
            )
        );
    }

    static void CensusCameras()
    {
        foreach (var cam in Camera.allCameras)
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] census enabled camera {cam.name} depth {cam.depth:0.#} target {(cam.targetTexture != null ? cam.targetTexture.name : "screen")} stereo {cam.stereoEnabled} mask {cam.cullingMask:X8}"
                )
            );
        var counts = new Dictionary<RenderMode, int>();
        var overlay = new StringBuilder();
        foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!canvas.isActiveAndEnabled || !canvas.isRootCanvas)
                continue;
            counts.TryGetValue(canvas.renderMode, out int n);
            counts[canvas.renderMode] = n + 1;
            if (canvas.renderMode != RenderMode.WorldSpace)
                overlay.Append(overlay.Length > 0 ? ", " : "").Append(canvas.name);
        }
        var line = new StringBuilder("[selftest] census root canvases");
        foreach (var pair in counts)
            line.Append(' ').Append(pair.Key).Append(' ').Append(pair.Value);
        Plugin.Log.LogInfo(line.Append("; not world space: ").Append(overlay).ToString());
    }

    static readonly FieldInfo StackComponents = typeof(VolumeStack).GetField(
        "components",
        BindingFlags.Instance | BindingFlags.NonPublic
    );

    static void CensusVolumes()
    {
        var cam = VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
        var stack = cam != null ? cam.GetUniversalAdditionalCameraData().volumeStack : null;
        stack ??= VolumeManager.instance.stack;
        if (StackComponents?.GetValue(stack) is not IDictionary components)
            return;
        var line = new StringBuilder("[selftest] census volume components active:");
        foreach (DictionaryEntry entry in components)
        {
            if (entry.Value is not VolumeComponent component || !component.active)
                continue;
            var isActive = component.GetType().GetMethod("IsActive", Type.EmptyTypes);
            string state =
                isActive != null && isActive.ReturnType == typeof(bool)
                    ? (bool)isActive.Invoke(component, null)
                        ? "on"
                        : "idle"
                    : "?";
            line.Append(' ').Append(component.GetType().Name).Append('(').Append(state).Append(')');
        }
        Plugin.Log.LogInfo(line.ToString());
    }
}
