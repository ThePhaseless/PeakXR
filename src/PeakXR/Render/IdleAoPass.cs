using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.VR;
using UnityEngine.Rendering;

namespace PeakXR.Render;

/// <summary>
/// Render.SkipIdleAOPass (#6, experimental, off by default). The game's HBAO renderer feature enqueues its pass for
/// every camera with post-processing on (HBAORendererFeature.AddRenderPasses), whether or not the HBAO volume is active,
/// and the pass's Setup asks for <c>Depth | Normal</c> input because <c>perPixelNormals</c> defaults to Camera
/// (HBAO.cs, <c>new PerPixelNormalsParameter(PerPixelNormals.Camera)</c>; read from the shipped HBAO.Universal.Runtime.dll).
/// In VR <see cref="RenderPatches.PostHandlerLateUpdate"/> switches the HBAO component off, so the stack reads the
/// defaults and the idle pass still asks for normals. URP then draws every opaque object a second time in each eye, as
/// a depth-normal prepass (UniversalRenderer.RequirePrepassForTextures: <c>renderPassInputs.requiresNormalsTexture</c>),
/// for a pass whose RecordRenderGraph returns at once (<c>!hbao.IsActive()</c>). Keeping the idle pass out drops the
/// prepass; the screen-space decal pass still asks for depth at AfterRenderingSkybox, so URP copies each eye's depth
/// after its skybox (CalculateDepthCopySchedule), before the transparents read it (#5). An HBAO the stack has active
/// is never skipped.
/// </summary>
internal static class IdleAoPass
{
    private const string Tag = "[render.fixes]";

    internal static ConfigEntry<bool> Setting;

    private static Type hbaoType;

    /// <summary>Times the pass was kept out (self-test vr.473 reads it).</summary>
    internal static int Skipped { get; private set; }

    internal static bool Available { get; private set; }

    /// <summary>HorizonBasedAmbientOcclusion.Universal.HBAORendererFeature.AddRenderPasses; the assembly is not
    /// referenced, so the types are found by name.</summary>
    [HarmonyPatch]
    internal static class Skip
    {
        // The analyzer cannot see HBAO.Universal.Runtime, which the plugin does not reference; the type ships with the game.
#pragma warning disable BHA0003
        private static MethodBase TargetMethod() =>
            AccessTools.Method(
                AccessTools.TypeByName(
                    "HorizonBasedAmbientOcclusion.Universal.HBAORendererFeature"
                ),
                "AddRenderPasses"
            ) ?? throw new MissingMethodException("HBAORendererFeature", "AddRenderPasses");
#pragma warning restore BHA0003

        private static bool Prefix()
        {
            if (!Setting.Value || !VRSession.Active || RenderFixesFeature.AmbientOcclusion.Value)
                return true;
            var stack = VolumeManager.instance.stack;
            if (stack?.GetComponent(hbaoType) is IPostProcessComponent hbao && hbao.IsActive())
                return true;
            Skipped++;
            return false;
        }
    }

    internal static void Install(Action<Type> patch)
    {
        try
        {
#pragma warning disable BHA0003 // HBAO.Universal.Runtime is not referenced; the type ships with the game
            hbaoType =
                AccessTools.TypeByName("HorizonBasedAmbientOcclusion.Universal.HBAO")
                ?? throw new TypeLoadException("HorizonBasedAmbientOcclusion.Universal.HBAO");
#pragma warning restore BHA0003
            patch(typeof(Skip));
            Available = true;
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning(
                $"{Tag} Render.SkipIdleAOPass unavailable: {e.GetType().Name}: {e.Message}; the HBAO pass stays"
            );
        }
    }
}
