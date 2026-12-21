using PeakXR.Core;
using UnityEngine;

namespace PeakXR.UI.World;

/// <summary>
/// One even tint on the game's paper and wood panels while VR UI runs (<c>UI.EvenPaper</c>, issue #5). <c>Scouts/UI</c>
/// lays its paper, and UI_Wood its dark blotches, by screen pixel: in a headset each eye saw another patch, and both slid
/// over the panel as the head turned. A <c>_TexScale</c> past the last mip makes the GPU read the paper's mean, so the
/// average tint stays and only the grain goes. The paper texture itself stays bound: the infinite stamina bar takes its
/// rainbow's scale from that texture's size.
/// The game's own materials are changed, not copies: mask stencil and on-top copies made later inherit the values, those
/// made earlier are found by the walk, and a graphic draws its live material, so nothing is repainted. Canvases drawn
/// into a render texture (guidebook pages, the hero card) lose their grain in VR too.
/// </summary>
internal static class EvenPaper
{
    private const string PaperShader = "Scouts/UI";

    internal static readonly int TexScaleId = Shader.PropertyToID("_TexScale");
    internal static readonly int OverlayColorId = Shader.PropertyToID("_OverlayColor");
    private static readonly int OverlaySmoothstepId = Shader.PropertyToID("_OverlaySmoothstep");

    internal static bool IsPaper(Material m) =>
        m != null && m.shader != null && m.shader.name == PaperShader;

    /// <summary>Brings every loaded paper material to what the setting and VR ask for; a second call changes nothing.
    /// Walks every loaded material, so only on a change, never per frame.</summary>
    internal static void Refresh()
    {
        bool on = UIWorldRuntime.Ready && UIWorldFeature.Settings.EvenPaper.Value;
        foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            if (IsPaper(m) && EyePatterns.IsEven(m.GetFloat(TexScaleId)) != on)
                Set(m, on);
    }

    private static void Set(Material m, bool on)
    {
        float scale = m.GetFloat(TexScaleId);
        m.SetFloat(
            TexScaleId,
            on ? scale * EyePatterns.LastMipScale : scale / EyePatterns.LastMipScale
        );
        // Over 0 in both states, so on and off take the same branch.
        var overlay = m.GetColor(OverlayColorId);
        if (overlay.a <= 0f)
            return;
        // The blotches everywhere, at the share of the panel they covered.
        overlay.a = on ? overlay.a * EyePatterns.WoodCover : overlay.a / EyePatterns.WoodCover;
        m.SetColor(OverlayColorId, overlay);
        float shift = on ? -EyePatterns.BlotchShift : EyePatterns.BlotchShift;
        var edges = m.GetVector(OverlaySmoothstepId);
        edges.x += shift;
        edges.y += shift;
        m.SetVector(OverlaySmoothstepId, edges);
    }
}
