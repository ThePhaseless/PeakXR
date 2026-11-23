using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.World;
using PeakXR.VR;
using Photon.Pun;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using UnityEngine.UI;

namespace PeakXR.Sandbox;

/// <summary>
/// The title's clicks as a player makes them. Offline, PEAK covers the title with its connection popup until it is
/// answered (MainMenuPageHandler.cs:89-107), so every title step answers it first, the way a player would, and then
/// judges the real title buttons (#170). A pull also reaches the real controller's Input System trigger, as a
/// player's does. With only the state isolation lost the game's module still found no title button (the raycast guard
/// of #132 held, 2026-11-23 run without the listener), so vr.489 is what catches that; a second click here needs both
/// lost (#133, #134).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The connection popup's PLAY OFFLINE button (MainMenuPageHandler.cs:103-106), found by its label: the
    /// popup's first button is TRY AGAIN.</summary>
    static Button PlayOfflineButton()
    {
        string label = LocalizedText.GetText("PLAYOFFLINE");
        var modal = Zorro.UI.Modal.Modal.Instance;
        if (modal == null || string.IsNullOrEmpty(label))
            return null;
        foreach (var button in modal.GetComponentsInChildren<Button>(false))
        {
            var text = button.GetComponentInChildren<TMP_Text>(false);
            if (
                button.IsInteractable()
                && text != null
                && string.Equals(text.text, label, StringComparison.Ordinal)
            )
                return button;
        }
        return null;
    }

    /// <summary>
    /// Offline: proves the connection popup in the eyes' pixels (vr.02c's check), then answers it with a laser pull
    /// on PLAY OFFLINE, which must close it, put PUN in offline mode (so the intro shows the buttons,
    /// MainMenuPageHandler.cs:85-87) and log no dropped click (#133). Does nothing without the popup, so whichever
    /// title step meets it answers it. Hold mode keeps the old SKIP: the hands are a person's.
    /// </summary>
    IEnumerator AnswerConnectPopup()
    {
        if (ConnectFailedPopup() is not { } popup)
            yield break;
        if (SelfTestFeature.Hold)
        {
            stepSkip =
                $"hold mode: Photon connect failed (game popup) and the hands are a person's; up: '{popup}'";
            yield break;
        }
        var root = RootCanvasOf(Zorro.UI.Modal.Modal.Instance);
        yield return WaitFor(
            () =>
                root != null
                && root.renderMode == RenderMode.WorldSpace
                && WorldCanvases.IsConverted(root),
            5f
        );
        if (root == null || root.renderMode != RenderMode.WorldSpace)
        {
            Fail("the connection popup is not a world-space panel");
            yield break;
        }
        // PanelInEyes appends to stepNote, which the step's own note would overwrite: keep its shares aside.
        var before = stepNote;
        yield return PanelInEyes(root, "vr-02c-popup");
        if (stepNote != before && stepNote != null)
        {
            stepExtras.Add(
                "popup "
                    + (
                        string.IsNullOrEmpty(before)
                            ? stepNote
                            : stepNote.Substring(before.Length + 2)
                    )
            );
            stepNote = before;
        }
        if (!stepOk)
            yield break;
        var button = PlayOfflineButton();
        if (button == null)
        {
            Fail($"the connection popup has no PLAY OFFLINE button; up: '{popup}'");
            yield break;
        }
        var ui = UIWorldFeature.Settings;
        bool left = ui != null && ui.PointerHand.Value == PointerHandMode.Left;
        BeginHands();
        try
        {
            yield return PlayerClick(
                left,
                button,
                () => !Zorro.UI.Modal.Modal.IsOpen,
                "PLAY OFFLINE"
            );
        }
        finally
        {
            EndHands();
        }
        if (!stepOk)
            yield break;
        if (!PhotonNetwork.OfflineMode)
            Fail("the popup closed but PUN is not in offline mode: the pull hit TRY AGAIN");
        else
            stepExtras.Add(
                $"answered the connection popup: {(left ? "left" : "right")} laser on PLAY OFFLINE, offline mode on, no dropped click, real trigger mirrored {lastPullMirrored}"
            );
    }

    /// <summary>The title as vr.02c, vr.134 and vr.137 read it: the popup answered, and with the stage on, the
    /// buttons up (the wait vr.02 has).</summary>
    IEnumerator TitleMenuUp()
    {
        yield return AnswerConnectPopup();
        if (!stepOk || stepSkip != null)
            yield break;
        var stage = UI.Menu.TitleStage.Instance;
        if (stage != null && stage.Active)
            yield return TitleButtonsUp(stage.Eye, TitleReachSetting + 0.25f);
    }

    /// <summary>
    /// One trigger pull a player would make on <paramref name="target"/>: the other hand points at the floor, this
    /// hand's laser at the control's centre, and the pull reaches both PeakXR's input and the real controller's
    /// Input System trigger. Fails unless <paramref name="done"/> holds within 2 s, or when the laser logged a
    /// dropped click (#133: a click that landed must not also say it was dropped).
    /// </summary>
    IEnumerator PlayerClick(bool left, Selectable target, Func<bool> done, string what)
    {
        HeadFrame(out var head, out var forward, out _);
        AimLaser(!left, VRRig.Instance.Origin.TransformPoint(head + forward - Vector3.up * 1.5f));
        var rect = (RectTransform)target.transform;
        AimLaser(left, rect.TransformPoint(rect.rect.center));
        yield return Wait(0.4f);
        string hand = left ? "left" : "right";
        int dropped = LaserPointer.DroppedClicks;
        bool mirrored = lastPullMirrored = MirrorTrigger(left, 1f);
        yield return LaserClick(left);
        MirrorTrigger(left, 0f);
        if (!stepOk)
            yield break;
        yield return Until(
            done,
            2f,
            $"the {hand} laser pull on {what} did nothing (laser over '{(LaserPointer.Over != null ? LaserPointer.Over.name : "nothing")}' from the {(LaserPointer.OverLeft ? "left" : "right")}, real trigger mirrored {mirrored})"
        );
        if (stepOk && LaserPointer.DroppedClicks != dropped)
            Fail(
                $"the {hand} laser click on {what} landed but logged 'laser click dropped' (#133)"
            );
    }

    /// <summary>Whether the last <see cref="PlayerClick"/> reached a real controller's Input System trigger.</summary>
    bool lastPullMirrored;

    /// <summary>Queues <paramref name="value"/> on the real controller's Input System trigger, as the runtime sends a
    /// pull (vr.489 does the same). False with no such device.</summary>
    static bool MirrorTrigger(bool left, float value)
    {
        var device = left ? XRController.leftHand : XRController.rightHand;
        var trigger = device?.TryGetChildControl<AxisControl>("trigger");
        if (trigger == null)
            return false;
        InputSystem.QueueDeltaStateEvent(trigger, value);
        return true;
    }

    /// <summary>
    /// vr.134: a left-hand laser pull on the title's CREDITS flips the credits exactly once (MainMenu.cs:46 wires it to
    /// <c>ToggleCredits</c>, :59-64, a toggle, so a second click from anywhere would undo the first), with one onClick
    /// and no dropped-click line (#133); a right-hand pull flips them back the same way.
    /// </summary>
    IEnumerator TitleCreditsCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the hands are a person's";
            yield break;
        }
        var ui = UIWorldFeature.Settings;
        if (ui != null && ui.PointerHand.Value != PointerHandMode.LastUsed)
        {
            stepSkip = $"UI.Pointer.PointerHand is {ui.PointerHand.Value}: one hand never clicks";
            yield break;
        }
        yield return TitleMenuUp();
        if (!stepOk || stepSkip != null)
            yield break;
        var menu = FindAnyObjectByType<MainMenu>();
        if (menu == null || menu.creditsButton == null || menu.credits == null)
        {
            Fail("no MainMenu.creditsButton");
            yield break;
        }
        bool was = menu.credits.activeSelf;
        int clicks = 0;
        UnityAction count = () => clicks++;
        menu.creditsButton.onClick.AddListener(count);
        var notes = new List<string>();
        BeginHands();
        try
        {
            foreach (bool left in new[] { true, false })
            {
                string hand = left ? "left" : "right";
                bool before = menu.credits.activeSelf;
                clicks = 0;
                yield return PlayerClick(left, menu.creditsButton, () => clicks > 0, "CREDITS");
                if (!stepOk)
                    yield break;
                // A second click (the game's module, a poke) lands within a few frames of the first.
                yield return Wait(0.3f);
                if (clicks != 1)
                    Fail($"the {hand} pull clicked CREDITS {clicks} times (#134)");
                else if (menu.credits.activeSelf == before)
                    Fail(
                        $"the {hand} pull clicked CREDITS but the credits stayed {(before ? "on" : "off")}"
                    );
                else if (LaserPointer.PressLeft != left)
                    Fail(
                        $"CREDITS clicked, but the press came from the other hand than the {hand} pull"
                    );
                if (!stepOk)
                    yield break;
                notes.Add(
                    $"{hand} pull: one click, credits {(before ? "off" : "on")}, real trigger mirrored {lastPullMirrored}"
                );
            }
        }
        finally
        {
            menu.creditsButton.onClick.RemoveListener(count);
            EndHands();
            if (menu.credits.activeSelf != was)
                menu.credits.SetActive(was);
        }
        stepNote = string.Join("; ", notes) + "; no dropped click";
    }
}
