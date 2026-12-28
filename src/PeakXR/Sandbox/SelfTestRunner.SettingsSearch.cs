using System.Collections;
using System.Collections.Generic;
using System.Linq;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Keyboard;
using PeakXR.UI.Settings;
using Zorro.Settings;

namespace PeakXR.Sandbox;

/// <summary>"Find a setting" over the rows of the settings window (vr.684).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.684: a laser click on "Find a setting" opens the keyboard, and "vign" typed on its keys by laser leaves only the
    /// vignette rows, with the sections that have none in a fainter ink. A row behind a page's Advanced button is found and
    /// the button stays as it was; "zzz" shows the empty line. The clear button, a section and closing the menu each end
    /// the search, the first and the last at the old place. A game row is found by its German name. The monitor's form
    /// goes on with the same search. The caller puts the language and VR back.
    /// </summary>
    IEnumerator SettingsSearchStep()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var fails = new List<string>();
        MoreOpen(open: false);
        yield return GoToPage(menu, SettingCatalog.DefaultPage);
        yield return HandsAside();
        yield return AllBuilt(menu);
        var window = SettingsWindow.On(menu);
        window.List.ScrollTo(RowOf("Inventory", "SlotHeight"));
        yield return Frames(2);
        var place = WindowState(window);
        if (window.ClearSearch.gameObject.activeInHierarchy)
            fails.Add("the clear button shows with nothing typed");

        // Typed on the keyboard.
        yield return OpenSearchKeyboard(window);
        if (!stepOk)
            yield break;
        foreach (char c in "vign")
        {
            if (!VRKeyboard.TryKey(c, KeyKind.Character, out var key))
            {
                Fail($"no key '{c}'");
                yield break;
            }
            AimLaser(false, key);
            yield return Wait(0.3f);
            yield return LaserClick(false);
            if (!stepOk)
                yield break;
        }
        if (window.Search.text != "vign" || !window.Search.isFocused)
            fails.Add($"typed 'vign', the field reads '{window.Search.text}' or lost the focus");
        yield return LeaveField();
        if (!stepOk)
            yield break;
        yield return HandsAside();
        yield return AllBuilt(menu);
        OnlyVignette("vign");
        yield return ShotAt("vr-684-found", CentreOf(menu.transform));

        // Cleared by laser.
        var plate = window.ClearSearch.targetGraphic;
        if (plate.depth < 0 || plate.canvasRenderer.GetColor().a > 0.01f)
            fails.Add($"the clear button's plate rests at depth {plate.depth}, or is drawn");
        AimLaser(false, CentreOf(window.ClearSearch.transform));
        yield return Wait(0.3f);
        yield return LaserClick(false);
        if (!stepOk)
            yield break;
        yield return HandsAside();
        yield return Ended("the clear button");

        var hidden = VRTab.BuildGroups().SelectMany(g => g.More).OfType<IConfigRow>().First().Entry;
        var hiddenRow = (IExposedSetting)VRTab.RowFor(hidden);
        window.Search.text = LocalizedText.GetText(hiddenRow.GetDisplayName());
        yield return AllBuilt(menu);
        if (RowOf(hidden)?.View == null)
            fails.Add($"'{window.Search.text}' does not find the Advanced row {IdOf(hidden)}");

        window.Search.text = "zzz";
        yield return AllBuilt(menu);
        var items = window.List.Items;
        if (items.Count != 1 || TextOf(items[0], "Label") is not { text: "Nothing found" })
            fails.Add($"'zzz' lists {items.Count} rows instead of the empty line");
        yield return ShotAt("vr-684-nothing", CentreOf(menu.transform));

        var comfort = SettingCatalog.ComfortPage;
        window.EntryOf(comfort).onClick.Invoke();
        yield return Frames(2);
        AtSection(window, comfort, fails);
        if (VRTab.Place.Search.Length > 0 || window.Search.text.Length > 0)
            fails.Add("a click on a section does not end the search");

        yield return AllBuilt(menu);
        window.List.ScrollTo(RowOf("Inventory", "SlotHeight"));
        yield return Frames(2);
        window.Search.text = "vign";
        yield return CloseAndOpen(menu);
        if (!stepOk)
            yield break;
        yield return Ended("closing the menu");

        yield return GermanName();

        // VR stops during a search in one of the mod's sections.
        window.Search.text = "vign";
        yield return Frames(2);
        yield return StopVR(menu);
        window = SettingsWindow.On(menu);
        if (window is not { World: false })
        {
            Fail("the monitor shows no settings after VR stopped");
            yield break;
        }
        yield return AllBuilt(menu);
        OnlyVignette("on the monitor");
        window.ClearSearch.onClick.Invoke();
        yield return AllBuilt(menu);
        if (window.Search.text.Length > 0 || RowOf("Inventory", "SlotHeight") == null)
            fails.Add("on the monitor the clear button does not bring the list back");
        Conclude(
            fails,
            new List<string> { $"'vign', {IdOf(hidden)}, 'zzz' and a German name, in both forms" }
        );

        void OnlyVignette(string when)
        {
            if (window.Search.text != "vign")
                fails.Add($"{when}: the field reads '{window.Search.text}'");
            if (
                RowOf("Comfort", "Vignette")?.View == null
                || RowOf("Comfort", "VignetteStrength")?.View == null
            )
                fails.Add($"{when}: a vignette row is missing");
            foreach (var item in window.List.Items)
                if (
                    item.Kind is not (ItemKind.Section or ItemKind.Page)
                    && !SettingSearch.Matches(
                        "vign",
                        SettingSearch.Key(item.Drawn.Label + "\n" + item.Drawn.Note)
                    )
                )
                    fails.Add($"{when}: {item.Id} is listed");
            foreach (var section in window.Sections)
            {
                bool has = window.List.Items.Any(i => i.Section == section.Id);
                bool faint = window.EntryParts(section.Id).Name.color == LookKit.Muted;
                if (has == faint || !window.EntryOf(section.Id).interactable)
                    fails.Add($"{when}: {section.Title} is {(faint ? "faint" : "not faint")}");
            }
        }

        IEnumerator Ended(string by)
        {
            yield return AllBuilt(menu);
            yield return Frames(2);
            var now = WindowState(window);
            if (
                window.Search.text.Length > 0
                || window.ClearSearch.gameObject.activeInHierarchy
                || now != place
            )
                fails.Add($"{by} leaves '{window.Search.text}' and [{now}], was [{place}]");
        }

        IEnumerator GermanName()
        {
            const string key = "Field of view";
            var own = LocalizedText.GetText(key);
            languageWas = LocalizedText.CURRENT_LANGUAGE;
            LocalizedText.SetLanguage((int)LocalizedText.Language.German);
            // Past the refit.
            yield return Wait(0.7f);
            var german = LocalizedText.GetText(key);
            if (languageWas != LocalizedText.Language.German && german == own)
                fails.Add($"set-up: '{own}' has no German name");
            window.Search.text = german.ToLowerInvariant();
            yield return AllBuilt(menu);
            if (!window.List.Items.Any(i => i.Setting is FovSetting && i.View != null))
                fails.Add($"'{window.Search.text}' does not find the game's field of view");
            window.Search.text = "";
            RestoreLanguage();
            yield return Wait(0.7f);
            yield return AllBuilt(menu);
        }
    }
}
