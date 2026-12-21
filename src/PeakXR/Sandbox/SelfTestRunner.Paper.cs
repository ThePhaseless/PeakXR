using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PeakXR.Core;
using PeakXR.UI.World;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace PeakXR.Sandbox;

/// <summary>
/// Whether the paper and wood of the game's panels look the same in both eyes with <c>UI.EvenPaper</c> on
/// (<see cref="EvenPaper"/>, issue #5): <c>vr.02d</c> the title's planks and <c>vr.487</c> the level's paper, each on two
/// test panels against the same panels with the setting off, plus a count of the scene's own panels.
/// </summary>
internal sealed partial class SelfTestRunner
{
    private const float PaperPanelSize = 0.35f;

    private static readonly int PaperTintId = Shader.PropertyToID("_TexColor");

    /// <summary>vr.02d: every paper panel on the title is even, and UI_Wood, which only the title uses, reads so.</summary>
    IEnumerator TitlePaperCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the hands are a person's";
            yield break;
        }
        yield return TitleMenuUp();
        if (!stepOk || stepSkip != null || !EyesReady(out var cam, out var display))
            yield break;
        // Not EyesSettled: it waits for a character's first still stand.
        yield return WaitFor(() => ViewClear, 5f);
        if (!ViewClear)
        {
            Fail("the view is still faded");
            yield break;
        }
        var left = PaperLeft(out int even);
        if (left.Count > 0)
            Fail(PaperLeftText(left));
        else if (even == 0)
            Fail("no paper panel on the title");
        if (!stepOk)
            yield break;
        yield return PaperPanels(cam, display, "UI_Wood", "vr-02d");
        stepNote += $"; {even} paper graphics on the title, all even";
    }

    /// <summary>vr.487: the paper most panels use, the level's own panels, and that the game's value comes back.</summary>
    IEnumerator EvenPaperStep()
    {
        if (!EyesReady(out var cam, out var display))
            yield break;
        if (!UIWorldRuntime.Ready)
        {
            Fail("UIWorldRuntime.Ready is false: ui.world does not even the paper");
            yield break;
        }
        yield return EyesSettled();
        if (!stepOk)
            yield break;
        const string material = "UI";
        var paper = LoadedPaper(material);
        float before = paper != null ? paper.GetFloat(EvenPaper.TexScaleId) : 0f;
        yield return PaperPanels(cam, display, material, "vr-487");
        if (!stepOk)
            yield break;
        var left = PaperLeft(out int even);
        stepNote += $"; {even} paper graphics in the level even, {left.Count} not";
        if (left.Count > 0)
        {
            Fail(PaperLeftText(left));
            yield break;
        }
        UIWorldFeature.Settings.EvenPaper.Value = false;
        float back = paper.GetFloat(EvenPaper.TexScaleId);
        stepNote += F($"; _TexScale {before:0.###} on, {back:0.###} off");
        if (back != before / EyePatterns.LastMipScale)
            Fail("the game's paper does not come back");
    }

    /// <summary>The names of the graphics on show whose drawn paper still has its grain; <paramref name="even"/> counts the
    /// others. Reads the drawn material, so mask and on-top copies count too.</summary>
    static List<string> PaperLeft(out int even)
    {
        even = 0;
        var left = new List<string>();
        foreach (var graphic in FindObjectsByType<Graphic>(FindObjectsSortMode.None))
        {
            var drawn = graphic.canvasRenderer;
            // A culled graphic still owes its rebuild.
            if (!graphic.isActiveAndEnabled || drawn.cull || drawn.materialCount == 0)
                continue;
            var material = drawn.GetMaterial(0);
            if (!EvenPaper.IsPaper(material))
                continue;
            if (EyePatterns.IsEven(material.GetFloat(EvenPaper.TexScaleId)))
                even++;
            else
                left.Add(graphic.name);
        }
        return left;
    }

    static string PaperLeftText(List<string> left) =>
        $"{left.Count} graphics still have the game's paper: {string.Join(", ", left.Take(5))}";

    static Material LoadedPaper(string name) =>
        Array.Find(
            Resources.FindObjectsOfTypeAll<Material>(),
            m => EvenPaper.IsPaper(m) && m.name == name
        );

    /// <summary>
    /// Two panels 1 m ahead with copies of the game's paper material <paramref name="material"/>, read with
    /// <c>UI.EvenPaper</c> off and then on: one with its patterns at full strength, which must differ between the eyes when
    /// off and match when on, and one unchanged, whose mean colour must stay. The setting's walk reaches the two copies and
    /// nothing repaints them, so this also proves that a graphic draws its live material. Leaves the setting on until the
    /// step's restore, and the panels hidden.
    /// </summary>
    IEnumerator PaperPanels(Camera cam, XRDisplaySubsystem display, string material, string shot)
    {
        var source = LoadedPaper(material);
        if (source == null)
        {
            Fail($"the game's paper material '{material}' is not loaded");
            yield break;
        }
        string avatar = HideAvatarFromReads();
        var setting = UIWorldFeature.Settings.EvenPaper;
        bool was = setting.Value;
        OnRestore(() => setting.Value = was);
        // Off first: the copies take the shipped values.
        setting.Value = false;
        FreezeWorld();
        if (HoldView(cam) is { } notHeld)
        {
            Fail(notHeld);
            yield break;
        }
        // Bloom is laid over the picture after UI: bright water on the title would add a glow that differs between the eyes.
        int blooms = BloomOff();

        var contrast = new Material(source);
        contrast.SetColor(PaperTintId, new Color(0f, 0f, 0f, source.GetColor(PaperTintId).a));
        if (source.GetColor(EvenPaper.OverlayColorId).a > 0f)
            contrast.SetColor(EvenPaper.OverlayColorId, Color.black);
        var plain = new Material(source);
        var root = new GameObject("PeakXR.SelfTest.Paper");
        OnRestore(() =>
        {
            Destroy(root);
            Destroy(contrast);
            Destroy(plain);
        });
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        // UI sorts by order before distance: the menu, the HUD and the laser would otherwise be drawn over the panels.
        canvas.sortingOrder = DrawOrder.WallCue;
        var head = cam.transform;
        root.transform.SetPositionAndRotation(head.position + head.forward, head.rotation);
        var contrastCorners = PaperPanel(root.transform, contrast, -0.2f);
        var plainCorners = PaperPanel(root.transform, plain, 0.2f);

        var off = new EyeImages(2);
        var on = new EyeImages(2);
        yield return Frames(3);
        yield return ReadEyes(cam, display, off);
        setting.Value = true;
        yield return Frames(3);
        yield return ReadEyes(cam, display, on);
        root.SetActive(false);
        if (ReadsProblem(off, on) is { } unread)
        {
            Fail(unread);
            yield break;
        }

        var offTint = CutPanel(off, 0, plainCorners);
        var onTint = CutPanel(on, 0, plainCorners);
        if (
            PanelApart(off, contrastCorners) is not { } grain
            || PanelApart(on, contrastCorners) is not { } even
            || offTint == null
            || onTint == null
        )
        {
            Fail("the test panels are not wholly in view");
        }
        else
        {
            var offColour = DrawnPixels.MeanColour(offTint);
            var onColour = DrawnPixels.MeanColour(onTint);
            stepNote = F(
                $"{material}: eyes' residual off {grain.Residual:0.000} (shift {grain.Shift}), on {even.Residual:0.000} (shift {even.Shift}); tint off {offColour}, on {onColour}; bloom off in {blooms} volume profiles; {avatar}"
            );
            if (grain.Residual < EyePatterns.MinGrain)
                Fail("no pattern with the setting off, so this proved nothing");
            else if (even.Residual > EyePatterns.EvenResidual)
                Fail("the paper still differs between the eyes");
            else if (!EyePatterns.SameColour(onColour, offColour, EyePatterns.TintTolerance))
                Fail($"the even tint {onColour} is not the paper's average {offColour}");
        }
        if (!stepOk)
        {
            SavePair(off, shot + "-off");
            SavePair(on, shot + "-on");
        }
    }

    /// <summary>A white square on the test canvas, <paramref name="x"/> metres off its middle; returns its
    /// <see cref="InnerCorners"/>.</summary>
    static List<Vector3> PaperPanel(Transform canvas, Material material, float x)
    {
        var image = new GameObject("Panel").AddComponent<Image>();
        image.material = material;
        image.raycastTarget = false;
        var rect = image.rectTransform;
        rect.SetParent(canvas, false);
        rect.sizeDelta = Vector2.one * PaperPanelSize;
        rect.anchoredPosition = new Vector2(x, 0f);
        return InnerCorners(rect, PaperPanelSize);
    }

    /// <summary>What still differs between the eyes on a panel, at the shift (in cells of 2 px) that explains most of it;
    /// null when it is not wholly in view.</summary>
    static (float Residual, int Shift)? PanelApart(EyeImages read, List<Vector3> corners)
    {
        const int step = 2;
        const int reach = 4;
        var left = EyeBox(read, 0, corners, out float insideLeft);
        var right = EyeBox(read, 1, corners, out float insideRight);
        // The left box's size about the right one's centre: rounding can make the two a pixel apart.
        right = new PixelBox(
            right.X + ((right.Width - left.Width) / 2),
            right.Y + ((right.Height - left.Height) / 2),
            left.Width,
            left.Height
        );
        if (Mathf.Min(insideLeft, insideRight) <= 0.999f)
            return null;
        var l = EyeImageMatch.Luma(
            WidgetPixels.Cut(read.Pixels[0], read.Width, left),
            left.Width,
            left.Height,
            step
        );
        var r = EyeImageMatch.Luma(
            WidgetPixels.Cut(read.Pixels[1], read.Width, right),
            left.Width,
            left.Height,
            step
        );
        int w = left.Width / step;
        int h = left.Height / step;
        int shift = EyeImageMatch.BestShift(l, r, w, h, -reach, reach);
        return (EyeImageMatch.Residual(l, r, w, h, shift), shift);
    }
}
