using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Zorro.UI;

namespace PeakXR.UI.Menu;

/// <summary>
/// Keeps the title's main page readable straight over the bright beach, without a plate (#435). The game's own shadows
/// are too faint here: a world-space canvas blends into HDR light before the tonemap, where a third off sunlit ground is
/// still near white. The PEAK logo's blurred shadow gets denser and wider. The version text and the two studio logos,
/// thin white strokes on near-white, take a dark ink instead: a dark edge round them doubled their lines.
/// <see cref="TitleMenuDepth"/> applies this, so with <c>UI.TitleOnBeach</c> off it is all left as the game has it.
/// </summary>
internal sealed class TitleEdges
{
    // Canvas pixels; 1 is about 0.23 px of the rig's 1076 px eye.
    private const float LogoShadowAlpha = 0.6f;
    private const float LogoShadowPixels = 12f;

    // The game dims a studio button to under half until it is pointed at; a light beach swallows that. Under 1, so
    // pointing at one still shows.
    private const float StudioRestAlpha = 0.8f;

    // The dark brown of the signpost's lettering.
    private static readonly Color Ink = new(0.16f, 0.1f, 0.08f);

    private readonly List<(Graphic Graphic, Color Had)> inked = new();
    private readonly List<(Button Button, ColorBlock Had)> woken = new();
    private Outline logoEdge;
    private MainMenuMainPage done;

    public int Count => inked.Count + (logoEdge != null ? 1 : 0);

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
            EdgeLogo(shadow);
        var studios = main.transform.Find("BottomRight");
        if (studios != null)
            foreach (var image in studios.GetComponentsInChildren<Image>(true))
            {
                Darken(image);
                var button = image.GetComponentInParent<Button>(true);
                if (button != null)
                    Wake(button);
            }
        var label = main.GetComponentInChildren<VersionString>(true);
        if (label != null && label.TryGetComponent(out Graphic text))
            Darken(text);
    }

    /// <summary>Puts the page back as the game has it; a colour someone else set since is left alone.</summary>
    public void Restore()
    {
        if (logoEdge != null)
            Object.Destroy(logoEdge);
        logoEdge = null;
        foreach (var (graphic, had) in inked)
            if (graphic != null && graphic.color == Ink)
                graphic.color = had;
        inked.Clear();
        foreach (var (button, had) in woken)
            if (button != null)
                button.colors = had;
        woken.Clear();
        done = null;
    }

    private void Darken(Graphic graphic)
    {
        inked.Add((graphic, graphic.color));
        graphic.color = Ink;
    }

    private void Wake(Button button)
    {
        var colors = button.colors;
        woken.Add((button, colors));
        colors.normalColor = new Color(1f, 1f, 1f, StudioRestAlpha);
        colors.selectedColor = colors.normalColor;
        colors.highlightedColor = Color.white;
        button.colors = colors;
    }

    private void EdgeLogo(Transform shadow)
    {
        if (!shadow.TryGetComponent(out Image _))
            return;
        logoEdge = shadow.gameObject.AddComponent<Outline>();
        logoEdge.useGraphicAlpha = false;
        logoEdge.effectColor = new Color(0f, 0f, 0f, LogoShadowAlpha);
        logoEdge.effectDistance = new Vector2(LogoShadowPixels, LogoShadowPixels);
    }
}
