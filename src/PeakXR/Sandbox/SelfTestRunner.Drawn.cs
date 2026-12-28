using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Controllers;
using PeakXR.UI.Menu;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using PeakXR.XRInput;
using TMPro;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace PeakXR.Sandbox;

/// <summary>
/// Whether a world-space panel really reaches the eye, from the eye's own render target (issue #131). The placement and
/// legibility steps compute where a panel would show, so they passed through a whole release in which no canvas was drawn
/// in the headset. Here the panel leaves the eye camera's mask for a frame: it is drawn exactly when that
/// changes the image more than one more frame of the moving scene does (Core <see cref="DrawnPixels"/>). Runs offline.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Frames a readback may take before the check says the eye could not be read.</summary>
    private const float EyeReadSeconds = 3f;

    /// <summary>The drawn fade above which the fade sphere shows (FadeSphere.Apply), so a frame is not the scene's own.</summary>
    private const float FadedAbove = 0.001f;

    /// <summary>vr.02c: the title menu with its buttons is in both eyes' pixels; offline, the connection popup is too,
    /// before it is answered (<see cref="AnswerConnectPopup"/>, by vr.02 in a full run). The main page must show no menu
    /// plate (#435) and is proved by its button group's own patch of each eye, and its signpost labels, version text and
    /// logos must read there (<see cref="TitleContrast"/>); any other page is proved by the whole panel.</summary>
    IEnumerator TitleDrawnCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip =
                "hold mode: a person can see the menu; this check needs a still head with the panel in view";
            yield break;
        }
        // Run alone, the popup may still be up: answered here, it gets its own pixel proof first.
        yield return AnswerConnectPopup();
        if (!stepOk)
            yield break;
        Canvas root = null;
        yield return WaitFor(
            () =>
            {
                root = RootCanvasOf(FindAnyObjectByType<MainMenuPageHandler>());
                return root != null
                    && root.renderMode == RenderMode.WorldSpace
                    && WorldCanvases.IsConverted(root);
            },
            10f
        );
        if (root == null || root.renderMode != RenderMode.WorldSpace)
        {
            Fail("no world-space title panel to look for");
            yield break;
        }
        // The panel is the full menu: read it once the intro has shown the buttons, past the depth fade.
        var stage = UI.Menu.TitleStage.Instance;
        if (stage != null && stage.Active)
        {
            yield return TitleButtonsUp(stage.Eye, TitleReachSetting + 0.25f);
            if (!stepOk)
                yield break;
            yield return Wait(0.5f);
        }
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        var page = handler != null ? handler.currentPage : null;
        bool mainPage = page is MainMenuMainPage;
        stepNote = TitlePlateNote(root, mainPage);
        if (!mainPage)
        {
            // A page with a plate (first-time setup) fills enough of the eye for the whole-panel proof.
            yield return PanelInEyes(root, "vr-02c-title");
            yield break;
        }
        // No plate on the main page (#435): the logo and signpost cover about 1.5 % of an eye, at PanelInEyes' bar,
        // so the button group is proved in its own patch of each eye, as vr.138 does.
        var menu = FindAnyObjectByType<MainMenu>();
        var group = TitlePageGroup(
            page.transform,
            menu != null && menu.creditsButton != null ? menu.creditsButton.transform : null
        );
        // The proof hides through cull, which the screen's crop (TitleMenuDepth.Crop, a RectMask2D) rewrites every
        // frame (RectMask2D.PerformClipping): off for the reads, as vr.138 has it at hand's reach.
        var crop = root.GetComponent<UnityEngine.UI.RectMask2D>();
        bool cropped = crop != null && crop.enabled;
        if (cropped)
            crop.enabled = false;
        // Guard's Unwind only disposes a cut-off step, so the restore must sit in finally.
        try
        {
            yield return DrawnOrRecordOnly(group, "vr-02c-title");
            if (stepOk && stage != null && stage.Active)
                yield return TitleContrast(page.transform, stage.Eye);
        }
        finally
        {
            if (cropped && crop != null)
                crop.enabled = true;
        }
    }

    /// <summary>
    /// vr.02c (#435): in each eye's own pixels every signpost label, the version text and the two studio logos must read
    /// at least <see cref="WidgetPixels.MinReadable"/> against what they cover, and the PEAK logo against what stands
    /// round it. One read has the page as the player sees it, the other the parts hidden and the logo black. Leaves both
    /// eyes as <c>vr-02c-contrast-*</c>.
    /// </summary>
    IEnumerator TitleContrast(Transform page, Vector3 stageEye)
    {
        var parts =
            new List<(string Name, List<UnityEngine.UI.Graphic> Shown, List<Vector3> Points)>();
        var missing = new List<string>();
        void Add(string name, Component part)
        {
            var shown = new List<UnityEngine.UI.Graphic>();
            var points = new List<Vector3>();
            if (part != null)
                DrawnGraphics((RectTransform)part.transform, shown, points);
            if (points.Count == 0)
                missing.Add(name);
            else
                parts.Add((name, shown, points));
        }
        var labels = LabelledTitleButtons(stageEye, TitleReachSetting + 0.25f);
        if (labels.Count == 0)
            missing.Add("signpost labels");
        foreach (var label in labels)
            Add($"'{label.GetParsedText()}'", label);
        Add("version text", page.GetComponentInChildren<VersionString>());
        var studios = page.Find("BottomRight");
        var images =
            studios != null
                ? studios.GetComponentsInChildren<UnityEngine.UI.Image>()
                : Array.Empty<UnityEngine.UI.Image>();
        if (images.Length < 2)
            missing.Add($"studio logos ({images.Length} of 2)");
        foreach (var image in images)
            Add(image.sprite != null ? image.sprite.name : image.name, image);
        var found = page.Find("Logo/Logo");
        var logo = found != null ? found.GetComponent<UnityEngine.UI.Image>() : null;
        var logoPoints = new List<Vector3>();
        if (logo != null)
            DrawnGraphics(logo.rectTransform, new List<UnityEngine.UI.Graphic>(), logoPoints);
        if (logoPoints.Count == 0)
            missing.Add("PEAK logo");
        if (missing.Count > 0)
        {
            Fail($"not shown on the title's main page: {string.Join(", ", missing)}");
            yield break;
        }
        var rig = VRRig.Instance;
        var display = XRRuntimeInfo.Display;
        var cam = rig != null ? rig.HeadCamera : null;
        if (cam == null || display == null || display.GetRenderPassCount() == 0)
        {
            Fail("no head camera or XR display to read an eye from");
            yield break;
        }
        int passes = display.GetRenderPassCount();
        var on = new EyeImages(passes);
        var off = new EyeImages(passes);
        var tint = logo.canvasRenderer.GetColor();
        float timeScale = Time.timeScale;
        // Guard's Unwind only disposes a cut-off step, so the restores must sit in finally.
        try
        {
            Time.timeScale = 0f;
            yield return null;
            yield return ReadEyes(cam, display, on);
            foreach (var part in parts)
            foreach (var g in part.Shown)
                if (g != null)
                    g.canvasRenderer.cull = true;
            if (logo != null)
                logo.canvasRenderer.SetColor(Color.black);
            yield return null;
            yield return ReadEyes(cam, display, off);
        }
        finally
        {
            foreach (var part in parts)
            foreach (var g in part.Shown)
            {
                if (g == null)
                    continue;
                g.canvasRenderer.cull = false;
                // A rebuild skipped while culled is still owed.
                g.SetVerticesDirty();
            }
            if (logo != null)
                logo.canvasRenderer.SetColor(tint);
            Time.timeScale = timeScale;
        }
        if ((on.Problem ?? off.Problem) is { } problem)
        {
            Fail("the title's contrast: " + problem);
            yield break;
        }
        SaveEye(on, "vr-02c-contrast-left");
        if (passes > 1)
            SaveEye(on, "vr-02c-contrast-right", 1);
        var fails = new List<string>();
        for (int eye = 0; eye < passes; eye++)
        {
            string label =
                passes == 1 ? "both eyes"
                : eye == 0 ? "left eye"
                : "right eye";
            var read = new List<string>();
            var faint = new List<string>();
            void Judge(string name, List<Vector3> points, Func<PixelBox, float> contrast)
            {
                var box = EyeBox(on, eye, points, out float inside);
                bool seen = box.Area > 0 && inside >= WidgetPixels.MinInside;
                float ratio = seen ? contrast(box) : 0f;
                string line = seen ? F($"{name} {ratio:0.00}:1") : $"{name} out of the eye's view";
                read.Add(line);
                if (ratio < WidgetPixels.MinReadable)
                    faint.Add(line);
            }
            // No WidgetPixels.Refusal: QUIT covers about 160 px of the rig's eye, under its floor.
            foreach (var part in parts)
                Judge(
                    part.Name,
                    part.Points,
                    box => WidgetPixels.InkRatio(on.Pixels[eye], off.Pixels[eye], on.Width, box)
                );
            Judge(
                "PEAK logo against its rim",
                logoPoints,
                box =>
                    WidgetPixels.RimRatio(
                        on.Pixels[eye],
                        off.Pixels[eye],
                        on.Width,
                        box,
                        Math.Max(2, box.Width / 100)
                    )
            );
            stepExtras.Add($"contrast in the {label}: {string.Join(", ", read)}");
            if (faint.Count > 0)
                fails.Add($"{label}: {string.Join(", ", faint)}");
        }
        if (fails.Count > 0)
            Fail(F($"{string.Join("; ", fails)}, under {WidgetPixels.MinReadable:0.0}:1 (#435)"));
    }

    /// <summary>The title's plate core, rim and clipping. The main page (<paramref name="mainPage"/>) must show no
    /// plate (#435); on a page that keeps one, the screen's crop (TitleMenuDepth.Crop) must not cut its rounded corners
    /// and rim back to the canvas rect (#420).</summary>
    string TitlePlateNote(Canvas root, bool mainPage)
    {
        var id = root.GetInstanceID();
        foreach (var t in WorldCanvases.Tracked)
        {
            if (t.Id != id)
                continue;
            if (t.Plate == null || !t.Plate.isActiveAndEnabled)
                return "no title plate shown";
            if (mainPage)
                Fail(
                    "the title's main page shows a menu plate: the game draws that page straight over the beach (#435)"
                );
            var rt = t.Plate.rectTransform;
            var r = t.Plate.canvasRenderer;
            if (r.hasRectClipping)
                Fail("the title plate is clipped to a rect: its rounded rim is cut square");
            return FormattableString.Invariant(
                $"plate {rt.sizeDelta.x:0}x{rt.sizeDelta.y:0} at {rt.anchoredPosition.x:0},{rt.anchoredPosition.y:0} rim {t.PlateFringe:0} px, corner x{1f / t.Plate.pixelsPerUnitMultiplier:0.00}, sprite {(t.Plate.sprite != null ? t.Plate.sprite.name : "none")}, maskable {t.Plate.maskable}, rect clipping {r.hasRectClipping}, alpha {t.Plate.color.a:0.00}x{r.GetInheritedAlpha():0.00}, content {t.PlateContentMin}..{t.PlateContentMax} on canvas {t.Rect.rect.size}, sibling {rt.GetSiblingIndex()}, parent '{rt.parent.name}'"
            );
        }
        return "title canvas not tracked";
    }

    /// <summary>vr.137: over a gap in the panel on show at the title, where no dot lands, the beam reaches that panel
    /// instead of stopping at its miss length in the air. Sweeps both hands over the panel's rect for such a spot. The
    /// beam and its dark edge are then proved in the eyes' pixels (<see cref="BeamMarked"/>), and so is the model of each
    /// controller, which stands in for the hands the title does not have (<see cref="ControllersShown"/>, #338).</summary>
    IEnumerator BeamOnPanelCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the hands are a person's";
            yield break;
        }
        yield return TitleMenuUp();
        if (!stepOk || stepSkip != null)
            yield break;
        var root = RootCanvasOf(FindAnyObjectByType<MainMenuPageHandler>());
        if (root == null || !WorldCanvases.IsConverted(root))
        {
            Fail("no converted title panel to aim at");
            yield break;
        }
        var rig = VRRig.Instance;
        var rect = (RectTransform)root.transform;
        var box = rect.rect;
        // At the title the override is IdleHands; only ApplyHands emits the script below.
        BeginHands();
        HeadFrame(out var head, out var forward, out var right);
        int aimed = 0;
        try
        {
            for (int x = 1; x < 8 && aimed == 0; x++)
            for (int y = 1; y < 6 && aimed == 0; y++)
            {
                var target = rect.TransformPoint(
                    new Vector3(box.xMin + box.width * x / 8f, box.yMin + box.height * y / 6f, 0f)
                );
                for (int i = 0; i < 2; i++)
                {
                    bool left = i == 0;
                    var p =
                        head
                        + (left ? -right : right) * 0.15f
                        + Vector3.down * 0.2f
                        + forward * 0.2f;
                    Script(left).Position = p;
                    Script(left).Rotation = HandLook(
                        rig.Origin.InverseTransformDirection(target - rig.Origin.TransformPoint(p)),
                        Vector3.up
                    );
                }
                yield return Wait(0.1f);
                var aim = rig.Aim(LaserPointer.OverLeft);
                float panel = Vector3.Distance(aim.position, target);
                if (
                    !LaserPointer.Showing
                    || LaserPointer.DotShown
                    || panel < LaserLook.MissLength + 0.2f
                )
                    continue;
                aimed++;
                float beam = Vector3.Distance(aim.position, LaserPointer.BeamEnd);
                if (beam < LaserLook.MissLength + 0.1f)
                    Fail(
                        F(
                            $"the beam stops at {beam:0.00} m over a gap in the panel {panel:0.00} m away"
                        )
                    );
                else
                    Note(
                        F(
                            $"over a gap the beam runs {beam:0.00} m to the panel {panel:0.00} m away"
                        )
                    );
                // While the hands are still scripted on the gap: the end shot comes after EndHands.
                if (stepOk)
                    yield return BeamMarked();
            }
            if (stepOk)
                yield return ControllersShown();
            if (stepOk && stepSkip == null)
                yield return BeamOverWater();
        }
        finally
        {
            EndHands();
        }
        if (stepOk && stepSkip == null && aimed == 0)
            SetupSkip("no spot on the panel past the miss length without a dot");
    }

    /// <summary>
    /// vr.137's proof and picture that the beam is drawn all the way, dark edge included. As a player has it the beam is
    /// a 4 to 1.5 mm half-clear white line in an edge about two pixels wide, too thin for the pixels to judge (#336). Here it is 2 cm wide
    /// in solid magenta, inside a 4 cm edge in the edge's own colour. The pixels fail a line that is off or drawn
    /// elsewhere, which its own state cannot tell, and an edge that does not darken what it covers (#338).
    /// </summary>
    IEnumerator BeamMarked()
    {
        var rig = VRRig.Instance;
        var found = GameObject.Find("PeakXR_Laser");
        var line = found != null ? found.GetComponent<LineRenderer>() : null;
        var foundEdge = GameObject.Find("PeakXR_LaserEdge");
        var edge = foundEdge != null ? foundEdge.GetComponent<LineRenderer>() : null;
        if (line == null || edge == null)
        {
            Fail(line == null ? "no PeakXR_Laser line" : "the beam has no dark edge");
            yield break;
        }
        // As the player has it, before the step widens both.
        if (
            !edge.enabled
            || edge.startWidth <= line.startWidth
            || edge.endWidth <= line.endWidth
            || edge.sortingOrder != line.sortingOrder
            || edge.sharedMaterial.renderQueue >= line.sharedMaterial.renderQueue
            || edge.GetPosition(0) != line.GetPosition(0)
            || edge.GetPosition(1) != line.GetPosition(1)
        )
        {
            Fail(
                F(
                    $"the dark edge does not frame the beam: on {edge.enabled}, {edge.startWidth * 1000f:0.0} to {edge.endWidth * 1000f:0.0} mm round {line.startWidth * 1000f:0.0} to {line.endWidth * 1000f:0.0} mm, queue {edge.sharedMaterial.renderQueue} before {line.sharedMaterial.renderQueue}, {Vector3.Distance(edge.GetPosition(1), line.GetPosition(1)):0.000} m apart at the end"
                )
            );
            yield break;
        }
        const float wide = 0.02f;
        var from = rig.Aim(LaserPointer.OverLeft).position;
        var to = LaserPointer.BeamEnd;
        var look = line.sharedMaterial;
        float startWas = line.startWidth,
            endWas = line.endWidth;
        var mark = UIMaterials.Create(Color.magenta, drawOnTop: false, look.renderQueue);
        try
        {
            line.sharedMaterial = mark;
            line.startWidth = line.endWidth = wide;
            LaserPointer.SelfTestEdgeWidth = 2f * wide;
            var across = rig.Head.right * wide;
            var up = rig.Head.up * wide;
            var corners = new List<Vector3>
            {
                from - across - up,
                from + across + up,
                to - across - up,
                to + across + up,
            };
            yield return InEyePixels(
                "beam",
                corners,
                line.name,
                mark.color.a,
                on => line.forceRenderingOff = !on,
                "vr-137-beam-eye"
            );
            if (stepOk)
                yield return Proved(
                    InEyePixels(
                        "beam edge",
                        corners,
                        edge.name,
                        edge.sharedMaterial.color.a,
                        on => edge.forceRenderingOff = !on,
                        "vr-137-edge-eye",
                        darkens: true
                    )
                );
            yield return ShotAt("vr-137-beam", Vector3.Lerp(from, to, 0.3f));
        }
        finally
        {
            line.sharedMaterial = look;
            line.startWidth = startWas;
            line.endWidth = endWas;
            LaserPointer.SelfTestEdgeWidth = 0f;
            Destroy(mark);
        }
    }

    /// <summary>
    /// vr.137 (#338): the beam as a player has it, off the menu and out over the bright water. In each eye's own pixels
    /// its dark edge must read at least <see cref="LaserLook.MinOverWater"/> against the water beside it, the median of the
    /// points along it that lie over bright water (luminance 0.5 and up). Leaves both eyes as <c>vr-137-water-*</c>.
    /// </summary>
    IEnumerator BeamOverWater()
    {
        var rig = VRRig.Instance;
        var cam = rig.HeadCamera;
        var display = XRRuntimeInfo.Display;
        var line = GameObject.Find("PeakXR_Laser").GetComponent<LineRenderer>();
        var edge = GameObject.Find("PeakXR_LaserEdge").GetComponent<LineRenderer>();
        bool left = LaserPointer.OverLeft;
        HeadFrame(out var head, out var forward, out var right);
        Script(left).Position =
            head + (left ? -right : right) * 0.15f + Vector3.down * 0.3f + forward * 0.35f;
        const int points = 24;
        const float bright = 0.5f;
        string seen = "";
        foreach (float yaw in new[] { 0f, -25f, 25f, -50f, 50f })
        {
            // Under the panel and out to sea, where both eyes look.
            Script(left).Rotation = HandLook(
                Quaternion.AngleAxis(yaw, Vector3.up) * Quaternion.AngleAxis(28f, right) * forward,
                Vector3.up
            );
            yield return Wait(0.15f);
            if (!line.enabled || !edge.enabled || LaserPointer.DotShown)
            {
                seen += F($"{yaw:0} deg: beam {line.enabled}, dot {LaserPointer.DotShown}; ");
                continue;
            }
            int passes = display.GetRenderPassCount();
            var on = new EyeImages(passes);
            var off = new EyeImages(passes);
            float timeScale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                yield return null;
                yield return ReadEyes(cam, display, on);
                line.forceRenderingOff = edge.forceRenderingOff = true;
                yield return null;
                yield return ReadEyes(cam, display, off);
            }
            finally
            {
                line.forceRenderingOff = edge.forceRenderingOff = false;
                Time.timeScale = timeScale;
            }
            if ((on.Problem ?? off.Problem) is { } problem)
            {
                Fail("the beam over the water: " + problem);
                yield break;
            }
            var ratios = new List<float>[passes];
            for (int eye = 0; eye < passes; eye++)
            {
                ratios[eye] = new List<float>();
                for (int i = 1; i <= points; i++)
                {
                    var at = Vector3.Lerp(
                        line.GetPosition(0),
                        line.GetPosition(1),
                        0.2f + 0.8f * i / points
                    );
                    if (!EyePixel(on, eye, at, out int x, out int y))
                        continue;
                    float ratio = WidgetPixels.LineRatio(
                        on.Pixels[eye],
                        off.Pixels[eye],
                        on.Width,
                        x,
                        y,
                        5,
                        out float ground
                    );
                    if (ground >= bright)
                        ratios[eye].Add(ratio);
                }
                ratios[eye].Sort();
            }
            if (Array.Exists(ratios, r => r.Count < points / 3))
            {
                seen += F(
                    $"{yaw:0} deg: {string.Join(" and ", Array.ConvertAll(ratios, r => r.Count))} of {points} points over bright water; "
                );
                continue;
            }
            SaveEye(on, "vr-137-water-left");
            if (passes > 1)
                SaveEye(on, "vr-137-water-right", 1);
            string note = "";
            bool faint = false;
            for (int eye = 0; eye < passes; eye++)
            {
                var r = ratios[eye];
                float median = r[r.Count / 2];
                faint |= median < LaserLook.MinOverWater;
                note += F(
                    $"{(eye == 0 ? "left" : "right")} eye {median:0.0}:1 (worst {r[0]:0.0}, {r.Count} of {points} points over bright water), "
                );
            }
            note = F(
                $"the beam over the water at {yaw:0} deg: {note}edge {edge.startWidth * 1000f:0.0} to {edge.endWidth * 1000f:0.0} mm, eye target {on.Width}x{on.Height}"
            );
            if (faint)
                Fail(F($"under {LaserLook.MinOverWater:0.0}:1, {note}"));
            else
                stepExtras.Add(note);
            yield break;
        }
        Fail("setup: nowhere to point the beam over bright water: " + seen);
    }

    /// <summary>The pixel <paramref name="world"/> falls on in <paramref name="read"/>'s <paramref name="eye"/>; false out
    /// of its view.</summary>
    static bool EyePixel(EyeImages read, int eye, Vector3 world, out int x, out int y)
    {
        x = y = 0;
        var clip =
            read.Projections[eye] * read.Views[eye] * new Vector4(world.x, world.y, world.z, 1f);
        if (clip.w <= 0f || Mathf.Abs(clip.x) >= clip.w || Mathf.Abs(clip.y) >= clip.w)
            return false;
        var view = read.Viewports[eye];
        x = Mathf.FloorToInt(view.x + (clip.x / clip.w + 1f) * 0.5f * view.width);
        int up = Mathf.FloorToInt(view.y + (clip.y / clip.w + 1f) * 0.5f * view.height);
        y = ShotWriter.TopRowFirst ? read.Height - 1 - up : up;
        return x >= 0 && x < read.Width && y >= 0 && y < read.Height;
    }

    /// <summary>Runs a pixel proof of something the step itself put in view: one that could not be judged (too faint, out
    /// of an eye's view) fails here instead of only recording.</summary>
    IEnumerator Proved(IEnumerator proof)
    {
        int refused = recordOnly.Count;
        yield return proof;
        if (stepOk && recordOnly.Count > refused)
            Fail(recordOnly[recordOnly.Count - 1]);
    }

    /// <summary>
    /// vr.137 (#338): the title has no scout, so each tracked controller's own model stands in for the hand: on the rig
    /// hand, opaque and in both eyes' pixels as the player has it, with the beam starting at the model. The hands are held
    /// out in front of the body, where both eyes see both. Then the live dots on that solid model
    /// (<see cref="ControllerDotsShown"/>).
    /// </summary>
    IEnumerator ControllersShown()
    {
        var rig = VRRig.Instance;
        HeadFrame(out var head, out var forward, out var right);
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            Script(left).Position =
                head + (left ? -right : right) * 0.15f + Vector3.down * 0.25f + forward * 0.45f;
            Script(left).Rotation = HandLook(forward, Vector3.up);
        }
        yield return Wait(0.1f);
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            string hand = left ? "left" : "right";
            // Scripted input brings no device, and the model loads from the device name.
            if (XRInputSampler.ControllerName(left) == null)
            {
                SetupSkip($"no controller device on the {hand} hand to show a model of");
                yield break;
            }
            string profile = null;
            float alpha = 0f;
            Transform root = null;
            yield return WaitFor(
                () =>
                    ControllerGhosts.TryState(left, out profile, out alpha, out root)
                    && alpha >= 1f
                    && root != null
                    && root.gameObject.activeSelf,
                1.5f
            );
            if (alpha < 1f || root == null || !root.gameObject.activeSelf)
            {
                Fail(
                    F(
                        $"the title shows no controller model in the tracked {hand} hand (loaded {profile ?? "none"}, alpha {alpha:0.00})"
                    )
                );
                yield break;
            }
            float off = Vector3.Distance(root.position, rig.Hand(left).position);
            var parts = root.GetComponentsInChildren<MeshRenderer>();
            var box = parts[0].bounds;
            foreach (var part in parts)
                box.Encapsulate(part.bounds);
            float start = Mathf.Sqrt(box.SqrDistance(rig.Aim(left).position));
            if (off > 0.001f || start > 0.1f)
            {
                Fail(
                    F(
                        $"the {hand} controller model sits {off * 1000f:0.0} mm off the hand and {start:0.000} m from where its laser starts"
                    )
                );
                yield break;
            }
            var corners = new List<Vector3>(8);
            for (int k = 0; k < 8; k++)
                corners.Add(
                    box.center
                        + Vector3.Scale(
                            box.extents,
                            new Vector3(k & 1, (k >> 1) & 1, k >> 2) * 2f - Vector3.one
                        )
                );
            yield return Proved(
                InEyePixels(
                    $"{hand} controller model",
                    corners,
                    parts[0].name,
                    parts[0].sharedMaterial.color.a,
                    on =>
                    {
                        foreach (var part in parts)
                            part.forceRenderingOff = !on;
                    },
                    $"vr-137-controller-{hand}-eye"
                )
            );
            if (!stepOk)
                yield break;
            stepExtras.Add($"{hand} hand: {profile}");
        }
        yield return ShotAt(
            "vr-137-controllers",
            (rig.LeftHand.position + rig.RightHand.position) * 0.5f
        );
        yield return ControllerDotsShown();
    }

    /// <summary>
    /// vr.137 (#466): both models as the generic stand-in, whose face buttons are dots buried in its solid body, with a
    /// finger on Primary and Secondary pressed: the right hand's press dot and finger dot reach both eyes' pixels.
    /// </summary>
    IEnumerator ControllerDotsShown()
    {
        var rig = VRRig.Instance;
        try
        {
            var sample = new ControllerSample { PrimaryTouch = true, Secondary = true };
            ControllerGhosts.Test = (LiveStandIn.Device, LiveStandIn.Layout, sample);
            yield return WaitFor(
                () => LiveUp(LiveStandIn, true, 1f) && LiveUp(LiveStandIn, false, 1f),
                1.5f
            );
            if (!LiveUp(LiveStandIn, true, 1f) || !LiveUp(LiveStandIn, false, 1f))
            {
                Fail("the title does not show the generic stand-in model on both hands");
                yield break;
            }
            if (
                !ControllerGhosts.TryDot(
                    false,
                    GhostControl.Secondary,
                    out var pressed,
                    out var look
                )
                || look != GhostLook.Press
            )
            {
                Fail($"the pressed Secondary shows no press dot at the title (look {look})");
                yield break;
            }
            yield return DotInEyes("press dot", pressed, 0.01f, "vr-137-press-dot-eye");
            if (!stepOk)
                yield break;
            if (!ControllerGhosts.TryFinger(false, GhostControl.Primary, out var finger))
            {
                Fail("the touched Primary shows no finger dot at the title");
                yield break;
            }
            // A box this much smaller than the press dot's keeps the ball well over the proof's floor
            // (WidgetPixels.MinShare).
            yield return DotInEyes("finger dot", finger, 0.0075f, "vr-137-finger-dot-eye");
            if (!stepOk)
                yield break;
            yield return ShotAt(
                "vr-137-controllers-live",
                (rig.LeftHand.position + rig.RightHand.position) * 0.5f
            );
        }
        finally
        {
            ControllerGhosts.Test = null;
        }
    }

    /// <summary>Proves a controller model's dot, with what hangs under it, in a box of <paramref name="half"/> metres
    /// each way round it.</summary>
    IEnumerator DotInEyes(string what, Transform dot, float half, string tag)
    {
        var drawn = dot.GetComponentsInChildren<MeshRenderer>();
        var corners = new List<Vector3>(8);
        for (int k = 0; k < 8; k++)
            corners.Add(
                dot.parent.TransformPoint(
                    dot.localPosition
                        + (new Vector3(k & 1, (k >> 1) & 1, k >> 2) * 2f - Vector3.one) * half
                )
            );
        yield return Proved(
            InEyePixels(
                what,
                corners,
                dot.name,
                drawn[0].sharedMaterial.color.a,
                on =>
                {
                    foreach (var r in drawn)
                        r.forceRenderingOff = !on;
                },
                tag
            )
        );
    }

    /// <summary>Fails the step unless <paramref name="root"/> shows in every eye. Reads each eye with the panel on,
    /// on again (what the scene changes by itself) and off the camera's mask; leaves
    /// <paramref name="shot"/> as the left eye's PNG, panel on, so a person can look at what the eye got.</summary>
    IEnumerator PanelInEyes(Canvas root, string shot)
    {
        var rig = VRRig.Instance;
        var display = XRRuntimeInfo.Display;
        var cam = rig != null ? rig.HeadCamera : null;
        if (cam == null || display == null || display.GetRenderPassCount() == 0)
        {
            Fail("no head camera or XR display to read an eye from");
            yield break;
        }
        int layer = FreeLayer(cam);
        if (layer < 0)
        {
            Fail($"no unused layer to hide the panel on (mask {cam.cullingMask})");
            yield break;
        }
        yield return WaitFor(() => ViewClear, 5f);
        if (!ViewClear)
        {
            Fail(
                F(
                    $"the view never cleared to read the eyes (drawn {FadeView.Alpha:0.00}, loading room {LoadingSpace.RoomUp})"
                )
            );
            yield break;
        }
        yield return PanelSettled(root);
        if (!stepOk)
            yield break;

        int passes = display.GetRenderPassCount();
        var on = new EyeImages(passes);
        var again = new EyeImages(passes);
        var off = new EyeImages(passes);
        yield return ReadEyes(cam, display, on);
        // Hiding the panel below spends one more frame; the same here, so both windows hold as much scene motion.
        yield return null;
        yield return ReadEyes(cam, display, again);
        int mask = cam.cullingMask;
        // The game's canvases share the Default layer with the world, so the panel steps onto an unused one for this.
        var parts = root.GetComponentsInChildren<Transform>(true);
        var layers = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            layers[i] = parts[i].gameObject.layer;
            parts[i].gameObject.layer = layer;
        }
        // Guard's Unwind only disposes a cut-off step, so the restore must sit in finally.
        try
        {
            cam.cullingMask = mask & ~(1 << layer);
            // A frame already under way may still hold the old mask's image.
            yield return null;
            yield return ReadEyes(cam, display, off);
        }
        finally
        {
            if (cam != null)
                cam.cullingMask = mask;
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null)
                    parts[i].gameObject.layer = layers[i];
        }

        var notes = new List<string>();
        var fails = new List<string>();
        for (int eye = 0; eye < passes; eye++)
        {
            string label =
                passes == 1 ? "both eyes"
                : eye == 0 ? "left eye"
                : "right eye";
            string problem = on.Problem ?? again.Problem ?? off.Problem;
            if (problem != null)
            {
                fails.Add($"{label}: {problem}");
                continue;
            }
            float noise = DrawnPixels.ChangedShare(on.Pixels[eye], again.Pixels[eye]);
            float signal = DrawnPixels.ChangedShare(again.Pixels[eye], off.Pixels[eye]);
            string line = FormattableString.Invariant(
                $"{label} {on.Width}x{on.Height}: hiding the panel changed {signal * 100f:0.0} %, a frame {noise * 100f:0.0} %"
            );
            notes.Add(line);
            if (!DrawnPixels.PanelDrawn(noise, signal))
                fails.Add($"'{root.name}' is not drawn in the {label}");
        }
        if (on.Problem == null)
            SaveEye(on, shot);
        string note = string.Join("; ", notes);
        if (fails.Count > 0)
            Fail(string.Join("; ", fails));
        stepNote = string.IsNullOrEmpty(stepNote) ? note : stepNote + "; " + note;
    }

    /// <summary>
    /// The UI placement steps' pixel proof (#328): hides only what <paramref name="element"/> draws and reads its own
    /// patch of each eye (<see cref="InEyePixels"/>). An element that shows nothing fails. One too faint to tell, or out
    /// of an eye's view, marks the step record-only with what was measured (Core <see cref="WidgetPixels.Refusal"/>).
    /// Call it while the element should show.
    /// </summary>
    internal IEnumerator DrawnOrRecordOnly(RectTransform element, string tag, bool cue = false)
    {
        var shown = new List<UnityEngine.UI.Graphic>();
        var points = new List<Vector3>();
        if (element != null)
            DrawnGraphics(element, shown, points);
        string what = element != null ? element.name : tag;
        if (points.Count == 0)
        {
            Fail($"'{what}' shows no graphic to look for in the eye's pixels");
            yield break;
        }
        UnityEngine.UI.Graphic strongest = null;
        foreach (var g in shown)
            if (strongest == null || Alpha(g) > Alpha(strongest))
                strongest = g;
        // Through cull, which only a RectMask2D writes and only raycasts and the poke read: the prompt rewrites its
        // alpha each frame, and the labels' own state hangs on what is active.
        void Show(bool on)
        {
            foreach (var g in shown)
            {
                if (g == null)
                    continue;
                g.canvasRenderer.cull = !on;
                // A rebuild skipped while culled is still owed.
                if (on)
                    g.SetVerticesDirty();
            }
        }
        yield return InEyePixels(
            what,
            points,
            strongest.name,
            Alpha(strongest),
            Show,
            tag,
            cue: cue
        );
    }

    /// <summary>Every graphic under <paramref name="element"/> that reaches the screen, and the world corners of what
    /// each draws: the letters of a text, else the rect cut to the masks above it (the stamina fill runs far past its
    /// bar). The elements' own rects say nothing: <c>SpatialBox</c>'s is empty and <c>HudBox</c>'s is the canvas.</summary>
    static void DrawnGraphics(
        RectTransform element,
        List<UnityEngine.UI.Graphic> shown,
        List<Vector3> points
    )
    {
        foreach (var g in element.GetComponentsInChildren<UnityEngine.UI.Graphic>())
        {
            if (
                !g.isActiveAndEnabled
                || g.canvasRenderer.cull
                || Alpha(g) < 0.05f
                || PointerHitRule.MaskOnly(g)
            )
                continue;
            Transform space = element;
            Vector2 lo,
                hi;
            if (g is TMP_SubMeshUI)
            {
                // Its letters are in its text's bounds.
                shown.Add(g);
                continue;
            }
            if (g is TMP_Text text)
            {
                if (string.IsNullOrWhiteSpace(text.GetParsedText()))
                    continue;
                space = text.transform;
                lo = text.textBounds.min;
                hi = text.textBounds.max;
            }
            else
            {
                if (!HudPlate.Visible(element, g, out var a, out var b))
                    continue;
                lo = new Vector2(a.X, a.Y);
                hi = new Vector2(b.X, b.Y);
            }
            if (hi.x <= lo.x || hi.y <= lo.y)
                continue;
            shown.Add(g);
            points.Add(space.TransformPoint(lo));
            points.Add(space.TransformPoint(hi));
            points.Add(space.TransformPoint(new Vector3(lo.x, hi.y)));
            points.Add(space.TransformPoint(new Vector3(hi.x, lo.y)));
        }
    }

    /// <summary>
    /// Fails the step unless <paramref name="what"/> shows in each eye's own pixels, inside the box round
    /// <paramref name="points"/> (world): reads the eyes with it on, hidden through <paramref name="show"/> and on again
    /// (Core <see cref="WidgetPixels"/>). From the headset's own targets, since #131's canvases were missing from those
    /// alone and a camera of the step's own would have drawn them. Time stands still for the reads, as in vr.173, and
    /// the subject and the view must too. With <see cref="SelfTestFeature.Undrawn"/> it stays hidden throughout, which
    /// must fail the step. A fail leaves the eye as <paramref name="tag"/>, on and hidden. With
    /// <paramref name="darkens"/> it must also darken what it covers (<see cref="WidgetPixels.DarkerShare"/>), and with
    /// <paramref name="cue"/> it belongs to a refusal cue, which the reads else wait out.
    /// </summary>
    IEnumerator InEyePixels(
        string what,
        List<Vector3> points,
        string strongest,
        float alpha,
        Action<bool> show,
        string tag,
        bool darkens = false,
        bool cue = false
    )
    {
        if (WidgetPixels.Refusal(strongest, alpha, 1f, int.MaxValue) is { } faint)
        {
            RecordOnly($"'{what}' not proved in the eye's pixels: {faint}");
            yield break;
        }
        var rig = VRRig.Instance;
        var display = XRRuntimeInfo.Display;
        var cam = rig != null ? rig.HeadCamera : null;
        if (cam == null || display == null || display.GetRenderPassCount() == 0)
        {
            Fail("no head camera or XR display to read an eye from");
            yield break;
        }
        int passes = display.GetRenderPassCount();
        var on = new EyeImages(passes);
        var off = new EyeImages(passes);
        var again = new EyeImages(passes);
        bool drawn = !SelfTestFeature.Undrawn;
        float timeScale = Time.timeScale;
        // Guard's Unwind only disposes a cut-off step, so the restores must sit in finally.
        try
        {
            Time.timeScale = 0f;
            // No physics step moves a collider after its item now, and the prompt lives on the hover ray.
            Physics.SyncTransforms();
            show(drawn);
            // A frame already under way may still hold the old image.
            yield return null;
            yield return ReadEyes(cam, display, on, cues: cue);
            show(false);
            yield return null;
            yield return ReadEyes(cam, display, off, cues: cue);
            show(drawn);
            yield return null;
            yield return ReadEyes(cam, display, again, cues: cue);
        }
        finally
        {
            show(true);
            Time.timeScale = timeScale;
        }
        string problem = on.Problem ?? off.Problem ?? again.Problem;
        if (problem != null)
        {
            Fail($"'{what}': {problem}");
            yield break;
        }
        for (int eye = 0; eye < passes; eye++)
        {
            string label =
                passes == 1 ? "both eyes"
                : eye == 0 ? "left eye"
                : "right eye";
            var box = EyeBox(on, eye, points, out float inside);
            if (WidgetPixels.Refusal(strongest, alpha, inside, box.Area) is { } why)
            {
                RecordOnly($"'{what}' not proved in the {label}: {why}");
                continue;
            }
            bool proved = WidgetPixels.Drawn(
                on.Pixels[eye],
                off.Pixels[eye],
                again.Pixels[eye],
                on.Width,
                box,
                out float signal,
                out float noise
            );
            string read = F(
                $"hiding it changed {signal * 100f:0.0} % of its {box.Width}x{box.Height} px, the scene alone {noise * 100f:0.0} %"
            );
            float darker = 1f;
            if (darkens)
            {
                darker = WidgetPixels.DarkerShare(
                    on.Pixels[eye],
                    off.Pixels[eye],
                    again.Pixels[eye],
                    on.Width,
                    box
                );
                read += F($", {darker * 100f:0} % of them darker with it");
            }
            if (proved && darker >= WidgetPixels.MinDarker)
            {
                stepExtras.Add($"pixels prove '{what}' in the {label}: {read}");
                continue;
            }
            Fail(
                $"'{what}' {(proved ? "does not darken what it covers" : "is not drawn")} in the {label}: {read}"
            );
            SaveEye(on, tag, eye);
            SaveEye(off, tag + "-hidden", eye);
            yield break;
        }
    }

    /// <summary>One part of a widget for <see cref="PartsInEyes"/>: the world corners of what it draws, its opacity, and
    /// how to hide it alone.</summary>
    readonly struct EyePart
    {
        public readonly string Name;
        public readonly float Alpha;
        public readonly List<Vector3> Points;
        public readonly Action<bool> Show;

        public EyePart(string name, float alpha, List<Vector3> points, Action<bool> show)
        {
            Name = name;
            Alpha = alpha;
            Points = points;
            Show = show;
        }
    }

    /// <summary>Longest <see cref="PartsInEyes"/> starts new reads, seconds: the parts left then are named unread.</summary>
    const float PartReadSeconds = 3f;

    /// <summary>
    /// #364, a record that never fails a step: how much of each part's own box in each eye changes when that part alone is
    /// hidden, against what the scene changes between the first and the last read. Hidden alone, since a missing slot's box
    /// still changes with the plate behind it. A part under another one, or of its neighbour's colour, reads near 0 though
    /// nothing is wrong: the numbers of several runs say which parts can be judged. With
    /// <see cref="SelfTestFeature.Undrawn"/> every part stays hidden, which gives the floor. Time stands still for the
    /// reads, as in <see cref="InEyePixels"/>.
    /// </summary>
    IEnumerator PartsInEyes(string what, List<EyePart> parts, bool cue = false)
    {
        var display = XRRuntimeInfo.Display;
        var cam = VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
        if (cam == null || display == null || display.GetRenderPassCount() == 0)
        {
            RecordOnly($"parts of {what} not read: no head camera or XR display");
            yield break;
        }
        int passes = display.GetRenderPassCount();
        var on = new EyeImages(passes);
        var again = new EyeImages(passes);
        // Per part and eye: where it is, what keeps it from being read, and its patch with it hidden.
        var boxes = new PixelBox[parts.Count * passes];
        var whys = new string[parts.Count * passes];
        var off = new byte[parts.Count * passes][];
        string problem = null;
        bool drawn = !SelfTestFeature.Undrawn;
        float started = Time.unscaledTime;
        float timeScale = Time.timeScale;
        void ShowAll(bool shown)
        {
            foreach (var part in parts)
                part.Show(shown);
        }
        // Guard's Unwind only disposes a cut-off step, so the restores must sit in finally.
        try
        {
            Time.timeScale = 0f;
            Physics.SyncTransforms();
            ShowAll(drawn);
            // A frame already under way may still hold the old image.
            yield return null;
            yield return ReadEyes(cam, display, on, cues: cue);
            problem = on.Problem;
            for (int i = 0; i < parts.Count && problem == null; i++)
            {
                bool any = false;
                for (int eye = 0; eye < passes; eye++)
                {
                    boxes[i * passes + eye] = EyeBox(on, eye, parts[i].Points, out float inside);
                    whys[i * passes + eye] = WidgetPixels.Refusal(
                        parts[i].Name,
                        parts[i].Alpha,
                        inside,
                        boxes[i * passes + eye].Area
                    );
                    any |= whys[i * passes + eye] == null;
                }
                if (!any)
                    continue;
                if (Time.unscaledTime - started > PartReadSeconds)
                {
                    for (int eye = 0; eye < passes; eye++)
                        whys[i * passes + eye] = "no time left";
                    continue;
                }
                var read = new EyeImages(passes);
                parts[i].Show(false);
                yield return null;
                yield return ReadEyes(cam, display, read, cues: cue);
                parts[i].Show(drawn);
                problem = read.Problem;
                for (int eye = 0; eye < passes; eye++)
                    off[i * passes + eye] = WidgetPixels.Cut(
                        read.Pixels[eye],
                        on.Width,
                        boxes[i * passes + eye]
                    );
            }
            yield return null;
            if (problem == null)
            {
                yield return ReadEyes(cam, display, again, cues: cue);
                problem = again.Problem;
            }
        }
        finally
        {
            Time.timeScale = timeScale;
            ShowAll(true);
        }
        float seconds = Time.unscaledTime - started;
        var lines = new List<string>();
        for (int i = 0; i < parts.Count && problem == null; i++)
        {
            string line = parts[i].Name;
            for (int eye = 0; eye < passes; eye++)
            {
                line += eye == 0 ? " " : " / ";
                var box = boxes[i * passes + eye];
                if (whys[i * passes + eye] != null)
                {
                    line += $"not read ({whys[i * passes + eye]})";
                    continue;
                }
                WidgetPixels.Drawn(
                    WidgetPixels.Cut(on.Pixels[eye], on.Width, box),
                    off[i * passes + eye],
                    WidgetPixels.Cut(again.Pixels[eye], on.Width, box),
                    box.Width,
                    new PixelBox(0, 0, box.Width, box.Height),
                    out float signal,
                    out float noise
                );
                line += F(
                    $"{signal * 100f:0.0} % of {box.Width}x{box.Height} px (scene {noise * 100f:0.0})"
                );
            }
            lines.Add(line);
        }
        RecordOnly(
            F(
                $"{what} in the eyes, each part hidden alone, left / right, {seconds:0.0} s: {problem ?? string.Join(", ", lines)}"
            )
        );
    }

    /// <summary><see cref="PartsInEyes"/> for every graphic <paramref name="element"/> draws.</summary>
    IEnumerator GraphicsInEyes(RectTransform element)
    {
        var shown = new List<UnityEngine.UI.Graphic>();
        var points = new List<Vector3>();
        if (element != null)
            DrawnGraphics(element, shown, points);
        var parts = new List<EyePart>();
        int at = 0;
        foreach (var g in shown)
        {
            // A text's extra meshes have no corners of their own; they are in its text's.
            if (g is TMP_SubMeshUI)
                continue;
            parts.Add(
                new EyePart(
                    $"{g.transform.parent.name}/{g.name}",
                    Alpha(g),
                    points.GetRange(at, 4),
                    on =>
                    {
                        if (g == null)
                            return;
                        g.canvasRenderer.cull = !on;
                        if (on)
                            g.SetVerticesDirty();
                    }
                )
            );
            at += 4;
        }
        yield return PartsInEyes(element != null ? element.name : "nothing", parts);
    }

    /// <summary><see cref="PartsInEyes"/> for the refusal plate at the <paramref name="left"/> hand, as one: a cue shows at
    /// full for <see cref="DenyFade.Hold"/>, so call it right after the refusal.</summary>
    IEnumerator PlateInEyes(bool left)
    {
        if (!AffordanceRuntime.DeniedPlate(left, out var centre, out float half))
        {
            RecordOnly("refusal plate not read in the eyes: no plate posed");
            yield break;
        }
        // A plate is at least as wide as it is tall, so this square lies on it.
        var head = VRRig.Instance.Head;
        var across = head.right * half;
        var up = head.up * half;
        var plate = new EyePart(
            "plate",
            1f,
            new List<Vector3>
            {
                centre - across - up,
                centre + across + up,
                centre - across + up,
                centre + across - up,
            },
            on => AffordanceRuntime.HidePlate(left, !on)
        );
        yield return PartsInEyes("cue", new List<EyePart> { plate }, cue: true);
        if (!AffordanceRuntime.DeniedPlate(left, out _, out _))
            RecordOnly("the cue faded during its plate's reads");
    }

    /// <summary>The box round <paramref name="points"/> (world) in <paramref name="read"/>'s <paramref name="eye"/>,
    /// through the matrices that eye rendered with; empty with a point behind it.</summary>
    static PixelBox EyeBox(EyeImages read, int eye, List<Vector3> points, out float inside)
    {
        inside = 0f;
        var toClip = read.Projections[eye] * read.Views[eye];
        var flat = new List<System.Numerics.Vector2>(points.Count);
        foreach (var p in points)
        {
            var clip = toClip * new Vector4(p.x, p.y, p.z, 1f);
            if (clip.w <= 0f)
                return default;
            flat.Add(new System.Numerics.Vector2(clip.x / clip.w, clip.y / clip.w));
        }
        var view = read.Viewports[eye];
        return WidgetPixels.Box(
            flat,
            view.x,
            view.y,
            view.width,
            view.height,
            read.Width,
            read.Height,
            ShotWriter.TopRowFirst,
            out inside
        );
    }

    /// <summary>Waits until <paramref name="root"/> stops changing. A modal fades in by Lerp (Zorro.UI.Modal/Modal.cs:80)
    /// and its plate is added once the fade lifts the content past 1 % (<see cref="BackplateView.Counts"/>), so reads taken
    /// as it opens hold the panel's own change in the noise (#131). This watches the canvas, never the pixels, so an
    /// undrawn panel still settles and fails at the reads.</summary>
    IEnumerator PanelSettled(Canvas root)
    {
        var steady = new SteadyFrames();
        var graphics = new List<UnityEngine.UI.Graphic>();
        float end = Now + DrawnPixels.SettleSeconds;
        while (steady.Feed(PanelLook(root, graphics)) < DrawnPixels.SettledFrames)
        {
            if (Now > end)
            {
                Fail(
                    $"'{root.name}' still changing after {DrawnPixels.SettleSeconds:0} s, {graphics.Count} graphics"
                );
                yield break;
            }
            yield return null;
        }
    }

    /// <summary>What is on a panel: each drawn graphic and its alpha to a sixteenth, fine enough for a fade and coarse
    /// enough that its last slow steps end. A plate's own colour is left out: <see cref="BackdropProbe"/> eases it for
    /// as long as the scene behind it moves.</summary>
    static int PanelLook(Canvas root, List<UnityEngine.UI.Graphic> graphics)
    {
        root.GetComponentsInChildren(false, graphics);
        int look = 17;
        foreach (var g in graphics)
        {
            if (!g.isActiveAndEnabled)
                continue;
            float alpha = g.canvasRenderer.GetAlpha() * g.canvasRenderer.GetInheritedAlpha();
            look = unchecked(look * 31 + g.GetInstanceID());
            look = unchecked(look * 31 + Mathf.RoundToInt(alpha * 16f));
        }
        return look;
    }

    /// <summary>A layer no project setting names that the camera draws, or -1.</summary>
    static int FreeLayer(Camera cam)
    {
        for (int i = 31; i > 7; i--)
            if (string.IsNullOrEmpty(LayerMask.LayerToName(i)) && (cam.cullingMask & (1 << i)) != 0)
                return i;
        return -1;
    }

    private sealed class EyeImages
    {
        public readonly byte[][] Pixels;
        public readonly Matrix4x4[] Views;
        public readonly Matrix4x4[] Projections;
        public readonly Rect[] Viewports;
        public int Width;
        public int Height;
        public int Pending;
        public string Problem;

        /// <summary>The eye target's graphics format: says whether the bytes read are sRGB-encoded.</summary>
        public string Format;

        /// <summary>The frame read ran with post-processing off under the full fade (<see cref="FadeSphere.PostOff"/>).</summary>
        public bool PostOff;

        /// <summary>The wall cue was drawn over the fade in the frame read: post-processing stays on for it.</summary>
        public bool WallCue;

        /// <summary>The head camera and render scale at the read, for the saved image's manifest line.</summary>
        public string Cam;
        public float RenderScale;

        public EyeImages(int passes)
        {
            Pixels = new byte[passes][];
            Views = new Matrix4x4[passes];
            Projections = new Matrix4x4[passes];
            Viewports = new Rect[passes];
        }
    }

    /// <summary>One frame of every eye target, read when the render context ends: endCameraRendering fires after the
    /// first eye pass, with the second eye's target still holding an older frame. A frame under a fade is skipped: its
    /// blink would read as a change in whatever two reads compare (a red on #5 was one), and
    /// <see cref="EyeImages.Problem"/> names a fade that outlasts <paramref name="seconds"/>. So is a frame with a
    /// refusal or notice cue drawn (<see cref="AffordanceRuntime.CueDrawn"/>): it fades within <see cref="DenyFade.Duration"/> of real time, and the
    /// one-time GPU pacing notice landing between two of vr.611's reads blamed the effect it toggled (#320);
    /// <paramref name="cues"/> reads it all the same, for a step that looks for the cue itself. With
    /// <paramref name="faded"/> only a frame under the full fade is read: the fade's own dark proof (#216), at the
    /// level where <see cref="FadeSphere"/> drops post-processing (#234).</summary>
    static IEnumerator ReadEyes(
        Camera cam,
        UnityEngine.XR.XRDisplaySubsystem display,
        EyeImages into,
        float seconds = EyeReadSeconds,
        bool faded = false,
        bool cues = false
    )
    {
        bool started = false;
        bool skipped = false;
        float fadedAt = 0f,
            cueSince = -1f,
            startedAt = 0f;
        string cueName = null;
        Action<ScriptableRenderContext, List<Camera>> hook = null;
        hook = (_, cameras) =>
        {
            // A fade's proof reads whichever camera feeds the headset now: a cutscene swaps the rig's head camera
            // (RigDriver's fallback), and vr.86's proof waited on the one switched off ("did not render").
            var live = faded && VRRig.Instance != null ? VRRig.Instance.HeadCamera : null;
            var eyeCam = live != null ? live : cam;
            if (!cameras.Contains(eyeCam))
                return;
            if (faded ? !FadeSphere.EyeFull : FadeView.Alpha > FadedAbove)
            {
                skipped = true;
                fadedAt = FadeView.Alpha;
                return;
            }
            if (!faded && !cues && AffordanceRuntime.CueDrawn(out var reason, out var text))
            {
                if (cueSince < 0f)
                {
                    cueSince = Time.unscaledTime;
                    cueName = text ?? reason.ToString();
                }
                return;
            }
            RenderPipelineManager.endContextRendering -= hook;
            started = true;
            startedAt = Time.unscaledTime;
            into.Cam = ShotWriter.Cam(eyeCam);
            into.PostOff = FadeSphere.PostOff;
            into.WallCue = Rig.WallCue.Showing;
            into.RenderScale = RenderDriver.CurrentScale;
            for (int i = 0; i < into.Pixels.Length; i++)
            {
                int eye = i;
                var record = EyeMatrixFeature.Eyes[eye & 1];
                into.Views[eye] = record.View;
                into.Projections[eye] = record.Proj;
                into.Viewports[eye] = record.Viewport;
                var target = display.GetRenderTextureForRenderPass(eye);
                if (target == null)
                {
                    into.Problem = $"render pass {eye} has no render texture";
                    continue;
                }
                into.Width = target.width;
                into.Height = target.height;
                into.Format = target.graphicsFormat.ToString();
                into.Pending++;
                AsyncGPUReadback.Request(
                    target,
                    0,
                    TextureFormat.RGBA32,
                    request =>
                    {
                        into.Pending--;
                        if (request.hasError)
                            into.Problem =
                                $"eye target {target.width}x{target.height} {target.graphicsFormat}, AA {target.antiAliasing}: readback failed";
                        else
                            into.Pixels[eye] = request
                                .GetData<byte>(Mathf.Min(eye, request.layerCount - 1))
                                .ToArray();
                    }
                );
            }
        };
        RenderPipelineManager.endContextRendering += hook;
        try
        {
            float deadline = Time.unscaledTime + seconds;
            while ((!started || into.Pending > 0) && Time.unscaledTime < deadline)
                yield return null;
        }
        finally
        {
            RenderPipelineManager.endContextRendering -= hook;
        }
        if (started && cueSince >= 0f)
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] eye read waited {startedAt - cueSince:0.00} s for the cue '{cueName}' to fade"
                )
            );
        if (!started || into.Pending > 0)
            into.Problem ??=
                started ? "eye readback never came back"
                : faded && skipped
                    ? F(
                        $"the fade never reached full black in {seconds:0.0} s (drawn {fadedAt:0.000})"
                    )
                : fadedAt > 0f
                    ? F($"every frame for {seconds:0.0} s was inside a fade (drawn {fadedAt:0.00})")
                : cueSince >= 0f
                    ? F($"every frame for {seconds:0.0} s had the cue '{cueName}' drawn")
                : "the head camera did not render";
    }

    void SaveEye(EyeImages eyes, string shot, int eye = 0)
    {
        var pixels = eyes.Pixels[eye];
        if (pixels == null)
            return;
        if (ShotWriter.TopRowFirst)
        {
            // Upright like the JPEG shots; a copy, since the steps compare the read as it came back.
            pixels = (byte[])pixels.Clone();
            ShotImage.FlipRows(pixels, eyes.Width, eyes.Height);
        }
        var png = ImageConversion.EncodeArrayToPNG(
            pixels,
            GraphicsFormat.R8G8B8A8_UNorm,
            (uint)eyes.Width,
            (uint)eyes.Height
        );
        var file = SelfTestReport.SafeName(shot) + ".png";
        File.WriteAllBytes(Path.Combine(shotDir, file), png);
        // Pixel-compared images stay PNG; the manifest still names them with their step.
        if (EnsureShots())
        {
            var (index, step) = ShotStep();
            shots.AppendLine(
                index,
                ShotWriter
                    .Meta(index, step, shot, eye == 0 ? "eye-L" : "eye-R")
                    .Num("renderScale", eyes.RenderScale)
                    .Raw("cam", eyes.Cam)
                    .Str("file", file)
            );
        }
    }
}
