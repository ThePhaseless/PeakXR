using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact.Physical;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Controllers;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using PeakXR.UI.Spatial;
using PeakXR.VR;
using PeakXR.XRInput;
using UnityEngine;
using Zorro.Settings;
using Zorro.UI;

namespace PeakXR.Sandbox;

/// <summary>
/// ui.guide steps, on the title before Play Solo: the VR Guide plays two demos beside the settings panel, then the
/// practice starts from the comfort-first view, scripted hands pass its first station (turning) and touch the exit
/// orb, and the run ends back on the title.
/// </summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator TutorialSteps()
    {
        if (!Framework.FeatureManager.IsActive<GuideFeature>())
        {
            // A flat run lists no VR step (VRStepRuns).
            if (VRRun)
            {
                Skip("vr.30-guide", "ui.guide not active");
                Skip("vr.30b-practice-offer", "ui.guide not active");
                Skip("vr.665-belt-setup-title", "ui.guide not active");
                Skip("vr.31-practice", "ui.guide not active");
            }
            yield break;
        }
        yield return VRStep("vr.30-guide", 150f, GuideStep());
        yield return Guard(TutorialCleanup(), Now + 100f, TutorialCleanupFailed);
        // Both do nothing after a step that ended by itself.
        MsaaLockRestore();
        SetupRestore();
        yield return VRStep("vr.30b-practice-offer", 20f, PracticeOfferStep());
        // A timed-out step skips its finally: the offer's modal must not block the steps after it.
        if (Zorro.UI.Modal.Modal.IsOpen)
            Zorro.UI.Modal.Modal.CloseModal();
        yield return VRStep("vr.665-belt-setup-title", 60f, BeltSetupTitleStep());
        yield return Guard(TutorialCleanup(), Now + 100f, TutorialCleanupFailed);
        // Last: leaving a setup page a failed step left open marks the setup done.
        SetupRestore();
        yield return VRStep("vr.31-practice", 330f, PracticeStep());
        yield return Guard(TutorialCleanup(), Now + 100f, TutorialCleanupFailed);
    }

    static void TutorialCleanupFailed(System.Exception e) =>
        Plugin.Log.LogWarning(
            $"[selftest] tutorial cleanup: {(e == null ? "timeout" : e.Message)}"
        );

    /// <summary>
    /// After each step, passed or not: the scripted hands let go, the comfort-first view is off, a practice still
    /// running is stopped (it leaves to the title), the game's language is the player's and the title is back on its main
    /// page, so 01-airport starts clean.
    /// </summary>
    IEnumerator TutorialCleanup()
    {
        RestoreLanguage();
        yield return HandsRelease();
        EndHands();
        GuideRows.ComfortFirst = false;
        TestTabRestore();
        GamepadSchemeRestore();
        if (PracticeRun.Current != null)
        {
            PracticeRun.Current.Stop();
            yield return WaitFor(() => !PracticeRun.Running, 60f);
            if (PracticeRun.Current != null)
            {
                Plugin.Log.LogWarning("[selftest] practice did not end; destroying it");
                Destroy(PracticeRun.Current.gameObject);
            }
        }
        yield return WaitFor(
            () =>
                InScene(MainMenu.SceneName)
                && !LoadingScreenHandler.loading
                && FindAnyObjectByType<MainMenuPageHandler>() != null,
            30f
        );
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        // MainMenuSettingsPage.BackClicked (MainMenuSettingsPage.cs:17) goes back the same way.
        if (handler != null && handler.currentPage is not MainMenuMainPage)
            handler.TransistionToPage<MainMenuMainPage>();
        yield return Wait(0.5f);
    }

    /// <summary>vr.30: the title's settings (MainMenuMainPage.cs:218) at Practice, its demos opened by their button, and
    /// the Grab and Climb demos each played for a loop beside their row with their cue sounds. Each row is scrolled to
    /// the top of the view first, as a player must before pointing at it: Climb sits under the fold at the title. While
    /// the Grab demo closes its grip, the grip on the player's own controller model lights (#466). Then the settings
    /// window itself, which is narrower here than in the pause menu (<see cref="TitleSettings"/>).</summary>
    IEnumerator GuideStep()
    {
        yield return ConnectionDecided();
        if (!stepOk)
            yield break;
        // A laser resting on another row would play that row's demo.
        yield return HandsAside();
        yield return OpenTitleGuide();
        if (!stepOk)
            yield break;
        if (GuideRowOf(GuideAction.Practice, GuideTopic.Count) == null)
        {
            Fail("no Practice row in the settings");
            yield break;
        }

        var fails = new List<string>();
        var notes = new List<string>();
        if (GuideRowOf(GuideAction.Demo, GuideTopic.Grab) != null)
            fails.Add("the demos are listed before their button is clicked");
        ClickHeading(GuideRows.Menu, SettingCatalog.GuidePage, fails);
        yield return Wait(FillSeconds);
        yield return AllBuilt(GuideRows.Menu);
        foreach (var topic in new[] { GuideTopic.Grab, GuideTopic.Climb })
        {
            var row = GuideRowOf(GuideAction.Demo, topic);
            if (row == null || row.Cell == null)
            {
                fails.Add($"no {topic} row");
                continue;
            }
            var list = SettingsWindow.On(GuideRows.Menu).List;
            list.ScrollTo(list.ItemOf(row.Cell.gameObject));
            yield return Frames(2);
            // From the button itself, as a click does.
            row.Cell.GetComponentInChildren<UnityEngine.UI.Button>().onClick.Invoke();
            yield return Wait(GuideTable.Get(topic).Loop + 0.3f);
            var stage = GuideStage.Instance;
            var demo = stage != null ? stage.Demo : null;
            if (demo == null || !demo.Alive || demo.Topic != topic)
            {
                fails.Add(
                    $"{topic} demo not showing (showing {(demo != null ? demo.Topic.ToString() : "none")}, last stop: {(stage != null ? stage.LastStop : "no stage") ?? "none"})"
                );
                continue;
            }
            // The ghost stands 0.3 m past the window's edge at the row, 0.15 m up and 0.08 m toward you (GuideStage.Place).
            SettingsWindow.RowOuterEdge(row.Cell, edgeCorners, out var edge, out _);
            float d = Vector3.Distance(demo.Root.position, edge);
            notes.Add(
                $"{topic}: {demo.SoundsPlayed} cue sounds, {d:0.00} m past its row's edge, {DemoInView(demo, topic, fails)}"
            );
            if (demo.SoundsPlayed < 1)
                fails.Add($"{topic} played no cue sound in a loop");
            if (d > 0.6f)
                fails.Add($"{topic} demo {d:0.00} m from its row's outer edge");
            // Row and demo together: the ghost stands past the panel's edge on the row's free side.
            yield return ShotAt(
                "vr-30-guide-" + topic,
                0.5f * (CentreOf(row.Cell.transform) + demo.Root.position)
            );
            if (topic == GuideTopic.Grab)
                yield return GuideLightsController(fails, notes);
        }
        yield return TitleSettings(GuideRows.Menu, fails, notes);
        Conclude(fails, notes);
    }

    /// <summary>Waits until the title is connected, or offline with its connection popup answered as a player would. The
    /// popup comes when Photon gives up, up to half a minute into this step, and then takes every click and the gamepad's
    /// focus from the settings.</summary>
    IEnumerator ConnectionDecided()
    {
        yield return WaitFor(
            () =>
                ConnectFailedPopup() != null
                || Photon.Pun.PhotonNetwork.OfflineMode
                || Photon.Pun.PhotonNetwork.NetworkClientState
                    == Photon.Realtime.ClientState.ConnectedToMasterServer,
            60f
        );
        // Placed in front of the head and faded in.
        yield return Wait(0.5f);
        if (ConnectFailedPopup() is { } popup)
            yield return PlayOffline(popup);
        else if (Zorro.UI.Modal.Modal.IsOpen)
            Zorro.UI.Modal.Modal.CloseModal();
    }

    /// <summary>vr.30: a popup of the game that opens over the settings, as the connection popup does, is readable and takes
    /// the laser: a click on a section beside it and on one behind it changes nothing, its button answers it, and then the
    /// window takes clicks again.</summary>
    IEnumerator PopupOverSettings(WindowCheck check, SettingsWindow window)
    {
        bool yes = false;
        window.EntryOf(window.Sections[0].Id).onClick.Invoke();
        try
        {
            Zorro.UI.Modal.Modal.OpenYesNoModal(
                new Zorro.UI.Modal.DefaultHeaderModalOption("Self-test popup", "Over the settings"),
                "No",
                "Yes",
                null,
                () => yes = true
            );
            yield return Wait(1f);
            var root = RootCanvasOf(Zorro.UI.Modal.Modal.Instance);
            yield return ShotAt("vr-30-popup", CentreOf(root.transform));
            JudgeFloor(check, "a popup over the settings", root.transform);
            foreach (int index in new[] { 1, window.Sections.Count / 2 })
            {
                AimLaser(false, CentreOf(window.EntryOf(window.Sections[index].Id).transform));
                yield return Wait(0.3f);
                yield return LaserClick(false);
                yield return Frames(2);
                if (!window.IsLit(window.Sections[0].Id))
                    check.Fails.Add(
                        $"under a popup a click on {window.Sections[index].Title} still shows {window.List.Lit}"
                    );
            }
            var button = Zorro
                .UI.Modal.Modal.Instance.bodyParent.GetComponentsInChildren<UnityEngine.UI.Button>(
                    false
                )
                .FirstOrDefault(b => Caption(b) == "Yes");
            if (button == null)
                check.Fails.Add("the popup over the settings has no Yes button");
            else
            {
                AimLaser(false, CentreOf(button.transform));
                yield return Wait(0.3f);
                yield return LaserClick(false);
                yield return Frames(2);
                if (!yes || Zorro.UI.Modal.Modal.IsOpen)
                    check.Fails.Add("a laser click on the popup's Yes does not answer it");
            }
        }
        finally
        {
            if (Zorro.UI.Modal.Modal.IsOpen)
                Zorro.UI.Modal.Modal.CloseModal();
        }
        yield return Wait(0.5f);
        AimLaser(false, CentreOf(window.EntryOf(window.Sections[1].Id).transform));
        yield return Wait(0.3f);
        yield return LaserClick(false);
        yield return Frames(2);
        if (!window.IsLit(window.Sections[1].Id))
            check.Fails.Add("once the popup is answered the settings take no click");
        yield return HandsAside();
    }

    /// <summary>The game's language before <see cref="TitleSettings"/> changed it; null when nothing is to put back.</summary>
    LocalizedText.Language? languageWas;

    void RestoreLanguage()
    {
        if (languageWas is not { } was)
            return;
        languageWas = null;
        LocalizedText.SetLanguage((int)was);
    }

    /// <summary>
    /// vr.30: the title's settings window, which is as wide as the title's canvas and lower than the pause menu's. Every
    /// section meets the text floor with nothing cut. Then the languages (<see cref="TitleLanguages"/>) and a section list
    /// with one tab more than the game has (<see cref="LongSections"/>). Ends in the old language with the demos closed.
    /// </summary>
    IEnumerator TitleSettings(SharedSettingsMenu menu, List<string> fails, List<string> notes)
    {
        // The idle hands point ahead: a laser on a control would hold the window's layout.
        yield return HandsAside();
        ClickHeading(menu, SettingCatalog.GuidePage, fails);
        yield return Wait(FillSeconds);
        var check = new WindowCheck { Menu = menu };
        var window = SettingsWindow.On(menu);
        int sprites = 0,
            drawings = 0;
        foreach (var section in window.Sections.ToArray())
        {
            window.EntryOf(section.Id).onClick.Invoke();
            yield return Wait(0.3f);
            JudgeWindow(check, "title " + section.Title, still: false);
            var icon = window.EntryParts(section.Id).Icon;
            if (icon.HasLetter)
                check.Fails.Add($"title: the section {section.Title} shows a letter for its icon");
            else if (icon.HasSprite)
                sprites++;
            else
                drawings++;
        }
        check.Notes.Add(
            $"title: {sprites} sections with the game's icon, {drawings} with our drawing of it"
        );
        yield return ShotAt("vr-30-title", CentreOf(menu.transform));
        yield return PopupOverSettings(check, window);
        yield return TitleLanguages(check);
        yield return LongSections(check);
        yield return GoToPage(menu, SettingCatalog.GuidePage);
        check.Notes.Add(F($"title: smallest text {check.Least:0.00} deg ({check.LeastAt})"));
        fails.AddRange(check.Fails);
        notes.AddRange(check.Notes);
    }

    /// <summary>
    /// vr.30: the game in German (its nouns keep their capitals), Ukrainian (long words) and Korean (the tallest font), each
    /// only set, never laid out by the step: the section names, their headings, Back, a kept on/off row and a game row with
    /// a list all follow, with nothing cut. Also a language changed while the settings are closed. Back in the old one all
    /// reads as before.
    /// </summary>
    IEnumerator TitleLanguages(WindowCheck check)
    {
        // The refit after the change, and the menu's own re-measure.
        const float refit = 0.7f;
        var menu = check.Menu;
        var window = SettingsWindow.On(menu);
        // Built in the language the game has, so it is a kept row from here on.
        yield return AllBuilt(menu);
        var toggle = RowOf("Comfort", "Vignette");
        var before = Reading();
        languageWas = LocalizedText.CURRENT_LANGUAGE;
        foreach (
            var language in new[]
            {
                LocalizedText.Language.German,
                LocalizedText.Language.Ukrainian,
                LocalizedText.Language.Korean,
            }
        )
        {
            LocalizedText.SetLanguage((int)language);
            yield return Wait(refit);
            yield return AllBuilt(menu);
            SectionNamesAre(menu, language, check.Fails);
            ChoiceCaptionsAre(RowOf("Comfort", "Vignette"), language, check.Fails);
            if (CapitalChoices(menu, asList: true) is { } list)
                ChoiceCaptionsAre(list, language, check.Fails);
            else
                check.Fails.Add($"{language}: no game row with a list of capitals");
            window.EntryOf(SettingsSections.IdOf(SettingsCategory.General)).onClick.Invoke();
            yield return Frames(2);
            RowsSpeak(window, language);
            yield return WalkRows(
                window,
                () => JudgeWindow(check, language.ToString(), still: false)
            );
            window.List.Bar.value = 0f;
            yield return Frames(2);
            yield return ShotAt($"vr-30-title-{language}", CentreOf(menu.transform));
        }

        // Changed while the settings are closed.
        window.Ribbon.onClick.Invoke();
        yield return Wait(0.5f);
        LocalizedText.SetLanguage((int)LocalizedText.Language.German);
        yield return null;
        var page = FindAnyObjectByType<MainMenuPageHandler>()
            .TransistionToPage<MainMenuSettingsPage>(new SetActivePageTransistion());
        yield return Frames(2);
        if (page.SharedSettingsMenu != menu || SettingsWindow.On(menu) != window)
            check.Fails.Add("the title's settings did not open again with their window");
        SectionNamesAre(menu, LocalizedText.Language.German, check.Fails);
        yield return GoToPage(menu, SettingCatalog.ComfortTurningPage);
        ChoiceCaptionsAre(RowOf("Comfort", "Vignette"), LocalizedText.Language.German, check.Fails);

        RestoreLanguage();
        yield return Wait(refit);
        yield return AllBuilt(menu);
        var after = Reading();
        if (after != before)
            check.Fails.Add($"back in the old language it reads [{after}], was [{before}]");

        string Reading() =>
            string.Join(", ", window.Sections.Select(s => s.Title))
            + "; "
            + window.RibbonText.text
            + "; "
            + string.Join(", ", CaptionsOf(toggle != null ? RowOf("Comfort", "Vignette") : null));

        // At least one row of General is not in English any more.
        void RowsSpeak(SettingsWindow shown, LocalizedText.Language language)
        {
            var general = SettingsSections.IdOf(SettingsCategory.General);
            bool speaks = shown.List.Items.Any(i =>
                i.Section == general
                && i.Setting is IExposedSetting setting
                && i.Drawn.Label
                    != SettingText.Sentence(
                        LocalizedText.GetText(
                            setting.GetDisplayName(),
                            LocalizedText.Language.English
                        ),
                        keepCapitals: false
                    )
            );
            if (!speaks)
                check.Fails.Add($"{language}: every row of General is still in English");
        }
    }

    /// <summary>The game's five section names, their headings in the list and the ribbon are the words of the game's table
    /// in <paramref name="language"/>, read here by the keys on its own tabs and Back.</summary>
    static void SectionNamesAre(
        SharedSettingsMenu menu,
        LocalizedText.Language language,
        List<string> fails
    )
    {
        if (SettingsWindow.On(menu) is not { } window)
        {
            fails.Add($"{language}: the settings window is not on show");
            return;
        }
        bool foreign = false;
        void Is(string what, string shown, TMPro.TMP_Text source)
        {
            var key = source.GetComponent<LocalizedText>().index;
            var raw = LocalizedText.GetText(key, language);
            foreign |= raw != LocalizedText.GetText(key, LocalizedText.Language.English);
            var want = SettingText.Sentence(raw, RowStyle.CapitalsKept);
            if (shown != want)
                fails.Add($"{language}: {what} reads '{shown}', want '{want}'");
        }
        foreach (SettingsCategory category in System.Enum.GetValues(typeof(SettingsCategory)))
        {
            var tab = SettingsSections.TabOf(menu, category);
            var id = SettingsSections.IdOf(category);
            if (tab == null || window.EntryOf(id) == null)
            {
                fails.Add($"{language}: no section {category}");
                continue;
            }
            Is($"the entry {category}", window.EntryParts(id).Name.text, tab.text);
            Is($"the heading {category}", ItemOf(menu, "section." + id)?.Drawn.Label, tab.text);
        }
        Is(
            "the ribbon",
            window.RibbonText.text,
            SettingsWindow.BackOf(menu).GetComponentInChildren<TMPro.TMP_Text>(true)
        );
        if (!foreign && language != LocalizedText.Language.English)
            fails.Add($"set-up: the game has no {language} words for its tabs");
    }

    /// <summary>
    /// vr.30: with a tab of another mod in the strip the title's section list is longer than its view, so it scrolls, with
    /// every name whole. A laser click on the last entry in view brings the next one in, by which the laser walks to Help; a
    /// gamepad's walk down to Help and back keeps every entry it is on wholly in view.
    /// </summary>
    IEnumerator LongSections(WindowCheck check)
    {
        const SettingsCategory added = (SettingsCategory)77;
        var menu = check.Menu;
        try
        {
            AddTestTab(menu, added, "Another mod");
            AddStandIn(new ListStandIn(added, "Choice", "one", "two"));
            GuideRows.Rebuild();
            yield return Wait(FillSeconds);
            var window = SettingsWindow.On(menu);
            var side = window.SideView.GetComponent<UnityEngine.UI.ScrollRect>();
            if (!side.enabled)
                check.Fails.Add($"{window.Sections.Count} sections on the title do not scroll");
            NamesWhole(window, "with one tab more", check.Fails);
            window.EntryOf(window.Sections[0].Id).onClick.Invoke();
            yield return Frames(2);
            // By the last entry in view, with the laser: this page is out of a hand's reach. The view ends in the middle
            // of that one, so the laser goes to its upper half.
            for (
                int i = 0;
                i < window.Sections.Count && !window.IsLit(SettingCatalog.HelpPage);
                i++
            )
            {
                var last = window.Sections.LastOrDefault(s => InView(window.EntryOf(s.Id)));
                if (last == null || window.IsLit(last.Id))
                    break;
                AimLaser(false, UpperHalf(window.EntryOf(last.Id)));
                yield return Wait(0.3f);
                yield return LaserClick(false);
                yield return Frames(2);
                if (!window.IsLit(last.Id))
                {
                    check.Fails.Add($"a laser click on {last.Id} shows {window.List.Lit}");
                    break;
                }
            }
            // A laser on a control would hold the window's layout.
            yield return HandsAside();
            if (!window.IsLit(SettingCatalog.HelpPage))
                check.Fails.Add(
                    $"walking the entries in view ends at {window.List.Lit}, not at Help"
                );
            yield return ShotAt("vr-30-title-long", CentreOf(menu.transform));
            yield return OnGamepadScheme(EntryWalk(window, check.Fails));

            bool InView(Component entry) =>
                side.viewport.rect.Contains(side.viewport.InverseTransformPoint(UpperHalf(entry)));

            static Vector3 UpperHalf(Component entry)
            {
                var rect = (RectTransform)entry.transform;
                return rect.TransformPoint(
                    new Vector2(rect.rect.center.x, rect.rect.yMax - rect.rect.height / 4f)
                );
            }
        }
        finally
        {
            TestTabRestore();
        }
        GuideRows.Rebuild();
        yield return Wait(FillSeconds);
    }

    IEnumerator EntryWalk(SettingsWindow window, List<string> fails)
    {
        var events = UnityEngine.EventSystems.EventSystem.current;
        int last = window.Sections.Count - 1;
        events.SetSelectedGameObject(window.EntryOf(window.Sections[0].Id).gameObject);
        for (int step = 1; step <= 2 * last; step++)
        {
            bool down = step <= last;
            Move(
                events.currentSelectedGameObject,
                down
                    ? UnityEngine.EventSystems.MoveDirection.Down
                    : UnityEngine.EventSystems.MoveDirection.Up
            );
            var want = window.Sections[down ? step : 2 * last - step].Id;
            var focus = events.currentSelectedGameObject;
            if (focus != window.EntryOf(want).gameObject)
            {
                fails.Add(
                    $"move {step} in the section list ends on '{(focus != null ? focus.name : "nothing")}', want {want}"
                );
                yield break;
            }
            yield return Frames(2);
            if (!Within((RectTransform)focus.transform, window.SideView, horizontal: false))
                fails.Add($"the entry {want} has the focus and is not wholly in view");
        }
    }

    /// <summary>The Grab demo playing now marks the grip on the player's own controller model once a loop
    /// (<c>GhostDemo.PosePad</c>); the practice stations draw the same demo.</summary>
    IEnumerator GuideLightsController(List<string> fails, List<string> notes)
    {
        if (
            XRInputSampler.ControllerName(true) == null
            && XRInputSampler.ControllerName(false) == null
        )
        {
            notes.Add("no controller device on either hand to show a model of");
            yield break;
        }
        if (ControllerGhosts.Instance == null || !ControllerGhostFeature.Enabled.Value)
        {
            notes.Add("ui.controllers off: no controller model to light");
            yield break;
        }
        bool left = false;
        bool Lit() =>
            ControllerGhosts.Lit(left = true, VRControl.Grip)
            || ControllerGhosts.Lit(left = false, VRControl.Grip);
        yield return WaitFor(Lit, GuideTable.Get(GuideTopic.Grab).Loop + 0.5f);
        if (!Lit())
        {
            fails.Add("the Grab demo never lit the grip on the player's controller model");
            yield break;
        }
        notes.Add($"the {Side(left)} controller model's grip lit");
        yield return ShotAt("vr-30-guide-controller", VRRig.Instance.Hand(left).position, 0.35f);
    }

    /// <summary>
    /// vr.30b: the practice offer opens in the game's yes/no modal (<see cref="GuideStage.OpenOffer"/>); its Practise
    /// button answers yes and closes it (ModalButtonsField.cs:22-29). A second modal replacing the offer destroys its
    /// header (Modal.cs:71), so <see cref="GuideStage.OfferOpen"/> turns false, and no offer opens over it. The test's
    /// own answers stand in for the real ones, so no practice starts. The first-run order (<see cref="FirstRun.Next"/>)
    /// puts the setup page before the offer.
    /// </summary>
    IEnumerator PracticeOfferStep()
    {
        var fails = new List<string>();
        var notes = new List<string>();
        bool yes = false,
            no = false;
        if (Zorro.UI.Modal.Modal.IsOpen)
            Zorro.UI.Modal.Modal.CloseModal();
        try
        {
            if (!GuideStage.OpenOffer(() => yes = true, () => no = true))
            {
                Fail("OpenOffer refused with no modal open");
                yield break;
            }
            if (!GuideStage.OfferOpen || !Zorro.UI.Modal.Modal.IsOpen)
                fails.Add(
                    $"offer not open after OpenOffer (OfferOpen {GuideStage.OfferOpen}, modal open {Zorro.UI.Modal.Modal.IsOpen})"
                );
            yield return Wait(0.5f);
            var root = RootCanvasOf(Zorro.UI.Modal.Modal.Instance);
            if (root != null)
                yield return ShotAt("vr-30b-offer", CentreOf(root.transform));
            else
                fails.Add("no modal canvas for the shot");

            UnityEngine.UI.Button practise = null;
            foreach (
                var b in Zorro.UI.Modal.Modal.Instance.bodyParent.GetComponentsInChildren<UnityEngine.UI.Button>(
                    false
                )
            )
            {
                var label = b.GetComponentInChildren<TMPro.TMP_Text>(false);
                if (label != null && label.text == "Practise")
                {
                    practise = b;
                    break;
                }
            }
            if (practise == null)
            {
                Fail("no Practise button in the modal");
                yield break;
            }
            practise.onClick.Invoke();
            yield return null;
            if (!yes || no)
                fails.Add($"Practise answered yes {yes}, no {no}");
            if (Zorro.UI.Modal.Modal.IsOpen || GuideStage.OfferOpen)
                fails.Add(
                    $"modal still open after Practise (open {Zorro.UI.Modal.Modal.IsOpen}, OfferOpen {GuideStage.OfferOpen})"
                );

            if (!GuideStage.OpenOffer(() => yes = true, () => no = true))
                fails.Add("OpenOffer refused the second time");
            Zorro.UI.Modal.Modal.OpenYesNoModal(
                new Zorro.UI.Modal.DefaultHeaderModalOption("test", "test"),
                "No",
                "Yes",
                null,
                null
            );
            yield return null;
            yield return null;
            if (GuideStage.OfferOpen)
                fails.Add("OfferOpen still true after another modal replaced the offer");
            if (GuideStage.OpenOffer(() => yes = true, () => no = true))
                fails.Add("OpenOffer opened over another modal");
            notes.Add($"Practise answered yes {yes}; offer ownership ends when replaced");
            // The first VR launch runs the setup page before the offer, and the offer once the setup is done.
            if (FirstRun.Next(true, false, true, false, false) != FirstRunStep.Setup)
                fails.Add("a fresh config does not start with the setup page");
            if (FirstRun.Next(true, false, true, true, false) != FirstRunStep.PracticeOffer)
                fails.Add("a config with the setup done is not offered the practice");
            Conclude(fails, notes);
        }
        finally
        {
            if (Zorro.UI.Modal.Modal.IsOpen)
                Zorro.UI.Modal.Modal.CloseModal();
        }
    }

    /// <summary>vr.31: the comfort-first view from another page (<see cref="ComfortFromMain"/>); then Practice, the
    /// comfort-first view (Start beside Back, turn mode, vignette strength, seated, "Not now" last), still on show 60 frames
    /// later; Start; Play Solo loads the airport; the right stick flicks until the turn station passes; a hand rests in the exit
    /// orb; the title returns.</summary>
    IEnumerator PracticeStep()
    {
        // vr.30's cleanup put the title back on its main page: open the VR tab again (OpenTitleGuide: the guide page).
        yield return OpenTitleGuide();
        if (!stepOk)
            yield break;
        // A red here goes into the step's verdict at its end; the practice still runs.
        var early = new List<string>();
        yield return ComfortFromMain(early);
        if (!stepOk)
            yield break;
        var practice = GuideRowOf(GuideAction.Practice, GuideTopic.Count);
        if (practice == null)
        {
            Fail("no Practice row");
            yield break;
        }
        GuideRows.Click(practice);
        yield return Frames(60);
        var turnMode = new ConfigDefinition("Comfort", "TurnMode");
        bool comfortRow =
            Plugin.Settings.ContainsKey(turnMode)
            && SettingPreviews.CellOf(Plugin.Settings[turnMode]) != null;
        var window = SettingsWindow.On(GuideRows.Menu);
        var begin = window != null ? window.Action : null;
        if (!GuideRows.ComfortFirst || begin == null || !comfortRow)
        {
            Fail(
                $"comfort-first view missing (view {GuideRows.ComfortFirst}, turn row {comfortRow}, start row {begin != null})"
            );
            yield break;
        }
        if (
            window.List.Items[window.List.Items.Count - 1].Setting
            is not GuideRow { Action: GuideAction.Back }
        )
        {
            Fail("the comfort-first view does not end in its Not now row");
            yield break;
        }
        yield return ShotAt("vr-31-comfort-first", CentreOf(window.Plate.transform));
        window.ActionButton.onClick.Invoke();
        yield return Until(() => PracticeRun.Running, 2f, "practice did not start");
        if (!stepOk)
            yield break;
        yield return Until(
            () =>
                PracticeRun.Current == null
                || PracticeRun.Current.Flow.Phase == PracticePhase.Station,
            170f,
            "practice never reached its first station"
        );
        if (!stepOk || PracticeRun.Current == null)
        {
            if (stepOk)
                Fail("practice ended before its first station");
            yield break;
        }
        var run = PracticeRun.Current;
        yield return Wait(0.5f);
        var stationAt = PracticeStation(run);
        yield return ShotAt(
            "vr-31-station",
            stationAt != null ? stationAt.position : run.ExitOrbPosition
        );

        var fails = early;
        var zoneNote = PracticeZoneCheck(run, stationAt, fails);

        BeginHands();
        bool turnHand = VRInput.LeftHanded;
        for (int i = 0; i < 3 && run != null && run.Flow.Completed == 0; i++)
        {
            Script(turnHand).Stick = new Vector2(1f, 0f);
            yield return Wait(0.3f);
            Script(turnHand).Stick = Vector2.zero;
            yield return Wait(0.5f);
        }
        int completed = run != null ? run.Flow.Completed : 0;
        if (completed < 1)
            fails.Add("the turn station did not pass after three stick flicks");
        yield return WaitFor(() => run == null || run.Flow.Phase == PracticePhase.Station, 3f);
        var nextStation = run != null ? run.Flow.Current.ToString() : "none";
        string holsterNote = "not reached";
        if (run != null && completed >= 1)
            yield return PracticeHolster(run, fails, note => holsterNote = note);
        if (!stepOk)
            yield break;

        // Off hand into the exit orb and held there until the dwell fires.
        bool offHand = !VRInput.LeftHanded;
        if (run != null)
        {
            yield return MoveTo(
                offHand,
                () => run != null ? run.ExitOrbPosition : Vector3.zero,
                0.6f
            );
            yield return WaitFor(() => run == null || run.Flow.Phase == PracticePhase.Exiting, 3f);
        }
        bool exiting = run == null || run.Flow.Phase == PracticePhase.Exiting;
        yield return HandsRelease();
        EndHands();
        if (!exiting)
            fails.Add("touching the exit orb did not end the practice");
        yield return WaitFor(
            () =>
                !PracticeRun.Running
                && InScene(MainMenu.SceneName)
                && !LoadingScreenHandler.loading
                && FindAnyObjectByType<MainMenu>() != null,
            60f
        );
        if (PracticeRun.Running || !InScene(MainMenu.SceneName))
            fails.Add("did not return to the title within 60 s");
        if (GuideRows.ComfortFirst)
            fails.Add("comfort-first view left on");
        yield return Wait(2f);
        Conclude(
            fails,
            new List<string>
            {
                $"{completed} station passed, next was {nextStation}, back on the title",
                zoneNote,
                holsterNote,
            }
        );
    }

    /// <summary>
    /// vr.31's layout check at the first station: the basics zone is where the player stands, its demo within 2 m and
    /// not inside scenery, the climb zone is tied to the airport's climbing wall (RopeAnchorWithRope), and every zone
    /// has room for a body. The note lists each zone's anchor and distance from the start.
    /// </summary>
    static string PracticeZoneCheck(PracticeRun run, Transform stationAt, List<string> fails)
    {
        var head = VRRig.Instance.Head.position;
        if (!run.TryZone(PracticeZone.Basics, out var start))
        {
            fails.Add("practice zones not laid out at the first station");
            return "no zones";
        }
        if (PracticeLayout.Flat(start.Feet - head).magnitude > 0.6f)
            fails.Add("basics zone is not where the player stands");
        if (stationAt != null)
        {
            if ((stationAt.position - head).magnitude > 2f)
                fails.Add(F($"first demo {(stationAt.position - head).magnitude:0.0} m away"));
            if (PracticeLayout.InScenery(stationAt.position, 0.1f))
                fails.Add("first demo inside scenery");
        }
        var note = new System.Text.StringBuilder("zones:");
        for (var z = PracticeZone.Basics; z <= PracticeZone.Social; z++)
        {
            run.TryZone(z, out var spot);
            // Only spots the layout chose: the start (and a zone that fell back onto it) is where the body already
            // stands, and a sphere there touches the walls of a cramped spawn or the held item, not a bad spot.
            if (
                spot.Feet != start.Feet
                && PracticeLayout.InScenery(spot.Feet + Vector3.up * 1.3f, 0.25f)
            )
                fails.Add($"{z} zone spot inside scenery");
            note.Append(
                F(
                    $" {z} {PracticeLayout.Flat(spot.Feet - start.Feet).magnitude:0.0} m ({spot.Anchor});"
                )
            );
        }
        run.TryZone(PracticeZone.Climb, out var climb);
        if (!climb.Fixed && FindAnyObjectByType<RopeAnchorWithRope>() != null)
            fails.Add("climb zone not at the airport's climbing wall");
        return note.ToString();
    }

    /// <summary>
    /// vr.30: the demo draws something, and its drawn bounds sit in the player's view at a size they can follow
    /// (<see cref="Legibility"/>); a demo that only exists and plays sounds would pass otherwise. The frame alone
    /// cannot tell: <see cref="ShotAt"/> re-aims the camera at it.
    /// </summary>
    static string DemoInView(GhostDemo demo, GuideTopic topic, List<string> fails)
    {
        var bounds = default(Bounds);
        bool any = false;
        // The figure's body: the material most of its parts draw with (torso, arms, rings).
        var uses = new Dictionary<Material, int>();
        Material body = null;
        foreach (var r in demo.Root.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled)
                continue;
            if (any)
                bounds.Encapsulate(r.bounds);
            else
                bounds = r.bounds;
            any = true;
            var m = r.sharedMaterial;
            if (m == null)
                continue;
            uses[m] = uses.TryGetValue(m, out int n) ? n + 1 : 1;
            if (body == null || uses[m] > uses[body])
                body = m;
        }
        if (!any)
        {
            fails.Add($"{topic} demo draws nothing");
            return "nothing drawn";
        }
        var head = VRRig.Instance.Head;
        var to = bounds.center - head.position;
        // A figure, not a sheet: it has no face to tilt away, so it faces along the line of sight.
        var why = Legibility.Check(
            head.position.ToNumerics(),
            head.forward.ToNumerics(),
            bounds.center.ToNumerics(),
            to.ToNumerics(),
            bounds.size.y,
            out float degrees,
            out float distance,
            out float off,
            out _
        );
        if (why != null)
            fails.Add($"{topic} demo {why}");
        // Fully shown, the body draws at GhostDemo.Ghost's 0.32 alpha times the demo fade (1 while it plays):
        // under 0.25 the fade never came in. Contrast against the scene behind is not measured.
        float alpha = body != null ? body.color.a : 0f;
        if (alpha < 0.25f)
            fails.Add(F($"{topic} demo body faded (alpha {alpha:0.00})"));
        return F(
            $"drawn {degrees:0.0} deg tall at {distance:0.00} m, {off:0} deg off the view, body alpha {alpha:0.00}"
        );
    }

    readonly Vector3[] edgeCorners = new Vector3[4];

    static AccessTools.FieldRef<PracticeRun, Transform> practiceStation;

    /// <summary>The practice's station root (its demo), for aiming the screenshot; null when the field moved.</summary>
    static Transform PracticeStation(PracticeRun run)
    {
        try
        {
            practiceStation ??= GameMember.Field<PracticeRun, Transform>("station");
            return practiceStation(run);
        }
        catch (System.MissingFieldException)
        {
            return null;
        }
    }

    /// <summary>
    /// vr.31's first part: the comfort-first view the practice offer opens (<c>GuideStage.OpenPractice</c>'s route, by
    /// hand: it is private) from another place in the list. Help is lit, Start stands beside Back over the rows, and resting
    /// on Turning shows the turn dial just outside the window. "Not now" and closing the settings both end the view, and the
    /// first comes back to where the list was. Adds what fails to <paramref name="fails"/>; fails the step only when the view
    /// does not open.
    /// </summary>
    IEnumerator ComfortFromMain(List<string> fails)
    {
        var menu = GuideRows.Menu;
        yield return GoToPage(menu, SettingCatalog.GuidePage);
        GuideRows.ComfortFirst = true;
        if (!GuideStage.OpenVRTab(menu))
        {
            Fail("could not open the comfort-first view from another page");
            yield break;
        }
        // The idle hands point ahead; their laser would rest on a row and start its preview.
        yield return HandsAside();
        yield return Wait(1f);
        ViewIs(menu, SettingsView.Practice, "Start", fails);
        var window = SettingsWindow.On(menu);
        if (window == null)
        {
            Fail("the settings window is not on show");
            yield break;
        }
        var start =
            window.ActionButton != null ? (RectTransform)window.ActionButton.transform : null;
        if (start != null && start.IsChildOf(window.List.Viewport))
            fails.Add("Start scrolls with the rows, not fixed over them");
        else if (
            start != null
            && !(
                Within(start, window.Plate.rectTransform, true)
                && Within(start, window.Plate.rectTransform, false)
            )
        )
            fails.Add("Start runs past the window");

        var turn = Bound("Comfort", "TurnMode");
        var cell = turn != null ? SettingPreviews.CellOf(turn) : null;
        var stage = PreviewStage.Instance;
        if (cell == null || !cell.gameObject.activeInHierarchy)
            fails.Add("no Turning row on show");
        else if (stage != null)
        {
            int problems = report.CurrentProblems;
            stage.HoverEnter(turn);
            // The 0.25 s dwell plus margin.
            yield return Wait(0.6f);
            if (stage.Showing != turn || !stage.DialShown)
                fails.Add("resting on Turning shows no turn dial");
            DrainModLog();
            if (report.CurrentProblems > problems)
                fails.Add("resting on Turning logged: " + report.CurrentLastProblem);
            yield return ShotAt("vr-31-comfort-from-main", CentreOf(cell));
            stage.HoverExit(turn);
        }

        var notNow = window.List.Items[window.List.Items.Count - 1];
        if (ButtonOf(notNow) is { } leave)
            leave.onClick.Invoke();
        yield return Frames(2);
        if (GuideRows.ComfortFirst || ItemOf(menu, "guide.Practice") == null)
            fails.Add("Not now does not lead back to the whole list");

        GuideRows.ComfortFirst = true;
        GuideRows.Rebuild();
        yield return Frames(2);
        if (window.Ribbon != null)
            window.Ribbon.onClick.Invoke();
        yield return Frames(3);
        if (GuideRows.ComfortFirst)
            fails.Add("closing the settings leaves the comfort-first view on");
        yield return OpenTitleGuide();
    }

    /// <summary>The title's settings (MainMenuMainPage.cs:218) at Practice, in the whole list.</summary>
    IEnumerator OpenTitleGuide()
    {
        var handler = FindAnyObjectByType<MainMenuPageHandler>();
        if (handler == null)
        {
            Fail("no MainMenuPageHandler on the title");
            yield break;
        }
        var page = handler.TransistionToPage<MainMenuSettingsPage>(new SetActivePageTransistion());
        yield return Wait(0.5f);
        GuideRows.ComfortFirst = false;
        MoreOpen(open: false);
        if (!GuideStage.OpenVRTab(page != null ? page.SharedSettingsMenu : null))
        {
            Fail("the title's settings show nothing of PeakXR");
            yield break;
        }
        yield return Wait(1f);
        if (GuideRowOf(GuideAction.Practice, GuideTopic.Count) == null)
            Fail("the settings have no Practice row (see the [ui.guide] lines)");
    }

    // ---------------------------------------------------------------- WP6 slice D: prompt glyphs (D8)

    /// <summary>Prompt steps for the level's hand steps; the lead wires <c>yield return PromptGlyphSteps();</c> into
    /// <c>CommsSteps</c>.</summary>
    IEnumerator PromptGlyphSteps()
    {
        // Glyphs, names and the hold ring are drawn by the target prompt: run with it on, as a player has it.
        // ui.spatial is VR-only: flat play never binds it, and every step here skips there (VRStepRuns).
        var prompt = SpatialFeature.Settings?.TargetPrompt;
        yield return WithOn("vr.121-prompt-glyphs", 31f, PromptGlyphStep(), prompt);
        yield return WithOn("vr.125-hold-glyph", 46f, HoldGlyphStep(), prompt);
        yield return WithOn("vr.133-target-names", 31f, TargetNamesStep(false), prompt);
        yield return WithOn("vr.221-colorblind-names", 31f, TargetNamesStep(true), prompt);
        // #409: the grip's glow ticks without the prompt (GripGlow moved to SpatialRuntime), so this one turns it off.
        yield return Restoring("vr.133b-glow-prompt-off", 20f, GlowPromptOffStep());
        var names = SpatialFeature.Settings?.TargetNames;
        yield return WithOn("vr.240-text-scale", 31f, TextScaleStep(), prompt, names);
        yield return WithOn("vr.242-prompt-occlusion", 31f, PromptOcclusionStep(), prompt, names);
        yield return WarpBack();
    }

    /// <summary>The target prompt's label (PeakXR_TargetPrompt, the name group's parent) proved in the eye's pixels
    /// (<see cref="DrawnOrRecordOnly"/>).</summary>
    IEnumerator PromptDrawn(string tag)
    {
        var label = GUIManager.instance.interactName.transform.parent as RectTransform;
        yield return DrawnOrRecordOnly(label, tag);
    }

    /// <summary>
    /// vr.125: a hand on the lid of the nearest closed suitcase starts its held open (Luggage is an
    /// <c>IInteractibleConstant</c>, Interaction.cs:120-123). The game's OPEN text shows (cue audit D10) and the hold
    /// ring (the game's empty track) is drawn beside it; raising the lid halfway fills the game's own ring under the
    /// label as far as its timer (<c>constantInteractableProgress</c>, Interaction.cs:57) and the hand feels the
    /// progress ramp.
    /// </summary>
    IEnumerator HoldGlyphStep()
    {
        var c = Character.localCharacter;
        var lug = Nearest<Luggage>(c.Center, l => !l.IsOpen && l is not RespawnChest);
        if (lug == null)
        {
            stepSkip = "no closed suitcase in the active segment";
            yield break;
        }
        var interaction = Interaction.instance;
        var verbText = GUIManager.instance.interactPromptText;
        bool left = VRInput.LeftHanded;
        var notes = new List<string>();
        var fails = new List<string>();
        yield return WarpFacing(lug.Center(), 0.8f);
        // Its prompt sits low in front of the feet: out of a level view.
        LookAtPoint(lug.Center());
        var top = LidPoint(lug);
        yield return MoveTo(left, () => top, 0.5f);
        float mark = CueMark();
        yield return GripTo(left, 1f, 0.1f);
        yield return WaitFor(() => ReferenceEquals(interaction.currentHeldInteractible, lug), 2f);
        if (!ReferenceEquals(interaction.currentHeldInteractible, lug))
        {
            Fail(
                $"grip did not hold the suitcase: hovered {Label(interaction.currentHovered)}, held {Label(interaction.currentHeldInteractible)}"
            );
            yield break;
        }
        yield return WaitFor(() => TargetPrompt.Drawn(PromptVerb.Hold), 1f);
        bool ring = TargetPrompt.Drawn(PromptVerb.Hold);
        // Active too: a CanvasRenderer of a prompt the game never showed still reads alpha 1.
        bool text =
            verbText.gameObject.activeInHierarchy && verbText.canvasRenderer.GetAlpha() >= 0.99f;
        // Read as the player does, looking at the suitcase they hold open.
        string read = GlyphReadable(
            "hold ring",
            PromptVerb.Hold,
            lug.Center() - VRRig.Instance.Head.position,
            fails
        );
        notes.Add($"hold ring {ring}, OPEN text shown {text}, {read}");
        if (!ring)
            fails.Add("no hold ring while the suitcase's open is held");
        if (!text)
            fails.Add("the game's OPEN text is hidden");

        // Half the lid's open time (Luggage timeToOpen, Luggage.cs:214); the lift gesture caps the timer at the
        // height reached, so half the lift height.
        float openTime = GameTiming.InteractSeconds(lug, c);
        float until = Now + Mathf.Max(0.8f, 0.6f * openTime);
        var at = Script(left).Position;
        bool lift = Setting("Interaction", "LiftLidToOpen", true);
        while (Now < until && !lug.IsOpen)
        {
            if (lift)
                SetHand(left, at + Vector3.up * (LidGesture.LiftHeight * 0.5f));
            yield return null;
        }
        // The game's own ring under the label (ui.hand) shows the progress; the ring beside OPEN is its empty track.
        var gameRing = UI.HandWidgets.HandWidgetsRuntime.RingRect;
        var gameProgress =
            gameRing != null ? gameRing.GetComponentInChildren<UI_UseItemProgress>(true) : null;
        float fill = gameProgress != null ? gameProgress.fill.fillAmount : -1f;
        float progress = Mathf.Clamp01(interaction.constantInteractableProgress);
        yield return PromptDrawn("vr-125-hold-glyph-eye");
        yield return ShotAt("vr-125-hold-glyph", lug.Center());
        notes.Add($"progress {progress:0.00}, ring filled {fill:0.00}");
        notes.Add(PromptPartsSize(fails));
        // The game's progress ring (ui.hand), as posed, sits under the label at the target, clear of the OPEN text,
        // also looking down on it.
        var rig = VRRig.Instance;
        var ringRect = UI.HandWidgets.HandWidgetsRuntime.RingRect;
        if (
            UI.HandWidgets.HandWidgetsRuntime.RingAtTarget
            && ringRect != null
            && TargetPrompt.LabelFrame(rig, out var labelAt, out var labelUp, out var half)
        )
        {
            var corners = new Vector3[4];
            ringRect.GetWorldCorners(corners);
            var ringTop = (corners[1] + corners[2]) * 0.5f;
            float gap = Vector3.Dot(labelAt - ringTop, labelUp) - half;
            notes.Add(F($"progress ring top {gap * 100f:0.0} cm under the label"));
            if (gap < 0f)
                fails.Add(
                    F($"the progress ring overlaps the label's text by {-gap * 100f:0.0} cm")
                );
        }
        else if (!lug.IsOpen)
            fails.Add(
                F(
                    $"the progress ring is not under the label while the open is held (at the target {UI.HandWidgets.HandWidgetsRuntime.RingAtTarget}, posed {ringRect != null})"
                )
            );
        if (progress > 0.05f && (fill <= 0f || Mathf.Abs(fill - progress) > 0.1f))
            fails.Add("the ring does not follow the hold's progress");
        yield return ExpectFeel(left, CueFeel.Progress, mark);
        if (stepOk)
            notes.Add(cueNote);
        yield return GripTo(left, 0f, 0.1f);
        if (stepOk)
            Conclude(fails, notes);
    }

    /// <summary>
    /// vr.121 (cue audit D10): an Apple on the head's interact ray (<c>Interaction.currentHovered</c>,
    /// Interaction.cs:15) with <c>UI.TargetNames</c> off (the default) shows neither the PICKUP text (Item.cs:680,
    /// GUIManager.cs:1075) nor its name: only the game's glow (<c>_Interactable</c> 1, Item.cs:1147). With names on,
    /// the game's PICKUP text and the name show. No verb glyph is drawn either way. Then a web
    /// (CharacterAfflictions.cs:803) shows the game's struggle prompt, with no glyph and one contact tick on each hand,
    /// and no more ticks while the web stays.
    /// </summary>
    IEnumerator PromptGlyphStep()
    {
        var head = VRRig.Instance.Head;
        var spot = head.position + Flat(head.forward) * 0.8f + Vector3.down * 0.2f;
        var world = SpawnTestItem(AppleFragment, spot);
        if (world == null)
            yield break;
        var gui = GUIManager.instance;
        var verbText = gui.interactPromptText;
        var fails = new List<string>();
        var notes = new List<string>();
        var names = SpatialFeature.Settings.TargetNames;
        bool namesWas = names.Value;
        // Put back after the step, a timeout too (Restoring): Guard never runs a dropped step's finally.
        names.Value = false;
        bodyRestore += () => names.Value = namesWas;
        float until = Now + 5f;
        while (Now < until && !ReferenceEquals(Interaction.instance.currentHovered, world))
        {
            HoldOnHeadRay(world, head);
            yield return null;
        }
        if (!ReferenceEquals(Interaction.instance.currentHovered, world))
        {
            Fail("the Apple never became the hovered target");
            yield break;
        }
        for (float t = Now + 0.4f; Now < t; )
        {
            HoldOnHeadRay(world, head);
            yield return null;
        }
        bool hidden =
            !verbText.gameObject.activeInHierarchy || verbText.canvasRenderer.GetAlpha() <= 0.001f;
        bool named = NameShown(gui);
        float glow = Glow(world);
        notes.Add($"names off: PICKUP text hidden {hidden}, name shown {named}, glow {glow:0.##}");
        if (!hidden)
            fails.Add("PICKUP text drawn for a plain pickup with UI.TargetNames off");
        if (named)
            fails.Add("the Apple's name shows with UI.TargetNames off");
        if (glow < 0.5f)
            fails.Add("the hovered Apple does not glow (_Interactable 0)");
        if (TargetPrompt.Drawn(PromptVerb.Grab))
            fails.Add("a grab glyph is drawn");
        yield return ShotAt("vr-121-prompt-glyphs", world.Center());

        names.Value = true;
        for (float t = Now + 0.3f; Now < t; )
        {
            HoldOnHeadRay(world, head);
            yield return null;
        }
        // Active too: a CanvasRenderer of a prompt the game never showed still reads alpha 1.
        bool text =
            verbText.gameObject.activeInHierarchy && verbText.canvasRenderer.GetAlpha() >= 0.99f;
        named = NameShown(gui);
        notes.Add($"names on: PICKUP text shown {text}, name shown {named}");
        if (!text)
            fails.Add("the game's PICKUP text is hidden with UI.TargetNames on");
        if (!named)
            fails.Add("the Apple's name is gone with UI.TargetNames on");
        else
            // Here and not with names off, when the prompt draws nothing on purpose.
            yield return PromptDrawn("vr-121-prompt-glyphs-eye");
        if (TargetPrompt.Drawn(PromptVerb.Grab))
            fails.Add("a grab glyph is drawn over the PICKUP text");
        names.Value = namesWas;

        // Struggle: the game shows its prompt only for a web added from zero (CharacterAfflictions.cs:799-806).
        SandboxActions.ClearStatus(CharacterAfflictions.STATUSTYPE.Web);
        yield return Wait(0.2f);
        var struggle = gui.strugglePrompt;
        float mark = CueMark();
        if (!SandboxActions.AddStatus(CharacterAfflictions.STATUSTYPE.Web, 0.3f))
            fails.Add("the game refused a web: " + SandboxActions.LastMessage);
        else
        {
            // The game fades it in from 0 (CharacterAfflictions.cs:803-805).
            bool Up() =>
                struggle != null && struggle.gameObject.activeInHierarchy && struggle.alpha > 0f;
            yield return WaitFor(Up, 2f);
            bool shown = Up();
            bool glyph = TargetPrompt.Drawn(PromptVerb.Struggle);
            notes.Add($"struggle prompt shown {shown}, glyph {glyph}");
            if (!shown)
                fails.Add("the game's struggle prompt never showed while webbed");
            if (glyph)
                fails.Add("a struggle glyph is drawn");
            yield return ExpectFeel(true, CueFeel.Contact, mark);
            if (stepOk)
                yield return ExpectFeel(false, CueFeel.Contact, mark);
            if (!stepOk)
            {
                SandboxActions.ClearStatus(CharacterAfflictions.STATUSTYPE.Web);
                yield break;
            }
            notes.Add(cueNote);
            // One tick per prompt: none more for 1 s while the web and its prompt stay.
            yield return null;
            float again = CueMark();
            yield return Wait(1f);
            bool stayed = Up();
            bool leftAgain = CueLog.Capture.Felt(true, CueFeel.Contact, again, out _);
            bool rightAgain = CueLog.Capture.Felt(false, CueFeel.Contact, again, out _);
            notes.Add(
                $"after 1 s: prompt still up {stayed}, contact again left {leftAgain}, right {rightAgain}"
            );
            if (stayed && (leftAgain || rightAgain))
                fails.Add(
                    "a Contact tick within 1 s while the struggle prompt stayed up (the prompt ticking again, "
                        + "or any other Contact source on that hand)"
                );
            SandboxActions.ClearStatus(CharacterAfflictions.STATUSTYPE.Web);
        }
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.133: an Apple off the head's ray, low beside you, with an empty hand reaching it (no grip): it glows through
    /// the game's highlight (<c>_Interactable</c> 1, Item.cs:1147) and, by default (<c>UI.TargetNames</c> off), no
    /// name shows; the hand moved away turns the glow off (Item.HoverExit, :1155). With <c>UI.TargetNames</c> on, the
    /// Apple on the head's ray shows its name.
    /// vr.221 (<paramref name="colourBlind"/>): with <c>UI.TargetNames</c> off and <c>UI.ColorBlindNames</c> On (as the
    /// game's colour-blind mode does with FollowGame), the Apple on the head's ray shows its name.
    /// </summary>
    IEnumerator TargetNamesStep(bool colourBlind)
    {
        var head = VRRig.Instance.Head;
        var c = Character.localCharacter;
        var right = Vector3.Cross(Vector3.up, Flat(head.forward)).normalized;
        var spot = head.position + Flat(head.forward) * 0.35f + right * 0.3f;
        spot.y = c.Center.y;
        var world = SpawnTestItem(AppleFragment, spot);
        if (world == null)
            yield break;
        var gui = GUIManager.instance;
        var names = SpatialFeature.Settings.TargetNames;
        bool namesWas = names.Value;
        var cb = SpatialFeature.Settings.ColorBlindNames;
        var cbWas = cb.Value;
        var fails = new List<string>();
        var notes = new List<string>();
        // Put back after the step, a timeout too (Restoring).
        names.Value = false;
        // Names off means off here, whatever the game's colour-blind setting says.
        cb.Value = colourBlind ? ColorBlindNames.On : ColorBlindNames.Off;
        bodyRestore += () =>
        {
            names.Value = namesWas;
            cb.Value = cbWas;
        };
        if (colourBlind)
        {
            yield return HoverOnHeadRay(world, head);
            bool cbShown = NameShown(gui);
            notes.Add($"UI.TargetNames off, UI.ColorBlindNames On: name shown {cbShown}");
            if (!ReferenceEquals(Interaction.instance.currentHovered, world))
                fails.Add("the Apple never became the hovered target");
            else if (!cbShown)
                fails.Add("no name in colour-blind mode");
            yield return PromptDrawn("vr-221-colorblind-names-eye");
            yield return ShotAt("vr-221-colorblind-names", world.Center());
            Conclude(fails, notes);
            yield break;
        }
        yield return Wait(0.3f);
        float before = Glow(world);
        var restAt = Script(false).Position;
        yield return MoveTo(false, () => world != null ? world.Center() : spot, 0.5f);
        yield return Wait(0.3f);
        float reached = Glow(world);
        bool headHover = ReferenceEquals(Interaction.instance.currentHovered, world);
        bool named = headHover && NameShown(gui);
        notes.Add(
            $"glow {before:0.##} before, {reached:0.##} at the hand (head hover {headHover}), name shown {named}"
        );
        if (reached < 0.5f)
            fails.Add("the Apple at the empty hand does not glow (_Interactable 0)");
        if (named)
            fails.Add("the Apple's name shows with UI.TargetNames off");
        yield return ShotAt("vr-133-target-names", world.Center());
        yield return MoveTrack(false, restAt, 0.3f);
        yield return Wait(0.3f);
        float left = Glow(world);
        notes.Add($"glow {left:0.##} after the hand left");
        if (!ReferenceEquals(Interaction.instance.currentHovered, world) && left > 0.5f)
            fails.Add("the Apple still glows after the hand left");

        names.Value = true;
        yield return HoverOnHeadRay(world, head);
        bool shown = NameShown(gui);
        notes.Add($"UI.TargetNames on: name shown {shown}");
        if (!ReferenceEquals(Interaction.instance.currentHovered, world))
            fails.Add("the Apple never became the hovered target");
        else if (!shown)
            fails.Add("no name with UI.TargetNames on");
        else
            yield return PromptDrawn("vr-133-target-names-eye");
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.133b (#409): with <c>UI.TargetPrompt</c> off (back after the step, a timeout too), an Apple off the head's ray,
    /// low beside you, glows through the game's highlight (<c>_Interactable</c> 1, Item.cs:1147) within 0.5 s of the
    /// empty right hand reaching it, and stops glowing within 0.5 s of the hand leaving (Item.HoverExit, :1155). The
    /// head's ray must not be on it, before the hand comes and after it leaves, or vanilla lit it: that read proves
    /// nothing and fails as setup. Red when the grip glow ticks only with the prompt on (GripGlow ticked by TargetPrompt, as before #409).
    /// </summary>
    IEnumerator GlowPromptOffStep()
    {
        var prompt = SpatialFeature.Settings?.TargetPrompt;
        if (prompt == null)
        {
            stepSkip = "ui.spatial not installed";
            yield break;
        }
        bool was = prompt.Value;
        prompt.Value = false;
        bodyRestore += () => prompt.Value = was;
        var head = VRRig.Instance.Head;
        var c = Character.localCharacter;
        var right = Vector3.Cross(Vector3.up, Flat(head.forward)).normalized;
        var spot = head.position + Flat(head.forward) * 0.35f + right * 0.3f;
        spot.y = c.Center.y;
        var world = SpawnTestItem(AppleFragment, spot);
        if (world == null)
            yield break;
        yield return Wait(0.3f);
        float before = Glow(world);
        // Read with the hand away: at the item, the game's hover follows the hand (GripIntent.HoverHand).
        bool headHover = ReferenceEquals(Interaction.instance.currentHovered, world);
        var restAt = Script(false).Position;
        yield return MoveTo(false, () => world != null ? world.Center() : spot, 0.5f);
        float reachedAt = Now;
        yield return WaitFor(() => Glow(world) >= 0.5f, 0.5f);
        float lit = Glow(world);
        float took = Now - reachedAt;
        yield return MoveTrack(false, restAt, 0.3f);
        float leftAt = Now;
        yield return WaitFor(() => Glow(world) < 0.5f, 0.5f);
        float after = Glow(world);
        bool headHoverAfter = ReferenceEquals(Interaction.instance.currentHovered, world);
        var note = F(
            $"UI.TargetPrompt off: glow {before:0.##} before (head hover {headHover}), {lit:0.##} {took:0.00} s after the hand reached it, {after:0.##} {Now - leftAt:0.00} s after it left (head hover {headHoverAfter})"
        );
        if (headHover || headHoverAfter)
            Fail("setup: the head's ray hovered the Apple, so vanilla lit it: " + note);
        else if (lit < 0.5f)
            Fail(
                "the Apple at the empty hand did not glow within 0.5 s with the prompt off: " + note
            );
        else if (after >= 0.5f)
            Fail("the Apple still glows 0.5 s after the hand left: " + note);
        else
            Note(note);
    }

    /// <summary>
    /// vr.31 (#402 F50): a Compass given to the hand, the practice skipped on to its Holster station
    /// (<c>PracticeFlow.Skip</c>, the walk to the body zone too), and the Compass holstered and drawn as vr.20 does
    /// (<see cref="HolsterAndDraw"/>): the station must pass (<c>Flow.Completed</c> up by one within 2 s). Red when the
    /// station counts only the practice's own apple (<c>PracticeRun.HotbarHolds</c> matched the apple before F50), or
    /// hands out an apple over the held item.
    /// </summary>
    IEnumerator PracticeHolster(PracticeRun run, List<string> fails, System.Action<string> note)
    {
        yield return GiveAndHold(FindItem(SandboxActions.Items, "Compass"));
        if (!stepOk)
            yield break;
        for (int i = 0; i < 3 * PracticeFlow.Stations.Length && run != null; i++)
        {
            if (
                run.Flow.Current == Core.PracticeStation.Holster
                && run.Flow.Phase == PracticePhase.Station
            )
                break;
            run.Flow.Skip();
            yield return null;
        }
        // The station is entered on the frame after it starts (PracticeRun.EnterStation).
        yield return Wait(0.5f);
        if (
            run == null
            || run.Flow.Current != Core.PracticeStation.Holster
            || run.Flow.Phase != PracticePhase.Station
        )
        {
            fails.Add(
                $"setup: the practice did not come to its Holster station ({(run != null ? $"{run.Flow.Current} {run.Flow.Phase}" : "ended")})"
            );
            yield break;
        }
        var held = HeldItem();
        if (held == null || held.name.Contains(AppleFragment))
        {
            fails.Add(
                $"setup: the hand holds {(held != null ? held.name : "nothing")} at the Holster station, not the Compass"
            );
            yield break;
        }
        // The holster destroys this Item and the draw spawns a new one, so keep its name now.
        string heldName = held.name;
        int before = run.Flow.Completed;
        yield return HolsterAndDraw();
        if (!stepOk)
            yield break;
        yield return WaitFor(() => run == null || run.Flow.Completed > before, 2f);
        bool passed = run != null && run.Flow.Completed > before;
        note($"holstered a {heldName} at the Holster station: passed {passed}");
        if (!passed)
            fails.Add(
                $"the Holster station did not pass with a {heldName} holstered (only the apple counts?)"
            );
    }

    /// <summary>Holds <paramref name="world"/> on the head's ray until it is the hovered target (5 s at most), then
    /// 0.4 s more for the prompt to settle.</summary>
    static IEnumerator HoverOnHeadRay(Item world, Transform head)
    {
        float until = Now + 5f;
        while (Now < until && !ReferenceEquals(Interaction.instance.currentHovered, world))
        {
            HoldOnHeadRay(world, head);
            yield return null;
        }
        for (float t = Now + 0.4f; Now < t; )
        {
            HoldOnHeadRay(world, head);
            yield return null;
        }
    }

    /// <summary>
    /// vr.125: the ring for <paramref name="verb"/> is drawn where a player looking along
    /// <paramref name="gaze"/> can make it out (<see cref="Readable(string, Vector3, Vector3, float, float, Vector3, List{string})"/>):
    /// its image's larger world side as its size, its drawn opacity. <c>Drawn</c> alone passes a ring posed
    /// off-screen or at zero size.
    /// </summary>
    static string GlyphReadable(string what, PromptVerb verb, Vector3 gaze, List<string> fails)
    {
        var root = TargetPrompt.DrawnRoot(verb);
        if (root == null)
        {
            fails.Add(what + " not drawn");
            return what + " not drawn";
        }
        var img = root.GetComponent<UnityEngine.UI.Image>();
        var corners = new Vector3[4];
        img.rectTransform.GetWorldCorners(corners);
        float size = Mathf.Max(
            Vector3.Distance(corners[0], corners[3]),
            Vector3.Distance(corners[0], corners[1])
        );
        return Readable(what, root.position, root.forward, size, Alpha(img), gaze, fails);
    }

    /// <summary>The target name is drawn: the game shows it (GUIManager.cs:1076) and ui.spatial has not hidden it.</summary>
    static bool NameShown(GUIManager gui) =>
        gui.interactName.activeInHierarchy && !TargetPrompt.NameHidden;

    static readonly MaterialPropertyBlock glowBlock = new();

    /// <summary>The game's highlight on <paramref name="item"/>: <c>_Interactable</c> in its main renderer's block
    /// (Item.HoverEnter, Item.cs:1145-1153).</summary>
    static float Glow(Item item)
    {
        if (item == null || item.mainRenderer == null)
            return 0f;
        item.mainRenderer.GetPropertyBlock(glowBlock);
        return glowBlock.GetFloat(Item.PROPERTY_INTERACTABLE);
    }

    static GuideRow GuideRowOf(GuideAction action, GuideTopic topic)
    {
        foreach (var hover in FindObjectsByType<GuideRowHover>(FindObjectsSortMode.None))
        {
            var row = hover.Row;
            if (
                row != null
                && row.Action == action
                && (action != GuideAction.Demo || row.Topic == topic)
            )
                return row;
        }
        Plugin.Log.LogInfo($"[selftest] no guide row {action} {topic} on show");
        return null;
    }
}
