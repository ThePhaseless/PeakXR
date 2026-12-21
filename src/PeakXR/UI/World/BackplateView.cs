using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.World;

/// <summary>
/// The dark rounded plate behind a world-space menu (<c>UI.MenuBackplate</c>), with a soft rim like the game's own text
/// shadows and a corner that grows with the plate (Core <see cref="MenuBackplate.EdgeScale"/>): the first child of the canvas, so it
/// draws under everything, sized to the content still drawn after <see cref="BackdropStrip"/> (the game's hidden
/// panels and dimmers do not count) plus <see cref="MenuBackplate.MarginPixels"/>. Never a raycast target, so clicks
/// and the laser behave as before. Resized whenever <see cref="WorldCanvases"/> re-measures the menu (page change,
/// refill, and every 0.5 s, which catches an open dropdown list). A page a feature registered with
/// <see cref="CanvasRules.AddPlatelessPage"/> (the title's main page) gets none.
/// </summary>
internal static class BackplateView
{
    /// <summary>Graphics further than this off the canvas plane (title buttons brought to arm's reach) have left the
    /// panel and stay off its plate.</summary>
    private const float OffPlanePixels = 50f;

    private static Sprite sprite;
    private static Sprite softSprite;
    private static readonly Vector3[] corners = new Vector3[4];

    /// <summary>Whether <paramref name="g"/> is drawn on the panel and so sits on the plate.</summary>
    public static bool Counts(TrackedCanvas t, Graphic g) =>
        g != t.Plate
        && g.canvasRenderer.GetAlpha() * g.canvasRenderer.GetInheritedAlpha() > 0.01f
        && !PointerHitRule.MaskOnly(g)
        && Mathf.Abs(t.Rect.InverseTransformPoint(g.rectTransform.position).z) < OffPlanePixels;

    /// <summary>Fits the plate to <paramref name="min"/>..<paramref name="max"/> (canvas pixels about the pivot), or
    /// hides it when off, out of VR or nothing is drawn. Allocates only when the plate is first made.</summary>
    /// <param name="placed">The canvas stands where it will be drawn. False for the measure taken before a menu that
    /// just opened is placed: its old pose would misjudge the spread, so the last verdict holds (no one-frame blink).</param>
    public static void Apply(TrackedCanvas t, Vector2 min, Vector2 max, bool placed)
    {
        t.PlateContentMin = min;
        t.PlateContentMax = max;
        var cfg = UIWorldFeature.Settings;
        if (
            !VRSession.Active
            || !cfg.MenuBackplate.Value
            // Before the spread test, so a plateless page logs no "content spans" verdicts.
            || CanvasRules.Plateless(t.Pages != null ? t.Pages.currentPage : null)
            || !MenuBackplate.Fit(
                new System.Numerics.Vector2(min.x, min.y),
                new System.Numerics.Vector2(max.x, max.y),
                MenuBackplate.MarginPixels,
                out var center,
                out var size
            )
            || (placed ? Scattered(t, center, size) : t.PlateScattered)
            || CoveredByKeptPanel(t, min, max)
        )
        {
            if (t.Plate != null && t.Plate.gameObject.activeSelf)
                t.Plate.gameObject.SetActive(false);
            return;
        }
        if (t.Plate == null)
            t.Plate = Create(t);
        var go = t.Plate.gameObject;
        if (!go.activeSelf)
            go.SetActive(true);
        var rt = t.Plate.rectTransform;
        // Anchored at the canvas pivot, the canvas's local origin, which is what the measure is relative to.
        if (rt.anchorMin != t.Rect.pivot)
            rt.anchorMin = rt.anchorMax = t.Rect.pivot;
        // The soft rim lies outside the fitted core, its corner and width grown with the plate: the sprite's border
        // drawn 1/multiplier times larger.
        float edge = MenuBackplate.EdgeScale(size);
        t.PlateFringe = MenuBackplate.FeatherPixels * edge;
        if (!Mathf.Approximately(t.Plate.pixelsPerUnitMultiplier, 1f / edge))
            t.Plate.pixelsPerUnitMultiplier = 1f / edge;
        // Set only on a change: each write dirties the canvas.
        var at = new Vector2(center.X, center.Y);
        var span =
            new Vector2(size.X, size.Y) + new Vector2(2f * t.PlateFringe, 2f * t.PlateFringe);
        if (rt.anchoredPosition != at)
            rt.anchoredPosition = at;
        if (rt.sizeDelta != span)
            rt.sizeDelta = span;
        if (rt.GetSiblingIndex() != 0)
            rt.SetAsFirstSibling();
        SetAlpha(t, Alpha(t, cfg));
    }

