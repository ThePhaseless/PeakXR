using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Render;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.Settings;

/// <summary>
/// ui.settings: every PeakXR config entry in the game's settings menu (title and pause), plus the feature compatibility
/// report: sections of <see cref="SettingsWindow"/> in the headset, a "VR" tab on the monitor. VR-only: a flat launch keeps the game's menu
/// untouched (#260); its report goes to the startup log and the bug report.
/// </summary>
public sealed class UISettingsFeature : Feature
{
    public override string Id => "ui.settings";

    public override int Order => 60;

    internal static AccessTools.FieldRef<SharedSettingsMenu, SettingsTABS> TabsRef;

    /// <summary>A forced start keeps the tab even when VR never rendered, so its report and settings
    /// stay reachable.</summary>
    internal static bool ShowsTab => VRSession.Active || VRSession.Start == XRStartReason.Forced;

    /// <summary>Set once the tab button was cloned into a settings menu.</summary>
    internal static bool TabAdded;

    protected internal override void Install()
    {
        TabsRef = GameMember.Field<SharedSettingsMenu, SettingsTABS>("m_tabs");

        Patch(typeof(SettingsMenuEnablePatch));
        Patch(typeof(ShowSettingsPatch));
        Patch(typeof(LocalizationReloadPatch));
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
        // Nor must a renamed language event: only the new texts after a language change hangs on it.
        try
        {
            HookLanguage();
        }
        catch (System.Exception e)
        {
            Plugin.Log.LogWarning(
                $"[ui.settings] settings page not drawn again on a language change: {e.GetBaseException().Message}"
            );
        }
        Plugin.Settings.SettingChanged += VRTab.OnSettingChanged;
        // render.fixes installs first (order -800): the MSAA row is held at 1 while foveation runs.
        if (FeatureManager.IsActive<RenderFixesFeature>())
            VRTab.LockWhen(
                RenderFixesFeature.Msaa,
                1,
                () => RenderFixesFeature.MsaaLocked ? "Off while foveated rendering is on." : null
            );
        SettingsSections.WantIcons();
        var saver = new GameObject("PeakXR_SettingsSaver");
        Object.DontDestroyOnLoad(saver);
        saver.AddComponent<ConfigSaver>();
        saver.AddComponent<PreviewStage>();
    }

    /// <summary>Raised once every shown text has its new string (A/LocalizedText.cs:528). Never inlined: a missing field
    /// throws where the method holding it is compiled, which must be inside the caller's try.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void HookLanguage() =>
        LocalizedText.OnLangugageChanged += SettingsWindow.RebuildSoon;
}

/// <summary>Saves the config file shortly after the last change made in the settings.</summary>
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
    /// <summary>The frame a settings menu opened in. The game shows its tab again in the same call.</summary>
    internal static int OpenedFrame { get; private set; } = -1;

    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(SharedSettingsMenu), "OnEnable");

    private static void Prefix(SharedSettingsMenu __instance)
    {
        OpenedFrame = Time.frameCount;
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
/// Shows <see cref="SettingsWindow"/> in place of the tabs it takes over: in the headset all but another mod's own page,
/// on the monitor the VR tab. The game then gets a category it knows nothing of, so it clears its rows and spawns none.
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

    private static void Prefix(
        SharedSettingsMenu __instance,
        ref SettingsCategory category,
        out SettingsCategory __state
    )
    {
        __state = category;
        if (!Ours)
            return;
        try
        {
            if (Takes(__instance, category))
                category = VRTab.Category;
        }
        catch (System.Exception e)
        {
            PatchGuard.Fail<UISettingsFeature>(e);
        }
    }

    // Last: another mod's own postfix has switched its page off by now, so the window does not take that over.
    [HarmonyPriority(Priority.Last)]
    private static void Postfix(SharedSettingsMenu __instance, SettingsCategory __state)
    {
        if (!Ours)
            return;
        try
        {
            if (Takes(__instance, __state))
                SettingsWindow.Show(__instance, __state);
            else
                SettingsWindow.Hide(__instance);
            World.WorldCanvases.Restrip(__instance);
        }
        catch (System.Exception e)
        {
            PatchGuard.Fail<UISettingsFeature>(e);
        }
    }

    /// <summary>The game asks every setting for its category, so one of another mod that throws there ends the call
    /// before our postfix. The window can do without that one
    /// (<see cref="SettingsSections.CategoryOf"/>), so it opens all the same, and it never stays over a tab it does not
    /// take. There the game's own failure goes on as without the mod.</summary>
    private static System.Exception Finalizer(
        System.Exception __exception,
        SharedSettingsMenu __instance,
        SettingsCategory __state
    )
    {
        if (__exception == null || !Ours)
            return __exception;
        bool takes = Takes(__instance, __state);
        if (takes)
            Plugin.Log.LogWarning(
                $"[ui.settings] the game's settings page failed, the window opens without it: {__exception}"
            );
        Postfix(__instance, __state);
        return takes ? null : __exception;
    }

    /// <summary>A flat launch has neither the tab nor the window. A session that added the tab and lost VR has.</summary>
    private static bool Ours => UISettingsFeature.TabAdded || VRSession.Active;

    private static bool Takes(SharedSettingsMenu menu, SettingsCategory category) =>
        !SettingsWindow.Broken
        && (
            SettingsWindow.InWorld(menu)
                ? !SettingsSections.HasOwnPage(category)
                : category == VRTab.Category
        );
}

/// <summary>Re-injects PeakXR strings after a language change rebuilds the table. A/LocalizedText.cs:206.</summary>
[HarmonyPatch]
internal static class LocalizationReloadPatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(LocalizedText), nameof(LocalizedText.LoadMainTable));

    private static void Postfix() => Loc.Reinject();
}
