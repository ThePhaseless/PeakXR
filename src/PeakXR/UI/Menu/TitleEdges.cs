using System.Collections.Generic;
using PeakXR.UI.Common;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zorro.UI;

namespace PeakXR.UI.Menu;

/// <summary>
/// Thin soft dark edges that keep the title's main page readable straight over the bright beach, without a plate (#435).
/// The game's own shadows are too faint here: a world-space canvas blends into HDR light before the tonemap, where a
/// third off sunlit ground is still near white. The PEAK logo's blurred shadow gets denser and wider, the two studio
/// logos and the version text get a thin rim. <see cref="TitleMenuDepth"/> applies them, so with <c>UI.TitleOnBeach</c>
/// off there are none.
/// </summary>
internal sealed class TitleEdges
{
    // Canvas pixels; 1 is about 0.23 px of the rig's 1076 px eye.
    private const float LogoShadowAlpha = 0.6f;
    private const float LogoShadowPixels = 12f;
    private const float StudioEdgeAlpha = 0.8f;
    private const float StudioEdgePixels = 4f;

    // SDF units. Between TextHalo's two: its tight halo is too faint over this sky (1.6:1), and its wide one joins
    // these small digits into a dark bar.
    private const float VersionEdgeDilate = 0.3f;
    private const float VersionEdgeSoftness = 0.2f;

    private readonly List<Outline> outlines = new();
    private MainMenuMainPage done;
    private TMP_Text version;
    private Material versionHad;
    private Material versionHalo;

    public int Count => outlines.Count + (versionHalo != null ? 1 : 0);

    /// <summary>Edges the main page once; any other page, or the same one again, costs nothing.</summary>
    public void Apply(UIPage page)
    {
        if (page is not MainMenuMainPage main || main == done)
            return;
        Restore();
        done = main;
        // The game's blurred copy of the logo: four more copies round it.
        var shadow = main.transform.Find("Logo/Shadow");
        if (shadow != null)
            Edge(shadow, LogoShadowAlpha, LogoShadowPixels);
        var studios = main.transform.Find("BottomRight");
        if (studios != null)
            foreach (var image in studios.GetComponentsInChildren<Image>(true))
                Edge(image.transform, StudioEdgeAlpha, StudioEdgePixels);
        EdgeVersion(main.GetComponentInChildren<VersionString>(true));
    }

    /// <summary>Takes the edges off again; a material someone else gave the version text since is left as set.</summary>
    public void Restore()
    {
        foreach (var outline in outlines)
            if (outline != null)
                Object.Destroy(outline);
        outlines.Clear();
        if (version != null && version.fontSharedMaterial == versionHalo)
            version.fontSharedMaterial = versionHad;
        if (versionHalo != null)
            Object.Destroy(versionHalo);
        version = null;
        versionHad = null;
        versionHalo = null;
        done = null;
    }

    private void Edge(Transform target, float alpha, float pixels)
    {
        if (!target.TryGetComponent(out Image _))
            return;
        var outline = target.gameObject.AddComponent<Outline>();
        outline.useGraphicAlpha = false;
        outline.effectColor = new Color(0f, 0f, 0f, alpha);
        outline.effectDistance = new Vector2(pixels, pixels);
        outlines.Add(outline);
    }

    private void EdgeVersion(VersionString label)
    {
        if (label == null || !label.TryGetComponent(out TMP_Text text))
            return;
        var had = text.fontSharedMaterial;
        if (had == null)
            return;
        // Not TextHalo.Apply: this text has the game's SDF Shadow material, black at 0.2, and Apply leaves an
        // underlaid text alone.
        var halo = new Material(had) { name = had.name + " (PeakXR title edge)" };
        if (!TextHalo.Halo(halo, light: false, tight: true))
        {
            Object.Destroy(halo);
            return;
        }
        halo.SetFloat(ShaderUtilities.ID_UnderlayDilate, VersionEdgeDilate);
        halo.SetFloat(ShaderUtilities.ID_UnderlaySoftness, VersionEdgeSoftness);
        ShaderUtilities.UpdateShaderRatios(halo);
        version = text;
        versionHad = had;
        versionHalo = halo;
        // Set last, so TMP sizes the glyph quads for the edge.
        version.fontSharedMaterial = halo;
    }
}