    /// <summary>With <c>UI.MenuPanels</c> on, a game panel still drawn covers the content
    /// <paramref name="min"/>..<paramref name="max"/> (<see cref="MenuBackplate.CoveredByPanel"/>): the game's own
    /// backing shows, so the menu needs no plate.</summary>
    private static bool CoveredByKeptPanel(TrackedCanvas t, Vector2 min, Vector2 max)
    {
        if (!UIWorldFeature.Settings.MenuPanels.Value)
            return false;
        foreach (var g in t.KeptPanels)
        {
            // Null first: a panel destroyed with its page since the last scan. Inherited alpha: PEAK fades whole
            // windows through a parent CanvasGroup (BoardingPass.cs:146-147), as Counts does.
            if (
                g == null
                || !g.isActiveAndEnabled
                || g.canvasRenderer.GetAlpha() * g.canvasRenderer.GetInheritedAlpha() <= 0.01f
            )
                continue;
            g.rectTransform.GetWorldCorners(corners);
            Vector2 a = t.Rect.InverseTransformPoint(corners[0]);
            Vector2 b = t.Rect.InverseTransformPoint(corners[2]);
            if (
                MenuBackplate.CoveredByPanel(
                    min.N(),
                    max.N(),
                    Vector2.Min(a, b).N(),
                    Vector2.Max(a, b).N()
                )
            )
                return true;
        }
        return false;
    }

    /// <summary>The plate's opacity: the setting, or with <c>UI.MenuBackplateAdaptive</c> what
    /// <see cref="BackdropProbe"/> measured behind it (never above the setting).</summary>
    public static float Alpha(TrackedCanvas t, UIWorldSettings cfg) => Alpha(t.PlateAlpha, cfg);

    /// <summary>As <see cref="Alpha(TrackedCanvas, UIWorldSettings)"/> for any plate's measured
    /// <paramref name="plateAlpha"/> (negative: not measured yet).</summary>
    public static float Alpha(float plateAlpha, UIWorldSettings cfg)
    {
        var max = cfg.MenuBackplateOpacity.Value;
        return cfg.MenuBackplateAdaptive.Value && plateAlpha >= 0f
            ? Mathf.Min(plateAlpha, max)
            : max;
    }

    public static void SetAlpha(TrackedCanvas t, float alpha) => SetAlpha(t.Plate, alpha);

    /// <summary>Writes the plate colour only when it changed: each write dirties the canvas.</summary>
    public static void SetAlpha(Image plate, float alpha)
    {
        var c = MenuBackplate.Color;
        var color = new Color(c.X, c.Y, c.Z, alpha);
        if (plate != null && plate.color != color)
            plate.color = color;
    }

