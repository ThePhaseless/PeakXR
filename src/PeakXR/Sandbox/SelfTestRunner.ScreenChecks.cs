using System.Collections;
using System.Linq;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Keyboard;
using PeakXR.UI.Settings;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Zorro.Settings;

namespace PeakXR.Sandbox;

/// <summary>Screen checks from the #220 list: the VR keyboard opened by a laser click on a game text field, and the
/// boarding pass's custom run options docked at the kiosk like the pass itself.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.614 (#220): a laser click on "Find a setting" opens the VR keyboard. Two clicks beside its keys
    /// (<see cref="PressBesideKeys"/>) leave it open with the field focused, and do nothing to the settings window right
    /// behind it: same section, scroll and values. The field losing focus closes it again (VRKeyboard WatchFocus) with its
    /// text unchanged.
    /// </summary>
    IEnumerator FieldKeyboardStep()
    {
        if (UISettingsFeature.TabsRef == null)
        {
            Fail("ui.settings inactive");
            yield break;
        }
        yield return OpenSettingsPage();
        if (!stepOk)
            yield break;
        yield return FieldKeyboardBody();
        ClosePause();
    }

    IEnumerator FieldKeyboardBody()
    {
        if (SettingsWindow.On(openedSettings) is not { } window)
        {
            Fail("the settings window is not on show");
            yield break;
        }
        yield return AllBuilt(openedSettings);
        var field = window.Search;
        if (VRKeyboard.IsOpen)
        {
            Fail("the keyboard was open before the click");
            yield break;
        }
        string before = field.text;
        yield return OpenSearchKeyboard(window);
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-614-keyboard-field", VRKeyboard.PanelPosition);

        var behind = WindowState(window);
        yield return PressBesideKeys();
        if (!stepOk)
            yield break;
        if (EventSystem.current.currentSelectedGameObject != field.gameObject || !field.isFocused)
            Fail("a click beside the keys took the focus off the field");
        else if (field.text != before)
            Fail($"a click beside the keys changed the text from '{before}' to '{field.text}'");
        else if (WindowState(window) is var now && now != behind)
            Fail($"a click beside the keys reached the settings: [{behind}] became [{now}]");
        if (!stepOk)
            yield break;

        yield return LeaveField();
        if (stepOk && field.text != before)
            Fail($"the field's text changed from '{before}' to '{field.text}'");
        else if (stepOk)
            stepNote =
                "the search field opened the keyboard by laser, two clicks beside the keys changed nothing behind it, and it closed on deselect";
    }

    /// <summary>A laser click on "Find a setting", until the keyboard is open for it.</summary>
    IEnumerator OpenSearchKeyboard(SettingsWindow window)
    {
        var field = window.Search;
        AimLaser(false, CentreOf(field.transform));
        yield return Wait(0.3f);
        yield return LaserClick(false);
        if (stepOk)
            yield return Until(
                () => VRKeyboard.IsOpen,
                2f,
                "the laser click on the field did not open the keyboard"
            );
        if (stepOk && EventSystem.current.currentSelectedGameObject != field.gameObject)
            Fail($"the keyboard opened but {field.name} is not the selected object");
    }

    /// <summary>Takes the focus off the field the keyboard types into, which closes it.</summary>
    IEnumerator LeaveField()
    {
        EventSystem.current.SetSelectedGameObject(null);
        yield return Until(
            () => !VRKeyboard.IsOpen,
            2f,
            "the keyboard stayed open after the field lost focus"
        );
    }

    /// <summary>What a click that went through to the window could change: the section on show, the scroll, what is
    /// listed and every value.</summary>
    static string WindowState(SettingsWindow window) =>
        F($"{window.List.Lit} at {window.List.Offset:0}: ")
        + string.Join(
            ", ",
            window.List.Items.Select(item =>
                item.Id
                + item.Setting switch
                {
                    IConfigRow row => "=" + row.Entry.GetSerializedValue(),
                    IEnumSetting choice => "=" + Show(choice.GetValue()),
                    FloatSetting number => "=" + Show(number.Value),
                    _ => "",
                }
            )
        );

    /// <summary>
    /// vr.615 (#220): the custom run options open from the boarding pass by laser and dock where the pass stood. The
    /// pass is opened by hand at the kiosk (<see cref="OpenKioskByHand"/>); outside a custom run the toggle is pressed
    /// first, which shows the options button (BoardingPass.cs:195-199, :237-244). The options window (ui.lobby docks
    /// <c>CustomOptionsWindow</c> with the same KioskDock) must be a world canvas within 0.3 m of the pass, in front of
    /// the eye and, unless drawn on top, with no corner hidden by geometry. Its close button hands back to the pass
    /// (CustomOptionsWindow.cs:45-49, :82-86). The registration restores <c>IsCustomRun</c>.
    /// </summary>
    IEnumerator OptionsDockStep()
    {
        var kiosk = FindAnyObjectByType<AirportCheckInKiosk>();
        var pass = GUIManager.instance != null ? GUIManager.instance.boardingPass : null;
        if (kiosk == null || pass == null || Character.localCharacter == null)
        {
            stepSkip = "no kiosk or boarding pass here";
            yield break;
        }
        yield return OpenKioskByHand(kiosk, pass);
        if (!stepOk)
            yield break;
        yield return Wait(0.8f);
        var passAt = CentreOf(pass.panel.transform);
        if (!RunSettings.IsCustomRun)
        {
            var toggle = pass.customRunButton;
            if (!toggle.gameObject.activeInHierarchy || !toggle.interactable)
            {
                stepSkip = "custom run button not shown here";
                yield break;
            }
            yield return OptionsDockPress(toggle);
            if (!stepOk)
                yield break;
            yield return Until(
                () => pass.customOptionsButton.gameObject.activeInHierarchy,
                2f,
                "the custom run toggle did not show the options button"
            );
            if (!stepOk)
                yield break;
        }
        var options = pass.customOptionsWindow;
        yield return OptionsDockPress(pass.customOptionsButton);
        if (!stepOk)
            yield break;
        yield return Until(
            () => options.isOpen,
            2f,
            "the options button did not open the run options"
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.8f);

        var panel = options.panel.transform;
        var at = CentreOf(panel);
        var canvas = RootCanvasOf(panel);
        var head = VRRig.Instance.Head;
        bool front =
            SelfTestChecks.InFront(
                head.position.ToNumerics(),
                head.forward.ToNumerics(),
                at.ToNumerics(),
                out float distance,
                out float angle
            )
            && angle <= Legibility.MaxOffViewDegrees;
        float off = Vector3.Distance(at, passAt);
        bool onTop = OnTop.AllOnTop(panel);
        int hidden = 0;
        if (!onTop)
        {
            var corners = new Vector3[4];
            ((RectTransform)panel).GetWorldCorners(corners);
            foreach (var corner in corners)
                if (Blocked(head.position, Vector3.Lerp(corner, at, 0.05f), null))
                    hidden++;
        }
        var mode = canvas != null ? canvas.renderMode.ToString() : "no canvas";
        stepNote =
            $"options {mode}, {off:0.00} m from the pass, {distance:0.0} m and {angle:0} deg from the eye, drawn on top {onTop}, {hidden}/4 corners hidden";
        yield return ShotAt("vr-615-options-dock", at);
        if (canvas == null || canvas.renderMode != RenderMode.WorldSpace)
            Fail($"the run options are not a world canvas: {stepNote}");
        else if (off > 0.3f)
            Fail($"the run options did not dock at the pass: {stepNote}");
        else if (!front)
            Fail($"the run options are not in front of the eye: {stepNote}");
        else if (hidden > 0)
            Fail($"the docked run options are partly hidden: {stepNote}");

        yield return OptionsDockPress(options.closeButtonCustom);
        if (stepOk)
            yield return Until(
                () => !options.isOpen && pass.isOpen,
                2f,
                "the options close button did not hand back to the boarding pass"
            );
        MenuWindow.CloseAllWindows();
    }

    /// <summary>A laser click on <paramref name="control"/>'s centre: the eyes on it, then <see cref="LaserPress"/>,
    /// which re-aims until a laser hovers it (run4 pressed the pass's Panel 3-5 cm off a 4.3 cm toggle) and pulls
    /// both triggers. A miss is logged there and fails at the caller's own effect check. The airport hands the
    /// passport to the right hand: the pull must not open it (as <see cref="LaserClick"/>).</summary>
    IEnumerator OptionsDockPress(Selectable control)
    {
        LookAtPoint(CentreOf(control.transform));
        bool passportShut = PassportManager.instance == null || !PassportManager.instance.isOpen;
        yield return LaserPress(control);
        yield return Wait(0.1f);
        if (passportShut && PassportManager.instance != null && PassportManager.instance.isOpen)
            Fail("the laser press also used the held passport");
    }
}
