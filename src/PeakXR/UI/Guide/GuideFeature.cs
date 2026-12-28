using System;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.Sandbox;
using PeakXR.UI.Settings;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>
/// ui.guide: the training island (<see cref="TrainingRun"/>) and its lessons, started from Help in the settings and offered
/// once, after the VR setup page that opens on the first VR launch. Teaches only what PeakXR adds or changes in VR. The rows ride on ui.settings and the lessons read game state; the patches are the progress guard's and
/// <see cref="TrainingFirePatch"/>, without which the island would write the player's quicksave and badges, so without them
/// nothing here installs, and <see cref="DummyFriend"/>'s, without which only the Team lesson's steps with a friend are
/// left out.
/// </summary>
public sealed class GuideFeature : Feature
{
    public override string Id => "ui.guide";

    // After ui.settings, whose tab it adds rows to.
    public override int Order => 61;

    /// <summary>The island was started by any route, or its offer declined.</summary>
    internal static ConfigEntry<bool> Offered { get; private set; }

    /// <summary><c>CharacterAfflictions.m_inAirport</c> (CharacterAfflictions.cs:160): while set the game drops every status
    /// (:741) and <c>RunManager.Start</c> starts no run (RunManager.cs:81).</summary>
    internal static AccessTools.FieldRef<CharacterAfflictions, bool> InAirport { get; private set; }

    /// <summary>The VR setup page was shown and closed (<see cref="VRTab.MarkSetupDone"/>); missing in a 0.4.0 file, so
    /// those players see the page once too.</summary>
    internal static ConfigEntry<bool> SetupDone { get; private set; }

    protected internal override void Install()
    {
        if (!FeatureManager.IsActive<UISettingsFeature>())
            throw new InvalidOperationException("ui.settings is not active");
        SelfTestProgressGuard.PatchOnce();
        Patch(typeof(TrainingFirePatch));
        LessonCamp.PreviousHold = GameMember.Field<Interaction, IInteractibleConstant>(
            "previousHeldInteractible"
        );
        LessonTeam.LastPinged = GameMember.Field<PointPinger, float>("_timeLastPinged");
        LessonTeam.Emoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        try
        {
            DummyFriend.PatchOnce();
        }
        catch (Exception e)
        {
            // Every spawn is refused then, and the Team lesson leaves its steps with a friend out.
            Plugin.Log.LogWarning($"[ui.guide] no friend for the Team lesson: {e.Message}");
        }
        InAirport = GameMember.Field<CharacterAfflictions, bool>("m_inAirport");
        // The offer of the old practice; who answered it is asked once about the island.
        ConfigMigration.Removed(Plugin.Settings, "Guide", "PracticeOffered");
        Offered = Plugin.Settings.Bind(
            "Guide",
            "IslandOffered",
            false,
            new ConfigDescription(
                "Internal: the training island's offer was answered, or the island was started from Help.",
                null,
                VRTab.HiddenTag
            )
        );
        SetupDone = Plugin.Settings.Bind(
            "Guide",
            "SetupDone",
            false,
            new ConfigDescription(
                "Internal: the VR setup page was shown and closed.",
                null,
                VRTab.HiddenTag
            )
        );
        GuideScene.Install();
        var go = new GameObject("PeakXR_Guide");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.AddComponent<GuideStage>();
    }
}
