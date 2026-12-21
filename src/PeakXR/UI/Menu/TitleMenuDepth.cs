using System.Collections.Generic;
using System.Text;
using PeakXR.Core;
using PeakXR.UI.Common;
using UnityEngine;
using UnityEngine.UI;
using Zorro.Core;
using Zorro.UI;
using Zorro.UI.Modal;

namespace PeakXR.UI.Menu;

/// <summary>
/// Gives the converted title canvas depth, using only what the game shows at runtime:
/// <list type="bullet">
/// <item>Each direct child of the current <see cref="UIPage"/> (MainMenuPageHandler, A/MainMenuPageHandler.cs:14) that
/// holds a <see cref="Selectable"/> and is hand-sized (<see cref="TitleLayout.IsHandSized"/>) slides along its sight
/// line to arm's reach and turns to face the eye: the signpost and the studio logos come to hand, the logo, timer and
/// credits stay out in the scene, and big pages (settings) stay a reading panel.</item>
/// <item>No flat-screen backdrop on any page: ui.world's BackdropStrip hides the backings (registered through
/// <see cref="PeakXR.UI.World.CanvasRules.AddCustomMenu"/>) and, with <c>UI.MenuPanels</c> off, outlines the text; the
/// main page also goes without ui.world's menu plate (<see cref="PeakXR.UI.World.CanvasRules.AddPlatelessPage"/>,
/// #435); <see cref="TitleSilhouettes"/> hides the logo's black reveal copy, which the strip keeps as art.</item>
/// <item>With no plate behind them, the PEAK logo gets a denser shadow, the studio logos and version text a dark ink
/// (<see cref="TitleEdges"/>, #435).</item>
/// <item>On one screen (no group brought to hand) the canvas Animator plays the game's own intro (TitleIn slides
/// <c>MainPage/Menu</c> up from below the screen edge), cropped to the canvas as a monitor's edge crops it. With groups
/// at hand it is run to the end of each non-looping state, and the canvas fades in at its final spot instead; pages
/// fade in when they switch.</item>
/// <item>A fingertip press on a near button clicks it through ui.world's shared <see cref="PeakXR.UI.World.MenuPoke"/>,
/// next to the laser.</item>
/// </list>
/// Anything not found leaves that part as the plain floating panel. Everything is undone when VR stops.
/// </summary>
internal sealed class TitleMenuDepth
{
    private const float FadeSeconds = 0.35f;
    private const float RescanSeconds = 2f;
    private const float ModalAlpha = 0.2f;

    private sealed class Group
    {
        public RectTransform Rect;
        public Vector3 BasePosition,
            BaseScale,
            AppliedPosition,
            AppliedScale;
        public Quaternion BaseRotation,
            AppliedRotation;

        /// <summary>0 for a group brought to hand; otherwise a text group left on the panel, scaled by this
        /// about its pivot to stay readable from the eye.</summary>
        public float Grow;
    }

    // Most a text group on the panel may grow: past this it would cover the scene it sits in.
    private const float MaxTextGrowth = 3f;

    private readonly List<Group> groups = new();
    private readonly List<Selectable> buttons = new();
    private readonly TitleSilhouettes silhouettes = new();
    private readonly TitleEdges edges = new();
    private readonly List<Graphic> graphics = new();
    private readonly List<Selectable> selectables = new();
    private readonly List<TMPro.TMP_Text> texts = new();
    private readonly float[] textHeights = new float[32];
    private readonly Vector3[] corners = new Vector3[4];
    private readonly StringBuilder log = new();

    // The page's top-level groups as last scanned, so the log line is built only when they change.
    private readonly List<(RectTransform Rect, bool Near, float W, float H, float Grow)> scanned =
        new();
    private int lastScanSig;

    private Canvas canvas;
    private RectTransform canvasRect;
    private UIPageHandler pages;
    private UIPage page;
    private Animator intro;
    private RectMask2D crop;
    private CanvasGroup fade;
    private bool ownFade;
    private float fadeStart;
    private float nextScan;
    private int introState;
    private int acquiredFrame;
    private string lastLog;

    /// <summary>Button groups brought to reach on the current page, for the self-test.</summary>
    public int NearGroups { get; private set; }

    /// <summary>Closest interactable near button to <paramref name="eye"/> in metres, or infinity.</summary>
    public float NearestButton(Vector3 eye)
    {
        var best = float.PositiveInfinity;
        foreach (var b in buttons)
            if (b != null && b.isActiveAndEnabled)
                best = Mathf.Min(best, Vector3.Distance(eye, b.transform.position));
        return best;
    }

