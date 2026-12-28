using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Zorro.Settings;

namespace PeakXR.Sandbox;

/// <summary>
/// The settings window's sections and rows (#455, #463): the section list, what every control shows under the laser and a
/// gamepad's walk (vr.660), the Advanced rows, the catalog against the bound settings and the rows kept over openings
/// (vr.661), and the setup (vr.662).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>A fill of the window, past the refit on the frame after it.</summary>
    const float FillSeconds = 0.4f;

    /// <summary>
    /// vr.660: the section list has the tabs of the game's strip that are on, in its order, and the mod's seven under them;
    /// every setting the game would show on a tab has one row there, in the handler's order. A click brings a section's
    /// heading to the top and lights only that entry, and scrolling lights them in order. An entry shows nothing at rest
    /// and still takes the laser over its whole rect. Every kind of control shows the laser on it, a press and the
    /// selection, and its caption reads on the plate under the laser. Captions from the game's table are in sentence case
    /// in the game's language and a click on one writes the setting. A tab another mod adds is a section, or leads to the
    /// game's page when it has no settings, or is not listed when it is switched off. On a gamepad the focus starts on the
    /// lit entry and walks every row that can be used, past locked ones (<see cref="GamepadWalk"/>).
    /// </summary>
    IEnumerator SettingsNavStep()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        var notes = new List<string>();
        yield return HandsAside();
        yield return AllBuilt(menu);
        var window = SettingsWindow.On(menu);
        SectionsAre(menu, window, fails, notes);

        foreach (var section in window.Sections.ToArray())
        {
            window.EntryOf(section.Id).onClick.Invoke();
            yield return Frames(2);
            AtSection(window, section.Id, fails);
            var icon = window.EntryParts(section.Id).Icon;
            if (!icon.HasSprite)
                fails.Add($"{section.Title} does not show its own icon");
        }
        NamesWhole(window, "sections", fails);
        yield return ShotAt("vr-660-main", CentreOf(menu.transform));
        yield return SectionsLightInOrder(window, fails);
        yield return EntryTakesLaser(window, fails);
        yield return ControlStates(menu, fails, notes);
        yield return GameCaptions(menu, fails, notes);
        yield return AddedTabs(menu, fails);
        yield return OnGamepadScheme(GamepadWalk(menu, fails, notes));
        Conclude(fails, notes);
    }

    /// <summary>vr.660: what the window lists against the game's strip and its settings handler.</summary>
    static void SectionsAre(
        SharedSettingsMenu menu,
        SettingsWindow window,
        List<string> fails,
        List<string> notes
    )
    {
        var want = new List<string>();
        int rows = 0;
        foreach (
            var tab in UISettingsFeature
                .TabsRef(menu)
                .GetComponentsInChildren<SettingsTABSButton>(true)
        )
        {
            if (!tab.gameObject.activeSelf || tab.category == VRTab.Category)
                continue;
            var id = SettingsSections.IdOf(tab.category);
            want.Add(id);
            var settings = GameHandler
                .Instance.SettingsHandler.GetAllSettings()
                .Where(s =>
                    s is IExposedSetting exposed && exposed.GetCategory() == tab.category.ToString()
                )
                .ToList();
            var shown = window
                .List.Items.Where(i => i.Section == id && i.Kind == ItemKind.Setting)
                .Select(i => i.Setting)
                .ToList();
            rows += shown.Count;
            if (!settings.SequenceEqual(shown))
                fails.Add(
                    $"{tab.category} lists {string.Join(", ", shown.Select(s => s.GetType().Name))}, the game has {string.Join(", ", settings.Select(s => s.GetType().Name))}"
                );
        }
        int game = want.Count;
        want.AddRange(SettingCatalog.Children(SettingCatalog.MainPage).Select(p => p.Id));
        var sections = window.Sections.Select(s => s.Id).ToList();
        if (!want.SequenceEqual(sections, StringComparer.Ordinal))
            fails.Add(
                $"sections [{string.Join(", ", sections)}], want [{string.Join(", ", want)}]"
            );
        notes.Add($"{game} tabs with {rows} rows and {sections.Count - game} sections of the mod");
    }

    /// <summary>The section's heading stands at the top of the view, and only its entry is lit.</summary>
    static void AtSection(SettingsWindow window, string id, List<string> fails)
    {
        var heading = window.List.Items.FirstOrDefault(i =>
            i.Kind == ItemKind.Section && i.Section == id
        );
        if (heading?.View == null || !heading.View.gameObject.activeInHierarchy)
        {
            fails.Add($"{id}: no heading in view");
            return;
        }
        float off =
            -((RectTransform)heading.View.transform).anchoredPosition.y - window.List.Offset;
        if (Mathf.Abs(off) > 1f)
            fails.Add(F($"{id}: its heading stands {off:0.0} units off the top"));
        var lit = LitEntries(window);
        if (!window.IsLit(id) || lit.Count != 1 || lit[0] != id)
            fails.Add($"{id}: lit entries [{string.Join(", ", lit)}]");
    }

    /// <summary>The entries drawn as the lit one.</summary>
    static List<string> LitEntries(SettingsWindow window) =>
        window
            .Sections.Where(s => window.EntryOf(s.Id).colors.normalColor == LookKit.Yellow)
            .Select(s => s.Id)
            .ToList();

    /// <summary>vr.660: scrolled from the top to the end, the list lights every section once, in order.</summary>
    static IEnumerator SectionsLightInOrder(SettingsWindow window, List<string> fails)
    {
        var seen = new List<string>();
        var list = window.List;
        float view = list.Viewport.rect.height;
        for (float at = 0f; ; at += view / 4f)
        {
            list.Bar.value = Mathf.Clamp01(at / Mathf.Max(list.End, 1f));
            yield return Frames(2);
            if (seen.Count == 0 || seen[seen.Count - 1] != list.Lit)
                seen.Add(list.Lit);
            if (at >= list.End)
                break;
        }
        var want = window.Sections.Where(s => !s.OwnPage).Select(s => s.Id).ToList();
        if (!want.SequenceEqual(seen, StringComparer.Ordinal))
            fails.Add($"scrolling lights [{string.Join(", ", seen)}]");
    }

    /// <summary>vr.660: an entry that is not lit draws no plate, and still the laser at its centre and near both ends
    /// shows one, and a click there goes to its section.</summary>
    IEnumerator EntryTakesLaser(SettingsWindow window, List<string> fails)
    {
        window.List.Bar.value = 0f;
        yield return Frames(2);
        var id = window.Sections[2].Id;
        var rect = (RectTransform)window.EntryOf(id).transform;
        var plate = window.EntryParts(id).Plate;
        if (plate.canvasRenderer.GetColor().a > 0.01f)
            fails.Add($"{id} shows a plate at rest");
        foreach (var x in new[] { rect.rect.center.x, rect.rect.xMin + 4f, rect.rect.xMax - 4f })
        {
            AimLaser(false, rect.TransformPoint(new Vector2(x, rect.rect.center.y)));
            yield return Wait(0.4f);
            if (LaserPointer.Over != rect.gameObject)
                fails.Add(
                    F(
                        $"{id}: the laser at {x:0} is on '{(LaserPointer.Over != null ? LaserPointer.Over.name : "nothing")}'"
                    )
                );
            else if (plate.canvasRenderer.GetColor().a < 0.9f)
                fails.Add(F($"{id}: no plate under the laser at {x:0}"));
        }
        yield return LaserClick(false);
        yield return Frames(2);
        AtSection(window, id, fails);
        yield return HandsAside();
    }

    /// <summary>vr.660: one control of each kind against its resting look. Only events that change nothing are sent: no
    /// click, and no press on a bar, which would write its setting.</summary>
    static IEnumerator ControlStates(
        SharedSettingsMenu menu,
        List<string> fails,
        List<string> notes
    )
    {
        yield return GoToPage(menu, SettingCatalog.ComfortTurningPage);
        var window = SettingsWindow.On(menu);
        var controls = new List<(string Name, Selectable Control, bool Caption)>();
        void Add(string name, Selectable control, bool caption = false)
        {
            if (control != null)
                controls.Add((name, control, caption));
            else
                fails.Add($"no {name} to judge");
        }
        Add("lit section", window.EntryOf(SettingCatalog.ComfortPage));
        Add("section", window.EntryOf(SettingCatalog.HelpPage));
        Add("Back", window.Ribbon, true);
        var turning = window.List.Items.FirstOrDefault(i =>
            i.Kind == ItemKind.Page && i.Page == SettingCatalog.ComfortTurningPage
        );
        Add("heading button", ButtonOf(turning), true);
        var choices = ChoicesOf(RowOf("Comfort", "TurnMode"));
        Add("chosen choice", choices.Find(IsChosen), true);
        Add("other choice", choices.Find(b => !IsChosen(b)), true);
        // In the middle of its range, so no step button is off.
        var strength = Bound("Comfort", "VignetteStrength");
        string was = strength?.GetSerializedValue();
        strength?.SetSerializedValue("0.5");
        yield return Frames(2);
        var number = NumberOf(RowOf("Comfort", "VignetteStrength"));
        Add("step button", number != null ? StepButton(number, "Small up") : null, true);
        Add("number box", number != null ? number.Box : null, true);
        foreach (var (name, control, caption) in controls)
            yield return ShowsStates(name, control, press: true, caption, fails);
        if (number != null)
            yield return ShowsStates(
                "bar",
                number.GetComponentInChildren<Slider>(),
                press: false,
                caption: false,
                fails
            );

        var row = window.List.Items.FirstOrDefault(i =>
            i.Setting is LanguageSetting && i.Failure == null
        );
        var dropdown = DropdownOf(row);
        if (dropdown == null)
            fails.Add("no dropdown on the Language row");
        else
        {
            window.List.ScrollTo(row);
            yield return Frames(2);
            yield return ShowsStates("dropdown", dropdown, press: true, caption: false, fails);
            dropdown.Show();
            yield return Wait(0.4f);
            // The list is a copy of the template: its first toggle is the first choice.
            var item = dropdown.GetComponentInChildren<Toggle>(false);
            if (item != null)
                yield return ShowsStates("dropdown item", item, press: true, caption: false, fails);
            else
                fails.Add("the open dropdown has no list item");
            dropdown.Hide();
            yield return Wait(0.3f);
        }
        if (was != null)
            strength.SetSerializedValue(was);
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);
        notes.Add($"{controls.Count + 3} kinds of control judged");
    }

    /// <summary>The control looks different from its rest under the laser, pressed and selected. With
    /// <paramref name="caption"/> its sign or text also reads on the plate under the laser.</summary>
    static IEnumerator ShowsStates(
        string name,
        Selectable control,
        bool press,
        bool caption,
        List<string> fails
    )
    {
        const float settle = 0.3f;
        var events = EventSystem.current;
        if (events == null)
        {
            fails.Add("no event system");
            yield break;
        }
        events.SetSelectedGameObject(null);
        yield return Wait(settle);
        var rest = Look(control);
        var pointer = new PointerEventData(events);
        var go = control.gameObject;

        ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerEnterHandler);
        yield return Wait(settle);
        if (control == null)
        {
            fails.Add($"{name} went away while it was judged");
            yield break;
        }
        if (SameLook(rest, Look(control)))
            fails.Add($"{name} looks the same under the laser");
        if (caption)
        {
            var mark = control
                .GetComponentsInChildren<Graphic>()
                .FirstOrDefault(g => g != control.targetGraphic);
            float contrast =
                mark == null
                    ? 0f
                    : Contrast.Ratio(
                        LookKit.Rgb(mark.color),
                        LookKit.Rgb(control.targetGraphic.canvasRenderer.GetColor())
                    );
            if (contrast < Contrast.MinText)
                fails.Add(F($"{name}: its caption has {contrast:0.0}:1 under the laser"));
        }
        if (press)
        {
            ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerDownHandler);
            yield return Wait(settle);
            if (SameLook(rest, Look(control)))
                fails.Add($"{name} looks the same pressed");
            ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerUpHandler);
        }
        ExecuteEvents.Execute(go, pointer, ExecuteEvents.pointerExitHandler);
        events.SetSelectedGameObject(null);
        yield return Wait(settle);
        // The game keeps a selection only on a gamepad (NavigationContainerHandler.LateUpdate), so the colours are read
        // instead of the look.
        var colors = control.colors;
        var change = colors.selectedColor - colors.normalColor;
        if (Mathf.Max(Mathf.Abs(change.r), Mathf.Abs(change.g), Mathf.Abs(change.b)) < 0.1f)
            fails.Add($"{name} has the same colour selected");
    }

    /// <summary>What a control shows: the drawn colour and size of each of its graphics.</summary>
    static List<(Color Colour, float Size)> Look(Selectable control)
    {
        var look = new List<(Color, float)>();
        foreach (var graphic in control.GetComponentsInChildren<Graphic>(true))
        {
            var cr = graphic.canvasRenderer;
            var colour = graphic.color * cr.GetColor();
            colour.a *= graphic.isActiveAndEnabled ? 1f : 0f;
            look.Add((colour, graphic.transform.lossyScale.x));
        }
        return look;
    }

    /// <summary>No graphic differs by 0.1 in a colour channel or 5 % in size.</summary>
    static bool SameLook(List<(Color Colour, float Size)> a, List<(Color Colour, float Size)> b)
    {
        for (int i = 0; i < a.Count && i < b.Count; i++)
        {
            for (int channel = 0; channel < 4; channel++)
                if (Mathf.Abs(a[i].Colour[channel] - b[i].Colour[channel]) >= 0.1f)
                    return false;
            if (Mathf.Abs(b[i].Size - a[i].Size) > 0.05f * a[i].Size)
                return false;
        }
        return true;
    }

    /// <summary>vr.660: a game row drawn as buttons, one drawn as a dropdown and an on/off row of the mod read the game's
    /// words in sentence case, in the open list too, and a click on another choice writes the setting. The mod's own
    /// choices and the names of languages stay as they are written.</summary>
    static IEnumerator GameCaptions(SharedSettingsMenu menu, List<string> fails, List<string> notes)
    {
        var window = SettingsWindow.On(menu);
        var language = LocalizedText.CURRENT_LANGUAGE;
        var vignette = RowOf("Comfort", "Vignette");
        foreach (
            var (what, item) in new[]
            {
                ("a game row of buttons", CapitalChoices(menu, asList: false)),
                ("a game row with a list", CapitalChoices(menu, asList: true)),
                ("Vignette", vignette),
            }
        )
        {
            if (item == null)
            {
                fails.Add($"{what}: none on the page");
                continue;
            }
            window.List.ScrollTo(item);
            yield return Frames(2);
            ChoiceCaptionsAre(item, language, fails);
            var dropdown = DropdownOf(item);
            if (dropdown != null)
            {
                dropdown.Show();
                yield return Wait(0.3f);
                var shown = dropdown
                    .GetComponentsInChildren<Toggle>(false)
                    .Select(t => t.GetComponentInChildren<TMP_Text>().text)
                    .ToList();
                if (!shown.SequenceEqual(CaptionsOf(item), StringComparer.Ordinal))
                    fails.Add($"{item.Id}: the open list reads [{string.Join(", ", shown)}]");
                dropdown.Hide();
                yield return Wait(0.3f);
            }
            var setting = (IEnumSetting)item.Setting;
            int was = setting.GetValue();
            int other = was == 0 ? 1 : 0;
            float since = CueMark();
            PickChoice(item, other);
            yield return Frames(2);
            if (setting.GetValue() != other)
                fails.Add($"{item.Id}: a click on choice {other} left it at {setting.GetValue()}");
            if (!CueLog.Capture.Quiet(false, since, out var why))
                fails.Add($"{item.Id}: a click on another choice was refused ({why})");
            PickChoice(item, was);
            yield return Frames(2);
            notes.Add($"{what}: {item.Id}");
        }
        if (language == LocalizedText.Language.English && vignette != null)
        {
            Reads(vignette, "Off", "On");
            Reads(RowOf("Comfort", "TurnMode"), "Snap", "Smooth");
        }
        var names = window.List.Items.FirstOrDefault(i => i.Setting is LanguageSetting);
        var own = names != null ? EnumChoices.Read((IEnumSetting)names.Setting) : null;
        if (own == null || !own.SequenceEqual(CaptionsOf(names), StringComparer.Ordinal))
            fails.Add("the Language row does not read the languages' own names");

        void Reads(SettingItem item, params string[] want)
        {
            var shown = CaptionsOf(item);
            foreach (var caption in want)
                if (!shown.Contains(caption))
                    fails.Add($"{item?.Id} reads [{string.Join(", ", shown)}], want '{caption}'");
        }
    }

    /// <summary>vr.660: a tab as another mod adds one.</summary>
    IEnumerator AddedTabs(SharedSettingsMenu menu, List<string> fails)
    {
        const SettingsCategory added = (SettingsCategory)77;
        const string title = "Test tab MOD";
        try
        {
            AddTestTab(menu, added, title);
            AddStandIn(new ListStandIn(added, "Choice", "one", "two"));
            yield return GoToPage(menu, SettingsSections.IdOf(added));
            var window = SettingsWindow.On(menu);
            var id = SettingsSections.IdOf(added);
            var section = window.Sections.FirstOrDefault(s => s.Id == id);
            if (section == null || section.OwnPage)
                fails.Add("a mod's tab with a setting is no section");
            else
            {
                if (section.Title != title)
                    fails.Add($"a mod's tab named '{title}' reads '{section.Title}'");
                AtSection(window, id, fails);
            }
            StandInsRestore();

            // Its page has a text of the mod's own and nothing of the game's.
            GuideRows.Rebuild();
            yield return Wait(FillSeconds);
            window.EntryOf(id).onClick.Invoke();
            yield return Wait(FillSeconds);
            if (SettingsWindow.On(menu) != null)
                fails.Add("the window stays over the page of a mod's tab without settings");
            var strip = UISettingsFeature.TabsRef(menu);
            if (!strip.isActiveAndEnabled || strip.selectedButton != testTab)
                fails.Add("the game's strip is not on, or not on the mod's tab");
            if (!testMarker.activeInHierarchy)
                fails.Add("the page of a mod's tab without settings is not drawn");
            strip.Select(SettingsSections.TabOf(menu, SettingsCategory.General));
            yield return Wait(FillSeconds);
            BackAtGeneral("General in the game's strip");
            window.EntryOf(id).onClick.Invoke();
            yield return Wait(FillSeconds);
            strip.Select(SettingsSections.TabOf(menu, SettingsCategory.General));
            yield return CloseAndOpen(menu);
            if (!stepOk)
                yield break;
            BackAtGeneral("reopened");

            testTab.gameObject.SetActive(false);
            GuideRows.Rebuild();
            yield return Wait(FillSeconds);
            if (window.Sections.Any(s => s.Id == id))
                fails.Add("a tab that is switched off is still a section");
        }
        finally
        {
            TestTabRestore();
        }
        GuideRows.Rebuild();
        yield return AllBuilt(menu);

        void BackAtGeneral(string when)
        {
            if (SettingsWindow.On(menu) is not { } back)
                fails.Add($"{when}: the window did not come back");
            else if (!back.IsLit(SettingsSections.IdOf(SettingsCategory.General)))
                fails.Add($"{when}: the window shows {back.List.Lit}, want General");
        }
    }

    /// <summary>
    /// vr.660, on the gamepad scheme: the lit section entry has the focus at once, and gets it back from an empty or a
    /// switched-off selection. Down from the first control of General, every row with a control that can be used is a stop,
    /// in order, wholly in view, through Accessibility, whose rows a room locks, into Graphics; and the same way back. The
    /// shoulder button goes to the next section.
    /// </summary>
    IEnumerator GamepadWalk(SharedSettingsMenu menu, List<string> fails, List<string> notes)
    {
        yield return Frames(2);
        var window = SettingsWindow.On(menu);
        var list = window.List;
        var events = EventSystem.current;
        LitHasFocus("on the gamepad's scheme");
        events.SetSelectedGameObject(null);
        list.KeepFocus();
        LitHasFocus("after the selection was cleared");
        events.SetSelectedGameObject(SettingsWindow.BackOf(menu).gameObject);
        list.KeepFocus();
        LitHasFocus("after the game's switched-off Back");

        list.GoTo(SettingsSections.IdOf(SettingsCategory.General));
        yield return Frames(2);
        var first = list.Items.First(i => i.Stop);
        events.SetSelectedGameObject(FirstControl(first).gameObject);
        list.FollowFocus(events.currentSelectedGameObject);
        var graphics = SettingsSections.IdOf(SettingsCategory.Graphics);
        var down = new List<SettingItem> { first };
        yield return Walk(MoveDirection.Down, i => i.Section == graphics, down);
        var last = down[down.Count - 1];
        if (last.Section != graphics)
            fails.Add($"40 moves down end on {last.Id}, not in Graphics");
        var up = new List<SettingItem> { last };
        yield return Walk(MoveDirection.Up, i => i == first, up);
        up.Reverse();
        if (!up.SequenceEqual(down))
            fails.Add($"the way up stops on [{Ids(up)}], the way down on [{Ids(down)}]");

        var accessibility = SettingsSections.IdOf(SettingsCategory.Accessibility);
        var locked = list.Items.Count(i => i.Section == accessibility && i.Drawn.Locked);
        notes.Add(
            $"{down.Count} stops from General to Graphics, {locked} Accessibility rows locked"
        );
        if (locked == 0 && Photon.Pun.PhotonNetwork.InRoom)
            fails.Add("no Accessibility row is locked although the game is in a room");

        window.EntryOf(SettingsSections.IdOf(SettingsCategory.General)).onClick.Invoke();
        yield return Frames(2);
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(
            testPad,
            new GamepadState(GamepadButton.RightShoulder)
        );
        yield return Frames(3);
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(testPad, default(GamepadState));
        yield return Frames(3);
        if (!window.IsLit(window.Sections[1].Id))
            fails.Add($"the shoulder button leads to {list.Lit}, want {window.Sections[1].Id}");

        IEnumerator Walk(MoveDirection way, Func<SettingItem, bool> end, List<SettingItem> stops)
        {
            for (int i = 0; i < 40 && !end(stops[stops.Count - 1]); i++)
            {
                Move(events.currentSelectedGameObject, way);
                var focus = events.currentSelectedGameObject;
                list.FollowFocus(focus);
                yield return null;
                var item = list.ItemOf(focus);
                if (item == null)
                {
                    fails.Add(
                        $"{way} from {stops[stops.Count - 1].Id} leaves the rows for '{(focus != null ? focus.name : "nothing")}'"
                    );
                    yield break;
                }
                var expected = NextStop(list, stops[stops.Count - 1], way == MoveDirection.Down);
                if (item != expected)
                    fails.Add(
                        $"{way} from {stops[stops.Count - 1].Id}: {item.Id}, want {expected?.Id}"
                    );
                stops.Add(item);
                if (!Within((RectTransform)item.View.transform, list.Viewport, horizontal: false))
                    fails.Add($"{item.Id} has the focus and is not wholly in view");
            }
        }

        void LitHasFocus(string when)
        {
            if (events.currentSelectedGameObject != window.EntryOf(list.Lit).gameObject)
                fails.Add(
                    $"{when} the focus is on '{(events.currentSelectedGameObject != null ? events.currentSelectedGameObject.name : "nothing")}', want {list.Lit}"
                );
        }

        static string Ids(List<SettingItem> stops) => string.Join(", ", stops.Select(i => i.Id));
    }

    static SettingItem NextStop(SettingsList list, SettingItem from, bool down)
    {
        var items = list.Items.ToList();
        int step = down ? 1 : -1;
        for (int i = items.IndexOf(from) + step; i >= 0 && i < items.Count; i += step)
            if (items[i].Stop)
                return items[i];
        return null;
    }

    /// <summary>One move of a gamepad's stick, as the event system sends it.</summary>
    static void Move(GameObject focus, MoveDirection way)
    {
        var move = new AxisEventData(EventSystem.current)
        {
            moveDir = way,
            moveVector = way switch
            {
                MoveDirection.Down => Vector2.down,
                MoveDirection.Up => Vector2.up,
                MoveDirection.Left => Vector2.left,
                _ => Vector2.right,
            },
        };
        ExecuteEvents.Execute(focus, move, ExecuteEvents.moveHandler);
    }

    /// <summary>
    /// vr.661: VR controls / Hands hides its Advanced rows until the button on its heading opens them, within 2 frames, and
    /// a second click takes them away; opening them keeps the place. No Hidden entry has a row on any page. The catalog
    /// against the bound settings: a row whose setting carries the Hidden tag could never show (fails by name), a row with
    /// no bound setting is a mistyped key when its section is bound (fails) and a feature not installed when it is not (a
    /// note); settings the catalog does not know show under Advanced and are noted. Then the rows kept over the menu's
    /// openings that changed meanwhile (<see cref="KeptPractice"/>, <see cref="KeptReport"/>).
    /// </summary>
    IEnumerator SettingsAdvancedStep()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        var notes = new List<string>();
        yield return HandsAside();

        var advanced = new List<ConfigEntryBase>();
        foreach (var placement in SettingCatalog.Rows)
            if (
                placement.Page == SettingCatalog.ControlsHandsPage
                && placement.Tier == SettingTier.Advanced
                && Bound(placement.Section, placement.Key) is { } entry
            )
                advanced.Add(entry);
        MoreOpen(open: false);
        yield return GoToPage(menu, SettingCatalog.ControlsHandsPage);
        yield return AllBuilt(menu);
        var window = SettingsWindow.On(menu);
        AdvancedShown(0, "before Advanced opens");
        yield return ShotAt("vr-661-closed", CentreOf(menu.transform));
        float at = window.List.Offset;
        ClickHeading(menu, SettingCatalog.ControlsHandsPage, fails);
        yield return Frames(2);
        AdvancedShown(advanced.Count, "2 frames after Advanced opens");
        if (Mathf.Abs(window.List.Offset - at) > 1f)
            fails.Add(F($"opening Advanced moved the list from {at:0} to {window.List.Offset:0}"));
        yield return ShotAt("vr-661-open", CentreOf(menu.transform));
        ClickHeading(menu, SettingCatalog.ControlsHandsPage, fails);
        yield return Frames(2);
        AdvancedShown(0, "2 frames after Advanced closes");
        notes.Add($"{advanced.Count} Advanced rows on Hands");
        CatalogAgainstBound(fails, notes);

        try
        {
            yield return KeptPractice(menu, fails, notes);
            if (stepOk)
                yield return KeptReport(menu, fails, notes);
        }
        finally
        {
            KeptRowsRestore();
        }
        if (stepOk)
            Conclude(fails, notes);

        void AdvancedShown(int want, string when)
        {
            int shown = advanced.Count(e => RowOf(e) != null);
            if (shown != want)
                fails.Add($"{shown} of {advanced.Count} Advanced rows are listed {when}");
        }
    }

    static void CatalogAgainstBound(List<string> fails, List<string> notes)
    {
        foreach (var group in VRTab.BuildGroups())
        foreach (var row in group.All)
            if (row is IConfigRow { Entry: { } entry })
            {
                var def = entry.Definition;
                if (
                    VRTab.IsHidden(entry)
                    || SettingCatalog.Of(def.Section, def.Key).Tier == SettingTier.Hidden
                )
                    fails.Add($"hidden {def.Section}.{def.Key} has a row on '{group.Title}'");
            }

        // The catalog against what this launch binds.
        var boundSections = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in Plugin.Settings)
            boundSections.Add(pair.Key.Section);
        var unbound = new List<string>();
        foreach (var placement in SettingCatalog.Rows)
        {
            string key = placement.Section + "." + placement.Key;
            var entry = Bound(placement.Section, placement.Key);
            if (entry != null)
            {
                if (VRTab.IsHidden(entry))
                    fails.Add($"catalog row {key} carries the Hidden tag and can never show");
            }
            else if (boundSections.Contains(placement.Section))
                fails.Add($"catalog row {key} is bound by nothing (a mistyped key?)");
            else
                unbound.Add(key);
        }
        if (unbound.Count > 0)
            notes.Add($"not bound in this launch: {string.Join(", ", unbound)}");
        var unknown = new List<string>();
        foreach (var pair in Plugin.Settings)
            if (
                !VRTab.IsHidden(pair.Value)
                && !SettingCatalog.Of(pair.Key.Section, pair.Key.Key).IsKnown
            )
                unknown.Add(pair.Key.Section + "." + pair.Key.Key);
        if (unknown.Count > 0)
            notes.Add($"not in the catalog, under Advanced: {string.Join(", ", unknown)}");
    }

    GameObject standInRun;
    (Feature Feature, FeatureState State, string Reason)? failedForTest;

    /// <summary>Puts back what the kept-row checks of vr.661 changed; also after a timed-out step (its caller runs it).
    /// Does nothing the second time.</summary>
    void KeptRowsRestore()
    {
        if (standInRun != null)
        {
            SetPractice(null);
            Destroy(standInRun);
        }
        standInRun = null;
        if (failedForTest is not { } failed)
            return;
        failedForTest = null;
        failed.Feature.State = failed.State;
        failed.Feature.FailureReason = failed.Reason;
    }

    static void SetPractice(PracticeRun run) =>
        AccessTools
            .PropertySetter(typeof(PracticeRun), nameof(PracticeRun.Current))
            .Invoke(null, new object[] { run });

    /// <summary>vr.661: the Practice row was built while no practice ran. When one runs at the next opening, the kept row
    /// has to read "Stop" in red. A stand-in on an inactive object, because a real run stopped by the player goes back to
    /// the title.</summary>
    IEnumerator KeptPractice(SharedSettingsMenu menu, List<string> fails, List<string> notes)
    {
        if (!GuideRows.Shown)
        {
            notes.Add("kept Practice row not judged: ui.guide not shown");
            yield break;
        }
        yield return GoToPage(menu, SettingCatalog.GuidePage);
        yield return AllBuilt(menu);
        PracticeReads("Start", LookKit.Go);
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;
        standInRun = new GameObject("PeakXR_SelfTestPractice");
        standInRun.SetActive(false);
        SetPractice(standInRun.AddComponent<PracticeRun>());
        yield return OpenVRTab(SettingCatalog.GuidePage);
        if (!stepOk)
            yield break;
        yield return AllBuilt(menu);
        PracticeReads("Stop", LookKit.Ribbon);
        KeptRowsRestore();
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        yield return AllBuilt(menu);
        PracticeReads("Start", LookKit.Go);

        void PracticeReads(string caption, Color plate)
        {
            var item = ItemOf(menu, "guide.Practice");
            var button = ButtonOf(item);
            var shown = button != null ? Caption(button) : null;
            if (shown != caption || button.colors.normalColor != plate)
                fails.Add($"the Practice button reads '{shown}', want '{caption}' in its colour");
            if (item?.Setting is GuideRow row && row.Cell == null)
                fails.Add($"the Practice row gathered last ('{caption}') has no cell");
        }
    }

    /// <summary>vr.661: a feature that fails after its line in the report was built is red, among the failed ones and
    /// counted at the next opening.</summary>
    IEnumerator KeptReport(SharedSettingsMenu menu, List<string> fails, List<string> notes)
    {
        var feature = FeatureManager.Features.FirstOrDefault(f => f.Id == "sandbox.mptest");
        if (feature == null || feature.State == FeatureState.Active)
        {
            notes.Add("kept report line not judged: sandbox.mptest is missing or runs");
            yield break;
        }
        var page = SettingCatalog.CompatPage;
        if (!VRTab.Place.MoreOpen(page))
            VRTab.Place.ToggleMore(page);
        yield return GoToPage(menu, page);
        yield return AllBuilt(menu);
        var id = "info." + Loc.Set("PEAKXR_FEATURE_" + feature.Id, feature.Id);
        var before = (ItemOf(menu, id)?.Drawn, HeadingOf(menu, page)?.Title);
        failedForTest = (feature, feature.State, feature.FailureReason);
        feature.State = FeatureState.Failed;
        feature.FailureReason = "self-test";
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        yield return AllBuilt(menu);
        var item = ItemOf(menu, id);
        var text = item?.View != null ? TextOf(item, "Text") : null;
        if (text == null || text.text != "Failed: self-test" || text.color != LookKit.Warn)
            fails.Add(
                $"the report's line of a failed feature reads '{(text != null ? text.text : null)}'"
            );
        if (item is { Advanced: true })
            fails.Add("a failed feature stands under the report's button");
        int failed = FeatureManager.Features.Count(f => f.State == FeatureState.Failed);
        if (HeadingOf(menu, page)?.Title.EndsWith($"({failed})", StringComparison.Ordinal) != true)
            fails.Add(
                $"the report's heading reads '{HeadingOf(menu, page)?.Title}', want ({failed})"
            );
        KeptRowsRestore();
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        yield return AllBuilt(menu);
        if (before != (ItemOf(menu, id)?.Drawn, HeadingOf(menu, page)?.Title))
            fails.Add("the report does not read as before once the feature is back");
        VRTab.Place.ToggleMore(page);
        notes.Add("kept Practice row and report line followed their changes");
    }

    /// <summary>Settings vr.662 and the belt steps (vr.664, vr.665, vr.669) change, as the config file spells them;
    /// <see cref="SetupRestore"/> puts them back.</summary>
    readonly List<(ConfigEntryBase Entry, string Was)> setupSaved = new();

    /// <summary>
    /// vr.662: the "VR setup" row in Help opens the catalog's setup keys in order, with Next beside Back; a preset picked
    /// there moves the Turning row beside it; Next shows the three belt sliders and Done (#462) and marks nothing. Each
    /// way out marks the setup done within 2 frames: a section click, which lands on the clicked section, Back, closing the
    /// menu, and Done, which shows Help. Opened again it starts at the first step; a test launch gets no first-run step.
    /// The settings it changes are put back after.
    /// </summary>
    IEnumerator SettingsSetupStep()
    {
        var done = GuideFeature.SetupDone;
        var presetEntry = Bound("Comfort", "Preset");
        var turnEntry = Bound("Comfort", "TurnMode");
        if (done == null || presetEntry == null || turnEntry == null || !GuideRows.Shown)
        {
            stepSkip = "ui.guide or comfort settings not active";
            yield break;
        }
        setupSaved.Clear();
        foreach (var pair in Plugin.Settings)
            if (pair.Key.Section == "Comfort" && pair.Value != presetEntry)
                setupSaved.Add((pair.Value, pair.Value.GetSerializedValue()));
        if (Bound("Camera", "ThirdPersonFollow") is { } follow)
            setupSaved.Add((follow, follow.GetSerializedValue()));
        // The belt step shows only with a belt.
        if (Bound("Inventory", "BodySlots") is { } bodySlots)
        {
            setupSaved.Add((bodySlots, bodySlots.GetSerializedValue()));
            bodySlots.BoxedValue = true;
        }
        // Last: a preset put back applies its own values over the ones before it.
        setupSaved.Add((presetEntry, presetEntry.GetSerializedValue()));
        setupSaved.Add((done, done.GetSerializedValue()));

        yield return OpenVRTab(SettingCatalog.HelpPage);
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        var notes = new List<string>();
        yield return HandsAside();
        done.Value = false;
        yield return OpenSetupRow(menu, fails);
        if (!VRTab.Place.IsSetup)
        {
            Fail("the VR setup row in Help does not open the setup");
            yield break;
        }

        // Its rows: the setup keys in order, Foveated rendering only where it is offered.
        bool render = FeatureManager.IsActive<RenderFixesFeature>();
        var expected = new List<ConfigEntryBase>();
        foreach (var (section, key) in SettingCatalog.SetupKeys)
            if (
                (
                    section != "Render"
                    || (render && (key != "Foveation" || RenderFixesFeature.FoveationOffered))
                ) && Bound(section, key) is { } entry
            )
                expected.Add(entry);
        notes.Add($"setup rows {RowsInOrder(menu, "the setup", expected, true, fails)}");
        yield return ShotAt("vr-662-setup", CentreOf(menu.transform));

        // A preset picked here moves the Turning row beside it.
        var intense =
            ComfortPresets.Get(ComfortPreset.Intense).Turn == TurnMode.Smooth ? "Smooth" : "Snap";
        turnEntry.SetSerializedValue(intense == "Smooth" ? "Snap" : "Smooth");
        yield return null;
        int pick = CaptionsOf(RowOf(presetEntry)).IndexOf(nameof(ComfortPreset.Intense));
        if (pick < 0)
            fails.Add("no Intense choice in the Preset row");
        else
        {
            PickChoice(RowOf(presetEntry), pick);
            yield return Frames(2);
            if (ShownChoice(RowOf(turnEntry)) is var turn && turn != intense)
                fails.Add(
                    $"after the Intense preset the Turning row shows '{turn}', want '{intense}'"
                );
        }

        // A section clicked in the first step: done, and there.
        var window = SettingsWindow.On(menu);
        var graphics = SettingsSections.IdOf(SettingsCategory.Graphics);
        window.EntryOf(graphics).onClick.Invoke();
        yield return Frames(2);
        SetupLeft("a section click");
        if (!window.IsLit(graphics))
            fails.Add($"a section clicked in the setup shows {window.List.Lit}, want Graphics");

        // The belt step, left by Back.
        done.Value = false;
        yield return ToBeltStep(menu, fails);
        var belt = BeltEntries(fails);
        notes.Add($"belt rows {RowsInOrder(menu, "the belt step", belt, true, fails)}");
        if (done.Value)
            fails.Add("Next marked the setup done");
        yield return ShotAt("vr-662-setup-belt", CentreOf(menu.transform));
        window.Ribbon.onClick.Invoke();
        yield return Frames(2);
        SetupLeft("Back");
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;

        // Left by closing the menu.
        yield return OpenVRTab(SettingCatalog.HelpPage);
        if (!stepOk)
            yield break;
        done.Value = false;
        yield return OpenSetupRow(menu, fails);
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        yield return Frames(2);
        SetupLeft("closing the menu");

        // Opened again it starts at the first step. Done on the second marks it and shows Help.
        yield return OpenVRTab(SettingCatalog.HelpPage);
        if (!stepOk)
            yield break;
        done.Value = false;
        yield return ToBeltStep(menu, fails);
        window.ActionButton.onClick.Invoke();
        yield return Frames(2);
        SetupLeft("Done");
        if (!window.IsLit(SettingCatalog.HelpPage))
            fails.Add($"Done shows {window.List.Lit}, want Help");

        // A test launch never opens the setup or the offer by itself, wherever the title stands.
        var step = FirstRun.Next(
            VRSession.Active,
            FeatureManager.IsActive<SelfTestFeature>() || FeatureManager.IsActive<MpTestFeature>(),
            true,
            done.Value,
            GuideFeature.Offered == null || GuideFeature.Offered.Value
        );
        if (step != FirstRunStep.None)
            fails.Add($"FirstRun.Next gives {step} in a test launch");
        SetupRestore();
        Conclude(fails, notes);

        void SetupLeft(string by)
        {
            if (!done.Value || VRTab.SetupFilled || VRTab.Place.IsSetup)
                fails.Add(
                    $"{by}: SetupDone {done.Value}, still filled {VRTab.SetupFilled}, view {VRTab.Place.View}"
                );
        }
    }

    /// <summary>Opens the setup from its row in Help, as a click does, and judges its first step: marked as shown within 2
    /// frames, Help lit, Next beside Back.</summary>
    static IEnumerator OpenSetupRow(SharedSettingsMenu menu, List<string> fails)
    {
        yield return GoToPage(menu, SettingCatalog.SetupPage);
        var row = SettingsWindow
            .On(menu)
            .List.Items.FirstOrDefault(i => i.Page == SettingCatalog.SetupPage);
        var button = ButtonOf(row);
        if (button == null)
        {
            fails.Add("no VR setup row in Help");
            yield break;
        }
        button.onClick.Invoke();
        yield return Frames(2);
        if (!VRTab.SetupFilled)
            fails.Add("the setup is not marked as shown 2 frames after it opened");
        ViewIs(menu, SettingsView.Setup, "Next", fails);
        yield return Wait(FillSeconds);
    }

    static IEnumerator ToBeltStep(SharedSettingsMenu menu, List<string> fails)
    {
        yield return OpenSetupRow(menu, fails);
        if (SettingsWindow.On(menu) is not { ActionButton: { } next })
            yield break;
        next.onClick.Invoke();
        yield return Wait(FillSeconds);
        ViewIs(menu, SettingsView.SetupBelt, "Done", fails);
    }

    /// <summary>The window shows <paramref name="view"/> with Help lit, and its action reads
    /// <paramref name="caption"/>.</summary>
    static void ViewIs(
        SharedSettingsMenu menu,
        SettingsView view,
        string caption,
        List<string> fails
    )
    {
        var window = SettingsWindow.On(menu);
        var shown =
            window != null && window.ActionButton != null ? Caption(window.ActionButton) : null;
        if (VRTab.Place.View != view || shown != caption)
            fails.Add($"view {VRTab.Place.View} with '{shown}', want {view} with '{caption}'");
        if (window == null || !window.IsLit(SettingCatalog.HelpPage))
            fails.Add($"{view}: Help is not lit");
    }

    /// <summary>Puts back what vr.662 or a belt step changed, in its saved order; also after a timed-out or thrown step
    /// (its caller runs it). Does nothing the second time.</summary>
    void SetupRestore()
    {
        foreach (var (entry, was) in setupSaved)
            entry.SetSerializedValue(was);
        setupSaved.Clear();
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Goes to a section or page of the open window, out of any other view.</summary>
    static IEnumerator GoToPage(SharedSettingsMenu menu, string target)
    {
        VRTab.Place.View = SettingsView.All;
        VRTab.Show(menu, target);
        yield return Wait(FillSeconds);
    }

    /// <summary>Waits until every row of the open window is measured and built.</summary>
    static IEnumerator AllBuilt(SharedSettingsMenu menu) =>
        WaitFor(() => SettingsWindow.On(menu) is not { } window || window.List.Pending == 0, 5f);

    /// <summary>Opens or closes what every page heading's button opens; the next fill shows it.</summary>
    static void MoreOpen(bool open)
    {
        foreach (var group in VRTab.BuildGroups())
            if (group.More.Count > 0 && VRTab.Place.MoreOpen(group.Key) != open)
                VRTab.Place.ToggleMore(group.Key);
    }

    /// <summary>Closes the pause menu and opens its settings again, with no tab clicked.</summary>
    IEnumerator CloseAndOpen(SharedSettingsMenu menu)
    {
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 3f, "pause menu did not close");
        if (!stepOk)
            yield break;
        yield return OpenSettingsPage();
        if (stepOk && openedSettings != menu)
            Fail("another settings page opened");
    }

    static SettingItem ItemOf(SharedSettingsMenu menu, string id) =>
        SettingsWindow.On(menu) is { } window
            ? window.List.Items.FirstOrDefault(i => i.Id == id)
            : null;

    static SettingItem HeadingOf(SharedSettingsMenu menu, string page) =>
        ItemOf(menu, "page." + page);

    /// <summary>The line of an entry in the window filled last; null for none.</summary>
    static SettingItem RowOf(ConfigEntryBase entry) =>
        SettingsWindow.On(GuideRows.Menu) is { } window
            ? window.List.Items.FirstOrDefault(i => i.Setting is IConfigRow r && r.Entry == entry)
            : null;

    static SettingItem RowOf(string section, string key) => RowOf(Bound(section, key));

    static T PartOf<T>(SettingItem item)
        where T : Component =>
        item?.View != null ? item.View.GetComponentInChildren<T>(true) : null;

    static NumberControl NumberOf(SettingItem item) => PartOf<NumberControl>(item);

    static TMP_Dropdown DropdownOf(SettingItem item) => PartOf<TMP_Dropdown>(item);

    /// <summary>The button of a heading or an action row.</summary>
    static Button ButtonOf(SettingItem item) =>
        item?.Kind is ItemKind.Page or ItemKind.Section or ItemKind.Action
            ? PartOf<Button>(item)
            : null;

    static TMP_Text TextOf(SettingItem item, string part)
    {
        var found = item?.View != null ? item.View.transform.Find(part) : null;
        return found != null ? found.GetComponent<TMP_Text>() : null;
    }

    static Selectable FirstControl(SettingItem item) =>
        item.View.GetComponentsInChildren<Selectable>().FirstOrDefault(s => s.IsInteractable());

    /// <summary>A row's choices drawn as buttons; empty when it has none.</summary>
    static List<LookButton> ChoicesOf(SettingItem item) =>
        PartOf<ButtonsControl>(item) is { } control
            ? control.GetComponentsInChildren<LookButton>(true).ToList()
            : new List<LookButton>();

    static bool IsChosen(Button button) => button.colors.normalColor == LookKit.Cream;

    /// <summary>The captions a choice row draws, as buttons or in its dropdown.</summary>
    static List<string> CaptionsOf(SettingItem item) =>
        DropdownOf(item) is { } dropdown
            ? dropdown.options.ConvertAll(o => o.text)
            : ChoicesOf(item).ConvertAll(b => Caption(b));

    /// <summary>The caption of the choice a row shows as set.</summary>
    static string ShownChoice(SettingItem item) =>
        DropdownOf(item) is { } dropdown ? dropdown.captionText.text
        : ChoicesOf(item).Find(IsChosen) is { } button ? Caption(button)
        : null;

    /// <summary>Picks a choice as a click does.</summary>
    static void PickChoice(SettingItem item, int index)
    {
        if (DropdownOf(item) is { } dropdown)
            dropdown.value = index;
        else
            ChoicesOf(item)[index].onClick.Invoke();
    }

    static LookButton StepButton(NumberControl number, string name)
    {
        var found = number.transform.Find(name);
        return found != null ? found.GetComponent<LookButton>() : null;
    }

    /// <summary>Clicks the button on a page's heading.</summary>
    static void ClickHeading(SharedSettingsMenu menu, string page, List<string> fails)
    {
        var button = ButtonOf(HeadingOf(menu, page));
        if (button != null)
            button.onClick.Invoke();
        else
            fails.Add($"no button on the heading of {page}");
    }

    static string Caption(Component button) => button.GetComponentInChildren<TMP_Text>(true).text;

    static ConfigEntryBase Bound(string section, string key)
    {
        var def = new ConfigDefinition(section, key);
        return Plugin.Settings.ContainsKey(def) ? Plugin.Settings[def] : null;
    }

    /// <summary>The list has a row for each of <paramref name="entries"/> in that order and, with
    /// <paramref name="only"/>, no other. Returns their keys for the note.</summary>
    static string RowsInOrder(
        SharedSettingsMenu menu,
        string page,
        List<ConfigEntryBase> entries,
        bool only,
        List<string> fails
    )
    {
        var keys = string.Join(", ", entries.Select(e => e.Definition.Key));
        var rows = SettingsWindow.On(menu) is { } window
            ? window
                .List.Items.Select(i => (i.Setting as IConfigRow)?.Entry)
                .Where(e => e != null)
                .ToList()
            : new List<ConfigEntryBase>();
        var shown = only ? rows : rows.Where(entries.Contains).ToList();
        if (!shown.SequenceEqual(entries))
            fails.Add(
                $"{page} lists [{string.Join(", ", shown.Select(e => e.Definition.Key))}], want [{keys}]"
            );
        return keys;
    }

    /// <summary>A masked view does not draw this graphic now, so its depth says nothing.</summary>
    static bool MaskedOut(Graphic graphic) =>
        graphic.canvasRenderer.cull && graphic.GetComponentInParent<RectMask2D>() != null;

    /// <summary>The first game row drawn as buttons, or as a list, whose captions come from the game's table without a small
    /// letter and which can be changed now. Korean has no capitals to look for.</summary>
    static SettingItem CapitalChoices(SharedSettingsMenu menu, bool asList) =>
        SettingsWindow
            .On(menu)
            .List.Items.FirstOrDefault(i =>
                i.Setting is ICustomLocalizedEnumSetting and IEnumSetting and not IConfigRow
                && i is { Failure: null, Drawn.Locked: false }
                && EnumChoices.Read((IEnumSetting)i.Setting) is var raw
                && raw.Count > 1
                && raw.Exists(c => c.Any(char.IsLetter))
                && !raw.Exists(c => c.Any(char.IsLower))
                && (asList ? DropdownOf(i) != null : ChoicesOf(i).Count > 0)
            );

    /// <summary>A row's captions are the raw ones of <paramref name="language"/> in sentence case. For an on/off row of the
    /// mod the raw ones are read from the game's table here, or a row that kept the words of another language would agree
    /// with itself.</summary>
    static void ChoiceCaptionsAre(
        SettingItem item,
        LocalizedText.Language language,
        List<string> fails
    )
    {
        bool toggle = item.Setting is IConfigRow;
        var raw = toggle
            ? new List<string>
            {
                LocalizedText.GetText("OFF", language),
                LocalizedText.GetText("ON", language),
            }
            : EnumChoices.Read((IEnumSetting)item.Setting);
        if (
            toggle
            && language != LocalizedText.Language.English
            && raw[0] == LocalizedText.GetText("OFF", LocalizedText.Language.English)
            && raw[1] == LocalizedText.GetText("ON", LocalizedText.Language.English)
        )
            fails.Add($"set-up: the game's {language} words for off and on are the English ones");
        var want = raw.ConvertAll(c => SettingText.Sentence(c, RowStyle.CapitalsKept));
        var shown = CaptionsOf(item);
        if (!want.SequenceEqual(shown, StringComparer.Ordinal))
            fails.Add(
                $"{language}: {item.Id} reads [{string.Join(", ", shown)}], want [{string.Join(", ", want)}]"
            );
    }

    /// <summary>Section names, Back and the action that end in an ellipsis, stand on a second line or run out of their
    /// box, or are under 1.8 degrees tall.</summary>
    static void NamesWhole(SettingsWindow window, string when, List<string> fails)
    {
        var eye = VRRig.Instance != null ? VRRig.Instance.Head : null;
        foreach (var section in window.Sections)
        {
            Whole(window.EntryParts(section.Id).Name);
            if (eye == null)
                continue;
            var rect = (RectTransform)window.EntryOf(section.Id).transform;
            float degrees = ReadableText.Degrees(
                rect.rect.height * rect.lossyScale.y,
                Vector3.Distance(eye.position, rect.position)
            );
            if (degrees < 1.75f)
                fails.Add(F($"{when}: the entry '{section.Title}' is {degrees:0.00} deg tall"));
        }
        if (window.RibbonText != null)
            Whole(window.RibbonText);
        if (window.ActionButton != null)
            Whole(window.ActionButton.GetComponentInChildren<TMP_Text>());

        void Whole(TMP_Text text)
        {
            text.ForceMeshUpdate();
            float width = text.rectTransform.rect.width;
            float drawn = text.GetRenderedValues(true).x;
            if (text.isTextTruncated || text.textInfo.lineCount != 1 || drawn > width + 1f)
                fails.Add(
                    F($"{when}: '{text.text}' drawn {drawn:0} units wide in a box of {width:0}")
                );
        }
    }
}
