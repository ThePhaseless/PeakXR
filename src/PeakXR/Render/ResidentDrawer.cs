using System;
using HarmonyLib;
using UnityEngine;

namespace PeakXR.Render;

/// <summary>
/// The internal <c>Renderer.allowGPUDrivenRendering</c> switch. The GPU Resident Drawer takes a renderer's state and
/// transform once a frame (GPUResidentDrawer.cs:458, :583-586), so a change made inside one camera's render never
/// reaches a renderer it holds. URP opts renderers out the same way (DisallowGPUDrivenRendering.cs:57). A missing
/// accessor costs one log line and nothing else: self-test vr.480's P4 then shows whether the head-locked quads still
/// hold one pose, and vr.247 whether the hidden own head reaches a mirror.
/// </summary>
internal static class ResidentDrawer
{
    private static Action<Renderer, bool> setter;
    private static Func<Renderer, bool> getter;
    private static bool resolved;

    /// <summary>Lets <paramref name="r"/> into the drawer or keeps it out; does nothing when the setter is missing.</summary>
    internal static void Allow(Renderer r, bool allow)
    {
        Resolve();
        if (setter != null)
            setter(r, allow);
    }

    /// <summary>Whether the drawer may take <paramref name="r"/>, or null when the getter is missing.</summary>
    internal static bool? Allowed(Renderer r)
    {
        Resolve();
        return getter != null ? getter(r) : null;
    }

    private static void Resolve()
    {
        if (resolved)
            return;
        resolved = true;
        try
        {
            var set = AccessTools.PropertySetter(typeof(Renderer), "allowGPUDrivenRendering");
            if (set != null)
                setter = AccessTools.MethodDelegate<Action<Renderer, bool>>(set);
            var get = AccessTools.PropertyGetter(typeof(Renderer), "allowGPUDrivenRendering");
            if (get != null)
                getter = AccessTools.MethodDelegate<Func<Renderer, bool>>(get);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"[render] {e.GetType().Name}: {e.Message}");
        }
        if (setter == null)
            Plugin.Log.LogWarning(
                "[render] Renderer.allowGPUDrivenRendering is not there to set: head-locked overlays and the hidden own head stay in the resident drawer"
            );
        if (getter == null)
            Plugin.Log.LogWarning("[render] Renderer.allowGPUDrivenRendering is not there to read");
    }
}
