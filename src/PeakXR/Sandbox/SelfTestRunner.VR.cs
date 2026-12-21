using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using BepInEx.Logging;
using PeakXR.Avatar;
using PeakXR.Comfort;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.UI.Common;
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
using Zorro.Settings;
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

    /// <summary>vr.04: the pause menu with the VR tab is a world panel in front of the head (ui.world PlaceMenu), with
    /// its full-screen dimmer hidden (BackdropStrip). With <c>UI.MenuPanels</c> on, a game panel stays drawn and the
    /// PeakXR plate steps aside for it; a page with no panel of its own is backed by the plate. Off, the flat-screen backdrops are hidden too: no row strip drawn on any
    /// page of the VR tab, on the longest game tab (scrolled to its end when it scrolls), or on the VR tab again after
    /// that tab change.</summary>
    IEnumerator SettingsPanel()
    {
        bool panels = UIWorldFeature.Settings.MenuPanels.Value;
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
        var rig = VRRig.Instance;
        if (root == null || rig == null || rig.Head == null)
            Fail("no pause menu canvas or rig head");
        else
        {
            var head = rig.Head;
            // The content centre, not the canvas pivot: a 1920x1080 canvas pivot sits far off its settings window.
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
            front &= angle <= Legibility.MaxOffViewDegrees;
            // The text a player reads, not only the panel: the row label nearest the view, its size and angle.
            var readFails = new List<string>();
            var label = RowLabelNearView(root, head);
            string read =
                label != null
                    ? Readable("row label", label, head.forward, readFails)
                    : "no row label";
            if (label == null)
                readFails.Add("no settings row label drawn");
            // The pause menu's full-canvas BG dimmer is a backdrop whatever UI.MenuPanels says.
            int hidden = WorldCanvases.HiddenBackdrops(root, out int unraycastable);
            int strips = RowStripReport.Count(root, "VR tab as opened");
            var note =
                $"canvas '{root.name}' {root.renderMode}, {distance:0.00} m, {angle:0} deg off the view, {read}, "
                + $"{hidden} backdrops hidden, {unraycastable} of them dropped from raycasts, {strips} row strips drawn, "
                + $"UI.MenuPanels {panels}, backed by {(KeptPanelDrawn(root) ? "a game panel" : PlateDrawn(root) ? "the PeakXR plate" : "nothing")}";
            if (root.renderMode != RenderMode.WorldSpace)
                Fail("not world space: " + note);
            else if (!front)
                Fail("not in front of the head: " + note);
            else if (readFails.Count > 0)
                Fail(string.Join("; ", readFails) + ": " + note);
            else if (hidden == 0 || (!panels && strips > 0))
                Fail("flat-screen backdrop left on the menu: " + note);
            // The settings page has no window panel of its own (only full-screen dimmers and row boxes): there the
            // PeakXR plate backs the content.
            else if (panels && !KeptPanelDrawn(root) && !PlateDrawn(root))
                Fail("content on neither a game panel nor the PeakXR plate: " + note);
            else if (panels && KeptPanelDrawn(root) && PlateDrawn(root))
                Fail("PeakXR plate drawn over the game's panel: " + note);
            // GraphicRaycaster skips depth -1 or culled graphics: a hidden dimmer must still block clicks behind it.
            else if (unraycastable > 0)
                Fail("hidden backdrop no longer takes raycasts: " + note);
            else
                stepNote = note;
        }
        // Placed and readable by computation; now from the eye's own pixels.
        if (root != null)
            yield return PanelInEyes(root, "vr-04-settings-eye");
        yield return root != null
            ? ShotAt("vr-04-settings", CentreOf(root.transform))
            : Shot("vr-04-settings");
        // Every page runs even after a failure: each one logs its row strip diagnostics (RowStripReport). Row strips
        // are panels the game draws on purpose while UI.MenuPanels is on.
        if (root != null && !panels)
        {
            yield return VRTabStrips(root);
            yield return GameTabStrips(root);
        }
        // #178 picture check: one shot per settings tab, independent of the row-strip checks above.
        if (root != null)
            yield return TabShots(root);
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
    }

    /// <summary>vr.04: the drawn settings row label (<c>SettingsUICell.m_text</c>, SettingsUICell.cs:11) nearest the
    /// head's view, or null.</summary>
    static TMP_Text RowLabelNearView(Canvas root, Transform head)
    {
        TMP_Text best = null;
        float bestOff = float.MaxValue;
        foreach (var cell in root.GetComponentsInChildren<SettingsUICell>(false))
        {
            var text = cell.m_text;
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

    /// <summary>vr.222: the pause menu's VR tab has a dark plate behind it (<c>UI.MenuBackplate</c>, ui.world
    /// BackplateView) that hugs what the menu draws: each edge <see cref="MenuBackplate.MarginPixels"/> outside the
    /// drawn content, within 2 px, never a full-canvas 16:9 panel around smaller content (the settings window really
    /// draws about 1700x990 px of its 1920x1080 canvas, VR run 47, so its plate is that big), never wider than
    /// <see cref="MenuBackplate.MaxSpanDegrees"/> of view and never a raycast target. Checked again on the
    /// Compatibility page, whose content differs, so the plate follows a page change.</summary>
    IEnumerator BackplateCheck() => PanelsOff(BackplateBody());

    IEnumerator BackplateBody()
    {
        if (!UIWorldFeature.Settings.MenuBackplate.Value)
        {
            stepSkip = "UI.MenuBackplate is off";
            yield break;
        }
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
        if (root == null)
        {
            Fail("no pause menu canvas");
            yield break;
        }
        var notes = new List<string>();
        yield return Until(
            () => WorldCanvases.TryBackplate(root, out _, out _, out _, out _, out _, out _),
            2f,
            "no menu backplate on the pause menu"
        );
        if (!stepOk)
            yield break;
        string bad = JudgePlate(root, "VR tab", notes);
        yield return ShotAt("vr-222-menu-backplate", CentreOf(root.transform));
        var menu = vrTabMenu;
        if (bad == null && menu != null && VRTabGrid.Shown)
        {
            string group = VRTab.Group;
            VRTabGrid.Select(menu, VRTab.CompatGroup);
            // Past one slow re-measure (0.5 s) and the page's settle.
            yield return Wait(1f);
            bad = JudgePlate(root, "Compatibility", notes);
            VRTabGrid.Select(menu, group);
            yield return Wait(0.25f);
        }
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

    /// <summary>vr.223: the VR tab is laid out for a headset. On its longest page with Advanced open: the page, its
    /// back row and its strip lie inside the window and on the canvas plate; every text on show meets
    /// <see cref="ReadableText.MinDegrees"/>; the rows span the window; no label is cut, and in a row of at least
    /// <see cref="OneLineRowWidth"/> px every label and the page title are on one line; the scrollbar shows only when
    /// the rows exceed the view, and scrolling to the end brings the last row fully into view; no row outside the
    /// scroll view hangs under the window (#402 F56). Then every page is laid out at the same scale.</summary>
    IEnumerator VRTabLayoutCheck()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        if (menu == null || head == null)
        {
            Fail("no settings window or rig head");
            yield break;
        }
        // The longest page of settings: the guide's demos and the compatibility report hold no setting rows.
        VRGroup longest = null;
        foreach (var g in VRTab.BuildGroups())
            if (
                g.Rows.Exists(r => r is IConfigRow)
                && (longest == null || g.Rows.Count > longest.Rows.Count)
            )
                longest = g;
        if (longest == null)
        {
            Fail("the VR tab has no page of settings");
            yield break;
        }
        SelectWithAdvanced(menu, longest.Key);
        // The idle hands rest in front of the face, and with the passport they hold covered the lower rows (run 4).
        yield return HandsAside();
        yield return Wait(0.8f);
        var layout = menu.m_settingsContentParent.GetComponent<VRTabLayout>();
        if (!VRTabGrid.Shown || layout == null || layout.Grid == null)
        {
            Fail("the VR tab fell back to plain rows (see the [ui.settings] warning)");
            yield break;
        }
        var column = layout.Grid.transform;
        var scroll = column.GetComponentInChildren<ScrollRect>();
        var viewport = scroll != null ? scroll.viewport : null;
        if (viewport == null)
        {
            Fail("the VR page has no scroll view");
            yield break;
        }
        var eye = head.position;
        var fails = new List<string>();
        var notes = new List<string>();
        // A menu held in front of a wall draws all of itself on top; a panel built after the last mark was left
        // depth tested behind the elevator wall and never seen (live run 3a1b2f9).
        if (WorldCanvases.WallOnTopOf(menu) && !OnTop.AllOnTop(column))
            fails.Add("the menu is drawn on top of a wall but its VR page is not");

        viewport.GetWorldCorners(edgeCorners);
        float wide = Vector3.Angle(
            (edgeCorners[0] + edgeCorners[1]) * 0.5f - eye,
            (edgeCorners[2] + edgeCorners[3]) * 0.5f - eye
        );
        notes.Add($"'{longest.Title}' rows {wide:0.0} deg wide");

        float smallest = float.MaxValue;
        string smallestText = null;
        void Floor(Transform root, bool clip)
        {
            foreach (var text in root.GetComponentsInChildren<TMPro.TMP_Text>())
            {
                // Only what is drawn: VR run 57 read a '0' at 0.19 deg that no frame shows (a template, placeholder or
                // faded part); its place goes into the note if one ever fails again.
                var cr = text.canvasRenderer;
                if (
                    !text.isActiveAndEnabled
                    || string.IsNullOrWhiteSpace(text.text)
                    || text.color.a * cr.GetAlpha() * cr.GetInheritedAlpha() < 0.1f
                    || cr.cull
                    || text.textInfo == null
                    || text.textInfo.characterCount == 0
                    || text.rectTransform.rect.width * text.rectTransform.rect.height < 1f
                )
                    continue;
                // Only what its scroll view shows: rows and chips scrolled away are not read.
                var view = text.GetComponentInParent<RectMask2D>();
                if (clip && view != null)
                {
                    var local = view.rectTransform.InverseTransformPoint(text.transform.position);
                    if (!view.rectTransform.rect.Contains(local))
                        continue;
                }
                float deg = ReadableText.Degrees(
                    text.fontSize * text.transform.lossyScale.y,
                    Vector3.Distance(eye, text.transform.position)
                );
                if (deg < smallest)
                {
                    smallest = deg;
                    smallestText =
                        $"{text.text}' at {NameChain(text.transform, menu.transform)}, scale "
                        + $"{text.transform.lossyScale.y:0.0000}, font {text.fontSize:0.#}";
                }
            }
        }
        Floor(column, clip: true);
        notes.Add($"smallest text {smallest:0.00} deg ('{smallestText}')");
        if (smallest < ReadableText.MinDegrees - 0.05f)
            fails.Add(
                $"text '{smallestText}' is {smallest:0.00} deg, under {ReadableText.MinDegrees}"
            );
        PageFits(menu, layout, scroll, fails, notes);

        var rows = scroll.content;
        RectTransform last = null;
        foreach (RectTransform row in rows)
            if (
                row.gameObject.activeSelf
                && (last == null || row.anchoredPosition.y < last.anchoredPosition.y)
            )
                last = row;
        if (last != null)
        {
            scroll.verticalNormalizedPosition = 0f;
            yield return Wait(0.3f);
            last.GetWorldCorners(edgeCorners);
            float top = viewport.InverseTransformPoint(edgeCorners[1]).y;
            float bottom = viewport.InverseTransformPoint(edgeCorners[0]).y;
            var view = viewport.rect;
            bool reached = bottom >= view.yMin - 1f && top <= view.yMax + 1f;
            notes.Add(
                $"{rows.childCount} rows, {rows.rect.height:0} px in a {view.height:0} px view, last row shown at the end {reached}"
            );
            // Framed on the page, as the main shot: the row's pivot sat at its left end and pushed the panel right.
            yield return ShotAt("vr-223-vr-tab-end", CentreOf(column), 0f, hideBody: true);
            scroll.verticalNormalizedPosition = 1f;
            if (!reached)
                fails.Add("scrolling to the end leaves the last row outside the view");
        }
        // Its centre: the pivot sits at the page's top edge, which framed the panel low and cut off at the corner.
        yield return ShotAt("vr-223-vr-tab", CentreOf(column), 0f, hideBody: true);

        // One scale for every page: the text size never jumps between pages.
        float minScale = float.MaxValue,
            maxScale = 0f;
        string minPage = null,
            maxPage = null;
        foreach (var g in VRTab.BuildGroups())
        {
            VRTabGrid.Select(menu, g.Key);
            yield return Wait(0.3f);
            var paged = menu.m_settingsContentParent.GetComponent<VRTabLayout>();
            if (!VRTabGrid.Shown || paged == null || paged.Grid == null)
            {
                fails.Add($"'{g.Title}' fell back to plain rows");
                continue;
            }
            float pageScale = paged.Grid.transform.localScale.x;
            if (pageScale < minScale)
                (minScale, minPage) = (pageScale, g.Title);
            if (pageScale > maxScale)
                (maxScale, maxPage) = (pageScale, g.Title);
            if (ScrollbarMismatch(paged) is { } bar)
                fails.Add($"'{g.Title}': {bar}");
        }
        notes.Add(
            $"page scales x{minScale:0.000} ('{minPage}') to x{maxScale:0.000} ('{maxPage}')"
        );
        if (maxScale - minScale > 0.02f)
            fails.Add(
                $"pages laid out at x{minScale:0.000} to x{maxScale:0.000}, more than 0.02 apart"
            );
        Conclude(fails, notes);
    }

    /// <summary>From this row width (px, the pause menu at its default distance) every label of the VR tab fits one
    /// line; at the title the rows are narrower and long labels wrap to a second line.</summary>
    const float OneLineRowWidth = 900f;

    /// <summary>The page on show against the window and the plate; see <see cref="VRTabLayoutCheck"/>.</summary>
    void PageFits(
        SharedSettingsMenu menu,
        VRTabLayout layout,
        ScrollRect scroll,
        List<string> fails,
        List<string> notes
    )
    {
        var content = (RectTransform)menu.m_settingsContentParent;
        var page = (RectTransform)layout.Grid.transform;
        var canvas = menu.GetComponentInParent<Canvas>();
        var root = canvas != null ? (RectTransform)canvas.rootCanvas.transform : null;
        var parts = new List<(string Name, RectTransform Rect)> { ("rows", scroll.viewport) };
        RectTransform nav = null;
        foreach (Transform child in page)
            if (child.GetComponent<SettingsUICell>() != null)
                nav = (RectTransform)child;
        if (nav != null)
            parts.Add(("back row", nav));
        if (VRTabGrid.Footer != null)
            parts.Add(("strip", VRTabGrid.Footer.rectTransform));
        else if (nav != null)
            fails.Add("the page has a back row but no description strip");

        // Inside the window, and on the plate the game's tabs have.
        bool plate = WorldCanvases.TryBackplate(
            canvas != null ? canvas.rootCanvas : null,
            out var core,
            out _,
            out _,
            out _,
            out _,
            out _
        );
        if (!plate)
            notes.Add("no canvas plate shown");
        foreach (var (part, rect) in parts)
        {
            if (root != null && !(Within(rect, root, true) && Within(rect, root, false)))
                fails.Add($"the page's {part} runs past the window");
            if (plate && !OnPlate(rect, root, core))
                fails.Add($"the page's {part} lies off the canvas plate");
        }

        // The rows span the window.
        RectTransform firstRow = null;
        foreach (RectTransform row in scroll.content)
            if (row.gameObject.activeSelf)
            {
                firstRow = row;
                break;
            }
        float scale = page.localScale.x;
        float rowWidth = firstRow != null ? firstRow.rect.width : 0f;
        if (rowWidth * scale < 0.95f * content.rect.width)
            fails.Add(
                $"rows {rowWidth * scale:0} units wide in a {content.rect.width:0} unit window, under 0.95 of it"
            );

        // Labels: never cut; on one line in a wide row.
        var cut = new List<string>();
        CutLabels(menu, "page", cut);
        fails.AddRange(cut);
        float widest = 0f;
        string widestLabel = null;
        foreach (var cell in UISettingsFeature.CellsRef(menu))
        {
            if (cell == null || cell.m_text == null || !cell.gameObject.activeInHierarchy)
                continue;
            var label = cell.m_text;
            label.ForceMeshUpdate();
            if (label.preferredWidth > widest)
                (widest, widestLabel) = (label.preferredWidth, label.text);
            if (rowWidth >= OneLineRowWidth && label.textInfo.lineCount > 1)
                fails.Add(
                    $"label '{label.text}' wraps to {label.textInfo.lineCount} lines in a {rowWidth:0} px row"
                );
        }
        notes.Add(
            $"rows {rowWidth:0} px at x{scale:0.00}, widest label '{widestLabel}' {widest:0} px"
        );

        if (ScrollbarMismatch(layout) is { } bar)
            fails.Add(bar);

        // #402 F56: a row outside the scroll view (the back row) must not hang under the window.
        float bottom = content.rect.yMin;
        foreach (var cell in UISettingsFeature.CellsRef(menu))
        {
            if (cell == null || cell.GetComponentInParent<RectMask2D>() != null)
                continue;
            ((RectTransform)cell.transform).GetWorldCorners(edgeCorners);
            float low = float.MaxValue;
            foreach (var corner in edgeCorners)
                low = Mathf.Min(low, content.InverseTransformPoint(corner).y);
            if (low < bottom - 1f)
                fails.Add($"row '{cell.name}' hangs {bottom - low:0} px under the window");
        }
    }

    /// <summary><paramref name="rect"/> lies on the plate's core (canvas pixels about the root's pivot), within 2 px.</summary>
    bool OnPlate(RectTransform rect, RectTransform root, Rect core)
    {
        if (root == null)
            return true;
        rect.GetWorldCorners(edgeCorners);
        foreach (var corner in edgeCorners)
        {
            var p = root.InverseTransformPoint(corner);
            if (
                p.x < core.xMin - 2f
                || p.x > core.xMax + 2f
                || p.y < core.yMin - 2f
                || p.y > core.yMax + 2f
            )
                return false;
        }
        return true;
    }

    /// <summary>The scrollbar shows exactly when the rows are taller than the view; null when it does.</summary>
    static string ScrollbarMismatch(VRTabLayout layout)
    {
        var scroll = layout.Scroll;
        if (scroll == null || scroll.viewport == null)
            return "no scroll view";
        bool over = scroll.content.rect.height > scroll.viewport.rect.height + 0.5f;
        bool bar = scroll.verticalScrollbar != null && scroll.verticalScrollbar.isActiveAndEnabled;
        return over == bar
            ? null
            : $"scrollbar shown {bar} for {scroll.content.rect.height:0} px of rows in a {scroll.viewport.rect.height:0} px view";
    }

    /// <summary>Shows the VR tab page <paramref name="key"/> with its Advanced rows open, so every row
    /// <see cref="VRTab.BuildGroups"/> lists for it has a cell.</summary>
    static void SelectWithAdvanced(SharedSettingsMenu menu, string key)
    {
        VRTab.Nav.Open(key);
        if (!VRTab.Nav.AdvancedOpen)
            VRTab.Nav.ToggleAdvanced();
        VRTabGrid.Select(menu, key);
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
            : span > MenuBackplate.MaxSpanDegrees
                ? $"{page}: plate spans {span:0} deg, over the {MenuBackplate.MaxSpanDegrees:0} deg cap"
            : null;
    }

    /// <summary>vr.04: every page of the VR tab, each filled by a page switch, draws no row strip. The page on show
    /// before is restored.</summary>
    IEnumerator VRTabStrips(Canvas root)
    {
        var menu = vrTabMenu;
        if (menu == null || !VRTabGrid.Shown)
        {
            stepNote += "; VR tab grid not shown, only the page as opened checked";
            yield break;
        }
        string group = VRTab.Group;
        var bad = new List<string>();
        int pages = 0;
        foreach (var g in VRTab.BuildGroups())
        {
            SelectWithAdvanced(menu, g.Key);
            yield return Wait(0.25f);
            pages++;
            int n = RowStripReport.Count(root, $"VR '{g.Title}'");
            if (n > 0)
                bad.Add($"{g.Title}: {n}");
        }
        VRTabGrid.Select(menu, group);
        yield return Wait(0.25f);
        var note = $"; {pages} VR tab pages";
        if (bad.Count > 0)
            Fail($"row strips drawn on VR tab pages: {string.Join(", ", bad)}" + note);
        else
            stepNote += note + " without strips";
    }

    /// <summary>vr.04: the longest game tab (a tab change from the VR tab) draws no row strip, scrolled to its end when
    /// its list scrolls (rows that sat below the canvas or the list's mask when the tab filled,
    /// WorldCanvases.Scrolled); then the VR tab again, after that tab change.</summary>
    IEnumerator GameTabStrips(Canvas root)
    {
        var menu = root.GetComponentInChildren<SharedSettingsMenu>();
        var tabs = menu != null ? UISettingsFeature.TabsRef(menu) : null;
        if (tabs == null || !LongestGameTab(tabs, out var longest, out var vr, out int most))
        {
            Fail("vr.04 game tab: no settings tabs or settings");
            yield break;
        }
        if (longest == null)
            yield break;
        tabs.Select(longest);
        yield return Wait(0.8f);
        // The game's own tabs keep their single column in VR; they are short enough to fit the window.
        int outside = RowsOutside(menu);
        int strips = RowStripReport.Count(root, $"game tab {longest.category}");
        bool scrolls = SettingsList(menu, out var list, out _);
        if (scrolls)
        {
            list.verticalNormalizedPosition = 0f;
            yield return Wait(0.5f);
            strips += RowStripReport.Count(root, $"game tab {longest.category} scrolled");
        }
        int back = 0;
        if (vr != null)
        {
            tabs.Select(vr);
            yield return Wait(0.5f);
            back = RowStripReport.Count(root, "VR tab after a game tab");
        }
        var note =
            $"; {longest.category} tab ({most} rows, {(scrolls ? "scrolled to its end" : "no scrolling")}): "
            + $"{strips} row strips drawn, {outside} rows outside the window; VR tab again: {back}";
        if (strips > 0 || back > 0)
            Fail("row strips drawn after a tab change" + note);
        else
            stepNote += note;
    }

    /// <summary>vr.04: a shot of every settings tab for the picture checklist (#178: tab chip colours, rows on each game
    /// tab), then the VR tab again. Shots only, nothing judged.</summary>
    IEnumerator TabShots(Canvas root)
    {
        var menu = root.GetComponentInChildren<SharedSettingsMenu>();
        var tabs = menu != null ? UISettingsFeature.TabsRef(menu) : null;
        if (tabs == null)
        {
            stepNote += "; no settings tabs to shoot";
            yield break;
        }
        var shot = new List<string>();
        SettingsTABSButton vr = null;
        foreach (var b in tabs.buttons)
        {
            if (b == null)
                continue;
            if (b.category == VRTab.Category)
                vr = b;
            tabs.Select(b);
            yield return Wait(0.6f);
            yield return ShotAt($"vr-04-tab-{b.category}", CentreOf(root.transform));
            shot.Add(b.category.ToString());
        }
        if (vr != null)
        {
            tabs.Select(vr);
            yield return Wait(0.5f);
        }
        stepNote += $"; shot {shot.Count} settings tabs ({string.Join(", ", shot)})";
    }

    /// <summary>The game's settings tab with the most settings, and the VR tab. False with no settings.</summary>
    static bool LongestGameTab(
        SettingsTABS tabs,
        out SettingsTABSButton longest,
        out SettingsTABSButton vr,
        out int most
    )
    {
        longest = vr = null;
        most = 0;
        var all =
            GameHandler.Instance != null
                ? GameHandler.Instance.SettingsHandler.GetSettingsThatImplements<IExposedSetting>()
                : null;
        if (all == null)
            return false;
        foreach (var b in tabs.buttons)
        {
            if (b == null)
                continue;
            if (b.category == VRTab.Category)
            {
                vr = b;
                continue;
            }
            int n = 0;
            foreach (var s in all)
                if (s.GetCategory() == b.category.ToString())
                    n++;
            if (n > most)
            {
                most = n;
                longest = b;
            }
        }
        return true;
    }

    /// <summary>The settings page's scroll list and its viewport; true when its rows run past the viewport.</summary>
    static bool SettingsList(
        SharedSettingsMenu menu,
        out ScrollRect list,
        out RectTransform viewport
    )
    {
        list =
            menu.m_settingsContentParent != null
                ? menu.m_settingsContentParent.GetComponentInParent<ScrollRect>()
                : null;
        viewport =
            list == null ? null
            : list.viewport != null ? list.viewport
            : (RectTransform)list.transform;
        return list != null
            && list.content != null
            && list.content.rect.height > viewport.rect.height + 1f;
    }

    /// <summary>
    /// vr.266: a menu's plate and placement count only what its scroll list shows. The step builds its own list on
    /// the open settings menu (a RectMask2D viewport near the canvas's bottom edge, rows four times its height), so it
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
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
        if (root == null)
        {
            Fail("no settings menu");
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
        StartCoroutine(
            Guard(
                WatchLoading(),
                Now + 300f,
                e => loadError = e == null ? "timeout" : $"{e.GetType().Name}: {e.Message}"
            )
        );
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

    /// <summary>vr.05: what <see cref="WatchLoading"/> saw during 04-beach.</summary>
    IEnumerator LoadingCheck()
    {
        loadWatching = false;
        var note =
            $"loading space shown {loadShownFrames} frames, game camera mask 0 in {loadCulledFrames}, "
            + $"not 0 in {loadOpenFrames}, screenshot {loadShot}";
        if (loadError != null)
            Fail($"watch {loadError}; {note}");
        else if (!loadSeen)
            Fail("no level load seen");
        // The load already ran, so the setting cannot be forced for it: a SKIP, not a pass that proved nothing.
        else if (!Setting("UI.Loading", "LoadingSpace", true))
            stepSkip = "UI.Loading.LoadingSpace is off; " + note;
        else if (loadShownFrames == 0)
            Fail("loading space never shown while loading");
        else if (loadCulledFrames == 0 && loadOpenFrames > 0)
            Fail("game camera kept its cullingMask: " + note);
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
    /// vr.580c: the settings page over sunlit snow (run in the Alpine segment, <see cref="SnowSteps"/>), first with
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
            yield return OpenSettingsPage();
            if (!stepOk)
                yield break;
            var root = RootCanvasOf(FindAnyObjectByType<PauseMenuHandler>());
            if (root == null)
            {
                Fail("no pause menu canvas");
                yield break;
            }
            yield return Wait(1f);
            // The text a player reads over the snow, as vr.04 measures it on the VR tab (4.60 deg on master).
            var readFails = new List<string>();
            var head = VRRig.Instance.Head;
            var label = RowLabelNearView(root, head);
            string read =
                label != null
                    ? Readable("row label", label, head.forward, readFails)
                    : "no row label";
            if (label == null)
                readFails.Add("no settings row label drawn");
            if (readFails.Count > 0)
                Fail(string.Join("; ", readFails) + ": " + read);
            // The settings page keeps no game window panel (only dimmers and row boxes): the plate backs it then.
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