    /// <summary>Called every frame from the title placement, before ui.world moves the canvas, with the stage's
    /// eye point: works on the pose the canvas had last frame, so a canvas gliding after the player trails it by one.</summary>
    /// <param name="oneScreen">Every group stays on the panel: the game's intro plays, cropped to the canvas.</param>
    public void Tick(Canvas target, Vector3 eye, float reach, bool oneScreen)
    {
        if (target != canvas)
        {
            Restore();
            Acquire(target);
            return;
        }
        if (
            canvas == null
            || Time.frameCount == acquiredFrame
            || Mathf.Abs(canvasRect.lossyScale.x) < 1e-6f
        )
            return;

        if (oneScreen)
            Crop();
        else
        {
            Uncrop();
            SkipIntro();
        }
        var current = pages != null ? pages.currentPage : null;
        if (current != page || Time.unscaledTime >= nextScan)
        {
            if (current != page)
                StartFade();
            page = current;
            Scan(eye);
        }
        ApplyGroups(eye, reach);
        UpdateFade();
    }

    /// <summary>Puts every moved group, hidden cover, title edge and the fade back as the game had them.</summary>
    public void Restore()
    {
        foreach (var g in groups)
            RestoreGroup(g);
        groups.Clear();
        NearGroups = 0;
        buttons.Clear();
        silhouettes.Restore();
        edges.Restore();
        Uncrop();
        if (ownFade && fade != null)
            Object.Destroy(fade);
        fade = null;
        ownFade = false;
        canvas = null;
        canvasRect = null;
        pages = null;
        page = null;
        intro = null;
        lastLog = null;
        lastScanSig = 0;
    }

    private void Acquire(Canvas target)
    {
        canvas = target;
        if (canvas == null)
            return;
        canvasRect = (RectTransform)canvas.transform;
        acquiredFrame = Time.frameCount;
        pages = canvas.GetComponentInParent<UIPageHandler>(true);
        if (pages == null)
            pages = canvas.GetComponentInChildren<UIPageHandler>(true);
        // MainMenuPageHandler.IntroAnimation (A/MainMenuPageHandler.cs:20) is the Animator on the canvas itself.
        intro = canvas.GetComponent<Animator>();
        introState = 0;
        // A root CanvasGroup the game owns is left alone: no fades then.
        ownFade = !canvas.TryGetComponent(out fade);
        if (ownFade)
            fade = canvas.gameObject.AddComponent<CanvasGroup>();
        page = null;
        nextScan = 0f;
        StartFade();
    }

    /// <summary>A world panel has no screen edge: the canvas rect stands in for it, so the intro's slide-in from
    /// below shows only inside the screen. A canvas that already masks itself is left alone.</summary>
    private void Crop()
    {
        if (crop == null && !canvas.TryGetComponent(out RectMask2D _))
            crop = canvas.gameObject.AddComponent<RectMask2D>();
    }

    private void Uncrop()
    {
        if (crop != null)
            Object.Destroy(crop);
        crop = null;
    }

    private void StartFade()
    {
        fadeStart = Time.unscaledTime;
        if (ownFade && fade != null)
            fade.alpha = 0f;
    }

    /// <summary>Runs the canvas Animator through any intro state it is in, so nothing slides in from beyond a
    /// screen edge that a world panel does not have; the fade plays at the final spot instead.</summary>
    private void SkipIntro()
    {
        if (intro == null || !intro.isActiveAndEnabled || intro.runtimeAnimatorController == null)
            return;
        for (int i = 0; i < 4; i++)
        {
            var info = intro.GetCurrentAnimatorStateInfo(0);
            if (!intro.IsInTransition(0) && (info.loop || info.normalizedTime >= 1f))
                return;
            if (info.fullPathHash != introState)
            {
                introState = info.fullPathHash;
                StartFade();
                Plugin.Log.LogInfo(
                    $"[ui.menu] title intro: ran '{intro.name}' Animator state {info.fullPathHash} ({info.length:0.00} s) to its end"
                );
            }
            intro.Update(info.length + 1f);
        }
    }

