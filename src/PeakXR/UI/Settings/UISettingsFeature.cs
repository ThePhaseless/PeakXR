using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;
using Zorro.Settings;

namespace PeakXR.UI.Settings;

/// <summary>
/// ui.settings: a "VR" tab in the game's own settings menu (title and pause), generated from every
/// PeakXR config entry, plus the feature compatibility report. VR-only: a flat launch keeps the game's menu
/// untouched (#260); its report goes to the startup log and the bug report.
/// </summary>
public sealed class UISettingsFeature : Feature
{
    public override string Id => "ui.settings";

    public override int Order => 60;

    internal static AccessTools.FieldRef<SharedSettingsMenu, SettingsTABS> TabsRef;
    internal static AccessTools.FieldRef<SharedSettingsMenu, List<SettingsUICell>> CellsRef;

    /// <summary>A forced start keeps the tab even when VR never rendered, so its report and settings
    /// stay reachable.</summary>
    internal static bool ShowsTab => VRSession.Active || VRSession.Start == XRStartReason.Forced;

    /// <summary>Set once the tab button was cloned into a settings menu.</summary>
    internal static bool TabAdded;

    protected internal override void Install()
    {
        TabsRef = GameMember.Field<SharedSettingsMenu, SettingsTABS>("m_tabs");
        CellsRef = GameMember.Field<SharedSettingsMenu, List<SettingsUICell>>("m_spawnedCells");

        Patch(typeof(SettingsMenuEnablePatch));
        Patch(typeof(ShowSettingsPatch));
        Patch(typeof(LocalizationReloadPatch));
        Patch(typeof(SliderTextPatch));
        // Only the Controls page note hangs on this name: a game rename must not roll back the whole feature.
        try
        {
            Patch(typeof(ControlsNotePatch));
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning(
                $"[ui.settings] Controls page note skipped: {e.GetBaseException().Message}"
            );
        }
        // Nor must a renamed language event: only the refit after a language change hangs on it.
        try
        {
            HookLanguage();
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning(
                $"[ui.settings] settings page not refitted on a language change: {e.GetBaseException().Message}"
            );
        }
        Plugin.Log.LogInfo(
            SliderTextPatch.Target != null
                ? "[ui.settings] VR tab sliders: FloatSettingUI.GetFormattedString patched, rows keep their own format"
                : "[ui.settings] VR tab sliders: no FloatSettingUI.GetFormattedString (game before 3.1.0), Expose formats rows"
        );

        Plugin.Settings.SettingChanged += VRTab.OnSettingChanged;
        // render.fixes installs first (order -800): the MSAA row reads Off while foveation holds it at 1.
        if (FeatureManager.IsActive<RenderFixesFeature>())
            VRTab.LockWhen(
                RenderFixesFeature.Msaa,
                1,
                () => RenderFixesFeature.MsaaLocked ? "Off (foveation on)" : null
            );
        var saver = new GameObject("PeakXR_SettingsSaver");
        Object.DontDestroyOnLoad(saver);
        saver.AddComponent<ConfigSaver>();
        saver.AddComponent<PreviewStage>();
    }

    /// <summary>Raised once every shown text has its new string (A/LocalizedText.cs:528). Never inlined: a missing field
    /// throws where the method holding it is compiled, which must be inside the caller's try.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void HookLanguage() => LocalizedText.OnLangugageChanged += VRTabGrid.RefitSoon;
}

/// <summary>Saves the config file shortly after the last change made from the tab.</summary>
internal sealed class ConfigSaver : MonoBehaviour
{
    private void Update() => ConfigWriter.Tick(force: false);

    private void OnApplicationQuit() => ConfigWriter.Tick(force: true);
}

/// <summary>
/// Adds the VR tab button by cloning an existing tab before <c>TABS.Start</c> collects them; on later
/// enables the clone already exists. A/SharedSettingsMenu.cs:22 <c>private void OnEnable()</c>.
/// </summary>
[HarmonyPatch]
internal static class SettingsMenuEnablePatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(SharedSettingsMenu), "OnEnable");

    private static void Prefix(SharedSettingsMenu __instance)
    {
        // A throw here would leave the game's settings menu half set up.
        try
        {
            AddTab(__instance);
        }
        catch (System.Exception e)
        {
            PatchGuard.Fail<UISettingsFeature>(e);
        }
    }

    /// <summary>Adds the VR tab when it is due and missing.</summary>
    internal static void AddTab(SharedSettingsMenu __instance)
    {
        if (!UISettingsFeature.ShowsTab)
            return;
        var tabs = UISettingsFeature.TabsRef(__instance);
        if (tabs == null)
            return;
        var buttons = tabs.GetComponentsInChildren<SettingsTABSButton>(true);
        if (buttons.Length == 0)
            return;
        foreach (var b in buttons)
            if (b.category == VRTab.Category)
                return;

        var source = buttons[buttons.Length - 1];
        var clone = Object.Instantiate(source, source.transform.parent);
        clone.name = "PeakXR_VRTab";
        clone.category = VRTab.Category;
        UISettingsFeature.TabAdded = true;
        clone.Deselect();
        var label = clone.text != null ? clone.text.GetComponent<LocalizedText>() : null;
        if (label != null)
            label.SetIndex(Loc.Set(VRTab.TabKey, "VR"));
        else if (clone.text != null)
            clone.text.text = "VR";

        // TABS.Start (Zorro.UI TABS.cs:14) already ran on an earlier enable: register by hand.
        if (tabs.buttons.Count > 0)
            tabs.AddButton(clone);
    }
}

