using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace PeakXR.Render;

/// <summary>
/// What a frame renders, for the self-test's frame census (vr.474, #6: find work done twice or for nothing). While
/// <see cref="Listening"/>, every camera render (one per XR pass in MultiPass) and every render graph it executes are
/// counted by name: the graph's recorded passes, before the render graph compiler culls the ones whose output nobody
/// reads. Self-test launches only; it allocates freely while listening.
/// </summary>
internal static class FrameCensus
{
    internal static bool Listening;

    /// <summary>Camera renders by label ("name, xr pass k" or "name -> target"), summed while listening.</summary>
    internal static readonly Dictionary<string, int> Cameras = new(StringComparer.Ordinal);

    /// <summary>Render graphs by camera label and pass list, summed while listening.</summary>
    internal static readonly Dictionary<string, int> Graphs = new(StringComparer.Ordinal);

    private static readonly Dictionary<Camera, int> PassesThisFrame = new();
    private static int frame = -1;
    private static string current = "no camera";
    private static bool hooked;

    internal static void Start()
    {
        Cameras.Clear();
        Graphs.Clear();
        PassesThisFrame.Clear();
        frame = -1;
        current = "no camera";
        if (!hooked)
        {
            hooked = true;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        }
        ResetTimes();
        Listening = true;
    }

    internal static void Stop()
    {
        Listening = false;
        if (hooked)
        {
            hooked = false;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        }
    }

    private static void OnBeginCamera(ScriptableRenderContext context, Camera cam)
    {
        if (!Listening || cam == null)
            return;
        if (Time.frameCount != frame)
        {
            frame = Time.frameCount;
            PassesThisFrame.Clear();
        }
        PassesThisFrame.TryGetValue(cam, out int pass);
        PassesThisFrame[cam] = pass + 1;
        current =
            cam.targetTexture != null ? $"{cam.name} -> {cam.targetTexture.name}"
            : cam.stereoEnabled ? $"{cam.name}, xr pass {pass}"
            : $"{cam.name} (screen)";
        Cameras.TryGetValue(current, out int n);
        Cameras[current] = n + 1;
    }

    /// <summary>RenderGraph.Execute (decompiled Core RP 17.3 RenderGraph.cs:1316, called from EndRecordingAndExecute
    /// :1285); <c>m_RenderPasses</c> (:672) holds what was recorded for this camera pass.</summary>
    [HarmonyPatch]
    internal static class ListGraph
    {
        // RenderGraphPass is internal to Core RP: read through reflection, self-test only.
        private static readonly FieldInfo Passes = AccessTools.Field(
            typeof(RenderGraph),
            "m_RenderPasses"
        );
        private static readonly PropertyInfo PassName = AccessTools.Property(
            AccessTools.TypeByName("UnityEngine.Rendering.RenderGraphModule.RenderGraphPass"),
            "name"
        );

        private static MethodBase TargetMethod() =>
            Passes == null || PassName == null
                ? throw new MissingMemberException("RenderGraph", "m_RenderPasses")
                : AccessTools.Method(typeof(RenderGraph), "Execute")
                    ?? throw new MissingMethodException("RenderGraph", "Execute");

        private static void Prefix(RenderGraph __instance)
        {
            if (!Listening || Passes.GetValue(__instance) is not System.Collections.IList passes)
                return;
            var line = new StringBuilder(current).Append(": ");
            for (int i = 0; i < passes.Count; i++)
                line.Append(i > 0 ? " > " : "")
                    .Append(passes[i] != null ? PassName.GetValue(passes[i]) as string : "?");
            string key = line.ToString();
            Graphs.TryGetValue(key, out int n);
            Graphs[key] = n + 1;
        }
    }

    private static readonly double TickMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    /// <summary>Main-thread time (ms) summed while listening, and calls: each camera pass whole
    /// (UniversalRenderPipeline.RenderSingleCamera, decompiled URP 17.3 UniversalRenderPipeline.cs:614), its
    /// <c>context.Cull</c> (:680) and its shadow-caster culling (ShadowCulling.CullShadowCasters, ShadowCulling.cs:10,
    /// called from :730).</summary>
    internal static double CameraMs;
    internal static double CullMs;
    internal static double ShadowCullMs;
    internal static int CameraCalls;
    internal static int CullCalls;
    internal static int ShadowCullCalls;

    internal static void ResetTimes()
    {
        CameraMs = CullMs = ShadowCullMs = 0;
        CameraCalls = CullCalls = ShadowCullCalls = 0;
    }

    private static long Now() => System.Diagnostics.Stopwatch.GetTimestamp();

    [HarmonyPatch]
    internal static class TimeCamera
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(
                typeof(UnityEngine.Rendering.Universal.UniversalRenderPipeline),
                "RenderSingleCamera",
                new[]
                {
                    typeof(ScriptableRenderContext),
                    typeof(UnityEngine.Rendering.Universal.UniversalCameraData),
                }
            ) ?? throw new MissingMethodException("UniversalRenderPipeline", "RenderSingleCamera");

        private static void Prefix(out long __state) => __state = Now();

        private static void Postfix(long __state)
        {
            if (!Listening)
                return;
            CameraMs += (Now() - __state) * TickMs;
            CameraCalls++;
        }
    }

    [HarmonyPatch]
    internal static class TimeCull
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(
                typeof(ScriptableRenderContext),
                nameof(ScriptableRenderContext.Cull),
                new[] { typeof(ScriptableCullingParameters).MakeByRefType() }
            ) ?? throw new MissingMethodException("ScriptableRenderContext", "Cull");

        private static void Prefix(out long __state) => __state = Now();

        private static void Postfix(long __state)
        {
            if (!Listening)
                return;
            CullMs += (Now() - __state) * TickMs;
            CullCalls++;
        }
    }

    [HarmonyPatch]
    internal static class TimeShadowCull
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method("UnityEngine.Rendering.Universal.ShadowCulling:CullShadowCasters")
            ?? throw new MissingMethodException("ShadowCulling", "CullShadowCasters");

        private static void Prefix(out long __state) => __state = Now();

        private static void Postfix(long __state)
        {
            if (!Listening)
                return;
            ShadowCullMs += (Now() - __state) * TickMs;
            ShadowCullCalls++;
        }
    }

    internal static void Install(Action<Type> patch)
    {
        foreach (
            var type in new[]
            {
                typeof(ListGraph),
                typeof(TimeCamera),
                typeof(TimeCull),
                typeof(TimeShadowCull),
            }
        )
            try
            {
                patch(type);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning(
                    $"[render.fixes] frame census {type.Name} unavailable: {e.GetType().Name}: {e.Message}"
                );
            }
    }
}