    private void UpdateFade()
    {
        if (!ownFade || fade == null)
            return;
        var modal = RetrievableResourceSingleton<Modal>.GetInstanceWithoutCreating();
        bool covered = modal != null && modal.Visible;
        // A modal (failed to connect, version) opens in front of the head: dim the title behind it and keep the
        // near buttons from catching the laser through it.
        var alpha = covered
            ? ModalAlpha
            : TitleLayout.Entrance(Time.unscaledTime - fadeStart, FadeSeconds);
        if (fade.alpha != alpha)
            fade.alpha = alpha;
        if (fade.blocksRaycasts == covered)
        {
            fade.blocksRaycasts = !covered;
            fade.interactable = !covered;
        }
    }

    // ---- what is on the page ----

    private void Scan(Vector3 eye)
    {
        nextScan = Time.unscaledTime + RescanSeconds;
        foreach (var g in groups)
            RestoreGroup(g);
        groups.Clear();
        NearGroups = 0;
        buttons.Clear();
        silhouettes.Apply(canvas);
        if (page == null || page.transform.parent == null)
        {
            lastScanSig = 0;
            Report("no UIPage on the title canvas: plain panel");
            return;
        }
        edges.Apply(page);

        scanned.Clear();
        int sig = page.GetInstanceID();
        var t = page.transform;
        var layout = t.GetComponent<LayoutGroup>() != null;
        for (int i = 0; i < t.childCount; i++)
        {
            if (t.GetChild(i) is not RectTransform child || !child.gameObject.activeInHierarchy)
                continue;
            child.GetComponentsInChildren(false, selectables);
            float w = 0f,
                h = 0f;
            bool near =
                selectables.Count > 0
                && !layout
                && Measure(child, out w, out h, out var center)
                && TitleLayout.IsHandSized(w, h, Vector3.Distance(eye, center));
            if (!near)
            {
                var grow = TextGrowth(child, eye);
                if (grow > 1.01f)
                    groups.Add(NewGroup(child, grow));
                scanned.Add((child, false, 0f, 0f, grow));
                sig = Mix(Mix(sig, child.GetInstanceID()), Mathf.RoundToInt(grow * 10f));
                continue;
            }
            groups.Add(NewGroup(child, 0f));
            NearGroups++;
            buttons.AddRange(selectables);
            scanned.Add((child, true, w, h, 0f));
            sig = Mix(Mix(sig, ~child.GetInstanceID()), Mathf.RoundToInt(w * 100f));
            sig = Mix(sig, Mathf.RoundToInt(h * 100f));
        }
        selectables.Clear();
        sig = Mix(Mix(Mix(sig, silhouettes.Hidden), edges.Count), ownFade ? 1 : 0);
        // Built only when the page changed: the 2 s rescan of an unchanged page allocates nothing.
        if (sig != lastScanSig)
        {
            lastScanSig = sig;
            Report(ScanLine());
        }
    }

    private static int Mix(int hash, int value) => unchecked(hash * 31 + value);

    private string ScanLine()
    {
        log.Clear();
        log.Append("[ui.menu] title page '").Append(page.name).Append("': near");
        foreach (var (rect, near, w, h, _) in scanned)
            if (near)
                log.Append(' ').Append(rect.name).Append($" ({w:0.00}x{h:0.00} m)");
        log.Append(" | on panel");
        foreach (var (rect, near, _, _, grow) in scanned)
        {
            if (near)
                continue;
            log.Append(' ').Append(rect.name);
            if (grow > 1.01f)
                log.Append($" (text x{grow:0.0})");
        }
        return log.Append(" | silhouettes hidden ")
            .Append(silhouettes.Hidden)
            .Append(", dark edges ")
            .Append(edges.Count)
            .Append(", fade ")
            .Append(ownFade ? "on" : "off (game CanvasGroup)")
            .ToString();
    }

    private static Group NewGroup(RectTransform child, float grow) =>
        new()
        {
            Rect = child,
            BasePosition = child.localPosition,
            BaseScale = child.localScale,
            BaseRotation = child.localRotation,
            AppliedPosition = child.localPosition,
            AppliedScale = child.localScale,
            AppliedRotation = child.localRotation,
            Grow = grow,
        };

    /// <summary>Scale that brings a small text group left out in the scene (the NEW ITEMS timer, the merch speech
    /// bubble) to <see cref="ReadableText.MinDegrees"/> from the eye, judged by its median font size; 1 for a
    /// reading panel (settings), the logo or a group without text.</summary>
    private float TextGrowth(RectTransform child, Vector3 eye)
    {
        child.GetComponentsInChildren(false, texts);
        int count = 0;
        var center = Vector3.zero;
        foreach (var text in texts)
        {
            if (!text.isActiveAndEnabled || count == textHeights.Length)
                continue;
            textHeights[count++] = text.fontSize * Mathf.Abs(text.transform.lossyScale.y);
            center += text.transform.position;
        }
        texts.Clear();
        if (count == 0 || !Measure(child, out var w, out var h, out _))
            return 1f;
        var distance = Vector3.Distance(eye, center / count);
        if (!TitleLayout.IsHandSized(w, h, distance))
            return 1f;
        return ReadableText.Grow(ReadableText.Median(textHeights, count), distance, MaxTextGrowth);
    }

