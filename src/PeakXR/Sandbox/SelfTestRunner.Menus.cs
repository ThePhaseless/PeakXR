using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>Menu legibility and lazy follow, from a tester's report on v0.1.1: "follows the head, but with a
/// terrible delay, and I think it's too small".</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Frame and wait slack on top of <see cref="LazyFollow.CatchUpBudget"/> in game.</summary>
    const float CatchUpSlack = 0.2f;

    /// <summary>Widest a pause page's plate may look, degrees (#433).</summary>
    const float MenuPlateDegrees = 65f;

    /// <summary>Smallest text a page may show, degrees: <see cref="ReadableText.MinDegrees"/> less vr.223's
    /// tolerance.</summary>
    const float LeastTextDegrees = ReadableText.MinDegrees - 0.05f;

    static readonly List<float> textDegrees = new();

    /// <summary>
    /// vr.248: the pause menu as drawn from the eye. Every page's plate looks under <see cref="MenuPlateDegrees"/>
    /// wide. The main page's text (em height) has a median of 1.30 to 1.42 degrees, its smallest at least 1.28; the
    /// accolades page, plain and with its first and last badge's popup open, shows no text under
    /// <see cref="LeastTextDegrees"/>. Texts the game's layout has no room for (the controls page, the player cards)
    /// are named in the note and must be no smaller than the game draws them. The settings page's text has the
    /// same floor. Then, with <c>UI.MenuFollow</c> LazyFollow, a scripted head sways +-10 degrees for 2 s (the
    /// menu must not move) and turns 60 degrees: the menu must be back in front within
    /// <see cref="LazyFollow.CatchUpBudget"/>.
    /// </summary>
    IEnumerator MenuFollowTextStep()
    {
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (gui == null || c == null || rig == null || rig.Head == null)
        {
            Fail("no GUIManager, character or rig");
            yield break;
        }
        // Hands low and pointing down, so the laser is off the menu.
        yield return HandsAside();
        c.input.pauseWasPressed = true;
        gui.UpdatePaused();
        yield return Until(
            () => GUIManager.InPauseMenu && FindAnyObjectByType<PauseMenuHandler>() != null,
            5f,
            "pause menu did not open"
        );
        if (!stepOk)
            yield break;
        var handler = FindAnyObjectByType<PauseMenuHandler>();
        var root = RootCanvasOf(handler);
        // Past the page's scale-in (ScaleOnEnable, 0.25 s) and the wall retest.
        yield return Wait(1f);
        var notes = new List<string>();
        var eye = rig.Head;
        string bad = JudgeText(root, eye, "main page", 1.28f, notes, out float median);
        if (median is < 1.30f or > 1.42f)
            bad ??= $"main page: median text {median:0.00} deg, not 1.30 to 1.42";
        bad ??= Shrunk(root, "main page", notes);

        handler.TransistionToPage<PauseMenuControlsPage>();
        yield return Wait(1f);
        bad ??= JudgeText(root, eye, "controls", LeastTextDegrees, notes, out _);
        bad ??= RebindSize(root);
        yield return ShotAt("vr-248-controls", CentreOf(root.transform));
        bad ??= Shrunk(root, "controls", notes);

        var accolades = handler.TransistionToPage<PauseMenuAccoladesPage>();
        yield return Wait(1f);
        bad ??= JudgeText(root, eye, "accolades", LeastTextDegrees, notes, out _);
        var badges = accolades.GetComponentInChildren<BadgeManager>();
        var (first, last) = OuterBadges(accolades);
        if (badges == null || first == null)
            bad ??= "accolades: no badge to open";
        else
        {
            var selected = badges.selectedBadge;
            try
            {
                foreach (var (badge, name) in new[] { (first, "first"), (last, "last") })
                {
                    badges.selectedBadge = badge;
                    // Past the popup's animation (0.33 s) and one slow re-measure (0.5 s).
                    yield return Wait(1f);
                    if (badges.selectedBadge != badge || !badges.badgePopup.activeInHierarchy)
                        bad ??= $"accolades: the {name} badge's popup did not stay open";
                    bad ??= JudgeText(
                        root,
                        eye,
                        $"accolades, {name} badge",
                        LeastTextDegrees,
                        notes,
                        out _
                    );
                    yield return ShotAt($"vr-248-badge-{name}", CentreOf(root.transform));
                }
            }
            finally
            {
                badges.selectedBadge = selected;
            }
        }

        handler.TransistionToPage<PauseMenuSettingsMenuPage>();
        yield return Wait(1f);
        bad ??= JudgeText(root, eye, "settings", LeastTextDegrees, notes, out _);

        if (UIWorldFeature.Settings.MenuFollow.Value != MenuFollowMode.LazyFollow)
            notes.Add("follow not checked: UI.MenuFollow is Fixed");
        else if (bad == null)
        {
            var home = VRInput.HeadPosition;
            var level = VRInput.HeadRotation;
            try
            {
                ScriptHead(home, level);
                yield return Wait(0.3f);
                if (!WorldCanvases.TryMenuCentre(root, out var start))
                {
                    Fail("the pause menu is not a placed menu");
                    yield break;
                }
                for (float t0 = Now, t = 0f; t < 2f; t = Now - t0)
                {
                    ScriptHead(home, Quaternion.Euler(0f, 10f * Mathf.Sin(t * 6f), 0f) * level);
                    yield return null;
                }
                WorldCanvases.TryMenuCentre(root, out var swayed);
                float drift = Vector3.Distance(start, swayed);
                if (drift > 0.01f)
                    bad = $"the menu moved {drift:0.000} m while the head swayed +-10 deg";

                ScriptHead(home, Quaternion.Euler(0f, 60f, 0f) * level);
                float turned = Now;
                yield return WaitFor(() => MenuOffHead(root, rig.Head) <= 3f, 3f);
                float latency = Now - turned;
                float off = MenuOffHead(root, rig.Head);
                notes.Add(
                    $"swayed +-10 deg: moved {drift:0.000} m; turned 60 deg: back in front in {latency:0.00} s "
                        + $"({off:0.0} deg off)"
                );
                if (bad == null && latency > LazyFollow.CatchUpBudget + CatchUpSlack)
                    bad =
                        $"the menu took {latency:0.00} s to follow a 60 deg turn "
                        + $"(budget {LazyFollow.CatchUpBudget:0.00} s; {off:0.0} deg off at the end)";
            }
            finally
            {
                ReleaseHead();
            }
        }
        if (bad != null)
            Fail(bad + "; " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>Degrees between the head's heading and the menu centre's, seen from the head; 180 when it is not
    /// placed.</summary>
    static float MenuOffHead(Canvas root, Transform head)
    {
        if (root == null || !WorldCanvases.TryMenuCentre(root, out var centre))
            return 180f;
        var to = centre - head.position;
        return Vector3.Angle(Flat(head.forward), Flat(to));
    }

    /// <summary>One page: em heights in degrees of the text on show under <paramref name="root"/>, as drawn from
    /// <paramref name="head"/>, and the plate's span. A note with the smallest, the median and the texts under
    /// <see cref="ReadableText.MinDegrees"/>; a failure when the plate spans <see cref="MenuPlateDegrees"/> or a text
    /// is under <paramref name="least"/>, unless it sits where the game's layout has no room (the controls page and the
    /// player cards).</summary>
    static string JudgeText(
        Canvas root,
        Transform head,
        string page,
        float least,
        List<string> notes,
        out float median
    )
    {
        median = 0f;
        var t = root != null ? TrackedOf(root) : null;
        if (t == null)
            return "no pause menu canvas";
        textDegrees.Clear();
        string bad = null;
        var smallest = (Degrees: float.MaxValue, Name: "");
        var worst = smallest;
        var under = new Dictionary<string, float>(System.StringComparer.Ordinal);
        foreach (var text in root.GetComponentsInChildren<TMPro.TMP_Text>())
        {
            var cr = text.canvasRenderer;
            // Only what is drawn, as vr.223 reads the settings.
            if (
                !text.isActiveAndEnabled
                || string.IsNullOrWhiteSpace(text.text)
                || text.color.a * cr.GetAlpha() * cr.GetInheritedAlpha() < 0.1f
                || cr.cull
                || text.textInfo == null
                || text.textInfo.characterCount == 0
                || text.rectTransform.rect.width * text.rectTransform.rect.height < 1f
                // The letter an icon shows until the game has loaded its sprite: a picture, not text to read.
                || text.GetComponentInParent<UI.Common.LookIcon>() != null
            )
                continue;
            float deg = ReadableText.Degrees(
                text.fontSize * text.transform.lossyScale.y,
                Vector3.Distance(head.position, CentreOf(text.transform))
            );
            textDegrees.Add(deg);
            if (deg < smallest.Degrees)
                smallest = (deg, text.text);
            if (
                deg < ReadableText.MinDegrees
                && (!under.TryGetValue(text.text, out float seen) || deg < seen)
            )
                under[text.text] = deg;
            bool cramped =
                text.GetComponentInParent<PauseMenuControlsPage>() != null
                || text.GetComponentInParent<AudioLevelSlider>() != null;
            if (!cramped && deg < worst.Degrees)
                worst = (deg, text.text);
        }
        if (textDegrees.Count == 0)
            return $"{page}: no visible text";
        textDegrees.Sort();
        median = textDegrees[textDegrees.Count / 2];

        // From the content's bounds: with the game's own panel behind a page (UI.MenuPanels) it has no plate.
        var lo = t.PlateContentMin;
        var hi = t.PlateContentMax;
        float pixels = Mathf.Max(hi.x - lo.x, hi.y - lo.y) + 2f * MenuBackplate.MarginPixels;
        float span = MenuBackplate.SpanDegrees(
            pixels * Mathf.Abs(t.Rect.lossyScale.x),
            Vector3.Distance(head.position, t.Rect.TransformPoint((lo + hi) * 0.5f))
        );
        var line =
            $"{page}: plate {span:0.0} deg, text em smallest {smallest.Degrees:0.00} deg ('{smallest.Name}'), "
            + $"median {median:0.00} deg of {textDegrees.Count}";
        if (under.Count > 0)
        {
            var parts = new List<string>();
            foreach (var pair in under)
                parts.Add($"'{pair.Key}' {pair.Value:0.00}");
            line += $", under {ReadableText.MinDegrees}: {string.Join(", ", parts)}";
        }
        notes.Add(line);
        if (span >= MenuPlateDegrees)
            bad = $"{page}: the plate spans {span:0.0} deg, not under {MenuPlateDegrees:0}";
        else if (worst.Degrees < least)
            bad = $"{page}: '{worst.Name}' text is {worst.Degrees:0.00} deg tall < {least:0.00}";
        return bad;
    }

    /// <summary>The controls page's REBIND captions keep at least the game's own 20 px (PauseMenu scene data): the
    /// floor must never shrink a text it has no room for.</summary>
    static string RebindSize(Canvas root)
    {
        foreach (var row in root.GetComponentsInChildren<PauseMenuRebindButton>())
        foreach (var text in row.GetComponentsInChildren<TMPro.TMP_Text>())
            if (text.name == "Rebind" && text.fontSize < 19.5f)
                return $"controls: '{text.text}' is {text.fontSize:0.0} px, under the game's 20";
        return null;
    }

    /// <summary>Every text of the page as drawn is at least as large as the game draws it: each is read, the floor is
    /// taken off and each is read again. The next measure of the menu grows them back.</summary>
    static string Shrunk(Canvas root, string page, List<string> notes)
    {
        var t = root != null ? TrackedOf(root) : null;
        if (t == null)
            return "no pause menu canvas";
        var drawn = new List<(TMPro.TMP_Text Text, float Size)>();
        foreach (var text in root.GetComponentsInChildren<TMPro.TMP_Text>())
            if (t.TextOriginals.ContainsKey(text) && !string.IsNullOrWhiteSpace(text.text))
                drawn.Add((text, text.fontSize));
        if (drawn.Count == 0)
            return $"{page}: the text floor has touched no text";
        MenuTextFloor.Restore(t);
        string bad = null;
        foreach (var (text, size) in drawn)
        {
            text.ForceMeshUpdate();
            // The auto-size stops within a fraction of a pixel.
            if (size < text.fontSize - 0.5f)
                bad ??=
                    $"{page}: '{text.text}' is {size:0.0} px, under the game's {text.fontSize:0.0}";
        }
        notes.Add($"{page}: {drawn.Count} texts compared with the game's own size");
        return bad;
    }

    /// <summary>The leftmost and rightmost badges on show: their popups reach farthest out.</summary>
    static (BadgeUI First, BadgeUI Last) OuterBadges(Component page)
    {
        BadgeUI first = null,
            last = null;
        float left = float.MaxValue,
            right = float.MinValue;
        foreach (var badge in page.GetComponentsInChildren<BadgeUI>())
        {
            if (badge.data == null)
                continue;
            float x = page.transform.InverseTransformPoint(badge.transform.position).x;
            if (x < left)
                (left, first) = (x, badge);
            if (x > right)
                (right, last) = (x, badge);
        }
        return (first, last);
    }

    /// <summary>
    /// vr.222: <see cref="BackplateCheck"/> at the default <c>UI.MenuWidth</c> and <c>UI.MenuDistance</c>, the main page's
    /// plate under <see cref="MenuPlateDegrees"/>; then the player's own settings: a width of 1.6 m applies to the open
    /// menu, a distance of 2.4 m the next time it opens, and with both back the plate has its first span again. Each span
    /// must be what the page's pixels give at those settings. The settings page has no menu plate, only its own, which is
    /// opaque, and stays under the same width at each of them.
    /// </summary>
    IEnumerator MenuSizeCheck() => PanelsOff(MenuSizeBody());

    IEnumerator MenuSizeBody()
    {
        var cfg = UIWorldFeature.Settings;
        float width = cfg.MenuWidth.Value,
            distance = cfg.MenuDistance.Value;
        float baseWidth = (float)cfg.MenuWidth.DefaultValue,
            baseDistance = (float)cfg.MenuDistance.DefaultValue;
        try
        {
            cfg.MenuWidth.Value = baseWidth;
            cfg.MenuDistance.Value = baseDistance;
            yield return BackplateCheck();
            if (!stepOk || stepSkip != null)
                yield break;
            var notes = new List<string> { stepNote };
            var fails = new List<string>();
            var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
            string sizes = $"{baseWidth:0.0} m wide at {baseDistance:0.0} m";
            Add(JudgeSpan(root, $"main page, {sizes}", baseWidth, baseDistance, notes));
            yield return SettingsSpan(sizes, fails, notes);

            cfg.MenuWidth.Value = 1.6f;
            yield return Wait(1.5f);
            Add(JudgeSpan(root, "width set to 1.6 m", 1.6f, baseDistance, notes));
            yield return SettingsSpan("width set to 1.6 m", fails, notes);
            cfg.MenuWidth.Value = baseWidth;

            foreach (float metres in new[] { 2.4f, baseDistance })
            {
                ClosePause();
                // Seen closed by the placement too: closed and opened within one frame, it stays where it was.
                yield return Until(
                    () => !GUIManager.InPauseMenu && TrackedOf(root) is not { WasOpen: true },
                    3f,
                    "pause menu did not close"
                );
                if (!stepOk)
                    yield break;
                cfg.MenuDistance.Value = metres;
                yield return OpenPauseMenu();
                if (!stepOk)
                    yield break;
                root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
                yield return Until(
                    () => TrackedOf(root) is { Settled: true, Retest: false },
                    3f,
                    "the reopened menu did not settle"
                );
                yield return Wait(0.6f);
                Add(JudgeSpan(root, $"reopened at {metres:0.0} m", baseWidth, metres, notes));
                yield return SettingsSpan($"reopened at {metres:0.0} m", fails, notes);
            }
            Conclude(fails, notes);

            void Add(string bad)
            {
                if (bad != null)
                    fails.Add(bad);
            }
        }
        finally
        {
            cfg.MenuWidth.Value = width;
            cfg.MenuDistance.Value = distance;
        }
    }

    /// <summary>From the pause menu's main page to the settings and back: no menu plate behind them, and the window under
    /// <see cref="MenuPlateDegrees"/> wide.</summary>
    static IEnumerator SettingsSpan(string what, List<string> fails, List<string> notes)
    {
        var handler = FindAnyObjectByType<PauseMenuHandler>();
        var page = handler.TransistionToPage<PauseMenuSettingsMenuPage>();
        // Past the page's settle and one slow re-measure (0.5 s).
        yield return Wait(1.2f);
        var menu = page != null ? page.sharedSettingsMenu : null;
        if (SettingsWindow.On(menu) is not { } window)
            fails.Add($"{what}: the settings window is not on show");
        else
        {
            if (
                WorldCanvases.TryBackplate(
                    RootCanvasOf(handler),
                    out _,
                    out _,
                    out _,
                    out _,
                    out _,
                    out _
                )
            )
                fails.Add($"{what}: the settings page has a menu plate");
            var corners = new Vector3[4];
            window.Plate.rectTransform.GetWorldCorners(corners);
            var eye = VRRig.Instance.Head.position;
            float span = Vector3.Angle(
                (corners[0] + corners[1]) / 2f - eye,
                (corners[2] + corners[3]) / 2f - eye
            );
            notes.Add($"{what}: settings {span:0.0} deg wide");
            if (span >= MenuPlateDegrees)
                fails.Add(
                    $"{what}: the settings span {span:0.0} deg, not under {MenuPlateDegrees:0}"
                );
        }
        handler.TransistionToPage<PauseMenuMainPage>();
        yield return Wait(1.2f);
    }

    /// <summary>The menu plate looks as wide as its pixels do on a menu <paramref name="width"/> metres wide,
    /// <paramref name="distance"/> away (within 1.5 degrees; a wall that pulls the menu in keeps its angles), and under
    /// <see cref="MenuPlateDegrees"/>.</summary>
    static string JudgeSpan(
        Canvas root,
        string what,
        float width,
        float distance,
        List<string> notes
    )
    {
        var t = root != null ? TrackedOf(root) : null;
        if (
            t == null
            || !WorldCanvases.TryBackplate(
                root,
                out var plate,
                out _,
                out _,
                out _,
                out _,
                out float span
            )
        )
            return $"{what}: no menu backplate shown";
        float metres =
            Mathf.Max(plate.width, plate.height)
            * PanelMath.MenuMetersPerPixel(t.ContentSize.x, t.ContentSize.y, width, distance);
        float expected = MenuBackplate.SpanDegrees(metres, distance);
        notes.Add($"{what}: plate {span:0.0} deg of {expected:0.0} expected");
        return Mathf.Abs(span - expected) > 1.5f
                ? $"{what}: the plate spans {span:0.0} deg, not {expected:0.0}"
            : span >= MenuPlateDegrees
                ? $"{what}: the plate spans {span:0.0} deg, not under {MenuPlateDegrees:0}"
            : null;
    }
}