    /// <summary>The content is spread over more than <see cref="MenuBackplate.MaxSpanDegrees"/> of view: one plate
    /// around it would be the full-view 2D panel, so the canvas gets none. Only canvases another feature places
    /// (<see cref="CanvasKind.Custom"/>) can be; a menu PlaceMenu sizes is never. Logged when that changes.</summary>
    private static bool Scattered(
        TrackedCanvas t,
        System.Numerics.Vector2 center,
        System.Numerics.Vector2 size
    )
    {
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null)
            return false;
        float mpp = Mathf.Abs(t.Rect.lossyScale.x);
        var at = t.Rect.TransformPoint(new Vector3(center.X, center.Y, 0f));
        float distance = Vector3.Distance(at, rig.Head.position);
        t.PlateSpanDegrees = MenuBackplate.SpanDegrees(
            Mathf.Max(size.X, size.Y) * mpp,
            Mathf.Max(distance, 1e-3f)
        );
        // A menu PlaceMenu sizes is held to UI.MenuWidth (67 deg by default, about 69 with the margin), so it is
        // never scattered: judged from the live head, a menu pulled to a wall flickered across the 70 deg line.
        bool scattered =
            t.Kind != CanvasKind.Menu
            && MenuBackplate.Scattered(size.X * mpp, size.Y * mpp, distance);
        if (scattered != t.PlateScattered)
        {
            t.PlateScattered = scattered;
            Plugin.Log.LogInfo(
                $"[ui.world] canvas '{t.Canvas.name}': content spans {t.PlateSpanDegrees:0} deg, menu backplate "
                    + (scattered ? "skipped" : "back")
            );
        }
        return scattered;
    }

    public static void Remove(TrackedCanvas t)
    {
        if (t.Plate != null)
            Object.Destroy(t.Plate.gameObject);
        t.Plate = null;
    }

    private static Image Create(TrackedCanvas t)
    {
        var go = new GameObject(
            "PeakXR_MenuBackplate",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(LayoutElement)
        );
        go.layer = t.Canvas.gameObject.layer;
        go.GetComponent<LayoutElement>().ignoreLayout = true;
        var rt = (RectTransform)go.transform;
        rt.SetParent(t.Rect, false);
        rt.pivot = new Vector2(0.5f, 0.5f);
        var image = go.GetComponent<Image>();
        image.sprite = SoftPlateSprite();
        image.type = Image.Type.Sliced;
        image.raycastTarget = false;
        // The title crops its canvas to the screen rect (TitleMenuDepth.Crop): clipped there, its plate's rounded
        // corners and rim were cut back to a hard 16:9 rectangle.
        image.maskable = false;
        // The setter only redoes the stencil: a crop already on the canvas registered the plate at SetParent.
        image.RecalculateClipping();
        Plugin.Log.LogInfo($"[ui.world] canvas '{t.Canvas.name}': menu backplate added");
        return image;
    }

    /// <summary>The menu plate's shape (Core <see cref="MenuBackplate.PlateAlpha"/>): an opaque rounded core inside a
    /// soft rim, the way the game backs floating text with its rounded <c>Shadow</c> fills. 9-sliced, so any plate
    /// size keeps the same corner and rim, which <see cref="Apply"/> scales with the plate.</summary>
    internal static Sprite SoftPlateSprite()
    {
        if (softSprite != null)
            return softSprite;
        const float r = MenuBackplate.CornerPixels;
        const float f = MenuBackplate.FeatherPixels;
        const int border = (int)(r + f);
        const int size = 2 * border + 16;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "PeakXR_MenuBackplateSoft",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
        };
        var pixels = new Color32[size * size];
        var extent = new System.Numerics.Vector2(size, size);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float a = MenuBackplate.PlateAlpha(
                new System.Numerics.Vector2(x + 0.5f, y + 0.5f),
                extent,
                r,
                f
            );
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        softSprite = UnityEngine.Sprite.Create(
            tex,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(border, border, border, border)
        );
        softSprite.hideFlags = HideFlags.DontSave;
        return softSprite;
    }

    /// <summary>A white rounded square, 9-sliced so any plate size keeps the same corner radius: the hard-edged plate
    /// for parts sized to their own edge (HUD and panel plates without a game sprite, button labels, keys).</summary>
    internal static Sprite PlateSprite()
    {
        if (sprite != null)
            return sprite;
        const int r = (int)MenuBackplate.CornerPixels;
        const int size = 2 * r + 16;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "PeakXR_MenuBackplate",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave,
        };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            // Distance past the corner circle's centre, antialiased over one texel.
            float dx = Mathf.Max(0f, Mathf.Max(r - (x + 0.5f), x + 0.5f - (size - r)));
            float dy = Mathf.Max(0f, Mathf.Max(r - (y + 0.5f), y + 0.5f - (size - r)));
            float a = Mathf.Clamp01(r + 0.5f - Mathf.Sqrt(dx * dx + dy * dy));
            pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        sprite = UnityEngine.Sprite.Create(
            tex,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect,
            new Vector4(r, r, r, r)
        );
        sprite.hideFlags = HideFlags.DontSave;
        return sprite;
    }
}
