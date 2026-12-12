using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Menu;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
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
    /// before it is answered (<see cref="AnswerConnectPopup"/>, by vr.02 in a full run).</summary>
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
        yield return PanelInEyes(root, "vr-02c-title");
    }

    /// <summary>vr.137: over a gap in the panel on show at the title, where no dot lands, the beam reaches that panel
    /// instead of stopping at its miss length in the air. Sweeps both hands over the panel's rect for such a spot.</summary>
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
                yield return ShotAt(
                    "vr-137-beam",
                    Vector3.Lerp(aim.position, LaserPointer.BeamEnd, 0.3f)
                );
            }
        }
        finally
        {
            EndHands();
        }
        if (stepOk && aimed == 0)
            SetupSkip("no spot on the panel past the miss length without a dot");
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
    /// <see cref="PanelInEyes"/> when <paramref name="element"/> is big, opaque and in the eye's view, so its pixels
    /// can prove anything: VR, a world-space <paramref name="root"/>, the element active, every enabled graphic under
    /// it at 95 % alpha or more (one at least), and its corners covering 3 % of the left eye's viewport (twice
    /// <see cref="DrawnPixels.MinShare"/>'s floor plus noise). The proof hides the whole root canvas, so the note says
    /// so. Otherwise the step is marked record-only instead of failing on a check its element cannot pass.
    /// </summary>
    internal IEnumerator DrawnOrRecordOnly(Canvas root, RectTransform element, string tag)
    {
        if (!PixelProvable(root, element))
        {
            RecordOnly(
                $"{(element != null ? element.name : tag)} too small, faded or out of the eye's view for a pixel proof"
            );
            yield break;
        }
        stepExtras.Add($"pixels prove root canvas '{root.name}'");
        // PanelInEyes appends its shares to stepNote, which the step's own note would overwrite: keep them aside.
        var before = stepNote;
        yield return PanelInEyes(root, tag);
        if (stepNote != before && stepNote != null)
        {
            stepExtras.Add(
                string.IsNullOrEmpty(before) ? stepNote : stepNote.Substring(before.Length + 2)
            );
            stepNote = before;
        }
    }

    const float ProvableShare = 0.03f;
    const float ProvableAlpha = 0.95f;

    static bool PixelProvable(Canvas root, RectTransform element)
    {
        var cam = ViewCamera();
        if (
            cam == null
            || root == null
            || element == null
            || root.renderMode != RenderMode.WorldSpace
            || !element.gameObject.activeInHierarchy
        )
            return false;
        int opaque = 0;
        foreach (var g in element.GetComponentsInChildren<UnityEngine.UI.Graphic>())
        {
            if (!g.isActiveAndEnabled)
                continue;
            if (g.canvasRenderer.GetInheritedAlpha() * g.color.a < ProvableAlpha)
                return false;
            opaque++;
        }
        if (opaque == 0)
            return false;
        var corners = new Vector3[4];
        element.GetWorldCorners(corners);
        var flat = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            var v = cam.WorldToViewportPoint(corners[i], Camera.MonoOrStereoscopicEye.Left);
            if (v.z <= 0f)
                return false;
            flat[i] = new Vector2(Mathf.Clamp01(v.x), Mathf.Clamp01(v.y));
        }
        return ShoelaceArea(flat) >= ProvableShare;
    }

    static float ShoelaceArea(Vector2[] p)
    {
        float twice = 0f;
        for (int i = 0; i < p.Length; i++)
        {
            var a = p[i];
            var b = p[(i + 1) % p.Length];
            twice += a.x * b.y - b.x * a.y;
        }
        return Mathf.Abs(twice) * 0.5f;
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
    /// refusal or notice cue drawn (<see cref="AffordanceRuntime.CueDrawn"/>): it fades in 1.62 s of real time, and the
    /// one-time GPU pacing notice landing between two of vr.611's reads blamed the effect it toggled (#320). With
    /// <paramref name="faded"/> only a frame under the full fade is read: the fade's own dark proof (#216), at the
    /// level where <see cref="FadeSphere"/> drops post-processing (#234).</summary>
    static IEnumerator ReadEyes(
        Camera cam,
        UnityEngine.XR.XRDisplaySubsystem display,
        EyeImages into,
        float seconds = EyeReadSeconds,
        bool faded = false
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
            if (!faded && AffordanceRuntime.CueDrawn(out var reason, out var text))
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
