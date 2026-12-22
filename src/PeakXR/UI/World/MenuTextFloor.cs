using System.Collections.Generic;
using PeakXR.Core;
using TMPro;
using UnityEngine;

namespace PeakXR.UI.World;

/// <summary>A text's own size and margins, before <see cref="MenuTextFloor"/>.</summary>
internal readonly struct TextOriginal(float size, Vector4 margin)
{
    public readonly float Size = size;
    public readonly Vector4 Margin = margin;
}

/// <summary>The badge popup's panel and its own place and scale, before <see cref="MenuTextFloor"/>.</summary>
internal sealed class PopupOriginal
{
    public RectTransform Panel;
    public Vector3 Scale;
    public Vector2 Pivot,
        Position;
}

/// <summary>
/// Brings the pause menu's text up to <see cref="ReadableText.MinDegrees"/> where it is drawn. A page as wide as
/// <c>UI.MenuWidth</c> draws the game's 24 px text at about a degree, and no menu width both fits the view and keeps
/// that readable, so the text grows inside the game's own layout: a caption stretched across its button takes the
/// button's whole width and a full line's height, any other auto-sized text grows as far as its own box holds one line
/// (REBIND and the player cards' buttons end under the floor there), a fixed-size text is set to the floor, and the
/// badge popup grows as a whole.
/// <para>
/// Serves the main page (A/PauseMenuMainPage.cs:11), the controls page (A/PauseMenuControlsPage.cs:10) and the
/// accolades page (A/PauseMenuAccoladesPage.cs:6). The settings page is not touched: the settings menu lays out its own
/// text. Every size starts from the game's, so a page that needs less later gets it back, and
/// <see cref="Restore"/> leaves flat play as it was.
/// </para>
/// </summary>
internal static class MenuTextFloor
{
    /// <summary>Kept clear of a button's ends by a widened caption, canvas pixels both sides together.</summary>
    private const float ParentInset = 10f;

    /// <summary>Smallest change worth a text rebuild: the drawn pose carries float noise while the menu follows the
    /// head.</summary>
    private const float SizeStep = 0.1f;

    /// <summary>Smallest size the badge popup's texts take (its description; the title is 28 px).</summary>
    private const float PopupTextPixels = 22f;

    /// <summary>Lower edge of the grown badge popup over the centre of its badge (a 70 px cell): growing about its
    /// middle, 120 px up, the panel would cover the badge.</summary>
    private const float PopupBottomPixels = 40f;

    private static readonly List<TMP_Text> texts = new();
    private static readonly List<TMP_Text> dead = new();

    /// <param name="t">A menu canvas measured this frame.</param>
    /// <param name="pixel">Metres per canvas pixel as drawn.</param>
    /// <param name="distance">Metres from the eye point the menu was placed for to its content's centre. Not the
    /// head's own distance: leaning in changes nothing.</param>
    public static void Apply(TrackedCanvas t, float pixel, float distance)
    {
        var page = t.Pages != null ? t.Pages.currentPage : null;
        if (page is not (PauseMenuMainPage or PauseMenuControlsPage or PauseMenuAccoladesPage))
            return;
        Prune(t);
        var span = t.ContentSize * pixel;
        // For what is not shown yet (the quit confirm, a badge popup), the farthest place it can open at.
        float far = ReadableText.FloorPixels(
            VRTabColumn.FarDistance(distance, span.x, span.y),
            pixel
        );
        var popup = page is PauseMenuAccoladesPage ? GrowPopup(t, page, far) : null;
        page.GetComponentsInChildren(true, texts);
        foreach (var text in texts)
        {
            var rect = text.rectTransform;
            // Not laid out yet, or grown with the popup.
            if (
                text.font == null
                || rect.rect.height < 1f
                || (popup != null && rect.IsChildOf(popup))
            )
                continue;
            float target = far;
            if (text.isActiveAndEnabled)
            {
                Vector2 at = t.Rect.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
                float off = (at - t.ContentCenter).magnitude * pixel;
                target = ReadableText.FloorPixels(
                    Mathf.Sqrt(distance * distance + off * off),
                    pixel
                );
            }
            float scale = WorldCanvases.ScaleInCanvas(rect, t.Rect);
            if (scale > 1e-3f)
                Grow(t, text, target / scale);
        }
        texts.Clear();
    }