/// <summary>
/// Fills the VR tab, and lays the game's own tabs out for the headset. The game spawns nothing for the unknown
/// category, then the generated rows are spawned with the game's own cell prefab and added to its cell list so the next
/// tab switch clears them.
/// A/SharedSettingsMenu.cs:39 <c>public void ShowSettings(SettingsCategory category)</c>.
/// </summary>
[HarmonyPatch]
internal static class ShowSettingsPatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(
            typeof(SharedSettingsMenu),
            nameof(SharedSettingsMenu.ShowSettings),
            new[] { typeof(SettingsCategory) }
        );

    private static void Postfix(SharedSettingsMenu __instance, SettingsCategory category)
    {
        try
        {
            Fill(__instance, category);
        }
        catch (System.Exception e)
        {
            PatchGuard.Fail<UISettingsFeature>(e);
        }
    }

    private static void Fill(SharedSettingsMenu __instance, SettingsCategory category)
    {
        // A VR session keeps restripping the game's rows even when the tab was never added; a session that added the
        // tab and lost VR still clears its grid.
        if (!UISettingsFeature.TabAdded && !VRSession.Active)
            return;
        foreach (var spawned in UISettingsFeature.CellsRef(__instance))
            World.RowStripReport.Born(spawned);
        // Every tab switch spawns new rows into the open page; their row backings would stay drawn until the
        // next page change.
        World.WorldCanvases.Restrip(__instance);
        VRTabGrid.Clear(__instance);
        if (category != VRTab.Category)
        {
            if (VRSession.Active)
                VRTabGrid.TryShowGameTab(__instance);
            return;
        }
        Guide.GuideRows.Menu = __instance;
        // One page laid out for the headset, or at scale 1 on a forced start that is not rendering.
        if (!VRTabGrid.TryShow(__instance))
        {
            // The fallback: the open page's rows straight into the game's list, which does not scroll, under its action,
            // so START, NEXT and DONE stay in reach.
            var rows = VRTab.ShownRows(out var groups);
#pragma warning disable CA2000 // the spawned cell holds the row, as it holds every other generated row
            var end = VRTab.EndRow(groups);
#pragma warning restore CA2000
            var first = true;
            if (end != null)
                Spawn(__instance, end, ref first);
            foreach (var setting in rows)
                Spawn(__instance, setting, ref first);
        }
        VRTab.Filled();
    }

    /// <summary>One row in the game's own cell prefab, registered in its cell list so the next tab switch clears it;
    /// null when the game cannot draw it.</summary>
    internal static SettingsUICell Spawn(SharedSettingsMenu menu, Setting setting, ref bool first)
    {
        var cell = Object
            .Instantiate(menu.m_settingsCellPrefab, menu.m_settingsContentParent)
            .GetComponent<SettingsUICell>();
        UISettingsFeature.CellsRef(menu).Add(cell);
        World.RowStripReport.Born(cell);
        try
        {
            cell.Setup(setting);
        }
        catch (System.Exception e)
        {
            // One row the game can't draw (missing cell prefab in a future build) must not empty the tab.
            Plugin.Log.LogWarning(
                $"[ui.settings] Row {setting.GetType().Name} failed: {e.GetBaseException().Message}"
            );
            return null;
        }
        if (setting is IConfigRow configRow)
            SettingPreviews.Track(configRow.Entry, cell);
        if (setting is ChoiceRow choice)
        {
            DropdownContrast.Apply(cell);
            choice.ShowHold(cell);
        }
        else if (setting is Guide.GuideRow guideRow)
            Guide.GuideRows.Spawned(guideRow, cell);
        // The game staggers fade-ins 50 ms apart; all at once, only the first cell plays its sound.
        var sfx = cell.fadeInSFX;
        if (!first)
            cell.fadeInSFX = null;
        cell.FadeIn();
        cell.fadeInSFX = sfx;
        first = false;
        return cell;
    }
}

/// <summary>Re-injects PeakXR strings after a language change rebuilds the table. A/LocalizedText.cs:206.</summary>
[HarmonyPatch]
internal static class LocalizationReloadPatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(LocalizedText), nameof(LocalizedText.LoadMainTable));

    private static void Postfix() => Loc.Reinject();
}