    private void Report(string line)
    {
        if (line == lastLog)
            return;
        lastLog = line;
        Plugin.Log.LogInfo(line);
    }

    /// <summary>Drawn size of a group on the panel in metres and its world centre.</summary>
    private bool Measure(RectTransform group, out float width, out float height, out Vector3 center)
    {
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        group.GetComponentsInChildren(false, graphics);
        foreach (var g in graphics)
        {
            if (!g.isActiveAndEnabled || g.color.a < 0.01f)
                continue;
            g.rectTransform.GetWorldCorners(corners);
            foreach (var c in corners)
            {
                Vector2 p = canvasRect.InverseTransformPoint(c);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
        }
        graphics.Clear();
        var scale = Mathf.Abs(canvasRect.lossyScale.x);
        width = (max.x - min.x) * scale;
        height = (max.y - min.y) * scale;
        center = canvasRect.TransformPoint((min + max) * 0.5f);
        return max.x > min.x && max.y > min.y;
    }

    // ---- near groups ----

    /// <summary>Each near group: its pivot slides along its sight line to <paramref name="reach"/>, it scales by the
    /// same factor (so it looks the same size and in the same spot) and turns to face the eye. A value the game or its
    /// Animator wrote since last frame (TitleIn writes <c>Menu</c>'s y) becomes the new base for that axis.</summary>
    private void ApplyGroups(Vector3 eye, float reach)
    {
        foreach (var g in groups)
        {
            var rect = g.Rect;
            if (rect == null || rect.parent == null)
                continue;
            g.BasePosition = Rebase(g.BasePosition, rect.localPosition, g.AppliedPosition);
            g.BaseScale = Rebase(g.BaseScale, rect.localScale, g.AppliedScale);
            if (rect.localRotation != g.AppliedRotation)
                g.BaseRotation = rect.localRotation;

            if (g.Grow > 0f)
            {
                var grown = g.BaseScale * g.Grow;
                if (rect.localScale != grown)
                    rect.localScale = grown;
                g.AppliedPosition = rect.localPosition;
                g.AppliedRotation = rect.localRotation;
                g.AppliedScale = rect.localScale;
                continue;
            }

            var parent = rect.parent;
            var k = TitleLayout.PullFactor(
                Vector3.Distance(eye, parent.TransformPoint(g.BasePosition)),
                reach
            );
            var eyeLocal = parent.InverseTransformPoint(eye);
            var position = TitleLayout
                .AlongSightLine(eyeLocal.ToNumerics(), g.BasePosition.ToNumerics(), k)
                .ToUnity();
            var look = position - eyeLocal;
            var rotation =
                k < 1f && look.sqrMagnitude > 1e-6f
                    ? Quaternion.LookRotation(look, Vector3.up) * g.BaseRotation
                    : g.BaseRotation;
            var scale = g.BaseScale * k;

            if (rect.localPosition != position)
                rect.localPosition = position;
            if (rect.localRotation != rotation)
                rect.localRotation = rotation;
            if (rect.localScale != scale)
                rect.localScale = scale;
            g.AppliedPosition = rect.localPosition;
            g.AppliedRotation = rect.localRotation;
            g.AppliedScale = rect.localScale;
        }
    }

    private static Vector3 Rebase(Vector3 baseValue, Vector3 current, Vector3 applied) =>
        new(
            current.x != applied.x ? current.x : baseValue.x,
            current.y != applied.y ? current.y : baseValue.y,
            current.z != applied.z ? current.z : baseValue.z
        );

    private static void RestoreGroup(Group g)
    {
        var rect = g.Rect;
        if (rect == null)
            return;
        rect.localPosition = Rebase(g.BasePosition, rect.localPosition, g.AppliedPosition);
        rect.localScale = Rebase(g.BaseScale, rect.localScale, g.AppliedScale);
        rect.localRotation =
            rect.localRotation != g.AppliedRotation ? rect.localRotation : g.BaseRotation;
    }
}