    /// <summary>Puts every text and the badge popup back to the game's own size.</summary>
    public static void Restore(TrackedCanvas t)
    {
        foreach (var pair in t.TextOriginals)
            if (pair.Key != null)
                Set(pair.Key, pair.Value.Size, pair.Value.Margin, 0f);
        t.TextOriginals.Clear();
        if (t.Popup != null && t.Popup.Panel != null)
        {
            t.Popup.Panel.pivot = t.Popup.Pivot;
            t.Popup.Panel.anchoredPosition = t.Popup.Position;
            t.Popup.Panel.localScale = t.Popup.Scale;
        }
        t.Popup = null;
    }

    private static void Grow(TrackedCanvas t, TMP_Text text, float target)
    {
        if (!t.TextOriginals.TryGetValue(text, out var own))
        {
            own = new TextOriginal(
                text.enableAutoSizing ? text.fontSizeMax : text.fontSize,
                text.margin
            );
            t.TextOriginals.Add(text, own);
        }
        float size = Mathf.Max(own.Size, target);
        var margin = own.Margin;
        if (text.enableAutoSizing && size > own.Size)
        {
            var rect = text.rectTransform;
            var face = text.font.faceInfo;
            float line = (face.ascentLine - face.descentLine) * face.scale / face.pointSize;
            if (
                rect.anchorMin.x == 0f
                && rect.anchorMax.x == 1f
                && rect.parent is RectTransform parent
            )
            {
                // A pixel over the line's height, so rounding in the auto-size never drops it under the target.
                float y = ReadableText.MarginCut(
                    rect.rect.height - margin.y - margin.w,
                    size * line + 1f
                );
                float x = ReadableText.MarginCut(
                    rect.rect.width - margin.x - margin.z,
                    parent.rect.width - ParentInset
                );
                margin -= new Vector4(x, y, x, y);
            }
            else
                // Capped: the game's layout widens a button to its caption's width at the largest size.
                size = ReadableText.FitLine(own.Size, target, rect.rect.height, line);
        }
        Set(text, size, margin, SizeStep);
    }

    /// <summary>Writes the size and margins that differ from the text's by more than <paramref name="step"/>: each
    /// write rebuilds the text.</summary>
    private static void Set(TMP_Text text, float size, Vector4 margin, float step)
    {
        if (!text.enableAutoSizing)
        {
            if (Mathf.Abs(text.fontSize - size) > step)
                text.fontSize = size;
        }
        else if (Mathf.Abs(text.fontSizeMax - size) > step)
            text.fontSizeMax = size;
        if ((text.margin - margin).sqrMagnitude > step * step)
            text.margin = margin;
    }

    /// <summary>
    /// Scales the badge popup's panel (A/BadgeManager.cs:9, over the hovered badge :107) so its smallest text meets the
    /// floor at the page's far corner: one size, whichever badge it opens on. The panel, not the popup's root: the
    /// root's scale belongs to the game's animation. Returns the panel, null when the page has none.
    /// </summary>
    private static RectTransform GrowPopup(TrackedCanvas t, Component page, float target)
    {
        if (t.Popup == null || t.Popup.Panel == null)
        {
            var badges = page.GetComponentInChildren<BadgeManager>(true);
            var panel =
                badges != null && badges.badgePopupName != null
                    ? badges.badgePopupName.transform.parent as RectTransform
                    : null;
            if (panel == null)
                return null;
            t.Popup = new PopupOriginal
            {
                Panel = panel,
                Scale = panel.localScale,
                Pivot = panel.pivot,
                Position = panel.anchoredPosition,
            };
        }
        var own = t.Popup;
        float around = WorldCanvases.ScaleInCanvas(own.Panel.parent, t.Rect);
        float size = PopupTextPixels * own.Scale.y * around;
        float grow = size > 1e-3f ? Mathf.Max(1f, target / size) : 1f;
        bool grown = grow > 1f;
        own.Panel.pivot = grown ? new Vector2(own.Pivot.x, 0f) : own.Pivot;
        own.Panel.anchoredPosition = grown
            ? new Vector2(own.Position.x, PopupBottomPixels)
            : own.Position;
        own.Panel.localScale = own.Scale * grow;
        return own.Panel;
    }

    /// <summary>Drops texts destroyed with their page or player card.</summary>
    private static void Prune(TrackedCanvas t)
    {
        foreach (var pair in t.TextOriginals)
            if (pair.Key == null)
                dead.Add(pair.Key);
        foreach (var text in dead)
            t.TextOriginals.Remove(text);
        dead.Clear();
    }
}
