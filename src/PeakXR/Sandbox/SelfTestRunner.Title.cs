using System;
using System.Collections;
using System.Collections.Generic;
using Peak.Network;
using PeakXR.Core;
using PeakXR.UI.Affordances;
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
/// player's does. A 2026-11-23 run without the state listener still saw one click per pull here (likely the raycast
/// guard of #132 keeping the game's module off the panel), so vr.489 is what catches a lost listener (#133, #134).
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

    /// <summary>
    /// vr.138 (#335): the title menu at hand, <c>UI.TitleReach</c> set to <see cref="TitleLayout.TouchReach"/> for the
    /// step; every other title step sees the default far screen. vr.02's checks at that reach, then every labelled
    /// button within it and not only the nearest, the panel and the menu's own group in the eyes' pixels, and CREDITS
    /// poked with the left fingertip and back with the right: one onClick each, from the poke, with no dropped laser
    /// click. The menu must go back to the far screen with the setting.
    /// </summary>
    IEnumerator TitleTouchCheck()
    {
        if (SelfTestFeature.Hold)
        {
            stepSkip = "hold mode: the hands are a person's";
            yield break;
        }
        var ui = UIWorldFeature.Settings;
        var stage = UI.Menu.TitleStage.Instance;
        if (ui == null || !ui.PokeMenus.Value || stage == null || !stage.Active)
        {
            stepSkip = "UI.Pointer.PokeMenus or UI.TitleOnBeach is off";
            yield break;
        }
        if (!Plugin.Settings.TryGetEntry<float>("UI", "TitleReach", out var reach))
        {
            Fail("no UI.TitleReach setting");
            yield break;
        }
        // The popup answered and the buttons up on the far screen first, as the steps before this one.
        yield return TitleMenuUp();
        if (!stepOk || stepSkip != null)
            yield break;
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        var menu = FindAnyObjectByType<MainMenu>();
        if (
            handler == null
            || handler.currentPage == null
            || menu == null
            || menu.creditsButton == null
            || menu.credits == null
        )
        {
            Fail("no title page or MainMenu.creditsButton");
            yield break;
        }
        var button = menu.creditsButton;
        float reachWas = reach.Value;
        bool creditsWas = menu.credits.activeSelf;
        int clicks = 0;
        UnityAction count = () => clicks++;
        button.onClick.AddListener(count);
        var notes = new List<string>();
        try
        {
            reach.Value = TitleLayout.TouchReach;
            yield return TitleStageCheck("vr-138-title-touch");
            if (!stepOk || stepSkip != null)
                yield break;
            notes.Add(stepNote);
            notes.Add(TitleButtonsAtHand(stage.Eye));
            if (!stepOk)
                yield break;
            // PanelInEyes appends to the step's note, which is kept in notes here.
            stepNote = null;
            // The whole panel would show by its logo alone: the group the fingers go to gets its own proof.
            yield return PanelInEyes(RootCanvasOf(handler), "vr-138-title-touch");
            notes.Add(stepNote);
            var group = button.transform;
            while (group.parent != null && group.parent != handler.currentPage.transform)
                group = group.parent;
            if (stepOk)
                yield return DrawnOrRecordOnly(group as RectTransform, "vr-138-title-touch-menu");
            foreach (bool left in new[] { true, false })
            {
                if (!stepOk)
                    yield break;
                string hand = left ? "left" : "right";
                // Also takes the other hand off the button.
                BeginHands();
                yield return Wait(0.3f);
                bool before = menu.credits.activeSelf;
                clicks = 0;
                int pokes = MenuPoke.Clicks;
                int dropped = LaserPointer.DroppedClicks;
                yield return PokeFace(left, (RectTransform)button.transform, "CREDITS");
                if (!stepOk)
                    yield break;
                // A second click lands within a few frames of the first.
                yield return Wait(0.3f);
                int poked = MenuPoke.Clicks - pokes;
                if (clicks != 1 || poked != 1)
                    Fail(
                        $"one {hand} poke on CREDITS gave {clicks} onClick and {poked} poke click(s), want 1 and 1"
                    );
                else if (MenuPoke.LastClicked != button.gameObject || MenuPoke.LastLeft != left)
                    Fail($"the {hand} poke on CREDITS clicked from elsewhere");
                else if (menu.credits.activeSelf == before)
                    Fail($"the {hand} poke clicked CREDITS but the credits did not change");
                else if (LaserPointer.DroppedClicks != dropped)
                    Fail($"the {hand} poke on CREDITS logged 'laser click dropped' (#133)");
                else
                    notes.Add($"{hand} poke: one click, credits {(before ? "off" : "on")}");
            }
            if (stepOk)
                yield return PokeWhileEntering(handler, notes);
        }
        finally
        {
            button.onClick.RemoveListener(count);
            EndHands();
            if (menu.credits.activeSelf != creditsWas)
                menu.credits.SetActive(creditsWas);
            reach.Value = reachWas;
            stepNote = string.Join("; ", notes);
        }
        if (stepOk)
            yield return Until(
                () => stage.Depth.NearestButton(stage.Eye) > TitleLayout.TouchReach + 0.25f,
                2f,
                "the title menu stayed at hand after UI.TitleReach went back"
            );
    }

    /// <summary>
    /// vr.138 (#402 F51): with a room being entered (<c>NetworkingUtilities.EnteringRoom</c>, back after), a fingertip
    /// poke on the title's SETTINGS, with each hand, does nothing (A/MainMenuMainPage.cs:217-223, the page stays) and
    /// gets the wait cue (<c>MenuWait.Refuse</c>): NotNow on the poking hand, ring, sound and pulse
    /// (<see cref="ExpectCue(bool, DenyReason, float, bool, float, bool)"/>), and SETTINGS itself tinted at least half
    /// way to its red (<c>DenyTintMath.Flat</c>, read off its target graphic). Red when the cue goes to the laser's
    /// last pressing hand or tints the laser's control (MenuWait before F51): one of the two hands is not the laser's.
    /// </summary>
    IEnumerator PokeWhileEntering(MainMenuPageHandler handler, List<string> notes)
    {
        var main = FindAnyObjectByType<MainMenuMainPage>();
        var settings =
            main != null
                ? Framework.GameMember.Field<MainMenuMainPage, Button>("m_settingsButton")(main)
                : null;
        var graphic = settings != null ? settings.targetGraphic : null;
        if (graphic == null || !settings.gameObject.activeInHierarchy)
        {
            Fail("no SETTINGS button on the title to poke while a room is entered");
            yield break;
        }
        var page = handler.currentPage;
        bool entering = NetworkingUtilities.EnteringRoom;
        try
        {
            foreach (bool left in new[] { false, true })
            {
                string hand = left ? "left" : "right";
                BeginHands();
                yield return Wait(0.3f);
                // The right poke's red holds about 1.2 s: read the base only once it has gone.
                yield return Until(
                    () => !DenyTint.Active,
                    DenyFade.Duration + 0.5f,
                    $"setup: an earlier refusal still tinted something before the {hand} poke"
                );
                if (!stepOk)
                    yield break;
                var baseColor = graphic.color;
                var b = new System.Numerics.Vector4(
                    baseColor.r,
                    baseColor.g,
                    baseColor.b,
                    baseColor.a
                );
                var red = DenyTintMath.Flat(b, 1f);
                float span = System.Numerics.Vector4.Distance(b, red);
                if (span <= 1e-3f)
                {
                    Fail(
                        $"setup: SETTINGS before the {hand} poke is already its red ({baseColor}), so its tint cannot be judged"
                    );
                    yield break;
                }
                float reddest = 0f;
                bool sampling = true;
                IEnumerator Sample()
                {
                    while (sampling)
                    {
                        var c = graphic.color;
                        var now = new System.Numerics.Vector4(c.r, c.g, c.b, c.a);
                        reddest = Mathf.Max(
                            reddest,
                            1f - (System.Numerics.Vector4.Distance(now, red) / span)
                        );
                        yield return null;
                    }
                }
                Affordance.ResetGate();
                NetworkingUtilities.EnteringRoom = true;
                float since = CueMark();
                var sampler = StartCoroutine(Sample());
                yield return PokeFace(left, (RectTransform)settings.transform, "SETTINGS");
                yield return Wait(0.6f);
                sampling = false;
                StopCoroutine(sampler);
                // The fingertip off SETTINGS before the room wait ends, so no later poke opens the page.
                BeginHands();
                yield return null;
                NetworkingUtilities.EnteringRoom = entering;
                if (!stepOk)
                    yield break;
                if (handler.currentPage != page)
                {
                    Fail(
                        $"the {hand} poke on SETTINGS left the title page while a room was entered"
                    );
                    yield break;
                }
                yield return ExpectCue(left, DenyReason.NotNow, since, true);
                if (!stepOk)
                    yield break;
                if (reddest < 0.5f)
                {
                    Fail(
                        F(
                            $"the {hand} poke on SETTINGS while a room was entered cued the hand but tinted SETTINGS only {reddest:0.00} of the way to red"
                        )
                    );
                    yield break;
                }
                notes.Add(
                    F($"{hand} poke while entering a room: {cueNote}, SETTINGS {reddest:0.00} red")
                );
            }
        }
        finally
        {
            NetworkingUtilities.EnteringRoom = entering;
        }
    }

    /// <summary>vr.138: every labelled, interactable button on the title's page within the touch reach (+0.25 m, as
    /// vr.02) of the stage eye. Fails by name; returns the farthest.</summary>
    string TitleButtonsAtHand(Vector3 stageEye)
    {
        const float within = TitleLayout.TouchReach + 0.25f;
        float farthest = 0f;
        var beyond = new List<string>();
        var labels = LabelledTitleButtons(stageEye, float.PositiveInfinity);
        foreach (var label in labels)
        {
            var at = label.GetComponentInParent<Selectable>().transform.position;
            float d = Vector3.Distance(stageEye, at);
            farthest = Mathf.Max(farthest, d);
            if (d > within)
                beyond.Add(F($"'{label.GetParsedText()}' {d:0.00} m"));
        }
        if (beyond.Count > 0)
            Fail(F($"title buttons past {within:0.00} m of the eye: ") + string.Join(", ", beyond));
        return F($"{labels.Count} labelled buttons at hand, the farthest {farthest:0.00} m");
    }
}
