using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using BepInEx.Logging;
using PeakXR.Avatar;
using PeakXR.Comfort;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.Menu;
using PeakXR.UI.RunFlow;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using Photon.Pun;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// The <c>vr.*</c> steps of the self-test, run only when a VR runtime was requested. Nobody can look into the
/// headset, so each step proves a VR path from state the mod exposes (rig, canvases, comfort outputs) and leaves a
/// screenshot of the desktop mirror. If VR never starts, <c>vr.00-session</c> fails, the later VR steps are SKIP and
/// the script still gives full flat coverage.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The comfort vignette's object under the rig head (VignetteMesh.Attach, Locomotion/VignetteMesh.cs).</summary>
    const string VignetteName = "PeakXR.ComfortVignette";

    /// <summary>Just over comfort.events' knockback threshold (50, ComfortEventsPatches.ForceAtPosition): a
    /// mild shove, so the speed-based launch detection does not hold the vignette as well.</summary>
    const float KnockbackForce = 60f;

    /// <summary>vr.05's limit for the headset's longest time without a new frame during a load: 58-81 ms measured,
    /// 128 ms on a busy machine, about 4300 ms when nothing keeps the picture.</summary>
    const double MaxHeadsetGapMs = 250;

    static readonly List<InputDevice> xrDevices = new();

    // Static: one runner per process, and CA1001 would want a MonoBehaviour to be IDisposable.
    static readonly BootstrapTail bootstrapTail = new();

    bool loadWatching;
    bool loadSeen;
    bool loadShot;
    int loadShownFrames;
    int loadCulledFrames;
    int loadOpenFrames;
    string loadError;
    float loadGameLongest;
    double loadHeadsetLongest;
    bool loadMeasured;

    // The run-start wake-up as WatchBeach saw it, for vr.561 (BeachWakeupCheck).
    FadeTrace beachTrace = new();
    BeachWake beachMirror;
    float beachSeenStart;
    float beachWakeAt = -1f;
    float lastMirrorAt;
    bool beachWatching;
    bool beachWatchDone;
    bool beachWakeSeen;
    bool beachWakeInLoad;
    bool beachEndInRoom;
    string beachWatchEnd;
    string beachEndReason;
    string beachError;
    int beachLyingAfter;
    int beachPreWakeUncovered;
    float beachRoomDownAt = -1f;
    float beachUncoveredFirst = -1f;
    float beachUncoveredLast = -1f;

    /// <summary>A VR runtime was requested and XR may start (not the compat probe).</summary>
    static bool VRRun => VRSession.Requested != VRRuntime.Disabled && !VRSession.CompatProbe;

    static string FlatSkip => $"VR-only step on a flat launch (start {VRSession.Start})";

    IEnumerator VRStep(string id, float timeout, IEnumerator body)
    {
        if (VRStepRuns(id))
            yield return Run(id, timeout, body);
    }

    /// <summary>Whether a VR step runs at all; a filtered run skips the wrapper's setup and teardown too, not only
    /// the step.</summary>
    bool VRStepRuns(string id)
    {
        if (Filtered(id))
            return false;
        if (!VRRun)
        {
            // An unfiltered flat run lists no VR step; one the filter names gets a line, or the run passes on its setup.
            if (filter != null)
                Skip(id, FlatSkip);
            return false;
        }
        if (VRSession.Active)
            return true;
        Skip(id, "VR not active");
        return false;
    }

    /// <summary>vr.00: XR display running; what xr.bootstrap logs at activation (XRBootstrapDriver.Activate).</summary>
    IEnumerator Session()
    {
        float end = Now + 58f;
        while (!VRSession.Active)
        {
            if (Now > end)
            {
                Fail(
                    $"VR not active after 58 s (running {VRSession.Running}); last xr.bootstrap line: "
                        + (bootstrapTail.Last ?? "none")
                        + bootstrapTail.ErrorNote()
                );
                yield break;
            }
            yield return null;
        }
        // Without focus xr.bootstrap pauses input and holds a 0.6 fade by design, so every input step would fail.
        yield return WaitFor(() => VRSession.HasFocus, Mathf.Max(1f, end - Now));
        if (!VRSession.HasFocus)
            Fail(
                $"runtime never gave the app input focus ({XRBootstrapDriver.FocusSource}): input paused, fade 0.6; "
                    + "close the runtime's dashboard or put the headset on (presence)"
            );
        // A few headset frames: the eye textures of a scale set too late resize one frame after the first (#316).
        yield return WaitFor(() => XRSettings.eyeTextureWidth > 0, Mathf.Max(1f, end - Now));
        yield return Wait(0.5f);
        if (RenderDriver.EyeTextureResizes > 0)
            Fail(
                $"eye textures resized {RenderDriver.EyeTextureResizes} time(s) since VR start (render scale {RenderDriver.CurrentScale:0.00}): "
                    + "the runtime remade the eye swapchains after its first frame (on SteamVR under Proton that showed the picture in the eye's top-left corner, #316)"
            );
        InputDevices.GetDevices(xrDevices);
        var names = new StringBuilder();
        foreach (var d in xrDevices)
            names.Append(names.Length > 0 ? ", '" : "'").Append(d.name).Append('\'');
        stepNote =
            $"{VRSession.Running}, eye texture {XRSettings.eyeTextureWidth}x{XRSettings.eyeTextureHeight}, "
            + $"stereo mode {XRSettings.stereoRenderingMode}, {xrDevices.Count} device(s): {names}"
            + bootstrapTail.ErrorNote();
    }

    /// <summary>vr.01: rig, tracked head, stereo game camera, listener at the head (Rig/RigDriver.cs BindMainCamera).</summary>
    IEnumerator RigCheck()
    {
        yield return WaitFor(
            () =>
                VRRig.Instance != null
                && VRRig.Instance.Head != null
                && MainCamera.instance != null,
            10f
        );
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null)
        {
            Fail("no VRRig.Instance with a Head");
            yield break;
        }
        var p0 = rig.Head.localPosition;
        var r0 = rig.Head.localRotation;
        yield return Wait(1f);
        var p1 = rig.Head.localPosition;
        var r1 = rig.Head.localRotation;
        bool moving = (p1 - p0).sqrMagnitude > 1e-8f || Quaternion.Angle(r0, r1) > 0.01f;
        float norm = r1.x * r1.x + r1.y * r1.y + r1.z * r1.z + r1.w * r1.w;
        bool valid =
            !float.IsNaN(p1.x + p1.y + p1.z)
            && !float.IsInfinity(p1.x + p1.y + p1.z)
            && Mathf.Abs(norm - 1f) < 0.01f;

        var fails = new List<string>();
        var notes = new List<string> { $"head {(moving ? "moving" : "static")} at {p1}" };
        if (!VRInput.HeadTracked)
            fails.Add("head not tracked");
        if (!valid)
            fails.Add("head pose invalid");

        var main = MainCamera.instance;
        var cam = main != null ? main.GetComponent<Camera>() : null;
        if (cam == null)
            fails.Add("no MainCamera.instance camera");
        else
        {
            notes.Add(
                $"camera '{cam.name}' stereoEnabled {cam.stereoEnabled} targetEye {cam.stereoTargetEye}"
                    + (rig.HeadCamera == cam ? "" : $" (rig renders '{Name(rig.HeadCamera)}')")
            );
            if (!cam.stereoEnabled || cam.stereoTargetEye != StereoTargetEyeMask.Both)
                fails.Add("game camera not stereo");
        }

        var listener = NearestListener(rig.Head.position, out float listenerDistance);
        notes.Add(
            listener != null
                ? $"listener '{listener.name}' {listenerDistance:0.00} m from the head"
                : "no enabled AudioListener"
        );
        if (listener == null || listenerDistance > 0.5f)
            fails.Add("no AudioListener at the head");
        Conclude(fails, notes);
    }

    /// <summary>vr.02: title menu converted by ui.world and the title stage holding the rig origin (UI/Menu/TitleStage.cs).</summary>
    /// <summary>The open modal's text when it is the game's connection-failed one (header
    /// <c>LocalizedText.GetText("FAILEDTOCONNECT")</c>, MainMenuPageHandler.cs:93), else null.</summary>
    static string ConnectFailedPopup()
    {
        if (!Zorro.UI.Modal.Modal.IsOpen || Zorro.UI.Modal.Modal.Instance == null)
            return null;
        string header = LocalizedText.GetText("FAILEDTOCONNECT");
        if (string.IsNullOrEmpty(header))
            return null;
        foreach (var text in Zorro.UI.Modal.Modal.Instance.GetComponentsInChildren<TMP_Text>(false))
        {
            if (
                text != null
                && text.text != null
                && text.text.Contains(header, StringComparison.Ordinal)
            )
                return text.text;
        }
        return null;
    }

    IEnumerator TitleStageCheck(string shot = "vr-02-title")
    {
        bool onBeach = Setting("UI", "TitleOnBeach", true);
        Canvas root = null;
        yield return WaitFor(
            () =>
            {
                root = RootCanvasOf(FindAnyObjectByType<MainMenuPageHandler>());
                return root != null
                    && root.renderMode == RenderMode.WorldSpace
                    && (!onBeach || (VRRig.Instance != null && VRRig.Instance.OriginOverride));
            },
            10f
        );
        // PEAK's own connection-failed popup (MainMenuPageHandler.cs:93, a Zorro modal headed FAILEDTOCONNECT with
        // Try again and Play offline) covers the title page when Photon does not connect at start (every offline
        // run): answered as a player would, so the title's buttons come up to be read.
        yield return AnswerConnectPopup();
        if (!stepOk || stepSkip != null)
            yield break;
        var fails = new List<string>();
        var notes = new List<string>();
        if (root == null)
            fails.Add("no MainMenuPageHandler canvas");
        else
        {
            notes.Add(
                $"canvas '{root.name}' {root.renderMode}, converted {WorldCanvases.IsConverted(root)}"
            );
            if (root.renderMode != RenderMode.WorldSpace)
                fails.Add("title menu not world space");
        }
        bool held = VRRig.Instance != null && VRRig.Instance.OriginOverride;
        notes.Add($"OriginOverride {held}, UI.TitleOnBeach {onBeach}");
        if (onBeach && !held)
            fails.Add("title stage does not hold the rig origin");
        var stage = TitleStage.Instance;
        if (onBeach && stage != null && stage.Active)
        {
            // The title's button groups come to arm's reach (UI/Menu/TitleMenuDepth.cs), measured from the stage eye.
            float reach = TitleReachSetting;
            yield return WaitFor(() => stage.Depth.NearGroups > 0, 5f);
            yield return TitleButtonsUp(stage.Eye, reach + 0.25f);
            if (stepSkip != null)
                yield break;
            if (!stepOk)
            {
                yield return Shot(shot);
                yield break;
            }
            float nearest = stage.Depth.NearestButton(stage.Eye);
            notes.Add(
                $"{stage.Depth.NearGroups} button groups near, nearest button {nearest:0.00} m (reach {reach:0.00})"
            );
            if (stage.Depth.NearGroups == 0)
                fails.Add("no title button group brought to reach");
            else if (nearest > reach + 0.25f)
                fails.Add(
                    $"nearest title button {nearest:0.00} m from the eye, reach is {reach:0.00}"
                );
            // Meta's 0.5-0.8 m band is neither touch nor comfortable ray; a reach set outside it must land outside.
            else if (!TitleLayout.InAvoidBand(reach) && TitleLayout.InAvoidBand(nearest))
                fails.Add(
                    $"nearest title button {nearest:0.00} m from the eye, in the 0.5-0.8 m avoid band"
                );
            // Past the depth fade (TitleMenuDepth.FadeSeconds 0.35), every labelled button on the page reads from
            // the head as it looks: one button within reach says nothing about the rest.
            yield return Wait(0.5f);
            notes.Add(TitleButtonsReadable(stage.Eye, reach + 0.25f, fails));
        }
        Conclude(fails, notes);
        yield return Shot(shot);
    }

    /// <summary>How long the title's intro may take to show its buttons once the page is up: it waits for Photon
    /// (MainMenuPageHandler.cs:85-87), which the online run reached about 4 s after the page.</summary>
    const float TitleButtonsSeconds = 15f;

    static float TitleReachSetting =>
        Plugin.Settings.TryGetEntry<float>("UI", "TitleReach", out var reach)
            ? reach.Value
            : TitleLayout.TouchReach;

    /// <summary>Waits for what vr.02 and vr.02c read: a labelled, interactable button within reach of the stage eye,
    /// which the game's intro holds back until Photon connects or plays offline (#136). A connection popup opening
    /// meanwhile is answered (<see cref="AnswerConnectPopup"/>) and the wait starts again; running out fails the step
    /// by name.</summary>
    IEnumerator TitleButtonsUp(Vector3 stageEye, float within)
    {
        yield return WaitFor(
            () => ConnectFailedPopup() != null || LabelledTitleButtons(stageEye, within).Count > 0,
            TitleButtonsSeconds
        );
        if (ConnectFailedPopup() != null)
        {
            yield return AnswerConnectPopup();
            if (!stepOk || stepSkip != null)
                yield break;
            yield return WaitFor(
                () => LabelledTitleButtons(stageEye, within).Count > 0,
                TitleButtonsSeconds
            );
        }
        if (LabelledTitleButtons(stageEye, within).Count == 0)
            Fail(
                $"the title's buttons never came up: no labelled, interactable button within {within:0.00} m of the stage eye after {TitleButtonsSeconds:0} s (Photon {Photon.Pun.PhotonNetwork.NetworkClientState})"
            );
    }

    /// <summary>The labels of the interactable buttons on the title's page within <paramref name="within"/> of the
    /// stage eye. Empty with no page.</summary>
    static List<TMP_Text> LabelledTitleButtons(Vector3 stageEye, float within)
    {
        var found = new List<TMP_Text>();
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        var page = handler != null ? handler.currentPage : null;
        if (page == null)
            return found;
        foreach (var button in page.GetComponentsInChildren<Selectable>(false))
        {
            if (
                !button.IsInteractable()
                || Vector3.Distance(stageEye, button.transform.position) > within
            )
                continue;
            var label = button.GetComponentInChildren<TMP_Text>(false);
            if (label != null && !string.IsNullOrWhiteSpace(label.GetParsedText()))
                found.Add(label);
        }
        return found;
    }

    /// <summary>vr.02: every labelled, interactable button on the title's page that was brought within
    /// <paramref name="within"/> of the stage eye (the hand-sized groups, TitleMenuDepth) reads from the head along
    /// its view (<see cref="Readable(string, TMP_Text, Vector3, List{string})"/>). The note gives the one farthest
    /// off the view.</summary>
    static string TitleButtonsReadable(Vector3 stageEye, float within, List<string> fails)
    {
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        var page = handler != null ? handler.currentPage : null;
        if (page == null)
        {
            fails.Add("no title page");
            return "no title page";
        }
        var head = VRRig.Instance.Head;
        int count = 0;
        float worst = -1f;
        string worstNote = "";
        foreach (var label in LabelledTitleButtons(stageEye, within))
        {
            count++;
            string note = Readable($"button '{label.GetParsedText()}'", label, head.forward, fails);
            float off = Vector3.Angle(head.forward, label.transform.position - head.position);
            if (off > worst)
            {
                worst = off;
                worstNote = note;
            }
        }
        if (count == 0)
            fails.Add("no labelled title button within reach");
        return $"{count} title buttons read from the head, farthest off the view: {worstNote}";
    }

    /// <summary>
    /// vr.03: every active root canvas that ui.world converts (WorldCanvases.ShouldConvert, minus the Hidden and
    /// Fade kinds of <see cref="CanvasRules.Classify"/>) is world space. Waits past ui.world's 10 s rescan.
    /// </summary>
    IEnumerator CanvasCheck()
    {
        var offenders = new List<string>();
        float end = Now + 12f;
        string counts;
        while (true)
        {
            counts = AuditCanvases(offenders);
            if (offenders.Count == 0 || Now > end)
                break;
            yield return Wait(0.5f);
        }
        if (offenders.Count > 0)
            Fail("not world space: " + string.Join(", ", offenders) + "; " + counts);
        else
            // Conversion only: placement in view is checked by ui.05 (wrist HUD) and vr.04 (menu panel and its text).
            stepNote = counts + "; placement checked by ui.05 and vr.04";
        yield return Shot("vr-03-airport");
    }

    static string AuditCanvases(List<string> offenders)
    {
        offenders.Clear();
        int world = 0,
            overlay = 0,
            camera = 0,
            exempt = 0;
        foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
        {
            if (!canvas.isRootCanvas || !canvas.isActiveAndEnabled)
                continue;
            switch (canvas.renderMode)
            {
                case RenderMode.WorldSpace:
                    world++;
                    continue;
                case RenderMode.ScreenSpaceCamera:
                    camera++;
                    // Drawn into a render texture: already 3D, ui.world leaves it.
                    if (canvas.worldCamera != null && canvas.worldCamera.targetTexture != null)
                        continue;
                    break;
                default:
                    overlay++;
                    break;
            }
            var kind = CanvasRules.Classify(
                canvas,
                canvas.GetComponentsInChildren<Selectable>(true).Length > 0,
                canvas.GetComponentInChildren<MenuWindow>(true) != null
                    || canvas.GetComponentInParent<MenuWindow>(true) != null,
                out _
            );
            if (kind is CanvasKind.Hidden or CanvasKind.Fade)
                exempt++;
            else
                offenders.Add($"'{canvas.name}' ({canvas.renderMode}, {kind})");
        }
        return $"{world} world, {overlay} overlay, {camera} screen-camera, {exempt} left on screen by rule";
    }

    /// <summary>
    /// vr.04: the pause menu's settings are a world panel in front of the head (ui.world PlaceMenu), drawn on the window's
    /// own plate, readable, with the menu's full-screen dimmer hidden (BackdropStrip) and none of the game's rows under the
    /// window. Then a wall that comes after the rows were filled (<see cref="WallAfterFill"/>).
    /// </summary>
    IEnumerator SettingsPanel()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
        var rig = VRRig.Instance;
        if (root == null || rig == null || rig.Head == null)
        {
            Fail("no pause menu canvas or rig head");
            yield break;
        }
        // A menu still being pulled to a wall moves between the frames the pixels are compared in.
        yield return Until(
            () => TrackedOf(root) is { Settled: true, Retest: false },
            3f,
            "the menu did not settle"
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        var head = rig.Head;
        var window = SettingsWindow.On(vrTabMenu);
        var fails = new List<string>();
        // The content centre, not the canvas pivot, which sits off the window.
        if (!WorldCanvases.TryMenuCentre(root, out var centre))
            centre = root.transform.position;
        bool front = SelfTestChecks.InFront(
            head.position.ToNumerics(),
            head.forward.ToNumerics(),
            centre.ToNumerics(),
            out float distance,
            out float angle
        );
        // The shared rule allows 60 deg; a menu read without turning the head sits within Legibility's 45.
        if (!front || angle > Legibility.MaxOffViewDegrees)
            fails.Add("not in front of the head");
        if (root.renderMode != RenderMode.WorldSpace)
            fails.Add("not world space");
        // The text a player reads, not only the panel: the row label nearest the view, its size and angle.
        var label = LabelNearView(RowLabels(window), head);
        string read =
            label != null ? Readable("row label", label, head.forward, fails) : "no row label";
        if (label == null)
            fails.Add("no settings row label drawn");
        // The pause menu's full-canvas BG dimmer is a backdrop whatever UI.MenuPanels says.
        int hidden = WorldCanvases.HiddenBackdrops(root, out int unraycastable);
        if (hidden == 0)
            fails.Add("flat-screen backdrop left on the menu");
        // GraphicRaycaster skips depth -1 or culled graphics: a hidden dimmer must still block clicks behind it.
        if (unraycastable > 0)
            fails.Add("hidden backdrop no longer takes raycasts");
        int cells = vrTabMenu.GetComponentsInChildren<SettingsUICell>(false).Length;
        if (cells > 0)
            fails.Add($"{cells} of the game's own rows are active under the window");
        var plate = window.Plate;
        if (!plate.isActiveAndEnabled || plate.canvasRenderer.GetAlpha() * plate.color.a < 0.99f)
            fails.Add("the window's own plate is not drawn");
        var notes = new List<string>
        {
            $"canvas '{root.name}' {root.renderMode}, {distance:0.00} m, {angle:0} deg off the view, {read}, "
                + $"{hidden} backdrops hidden, {unraycastable} of them dropped from raycasts",
        };
        // Placed and readable by computation; now from the eye's own pixels.
        yield return PanelInEyes(root, "vr-04-settings-eye");
        yield return ShotAt("vr-04-settings", CentreOf(root.transform));
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;
        try
        {
            yield return WallAfterFill(fails, notes);
        }
        finally
        {
            DestroyTestWall();
        }
        if (stepOk)
            Conclude(fails, notes);
    }

    /// <summary>
    /// vr.04: a wall that holds the menu nearer is found only after the first rows were built. The rows of that fill, rows
    /// built later, the number pad and an open list must all be drawn on top of it, and none of them once the wall is gone.
    /// </summary>
    IEnumerator WallAfterFill(List<string> fails, List<string> notes)
    {
        // 1. No row kept, and the menu settled with room before it.
        SettingsWindow.Restore(vrTabMenu);
        MoreOpen(open: false);
        yield return Wait(0.3f);
        yield return OpenPauseMenu();
        if (!stepOk)
            yield break;
        var handler = FindAnyObjectByType<PauseMenuHandler>();
        var root = RootCanvasOf(handler);
        yield return Until(
            () => TrackedOf(root) is { Settled: true, Retest: false },
            3f,
            "the main page did not settle"
        );
        if (!stepOk)
            yield break;
        if (WorldCanvases.WallOnTopOf(handler))
        {
            Fail("set-up: a wall holds the menu here already");
            yield break;
        }

        // 2. Wall and settings in one frame: the first rows are built before the menu is tested against it.
        TestWall(0.6f);
        var page = handler.TransistionToPage<PauseMenuSettingsMenuPage>();
        var menu = page.sharedSettingsMenu;
        if (WorldCanvases.WallOnTopOf(menu))
            fails.Add("set-up: the wall was found before the rows were filled");
        // 3. Found, then rows built after the last mark.
        yield return Until(
            () =>
                WorldCanvases.WallOnTopOf(menu)
                && TrackedOf(root) is { Settled: true, Retest: false },
            3f,
            "the wall does not hold the menu on top"
        );
        if (!stepOk)
            yield break;
        var window = SettingsWindow.On(menu);
        var last = VRTab
            .BuildGroups()
            .FindLast(g => g.More.Count > 0 && HeadingOf(menu, g.Key) != null);
        VRTab.Place.ToggleMore(last.Key);
        GuideRows.Rebuild();
        yield return AllBuilt(menu);
        if (window.List.Pending > 0)
            fails.Add($"{window.List.Pending} rows are still to be built after 5 s");

        // 4. Each only looks at active graphics, so it is asked after each scroll.
        var opened = window.List.Items.First(i => i.Page == last.Key && i.Advanced);
        window.List.Bar.value = 0f;
        yield return Frames(3);
        OnTopNow("the top of the list");
        window.List.ScrollTo(opened);
        yield return Frames(3);
        OnTopNow($"the opened rows of {last.Title}");
        window.List.Bar.value = 1f;
        yield return Frames(3);
        OnTopNow("the last section");

        // 5. The pad and a list are built only now.
        var strength = RowOf("Comfort", "VignetteStrength");
        window.List.ScrollTo(strength);
        yield return Frames(2);
        NumberOf(strength).Box.onClick.Invoke();
        yield return Frames(2);
        OnTopNow("the number pad");
        yield return ShotAt("vr-04-wall", CentreOf(window.Plate.transform));
        window.Pad.Close();
        var language = window.List.Items.First(i => i.Setting is LanguageSetting);
        window.List.ScrollTo(language);
        yield return Frames(2);
        DropdownOf(language).Show();
        yield return Frames(3);
        OnTopNow("an open list");
        DropdownOf(language).Hide();
        yield return Wait(0.3f);

        // 6. Without the wall, in the same kept rows.
        ClosePause();
        yield return Until(
            () => !GUIManager.InPauseMenu && TrackedOf(root) is not { WasOpen: true },
            3f,
            "pause menu did not close"
        );
        DestroyTestWall();
        yield return Frames(2);
        yield return OpenSettingsPage();
        if (!stepOk)
            yield break;
        yield return Wait(1f);
        if (WorldCanvases.WallOnTopOf(menu))
            fails.Add("the menu is still drawn on top with the wall gone");
        foreach (
            var (what, text) in new[]
            {
                ("a row label", TextOf(strength, "Label")),
                ("a section name", window.EntryParts(window.Sections[0].Id).Name),
                ("a row built behind the wall", TextOf(opened, "Label")),
            }
        )
            if (text == null || OnTop.IsOnTop(text))
                fails.Add($"{what} is still drawn on top with the wall gone");
        VRTab.Place.ToggleMore(last.Key);
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        notes.Add("a wall that came after the fill: all drawn on top, and none without it");

        void OnTopNow(string where)
        {
            if (!OnTop.AllOnTop(window.Plate.transform))
                fails.Add($"behind the wall: something at {where}");
        }
    }

    /// <summary>The labels of the rows that are switched on.</summary>
    static IEnumerable<TMP_Text> RowLabels(SettingsWindow window)
    {
        foreach (var item in window.List.Items)
            if (item.View != null && item.View.gameObject.activeInHierarchy)
                yield return TextOf(item, "Label");
    }

    /// <summary>The drawn text of <paramref name="labels"/> nearest the head's view, or null.</summary>
    static TMP_Text LabelNearView(IEnumerable<TMP_Text> labels, Transform head)
    {
        TMP_Text best = null;
        float bestOff = float.MaxValue;
        foreach (var text in labels)
        {
            if (
                text == null
                || !text.isActiveAndEnabled
                || string.IsNullOrWhiteSpace(text.GetParsedText())
            )
                continue;
            float off = Vector3.Angle(head.forward, text.transform.position - head.position);
            if (off < bestOff)
            {
                bestOff = off;
                best = text;
            }
        }
        return best;
    }

    /// <summary>vr.222: the pause menu's main page has a dark plate behind it (<c>UI.MenuBackplate</c>, ui.world
    /// BackplateView) that hugs what the menu draws: each edge <see cref="MenuBackplate.MarginPixels"/> outside the
    /// drawn content, within 2 px, never a full-canvas 16:9 panel around smaller content and never a raycast target. The 70
    /// degree span cap is not judged: a menu sized to <c>UI.MenuWidth</c> always gets its plate.</summary>
    IEnumerator BackplateCheck() => PanelsOff(BackplateBody());

    IEnumerator BackplateBody()
    {
        if (!UIWorldFeature.Settings.MenuBackplate.Value)
        {
            stepSkip = "UI.MenuBackplate is off";
            yield break;
        }
        yield return OpenPauseMenu();
        if (!stepOk)
            yield break;
        var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
        if (root == null)
        {
            Fail("no pause menu canvas");
            yield break;
        }
        yield return Until(
            () => WorldCanvases.TryBackplate(root, out _, out _, out _, out _, out _, out _),
            2f,
            "no menu backplate on the pause menu"
        );
        if (!stepOk)
            yield break;
        // Past the page's settle and one slow re-measure (0.5 s).
        yield return Wait(1f);
        var notes = new List<string>();
        string bad = JudgePlate(root, "main page", notes);
        yield return ShotAt("vr-222-menu-backplate", CentreOf(root.transform));
        if (bad != null)
            Fail(bad + "; " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    /// <summary>
    /// vr.224: the pause menu's "Leave the expedition?" confirm (PauseMenuMainPage.cs:169) is blacked out over the
    /// ribbons on a monitor by ConfirmPage's BG; in VR, where that dimmer is hidden, the ribbons are hidden instead
    /// (<see cref="BackdropStrip.UpdateCover"/>), the plate fits the popup alone, and the ribbons come back on cancel.
    /// A manual run saw X/OK drawn over BACK/ACCOLADES with one plate round both.
    /// </summary>
    IEnumerator QuitConfirmCheck() => PanelsOff(QuitConfirmBody());

    IEnumerator QuitConfirmBody()
    {
        var gui = GUIManager.instance;
        var c = Character.localCharacter;
        if (gui == null || c == null)
        {
            Fail("no GUIManager or character");
            yield break;
        }
        c.input.pauseWasPressed = true;
        gui.UpdatePaused();
        yield return Until(
            () => GUIManager.InPauseMenu && FindAnyObjectByType<PauseMenuMainPage>() != null,
            5f,
            "pause menu did not open"
        );
        if (!stepOk)
            yield break;
        var page = FindAnyObjectByType<PauseMenuMainPage>();
        var root = RootCanvasOf(page);
        // The analyzer cannot see the game assembly's private members; both exist (PauseMenuMainPage.cs:169, :201).
#pragma warning disable BHA0003
        HarmonyLib
            .AccessTools.Method(typeof(PauseMenuMainPage), "OpenQuitConfirmWindow")
            .Invoke(page, null);
#pragma warning restore BHA0003
        // Past the cover's refit delay and one slow re-measure.
        yield return Wait(1f);
        var notes = new List<string>();
        int ribbons = ShownButtons(page, outsideConfirm: true);
        int popup = ShownButtons(page, outsideConfirm: false);
        string bad = JudgePlate(root, "quit confirm", notes);
        bool narrow =
            WorldCanvases.TryBackplate(root, out _, out var lo, out var hi, out _, out _, out _)
            && hi.x - lo.x < 800f;
        yield return ShotAt("vr-224-quit-confirm", CentreOf(root.transform));
        // The analyzer cannot see the game assembly's private members; both exist (PauseMenuMainPage.cs:169, :201).
#pragma warning disable BHA0003
        HarmonyLib
            .AccessTools.Method(typeof(PauseMenuMainPage), "ConfirmCancel")
            .Invoke(page, null);
#pragma warning restore BHA0003
        yield return Wait(0.5f);
        int back = ShownButtons(page, outsideConfirm: true);
        stepNote =
            $"confirm open: {ribbons} ribbon(s) shown, {popup} popup button(s) shown, plate content {hi.x - lo.x:0} px wide; "
            + $"after cancel {back} ribbon(s) shown; "
            + string.Join("; ", notes);
        if (popup == 0)
            Fail("the confirm's X/OK are not shown");
        else if (ribbons > 0)
            Fail($"{ribbons} pause ribbon(s) still drawn under the open confirm");
        else if (bad != null)
            Fail(bad);
        else if (!narrow)
            Fail("the plate still spans the pause ribbons, not the confirm alone");
        else if (back == 0)
            Fail("the pause ribbons did not come back after cancel");
    }

    /// <summary>Buttons of the pause main page drawn now (inherited alpha after canvas groups), outside its quit
    /// confirm or inside it.</summary>
    static int ShownButtons(PauseMenuMainPage page, bool outsideConfirm)
    {
        var confirm = page.confirmWindow.transform;
        int shown = 0;
        foreach (var b in page.GetComponentsInChildren<Button>(false))
        {
            if (b.transform.IsChildOf(confirm) == outsideConfirm || b.targetGraphic == null)
                continue;
            if (b.targetGraphic.canvasRenderer.GetInheritedAlpha() > 0.01f)
                shown++;
        }
        return shown;
    }

    /// <summary>
    /// vr.223: the settings window as drawn. With every page's button open, at the list's top, at its end and at each stop
    /// between: every text and control stands at least 12 units inside the window's crooked outline, text meets
    /// <see cref="ReadableText.MinDegrees"/>, and a fingertip can press every control (its plate has a depth). One scrollbar
    /// stands beside the rows, labels take at most two lines in English, a small step button is at least 1.8 degrees wide.
    /// Navy text on light plates reads in the eye's pixels (<see cref="DarkInkReads"/>). No text on the window has a halo,
    /// also the rows out of view, and every plate has the same outline after closing and opening.
    /// </summary>
    IEnumerator SettingsLayoutCheck()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        // The idle hands rest in front of the face, and with the passport they hold covered the lower rows (run 4).
        yield return HandsAside();
        MoreOpen(open: true);
        var fails = new List<string>();
        var notes = new List<string>();
        try
        {
            yield return GoToPage(menu, SettingCatalog.DefaultPage);
            yield return AllBuilt(menu);
            yield return LayoutBody(menu, fails, notes);
        }
        finally
        {
            MoreOpen(open: false);
        }
        if (stepOk)
            Conclude(fails, notes);
    }

    IEnumerator LayoutBody(SharedSettingsMenu menu, List<string> fails, List<string> notes)
    {
        var window = SettingsWindow.On(menu);
        var root = window.Plate.transform;
        var eye = VRRig.Instance.Head.position;
        // A menu held in front of a wall draws all of itself on top (live run 3a1b2f9).
        if (WorldCanvases.WallOnTopOf(menu) && !OnTop.AllOnTop(root))
            fails.Add("the menu is drawn on top of a wall but its settings are not");
        var bars = root.GetComponentsInChildren<Scrollbar>(false);
        if (bars.Length != 1 || bars[0] != window.List.Bar)
            fails.Add($"{bars.Length} scrollbars, want the one beside the rows");
        var outline = new List<Vector2>();
        window.Plate.Outline(outline);
        var judged = new HashSet<string>(StringComparer.Ordinal);
        float smallest = float.MaxValue,
            step = float.MaxValue;
        string smallestText = null;
        yield return WalkRows(
            window,
            () =>
            {
                float now = SmallestText(root, eye, out var what);
                if (now < smallest)
                    (smallest, smallestText) = (now, what);
                InsideOutline(window, outline, fails);
                foreach (var control in root.GetComponentsInChildren<Selectable>(false))
                    Pressable(control, judged, fails);
                foreach (var item in window.List.Items)
                    RowLooks(item);
            }
        );
        // A long section list shows the rest when it is scrolled.
        var side = window.SideView.GetComponent<ScrollRect>();
        foreach (var section in window.Sections)
        {
            var entry = window.EntryOf(section.Id);
            if (judged.Contains(entry.name))
                continue;
            side.content.anchoredPosition = new Vector2(
                0f,
                VRTabColumn.ClampScroll(
                    -((RectTransform)entry.transform).anchoredPosition.y,
                    side.content.rect.height,
                    side.viewport.rect.height
                )
            );
            yield return Frames(2);
            Pressable(entry, judged, fails);
            if (!judged.Contains(entry.name))
                fails.Add($"the entry {section.Title} never came into view");
        }
        notes.Add(
            F(
                $"smallest text {smallest:0.00} deg ({smallestText}), small steps {step:0.00} deg, {judged.Count} controls"
            )
        );
        if (smallest < LeastTextDegrees)
            fails.Add(
                F($"text {smallestText} is {smallest:0.00} deg, under {ReadableText.MinDegrees}")
            );
        if (step < 1.75f)
            fails.Add(F($"a small step button is {step:0.00} deg wide"));
        yield return ShotAt("vr-223-vr-tab-end", CentreOf(root), 0f, hideBody: true);
        window.List.Bar.value = 0f;
        yield return Frames(2);
        yield return ShotAt("vr-223-vr-tab", CentreOf(root), 0f, hideBody: true);
        yield return DarkInkReads(window, fails, notes);
        if (!stepOk)
            yield break;

        // No halo on any row, built or out of view, right after a scan.
        WorldCanvases.Restrip(menu);
        yield return Frames(3);
        var halos = Halos(root);
        if (halos.Count > 0)
            fails.Add($"{halos.Count} texts of the window have a halo: {string.Join(", ", halos)}");
        int hidden = TrackedOf(RootCanvasOf(menu))?.Hidden.Count ?? 0;
        notes.Add(
            hidden > 0
                ? $"no halo with {hidden} graphics hidden"
                : "halo not judged: nothing hidden"
        );

        var before = Outlines(root);
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        yield return AllBuilt(menu);
        var after = Outlines(root);
        int changed = 0;
        foreach (var pair in before)
            if (after.TryGetValue(pair.Key, out var points) && points != pair.Value)
                changed++;
        if (changed > 0 || before.Count == 0)
            fails.Add($"{changed} of {before.Count} plates have another outline after reopening");

        void RowLooks(SettingItem item)
        {
            if (item.View == null || !item.View.gameObject.activeInHierarchy)
                return;
            var label = TextOf(item, "Label");
            label.ForceMeshUpdate();
            var line = $"the label '{label.text}' takes {label.textInfo.lineCount} lines";
            if (
                LocalizedText.CURRENT_LANGUAGE == LocalizedText.Language.English
                && label.textInfo.lineCount > 2
                && !fails.Contains(line)
            )
                fails.Add(line);
            if (NumberOf(item) is not { } number)
                return;
            var button = (RectTransform)StepButton(number, "Small up").transform;
            step = Mathf.Min(
                step,
                ReadableText.Degrees(
                    button.rect.width * button.lossyScale.x,
                    Vector3.Distance(eye, button.position)
                )
            );
        }
    }

    /// <summary>vr.223: navy letters on a light plate, in the eye's own pixels: the lit section, a number and a chosen
    /// choice of General reach <see cref="Contrast.MinText"/> against their plate. Their colours always did, and the letters
    /// were still too thin to read (<see cref="UiLook.DarkInkDilate"/>).</summary>
    IEnumerator DarkInkReads(SettingsWindow window, List<string> fails, List<string> notes)
    {
        var list = window.List;
        var texts = new List<(string Name, TMP_Text Text)>
        {
            ("the lit section", window.EntryParts(list.Lit).Name),
        };
        var seen = list
            .Items.Where(i =>
                !i.Drawn.Locked
                && i.View != null
                && Within((RectTransform)i.View.transform, list.Viewport, horizontal: false)
            )
            .ToList();
        if (seen.Select(NumberOf).FirstOrDefault(n => n != null) is { } number)
            texts.Add(("a number", number.Box.GetComponentInChildren<TMP_Text>()));
        if (seen.Select(i => ChoicesOf(i).Find(IsChosen)).FirstOrDefault(b => b != null) is { } on)
            texts.Add(("a chosen choice", on.GetComponentInChildren<TMP_Text>()));
        if (texts.Count < 3)
            fails.Add($"only {texts.Count} of 3 navy texts in view to judge");

        var cam = VRRig.Instance.HeadCamera;
        var display = XRRuntimeInfo.Display;
        if (cam == null || display == null || display.GetRenderPassCount() == 0)
        {
            fails.Add("no head camera or XR display to read an eye from");
            yield break;
        }
        var shown = new EyeImages(display.GetRenderPassCount());
        var hidden = new EyeImages(display.GetRenderPassCount());
        // Even held aside, the hands and the passport cover the lower rows.
        HideBody(true);
        try
        {
            yield return Frames(2);
            yield return ReadEyes(cam, display, shown);
            foreach (var (_, text) in texts)
                text.canvasRenderer.SetAlpha(0f);
            yield return Frames(2);
            yield return ReadEyes(cam, display, hidden);
        }
        finally
        {
            HideBody(false);
            foreach (var (_, text) in texts)
                if (text != null)
                    text.canvasRenderer.SetAlpha(1f);
        }
        if ((shown.Problem ?? hidden.Problem) is { } problem)
        {
            notes.Add("navy text not judged: " + problem);
            yield break;
        }
        foreach (var (name, text) in texts)
        {
            var points = new List<Vector3>();
            DrawnGraphics(text.rectTransform, new List<Graphic>(), points);
            var box = EyeBox(shown, 0, points, out float inside);
            if (box.Area == 0 || inside < WidgetPixels.MinInside)
            {
                notes.Add($"{name} '{text.text}' is out of the eye's view");
                continue;
            }
            float ratio = WidgetPixels.InkRatio(
                shown.Pixels[0],
                hidden.Pixels[0],
                shown.Width,
                box
            );
            if (ratio < 1.05f)
            {
                fails.Add(
                    $"{name} '{text.text}': hiding it changes nothing in the eye, it is covered"
                );
                continue;
            }
            var line = F($"{name} '{text.text}' reads {ratio:0.0}:1 in the eye");
            notes.Add(line);
            if (ratio < Contrast.MinText)
                fails.Add(F($"{line}, under {Contrast.MinText}"));
        }
    }

    /// <summary>A fingertip can press the control: <c>MenuPoke</c> compares what lies over it with its plate's depth. One
    /// outside its scroll view is not judged; one that was goes into <paramref name="judged"/>.</summary>
    static void Pressable(Selectable control, HashSet<string> judged, List<string> fails)
    {
        var plate = control.targetGraphic;
        if (plate != null && MaskedOut(plate))
            return;
        judged.Add(control.name);
        var line =
            $"the control '{control.name}' has no plate in the batch, a poke on it is refused";
        if ((plate == null || plate.depth < 0) && !fails.Contains(line))
            fails.Add(line);
    }

    /// <summary>Texts and controls of the window nearer than 12 units to its drawn edge.</summary>
    static void InsideOutline(SettingsWindow window, List<Vector2> outline, List<string> fails)
    {
        var root = window.Plate.rectTransform;
        var corners = new Vector3[4];
        foreach (var graphic in root.GetComponentsInChildren<Graphic>(false))
        {
            bool shown =
                graphic is TMP_Text { text.Length: > 0 }
                || (graphic is CutPlate && graphic.canvasRenderer.GetColor().a > 0.01f);
            if (!shown || !graphic.enabled || graphic == window.Plate || MaskedOut(graphic))
                continue;
            graphic.rectTransform.GetWorldCorners(corners);
            Vector2 a = root.InverseTransformPoint(corners[0]),
                b = root.InverseTransformPoint(corners[2]);
            // Only the part a scroll view shows.
            if (graphic.GetComponentInParent<RectMask2D>() is { } mask)
            {
                mask.rectTransform.GetWorldCorners(corners);
                a = Vector2.Max(a, root.InverseTransformPoint(corners[0]));
                b = Vector2.Min(b, root.InverseTransformPoint(corners[2]));
                if (a.x >= b.x || a.y >= b.y)
                    continue;
            }
            float gap = Clearance(Rect.MinMaxRect(a.x, a.y, b.x, b.y), outline);
            var line = $"'{graphic.name}' of '{graphic.transform.parent.name}'";
            if (gap < 12f && !fails.Exists(f => f.StartsWith(line, StringComparison.Ordinal)))
                fails.Add(F($"{line} is {gap:0.0} units inside the window's edge, under 12"));
        }
    }

    /// <summary>The points of every plate under <paramref name="root"/>, by its place in the hierarchy.</summary>
    static Dictionary<string, string> Outlines(Transform root)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        var points = new List<Vector2>();
        foreach (var plate in root.GetComponentsInChildren<CutPlate>(false))
        {
            plate.Outline(points);
            all[NameChain(plate.transform, root)] = string.Join(
                " ",
                points.ConvertAll(p => F($"{p.x:0.0},{p.y:0.0}"))
            );
        }
        return all;
    }

    /// <summary>Names from <paramref name="root"/> down to <paramref name="t"/>, for a step's note.</summary>
    static string NameChain(Transform t, Transform root)
    {
        var chain = t.name;
        for (var up = t.parent; up != null && up != root; up = up.parent)
            chain = up.name + "/" + chain;
        return chain;
    }

    /// <summary>One vr.222 check of the plate on <paramref name="root"/>; null when it passes.</summary>
    static string JudgePlate(Canvas root, string page, List<string> notes)
    {
        if (
            !WorldCanvases.TryBackplate(
                root,
                out var plate,
                out var lo,
                out var hi,
                out var canvas,
                out bool raycast,
                out float span
            )
        )
            return $"{page}: no menu backplate shown";
        var centre = new System.Numerics.Vector2(plate.center.x, plate.center.y);
        var size = new System.Numerics.Vector2(plate.width, plate.height);
        bool fits = MenuBackplate.FitsContent(
            centre,
            size,
            new System.Numerics.Vector2(lo.x, lo.y),
            new System.Numerics.Vector2(hi.x, hi.y),
            MenuBackplate.MarginPixels,
            2f
        );
        bool full = MenuBackplate.IsFullPanel(
            size,
            new System.Numerics.Vector2(hi.x - lo.x, hi.y - lo.y),
            MenuBackplate.MarginPixels,
            new System.Numerics.Vector2(canvas.x, canvas.y)
        );
        notes.Add(
            $"{page}: plate {plate.width:0}x{plate.height:0} px around content {hi.x - lo.x:0}x{hi.y - lo.y:0} on a "
                + $"{canvas.x:0}x{canvas.y:0} canvas, {span:0} deg wide, raycast target {raycast}"
        );
        return !fits
                ? $"{page}: plate edges not {MenuBackplate.MarginPixels:0} px outside the content"
            : full ? $"{page}: plate is a full-canvas panel around smaller content"
            : raycast ? $"{page}: plate takes raycasts"
            : null;
    }

    /// <summary>
    /// vr.266: a menu's plate and placement count only what its scroll list shows. The step builds its own list on
    /// the open pause menu (a RectMask2D viewport near the canvas's bottom edge, rows four times its height), so it
    /// runs on any rig, whether or not a game tab scrolls. The list is scrolled to its top, then its end. Rows out of
    /// the viewport draw nothing, so the plate's content bounds stay put within 4 px (WorldCanvases.Clip cuts each
    /// graphic to the masks above it, the rule HudPlate.Visible uses). Counted whole, the rows hanging below the view
    /// at the top would stretch the plate to the canvas's bottom edge.
    /// </summary>
    IEnumerator PlateMaskCheck() => PanelsOff(PlateMaskBody());

    IEnumerator PlateMaskBody()
    {
        if (!UIWorldFeature.Settings.MenuBackplate.Value)
        {
            stepSkip = "UI.MenuBackplate is off";
            yield break;
        }
        yield return OpenPauseMenu();
        if (!stepOk)
            yield break;
        var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
        if (root == null)
        {
            Fail("no pause menu canvas");
            yield break;
        }
        var list = BuildMaskList((RectTransform)root.transform, out var viewport);
        try
        {
            // Past the plate's slow re-measure (0.5 s) after each scroll.
            list.verticalNormalizedPosition = 1f;
            yield return Wait(1f);
            bool atTop = WorldCanvases.TryBackplate(
                root,
                out _,
                out var lo1,
                out var hi1,
                out _,
                out _,
                out _
            );
            int hiddenTop = OutOfView(list, viewport, root);
            list.verticalNormalizedPosition = 0f;
            yield return Wait(1f);
            bool atEnd = WorldCanvases.TryBackplate(
                root,
                out _,
                out var lo2,
                out var hi2,
                out _,
                out _,
                out _
            );
            int hiddenEnd = OutOfView(list, viewport, root);
            yield return ShotAt("vr-266-menu-plate-masks", CentreOf(root.transform));
            var d1 = lo1 - lo2;
            var d2 = hi1 - hi2;
            float drift = Mathf.Max(
                Mathf.Max(Mathf.Abs(d1.x), Mathf.Abs(d1.y)),
                Mathf.Max(Mathf.Abs(d2.x), Mathf.Abs(d2.y))
            );
            var note =
                $"test list: plate content {lo1}..{hi1} at the top ({hiddenTop} rows out of view on the canvas), "
                + $"{lo2}..{hi2} at the end ({hiddenEnd}), {drift:0} px apart";
            if (!atTop || !atEnd)
                Fail("no menu backplate shown; " + note);
            else if (hiddenTop == 0 || hiddenEnd == 0)
                Fail("the test list hung no row out of its view on the canvas; " + note);
            else if (drift > 4f)
                Fail(
                    "the plate moved with the scroll: rows out of the list's view were counted; "
                        + note
                );
            else
                stepNote = note;
        }
        finally
        {
            Destroy(list.gameObject);
        }
    }

    /// <summary>
    /// vr.266: a scroll list owned by the step, on <paramref name="canvas"/>: a 360x160 px RectMask2D viewport whose
    /// bottom sits 200 px above the canvas's bottom edge, and 16 rows of 40 px. Scrolled to the top, rows hang below
    /// the view down to the canvas's edge; scrolled to the end, they hang above it.
    /// </summary>
    static ScrollRect BuildMaskList(RectTransform canvas, out RectTransform viewport)
    {
        const float Width = 360f;
        const float ViewHeight = 160f;
        const float Row = 40f;
        const int Rows = 16;
        int layer = canvas.gameObject.layer;
        RectTransform Child(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = layer };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }
        var box = Child("PeakXR_SelfTestMaskList", canvas);
        box.anchorMin = box.anchorMax = box.pivot = new Vector2(0.5f, 0f);
        box.anchoredPosition = new Vector2(0f, 200f);
        box.sizeDelta = new Vector2(Width, ViewHeight);
        viewport = Child("Viewport", box);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.sizeDelta = Vector2.zero;
        viewport.gameObject.AddComponent<RectMask2D>();
        var content = Child("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = new Vector2(0f, Rows * Row);
        for (int i = 0; i < Rows; i++)
        {
            var row = Child("Row" + i, content);
            row.anchorMin = new Vector2(0f, 1f);
            row.anchorMax = Vector2.one;
            row.pivot = new Vector2(0.5f, 1f);
            row.anchoredPosition = new Vector2(0f, -i * Row);
            row.sizeDelta = new Vector2(0f, Row - 6f);
            row.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, 0.6f);
        }
        var list = box.gameObject.AddComponent<ScrollRect>();
        list.viewport = viewport;
        list.content = content;
        list.horizontal = false;
        list.movementType = ScrollRect.MovementType.Clamped;
        list.inertia = false;
        Canvas.ForceUpdateCanvases();
        return list;
    }

    /// <summary>vr.266: graphics of the list drawn on the canvas but wholly outside its viewport.</summary>
    int OutOfView(ScrollRect list, RectTransform viewport, Canvas root)
    {
        var space = (RectTransform)root.transform;
        var view = CanvasRect(viewport, space);
        int n = 0;
        foreach (var g in list.content.GetComponentsInChildren<Graphic>(false))
        {
            if (g.color.a < 0.01f)
                continue;
            var r = CanvasRect(g.rectTransform, space);
            if (!r.Overlaps(view) && r.Overlaps(space.rect))
                n++;
        }
        return n;
    }

    Rect CanvasRect(RectTransform rt, RectTransform space)
    {
        rt.GetWorldCorners(edgeCorners);
        Vector2 a = space.InverseTransformPoint(edgeCorners[0]);
        Vector2 b = space.InverseTransformPoint(edgeCorners[2]);
        return Rect.MinMaxRect(
            Mathf.Min(a.x, b.x),
            Mathf.Min(a.y, b.y),
            Mathf.Max(a.x, b.x),
            Mathf.Max(a.y, b.y)
        );
    }

    /// <summary>Samples the next level load in the background for vr.05; its own coroutine, so 04-beach is untouched.</summary>
    void StartLoadWatch()
    {
        if (!VRRun || !VRSession.Active)
            return;
        loadWatching = true;
        void Failed(Exception e) =>
            loadError = e == null ? "timeout" : $"{e.GetType().Name}: {e.Message}";
        StartCoroutine(Guard(WatchLoading(), Now + 300f, Failed));
        StartCoroutine(Guard(SampleLoadFrames(), Now + 300f, Failed));
        StartCoroutine(Guard(WatchFlight(), Now + 300f, Failed));
        beachWatching = true;
        StartCoroutine(
            Guard(
                WatchBeach(),
                Now + 330f,
                e =>
                {
                    beachError = e == null ? "timeout" : $"{e.GetType().Name}: {e.Message}";
                    beachWatching = false;
                    beachWatchDone = true;
                }
            )
        );
    }

    /// <summary>
    /// For vr.561: samples the view through the next level load and the beach wake-up after it, beside
    /// <see cref="WatchLoading"/> (whose flag vr.05 clears). Runs its own copy of the product's <see cref="BeachWake"/>
    /// rule, seeded when <see cref="RunFlowRuntime.WakeStartedAt"/> moves and fed the same inputs
    /// (RunFlowRuntime.UpdateWake), so the frames the body lies on the sand are known. Never yields a shot: the
    /// sampling must not pause.
    /// </summary>
    IEnumerator WatchBeach()
    {
        try
        {
            beachSeenStart = RunFlowRuntime.WakeStartedAt;
            float end = Now + 30f;
            while (!LoadingScreenHandler.loading)
            {
                if (!beachWatching)
                {
                    beachWatchEnd = "given up";
                    yield break;
                }
                if (Now > end)
                {
                    beachWatchEnd = "no load seen";
                    yield break;
                }
                yield return null;
            }
            float loadEndAt = -1f;
            float clearSince = -1f;
            bool roomWas = LoadingSpace.RoomUp;
            while (true)
            {
                if (!beachWatching)
                {
                    beachWatchEnd = "given up";
                    yield break;
                }
                bool loading = LoadingScreenHandler.loading;
                if (!loading && loadEndAt < 0f)
                    loadEndAt = Now;
                float now = Time.unscaledTime;
                var c = Character.localCharacter;
                bool body = c != null && c.data != null;
                // RunFlowRuntime.BeachFalling: passedOutOnTheBeach (3 s) and the Fall(7) ragdoll.
                bool lying = body && (c.data.passedOutOnTheBeach > 0f || c.data.fallSeconds > 0f);
                if (beachMirror == null && RunFlowRuntime.WakeStartedAt != beachSeenStart)
                {
                    beachWakeSeen = true;
                    beachWakeInLoad = loading;
                    beachWakeAt = RunFlowRuntime.WakeStartedAt;
                    beachMirror = new BeachWake();
                    beachMirror.Start();
                    lastMirrorAt = beachWakeAt;
                }
                bool wasActive = false;
                if (beachMirror != null)
                {
                    wasActive = beachMirror.Active;
                    var hip = body && c.refs.hip != null ? c.refs.hip.Rig : null;
                    float speed = hip != null ? hip.linearVelocity.magnitude : 0f;
                    beachMirror.Update(now - lastMirrorAt, lying, body && c.data.isGrounded, speed);
                    lastMirrorAt = now;
                    if (wasActive && !beachMirror.Active)
                    {
                        beachEndReason =
                            !lying ? "body up"
                            : now - beachWakeAt >= BeachWake.Budget ? "budget"
                            : "rested off the ground";
                        beachEndInRoom = LoadingSpace.RoomUp;
                    }
                }
                // Load frames count only once the wake started; the frame the mirror ends on does not (the product's
                // fade-in may already have begun within it).
                bool busy = beachMirror != null && (loading || (wasActive && beachMirror.Active));
                bool room = LoadingSpace.RoomUp;
                if (roomWas && !room)
                    beachRoomDownAt = now;
                roomWas = room;
                float drawn = Mathf.Max(FadeView.Alpha, room ? 1f : 0f);
                beachTrace.Sample(now, VRFade.Target, drawn, busy, false);
                bool black = drawn >= FadeTrace.Black;
                if (beachMirror == null && !black)
                    beachPreWakeUncovered++;
                if (busy && !black)
                {
                    if (beachUncoveredFirst < 0f)
                        beachUncoveredFirst = now;
                    beachUncoveredLast = now;
                }
                if (beachMirror != null && !beachMirror.Active && lying)
                    beachLyingAfter++;
                if (loadEndAt >= 0f)
                {
                    // Clear counts only once the wake has ended: a view open under a lying body is the fault, not the end.
                    bool clear =
                        (beachMirror == null || !beachMirror.Active)
                        && VRFade.Target <= FadeTrace.Clear
                        && drawn <= FadeTrace.Clear;
                    clearSince =
                        !clear ? -1f
                        : clearSince < 0f ? Now
                        : clearSince;
                    if (beachMirror == null && Now - loadEndAt >= 10f)
                    {
                        beachWatchEnd = "clear, no wake-up";
                        yield break;
                    }
                    if (
                        beachMirror != null
                        && !beachMirror.Active
                        && clearSince >= 0f
                        && Now - clearSince >= 1f
                    )
                    {
                        beachWatchEnd = "clear";
                        yield break;
                    }
                    if (Now - loadEndAt >= 30f)
                    {
                        beachWatchEnd = "timeout";
                        yield break;
                    }
                }
                yield return null;
            }
        }
        finally
        {
            beachWatching = false;
            beachWatchDone = true;
        }
    }

    /// <summary>While <c>LoadingScreenHandler.loading</c>: is ui.menu's loading space shown, and is the game
    /// camera culled to nothing under it (LoadingSpace.HideGameCamera)?</summary>
    IEnumerator WatchLoading()
    {
        float end = Now + 30f;
        while (!LoadingScreenHandler.loading)
        {
            if (!loadWatching || Now > end)
                yield break;
            yield return null;
        }
        loadSeen = true;
        var space = FindAnyObjectByType<LoadingSpace>();
        float shownAt = -1f;
        while (LoadingScreenHandler.loading && loadWatching)
        {
            if (space != null && space.Shown)
            {
                loadShownFrames++;
                if (shownAt < 0f)
                    shownAt = Now;
                var main = MainCamera.instance;
                var cam = main != null ? main.GetComponent<Camera>() : null;
                if (cam != null)
                {
                    if (cam.cullingMask == 0)
                        loadCulledFrames++;
                    else
                        loadOpenFrames++;
                }
                // A level load runs ~15 s at a low frame rate; by 3 s the screen's own art has animated in.
                if (!loadShot && Now - shownAt > 3f)
                {
                    loadShot = true;
                    yield return Shot("vr-05-loading");
                    continue;
                }
            }
            yield return null;
        }
    }

    /// <summary>The longest frame of the next load, for the game and for the headset. Beside <see cref="WatchLoading"/>,
    /// whose shot would hide the long frame; never yields one itself.</summary>
    IEnumerator SampleLoadFrames()
    {
        float end = Now + 30f;
        while (!LoadingScreenHandler.loading)
        {
            if (!loadWatching || Now > end)
                yield break;
            yield return null;
        }
        FrameKeeper.StartMeasure();
        while (LoadingScreenHandler.loading)
        {
            if (!loadWatching)
                yield break;
            // After the wait: a frame's length is known only in the next one, also for the load's last frame.
            yield return null;
            loadGameLongest = Mathf.Max(loadGameLongest, Time.unscaledDeltaTime * 1000f);
        }
        loadHeadsetLongest = FrameKeeper.LongestGap;
        loadMeasured = true;
    }

    /// <summary>What is wrong with the headset's frames during the load, or null. Judged only where
    /// <see cref="FrameKeeper"/> works: Direct3D 12 with XR.KeepPicture on.</summary>
    string HeadsetFramesFault()
    {
        if (!FrameKeeper.Active)
        {
            bool expected =
                BootstrapFeature.KeepPicture.Value
                && SystemInfo.graphicsDeviceType
                    == UnityEngine.Rendering.GraphicsDeviceType.Direct3D12;
            return expected ? "XR.KeepPicture is on, but the last picture is not kept" : null;
        }
        if (!loadMeasured || loadHeadsetLongest <= 0)
            return "the headset's frames were not measured during the load";
        return loadHeadsetLongest > MaxHeadsetGapMs
            ? $"the headset got no new frame for {loadHeadsetLongest:0} ms (limit {MaxHeadsetGapMs:0})"
            : null;
    }

    /// <summary>vr.05: what <see cref="WatchLoading"/> and <see cref="SampleLoadFrames"/> saw during 04-beach.</summary>
    IEnumerator LoadingCheck()
    {
        loadWatching = false;
        var flightFault = FlightFault(out var flightNote);
        var note =
            $"loading space shown {loadShownFrames} frames, game camera mask 0 in {loadCulledFrames}, "
            + $"not 0 in {loadOpenFrames}, screenshot {loadShot}; game's longest frame {loadGameLongest:0} ms, "
            + (
                FrameKeeper.Active
                    ? $"headset's longest gap {loadHeadsetLongest:0} ms"
                    : $"headset's frames not kept ({SystemInfo.graphicsDeviceType}, XR.KeepPicture {BootstrapFeature.KeepPicture.Value})"
            )
            + "; "
            + flightNote;
        if (loadError != null)
            Fail($"watch {loadError}; {note}");
        else if (!loadSeen)
            Fail("no level load seen");
        // Before the room's SKIP: the headset's frames do not depend on the room.
        else if (HeadsetFramesFault() is { } fault)
            Fail($"{fault}; {note}");
        // The load already ran, so the setting cannot be forced for it: a SKIP, not a pass that proved nothing.
        else if (!Setting("UI.Loading", "LoadingSpace", true))
            stepSkip = "UI.Loading.LoadingSpace is off; " + note;
        else if (loadShownFrames == 0)
            Fail("loading space never shown while loading");
        else if (loadCulledFrames == 0 && loadOpenFrames > 0)
            Fail("game camera kept its cullingMask: " + note);
        else if (flightFault != null)
            Fail($"{flightFault}; {note}");
        else
            stepNote = note;
        yield break;
    }

    /// <summary>vr.06: after the beach load, every VR feature active, own avatar posed, HUD in the world, no stuck fade.</summary>
    IEnumerator FeaturesCheck()
    {
        var fails = new List<string>();
        var notes = new List<string>();
        var inactive = new List<string>();
        int vrFeatures = 0;
        foreach (var f in FeatureManager.Features)
        {
            if (!f.VROnly)
                continue;
            vrFeatures++;
            if (f.State != FeatureState.Active)
                inactive.Add($"{f.Id}={f.State}");
        }
        notes.Add($"{vrFeatures - inactive.Count}/{vrFeatures} VR features active");
        if (inactive.Count > 0)
            fails.Add("not active: " + string.Join(", ", inactive));

        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null)
            fails.Add("no AvatarPoseDriver on the local character");
        else
        {
            var pose = driver.Pose;
            notes.Add(
                $"pose {Time.time - driver.LastPoseTime:0.00} s old, head {pose.HasHead}, hands {pose.HasLeftHand}/{pose.HasRightHand}"
            );
            if (!driver.HasFreshPose)
                fails.Add("avatar pose stale");
        }

        var gui = GUIManager.instance;
        var hud = gui != null ? gui.hudCanvas : null;
        if (hud == null)
            fails.Add("no HUD canvas");
        else
        {
            // World space only: ui.05 checks the HUD is placed in view and readable.
            notes.Add("HUD " + hud.renderMode + " (placement: ui.05)");
            if (hud.renderMode != RenderMode.WorldSpace)
                fails.Add("HUD not world space");
        }

        var vignette = Vignette();
        notes.Add(
            vignette != null
                ? $"vignette present, shown {vignette.gameObject.activeSelf}"
                : "vignette not built yet (built on first show)"
        );

        yield return WaitFor(() => VRFade.Target <= 0f, 5f);
        notes.Add($"fade target {VRFade.Target:0.00}, drawn {FadeView.Alpha:0.00}");
        if (VRFade.Target > 0f)
            fails.Add("fade stuck");
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.07: a knockback through the game's RPC (<c>Character.RPCA_AddForceAtPosition</c>, decomp
    /// Assembly-CSharp/Character.cs:460, sent the way <c>AddForceAtPosition</c> :454 does) pulses comfort.events'
    /// vignette, which is open again within 2 s; then a warp to spawn (<c>Character.WarpToSpawn</c>) leaves <see cref="VRFade.Target"/> at 0.
    /// </summary>
    IEnumerator ComfortCheck()
    {
        Recover();
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null || rig.Head == null)
        {
            Fail("no character or rig");
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        yield return WaitFor(() => ComfortEventsRuntime.VignetteBoost <= 0f, 5f);
        if (ComfortEventsRuntime.VignetteBoost > 0f)
        {
            Fail(
                F(
                    $"vignette never relaxed before the trigger: boost {ComfortEventsRuntime.VignetteBoost:0.00}"
                )
            );
            yield break;
        }

        var back = -Vector3.ProjectOnPlane(rig.Head.forward, Vector3.up).normalized;
        if (back.sqrMagnitude < 0.5f)
            back = Vector3.back;
        c.photonView.RPC(
            "RPCA_AddForceAtPosition",
            RpcTarget.All,
            back * KnockbackForce,
            c.Center,
            1f
        );
        var pulse = new PulseWatch();
        bool meshShown = false;
        bool shot = false;
        float prevBoost = 0f;
        float start = Now;
        while (Now - start < 3f)
        {
            float boost = ComfortEventsRuntime.VignetteBoost;
            pulse.Sample(boost, Now - start);
            var mesh = Vignette();
            bool ringUp = mesh != null && mesh.gameObject.activeInHierarchy;
            meshShown |= ringUp;
            // At the pulse's peak with the ring drawn: the first rising frame showed hardly any ring.
            if (pulse.Rose && ringUp && boost < prevBoost && !shot)
            {
                shot = true;
                yield return Shot("vr-07-knockback");
                continue;
            }
            prevBoost = boost;
            yield return null;
        }
        if (!shot)
            yield return Shot("vr-07-knockback");
        notes.Add(
            $"knockback pulse peak {pulse.Peak:0.00}, open after {pulse.SettleSeconds:0.00} s, ring shown {meshShown}"
        );
        if (!pulse.Rose)
            fails.Add("no vignette pulse");
        else if (!pulse.Settled || pulse.SettleSeconds > 2f)
            fails.Add("vignette not open within 2 s");
        else if (!meshShown)
            fails.Add("vignette ring not shown");

        // A teleport inside the segment: a segment jump here would leave the later segment loop revisiting
        // segments, which throws in vanilla SingleItemSpawner.TrySpawnItems.
        if (!SandboxActions.WarpToSpawn())
            fails.Add(SandboxActions.LastMessage);
        else
        {
            var fade = new PulseWatch();
            float warpAt = Now;
            while (Now - warpAt < 3f)
            {
                fade.Sample(VRFade.Target, Now - warpAt);
                yield return null;
            }
            float settleAt = Now;
            while (VRFade.Target > 0f && Now - settleAt < 10f)
            {
                fade.Sample(VRFade.Target, Now - warpAt);
                yield return null;
            }
            notes.Add(
                $"warp to spawn: fade peak {fade.Peak:0.00}, target {VRFade.Target:0.00} {Now - settleAt:0.0} s after"
            );
            if (VRFade.Target > 0f)
                fails.Add("VRFade.Target stuck after the warp");
            var warped = VRRig.Instance;
            if (
                warped != null
                && VRFade.Target < 0.99f
                && Rig.RigDriver.EyeInside(warped.Head.position)
            )
                fails.Add("the eye is inside rock and the view is not black after the warp");
            Recover();
        }
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.235: a 1 s fall through the game's RPC (<c>Character.RPCA_Fall</c>, decomp Assembly-CSharp/Character.cs:1792)
    /// pulses comfort.events' vignette at the ragdoll onset (the default <c>ComfortEvents.Ragdoll</c> VignettePulse),
    /// which is open again within 2 s.
    /// </summary>
    IEnumerator RagdollVignetteCheck()
    {
        Recover();
        var c = Character.localCharacter;
        if (c == null)
        {
            Fail("no character");
            yield break;
        }
        var treatment = ComfortEventsConfig.Treatment(ComfortEvent.Ragdoll);
        if (treatment != ComfortTreatment.VignettePulse || ComfortEventsConfig.Intensity <= 0f)
        {
            stepSkip =
                $"ComfortEvents.Ragdoll is {treatment}, Intensity {ComfortEventsConfig.Intensity:0.00}";
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        yield return WaitFor(() => ComfortEventsRuntime.VignetteBoost <= 0f, 5f);
        if (ComfortEventsRuntime.VignetteBoost > 0f)
        {
            Fail(
                F(
                    $"vignette never relaxed before the trigger: boost {ComfortEventsRuntime.VignetteBoost:0.00}"
                )
            );
            yield break;
        }
        c.photonView.RPC("RPCA_Fall", RpcTarget.All, 1f, 0f);
        var pulse = new PulseWatch();
        float start = Now;
        while (Now - start < 3f)
        {
            pulse.Sample(ComfortEventsRuntime.VignetteBoost, Now - start);
            yield return null;
        }
        notes.Add($"ragdoll pulse peak {pulse.Peak:0.00}, open after {pulse.SettleSeconds:0.00} s");
        if (!pulse.Rose)
            fails.Add("no vignette pulse at the ragdoll onset");
        else if (!pulse.Settled || pulse.SettleSeconds > 2f)
            fails.Add("vignette not open within 2 s");
        yield return WaitFor(() => c.data.fallSeconds <= 0f, 3f);
        Recover();
        Conclude(fails, notes);
    }

    // ---------------------------------------------------------------- VR helpers

    void Conclude(List<string> fails, List<string> notes)
    {
        var all = string.Join("; ", notes);
        if (fails.Count > 0)
            Fail(string.Join("; ", fails) + " | " + all);
        else
            stepNote = all;
    }

    /// <summary>
    /// vr.580c: the pause menu's main page over sunlit snow (run in the Alpine segment, <see cref="SnowSteps"/>), first with
    /// <c>UI.MenuPanels</c> on (a game panel drawn and no PeakXR plate, or the plate where the page has no panel), then
    /// off (the adaptive plate, measured). It proves the path and a bright scene; readability is judged by eye on the
    /// two shots, because <see cref="BackdropProbe"/> measures only canvases whose plate is shown. A plate still unmeasured with
    /// <c>UI.MenuBackplate</c> and <c>UI.MenuBackplateAdaptive</c> forced on is a probe fault, not a dark scene.
    /// </summary>
    IEnumerator MenuPanelsSnowCheck()
    {
        var map = Zorro.Core.Singleton<MapHandler>.Instance;
        Biome.BiomeType? biome = map != null ? map.GetCurrentBiome() : null;
        if (biome != Biome.BiomeType.Alpine)
        {
            SetupSkip($"biome is {biome?.ToString() ?? "unknown"}: needs an Alpine-biome map");
            yield break;
        }
        var c = Character.localCharacter;
        if (c == null)
        {
            SetupSkip("no local character");
            yield break;
        }
        // Level snow is the snowball's need, not the menu's. The Alpine segment starts on the green edge below the
        // snow, so stand on the nearest walkable snow slope within 150 m when no level snow is near.
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        if (
            SnowGround(c.Center, SnowSearch, 2f, out var snow)
            || SnowSlope(c.Center, seen, out snow)
        )
            yield return WarpFacing(snow.point, 0.7f);
        // The menu opens along the view, so turn until snow lies ahead to sit behind it. It hangs at eye height, so the
        // first turn asks for snow or open sky both level and 10 deg down: snow under the feet with a cliff beyond left
        // the plate over the cliff (rel2-s6, relr-trip-1/2: needed 0.40 on the same map every time). The second turn
        // takes snow 10 or 25 deg down, as before.
        var rig = VRRig.Instance;
        bool ahead = false;
        for (int i = 0; i < 36 && !ahead; i++)
        {
            ahead =
                i < 12
                    ? SnowOrSky(rig.Head.position, Flat(rig.Head.forward), 0f)
                        && SnowOrSky(rig.Head.position, Flat(rig.Head.forward), 10f)
                    : SnowAt(rig.Head.position, Flat(rig.Head.forward), i < 24 ? 10f : 25f);
            if (!ahead)
            {
                rig.RotateYaw(30f);
                yield return Wait(0.2f);
            }
        }
        if (!ahead)
        {
            var names = new List<string>();
            foreach (var kv in seen)
                names.Add($"{kv.Key} x{kv.Value}");
            names.Sort(StringComparer.Ordinal);
            SetupSkip(
                "no snow ahead within 40 m in any direction, 10 or 25 deg down; ground materials within 150 m: "
                    + string.Join(", ", names)
            );
            yield break;
        }
        var cfg = UIWorldFeature.Settings;
        bool panels = cfg.MenuPanels.Value;
        bool plate = cfg.MenuBackplate.Value;
        bool adaptive = cfg.MenuBackplateAdaptive.Value;
        // Sunlit snow needs the day: a full run reached the Alpine at 22.2 h, where the plate over the night snow needed
        // only its 0.40 floor (BackdropContrast.MinOpacity); the same step at 12 h needed 0.87. The clock goes back after.
        float hours = DayNightManager.instance != null ? DayNightManager.instance.timeOfDay : -1f;
        SandboxActions.SetTimeOfDay(12f);
        // The probe runs only with both plate settings on (BackdropProbe.Ease holds the measure at -1 otherwise).
        cfg.MenuPanels.Value = true;
        cfg.MenuBackplate.Value = true;
        cfg.MenuBackplateAdaptive.Value = true;
        try
        {
            yield return OpenPauseMenu();
            if (!stepOk)
                yield break;
            var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
            if (root == null)
            {
                Fail("no pause menu canvas");
                yield break;
            }
            yield return Wait(1f);
            // The text a player reads over the snow, as vr.04 measures it on the settings.
            var readFails = new List<string>();
            var head = VRRig.Instance.Head;
            var label = LabelNearView(
                FindAnyObjectByType<PauseMenuMainPage>().GetComponentsInChildren<TMP_Text>(),
                head
            );
            string read =
                label != null
                    ? Readable("main page caption", label, head.forward, readFails)
                    : "no caption";
            if (label == null)
                readFails.Add("no main page caption drawn");
            if (readFails.Count > 0)
                Fail(string.Join("; ", readFails) + ": " + read);
            bool gamePanel = KeptPanelDrawn(root);
            if (!gamePanel && !PlateDrawn(root))
                Fail("content on neither a game panel nor the PeakXR plate");
            else if (gamePanel && PlateDrawn(root))
                Fail("PeakXR plate drawn over the game's panel");
            yield return ShotAt("vr-580c-menu-panels-snow", CentreOf(root.transform));
            cfg.MenuPanels.Value = false;
            // Past a few probe turns (0.5 s each) and the readback.
            yield return WaitFor(() => PlateTargetOf(root) >= 0f, 3f);
            yield return ShotAt("vr-580c-menu-plate-snow", CentreOf(root.transform));
            float needed = PlateTargetOf(root);
            stepNote = F(
                $"needed plate opacity {needed:0.00}; panels on: backed by {(gamePanel ? "a game panel" : "the PeakXR plate")}, {read}"
            );
            if (needed < 0f)
                Fail("plate never measured");
            // 0.6 on the navy plate at TargetContrast 6 is a backdrop luminance of about 0.27: sunlit snow, not rock.
            else if (needed < 0.6f && stepOk)
                SetupSkip(F($"backdrop not bright: needed plate opacity {needed:0.00}"));
        }
        finally
        {
            cfg.MenuPanels.Value = panels;
            cfg.MenuBackplate.Value = plate;
            cfg.MenuBackplateAdaptive.Value = adaptive;
            if (hours >= 0f)
                SandboxActions.SetTimeOfDay(hours);
            ClosePause();
        }
    }

    /// <summary>Runs a plate judge (vr.222, vr.224, vr.266) with <c>UI.MenuPanels</c> off: a kept game panel would
    /// hide the plate it judges (<see cref="BackplateView"/>). Restored even when the step is cut off.</summary>
    static IEnumerator PanelsOff(IEnumerator body)
    {
        var panels = UIWorldFeature.Settings.MenuPanels;
        bool was = panels.Value;
        panels.Value = false;
        try
        {
            yield return Wait(1f);
            yield return body;
        }
        finally
        {
            panels.Value = was;
        }
    }

    /// <summary>The tracked menu canvas <paramref name="root"/>, or null.</summary>
    static TrackedCanvas TrackedOf(Canvas root)
    {
        foreach (var t in WorldCanvases.Tracked)
            if (t.Canvas == root)
                return t;
        return null;
    }

    /// <summary>A game panel kept on show by <c>UI.MenuPanels</c> is drawn on <paramref name="root"/> (the test
    /// <see cref="BackplateView"/> hides the plate by).</summary>
    static bool KeptPanelDrawn(Canvas root)
    {
        var t = TrackedOf(root);
        if (t != null)
            foreach (var g in t.KeptPanels)
                if (g != null && g.isActiveAndEnabled && g.canvasRenderer.GetAlpha() > 0f)
                    return true;
        return false;
    }

    /// <summary>vr.580c: snow <paramref name="down"/> degrees under the level <paramref name="flat"/> within 40 m of
    /// <paramref name="eye"/>.</summary>
    static bool SnowAt(Vector3 eye, Vector3 flat, float down) =>
        Terrain(
            eye,
            Vector3.RotateTowards(flat, Vector3.down, down * Mathf.Deg2Rad, 0f),
            40f,
            out var hit
        )
        && SnowMaterial(hit.collider) != null;

    /// <summary>vr.580c: <see cref="SnowAt"/>, or nothing of the map within 60 m that way (sky).</summary>
    static bool SnowOrSky(Vector3 eye, Vector3 flat, float down) =>
        !Terrain(
            eye,
            Vector3.RotateTowards(flat, Vector3.down, down * Mathf.Deg2Rad, 0f),
            60f,
            out var hit
        )
        || SnowMaterial(hit.collider) != null;

    /// <summary>vr.580c: the nearest walkable (up to about 45 deg) snow or ice ground within 150 m of
    /// <paramref name="from"/> on a 10 m grid, by the game's snow test; <paramref name="seen"/> counts every ground
    /// material the grid hit, for the skip note.</summary>
    static bool SnowSlope(Vector3 from, Dictionary<string, int> seen, out RaycastHit snow)
    {
        snow = default;
        float best = float.MaxValue;
        for (int x = -15; x <= 15; x++)
        for (int z = -15; z <= 15; z++)
        {
            float d = new Vector2(x, z).sqrMagnitude;
            if (
                d > 225f
                || !Terrain(
                    from + new Vector3(x * 10f, 200f, z * 10f),
                    Vector3.down,
                    400f,
                    out var hit
                )
            )
                continue;
            string mat =
                hit.collider.TryGetComponent<Renderer>(out var r) && r.sharedMaterial != null
                    ? r.sharedMaterial.name
                    : $"no material ({LayerMask.LayerToName(hit.collider.gameObject.layer)})";
            seen[mat] = seen.TryGetValue(mat, out int n) ? n + 1 : 1;
            if (d >= best || hit.normal.y < 0.7f || SnowMaterial(hit.collider) == null)
                continue;
            best = d;
            snow = hit;
        }
        return best < float.MaxValue;
    }

    /// <summary>The PeakXR menu plate is drawn behind <paramref name="root"/>.</summary>
    static bool PlateDrawn(Canvas root) =>
        WorldCanvases.TryBackplate(root, out _, out _, out _, out _, out _, out _);

    /// <summary>The plate opacity <see cref="BackdropProbe"/> measured behind <paramref name="root"/>; -1 when not
    /// measured or not tracked.</summary>
    static float PlateTargetOf(Canvas root) => TrackedOf(root)?.PlateTarget ?? -1f;

    /// <summary>Waits for a condition without failing the step; the caller judges the outcome.</summary>
    static IEnumerator WaitFor(Func<bool> condition, float seconds)
    {
        float end = Now + seconds;
        while (!condition() && Now <= end)
            yield return null;
    }

    static bool Setting(string section, string key, bool fallback) =>
        Plugin.Settings.TryGetEntry<bool>(section, key, out var entry) ? entry.Value : fallback;

    static Canvas RootCanvasOf(Component c)
    {
        if (c == null)
            return null;
        var canvas = c.GetComponentInParent<Canvas>(true);
        if (canvas == null)
            canvas = c.GetComponentInChildren<Canvas>(true);
        return canvas != null ? canvas.rootCanvas : null;
    }

    static Transform Vignette()
    {
        var rig = VRRig.Instance;
        return rig != null && rig.Head != null ? rig.Head.Find(VignetteName) : null;
    }

    static AudioListener NearestListener(Vector3 head, out float distance)
    {
        AudioListener best = null;
        distance = float.PositiveInfinity;
        foreach (var l in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
        {
            if (!l.isActiveAndEnabled)
                continue;
            float d = Vector3.Distance(l.transform.position, head);
            if (d < distance)
            {
                distance = d;
                best = l;
            }
        }
        return best;
    }

    static string Name(UnityEngine.Object o) => o != null ? o.name : "none";

    /// <summary>Keeps the last <c>[xr.bootstrap]</c> log line, so a VR start failure names the bootstrap's state, and
    /// counts its errors: those happen only while VR starts, so the step tap leaves them to vr.00-session
    /// (<see cref="SelfTestReport.IsModLine"/>), which fails once when VR does not start and notes them when a later
    /// runtime did. BepInEx log lines do not reach Unity's <c>Application.logMessageReceived</c>.</summary>
    sealed class BootstrapTail : ILogListener
    {
        volatile string last;
        string firstError;
        int errors;

        public string Last => last;

        /// <summary><c>; N [xr.bootstrap] error(s), first: ...</c>, or empty when there were none.</summary>
        public string ErrorNote()
        {
            int n = Volatile.Read(ref errors);
            return n == 0
                ? ""
                : $"; {n} [xr.bootstrap] error(s), first: {Volatile.Read(ref firstError)}";
        }

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (
                eventArgs.Data is not string text
                || !text.StartsWith("[xr.bootstrap]", StringComparison.Ordinal)
            )
                return;
            last = text;
            if ((eventArgs.Level & (LogLevel.Error | LogLevel.Fatal)) == 0)
                return;
            Interlocked.CompareExchange(ref firstError, text, null);
            Interlocked.Increment(ref errors);
        }

        public void Dispose() { }
    }
}
