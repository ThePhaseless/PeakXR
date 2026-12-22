using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Peak;
using PeakXR.Core;
using PeakXR.Framework;
using Steamworks;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Unattended creative-mode run (feature id <c>sandbox.selftest</c>) for when nobody can watch the screen or
/// touch input. Only with the launch option <c>-peakxr-selftest</c>: it forces the sandbox on for this run
/// (never written to the config), plays solo, spawns and uses items, spawns every entity, visits every segment,
/// saves screenshots and a result log under BepInEx, then quits. See docs/testing.md and <see cref="SelfTestRunner"/>.
/// </summary>
public sealed class SelfTestFeature : Feature
{
    public const string LaunchFlag = "-peakxr-selftest";

    /// <summary>Stop the script after <c>04-beach</c> and keep the game running for live-input tests.</summary>
    public const string HoldFlag = "-peakxr-selftest-hold";

    internal static bool Hold => Array.IndexOf(Environment.GetCommandLineArgs(), HoldFlag) >= 0;

    /// <summary>Run only these steps: the next argument is a comma-separated list of step ids or prefixes ending in
    /// <c>*</c> (<see cref="Core.StepFilter"/>). Setup steps still run (<see cref="Core.SelfTestIds.Setup"/>).</summary>
    public const string OnlyFlag = "-peakxr-selftest-only";

    /// <summary>The value after <see cref="OnlyFlag"/>, empty when the flag has none, null without the flag.</summary>
    internal static string OnlySpec
    {
        get
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, OnlyFlag);
            if (i < 0)
                return null;
            return i + 1 < args.Length ? args[i + 1] : "";
        }
    }

    /// <summary>Draw held items at this size for the run (<see cref="Core.SelfTestHeldScale"/>): the next argument,
    /// 0.4 to 1. Without it the run pins <c>Interaction.HeldItemScale</c> to its default like every other setting.</summary>
    public const string HeldScaleFlag = "-peakxr-selftest-held-scale";

    /// <summary>The value after <see cref="HeldScaleFlag"/>, empty when the flag has none, null without the flag.</summary>
    internal static string HeldScaleSpec
    {
        get
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, HeldScaleFlag);
            if (i < 0)
                return null;
            return i + 1 < args.Length ? args[i + 1] : "";
        }
    }

    /// <summary>Stand in the airport until the Auto world scale is measured, before the first step that has a scout
    /// (<see cref="SelfTestRunner.MeasuredScaleStart"/>, #367): every later step then runs at the scale a player gets.</summary>
    public const string MeasuredScaleFlag = "-peakxr-selftest-measured-scale";

    internal static bool MeasuredScale =>
        Array.IndexOf(Environment.GetCommandLineArgs(), MeasuredScaleFlag) >= 0;

    /// <summary>Film the movements of the watched steps with the witness camera, 15 side and front pairs a second
    /// (<see cref="SelfTestRunner.WatchElbows"/>). Pictures for somebody to look at: they cost frames, so a run's
    /// verdicts come from one without it.</summary>
    public const string ElbowShotsFlag = "-peakxr-selftest-elbow-shots";

    internal static bool ElbowShots { get; } =
        Array.IndexOf(Environment.GetCommandLineArgs(), ElbowShotsFlag) >= 0;

    /// <summary>Film these steps (the next argument, as <see cref="OnlyFlag"/>'s list) into
    /// <c>film-&lt;step&gt;-&lt;view&gt;/</c> beside the shots, for <c>tools/film.sh</c> (<see cref="SelfTestRunner"/>'s
    /// film). Single-player script only. Pictures for an issue: filming costs frames, so the run's verdicts come from
    /// one without it.</summary>
    public const string FilmFlag = "-peakxr-film";

    /// <summary>The film's view: <c>front</c> (default), <c>side</c> or <c>eye</c>.</summary>
    public const string FilmViewFlag = "-peakxr-film-view";

    /// <summary>The film's frame rate, 1 to 30 (default 15).</summary>
    public const string FilmFpsFlag = "-peakxr-film-fps";

    /// <summary>The value after <paramref name="flag"/>, empty when the flag has none, null without the flag.</summary>
    internal static string ValueOf(string flag)
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, flag);
        if (i < 0)
            return null;
        return i + 1 < args.Length ? args[i + 1] : "";
    }

    /// <summary>Seeds the fault the UI steps' pixel proofs are there for: each proved element keeps its place, alpha and
    /// text but never reaches the eye (<see cref="SelfTestRunner.DrawnOrRecordOnly"/>), so every step with a proof must
    /// fail.</summary>
    public const string UndrawnFlag = "-peakxr-selftest-undrawn";

    internal static bool Undrawn =>
        Array.IndexOf(Environment.GetCommandLineArgs(), UndrawnFlag) >= 0;

    public override string Id => "sandbox.selftest";

    // After sandbox (Order 0), which it drives.
    public override int Order => 1;

    public override bool VROnly => false;

    public override bool Requested =>
        Array.IndexOf(Environment.GetCommandLineArgs(), LaunchFlag) >= 0;

    protected internal override void Install()
    {
        if (!FeatureManager.IsActive<SandboxFeature>())
            throw new InvalidOperationException("the sandbox feature is not active");
        Patch(typeof(SelfTestInputPatch));
        Patch(typeof(InputEdgeCharacterPatch));
        InputEdgeLog.Install();
        Patch(typeof(SelfTestUseProbe));
        Patch(typeof(SelfTestEndGamePatch));
        Patch(typeof(SelfTestCampfirePatch));
        Patch(typeof(SelfTestBackflipProbe));
        Patch(typeof(SelfTestMuteIconPatch));
        Patch(typeof(SelfTestAfflictionPatch));
        Patch(typeof(SelfTestStartGamePatch));
        Patch(typeof(SelfTestPassOutDrop));
        // The friend dummy (DummyFriend): inert until the runner spawns one.
        Patch(typeof(DummyRegisterPatch));
        Patch(typeof(DummyVoicePatch));
        Patch(typeof(DummyDataPatch));
        Patch(typeof(DummyConsumePatch));
        Patch(typeof(DummyPackViewPatch));
        Patch(typeof(DummyClimbPatch));
        SelfTestProgressGuard.PatchOnce();
        SelfTestProgressGuard.Arm(Id);
        SelfTestRunner.BingBongRef = GameMember.Field<BingBongForceAbilities, Transform>(
            "bingbong"
        );
        // Item.castProgress (Item.cs:344) is an auto-property with a private setter: its compiler backing field.
        // Missing in a game version, vr.566's per-frame case fails its setup instead of the whole self-test.
        try
        {
            SelfTestRunner.CastProgressRef = GameMember.Field<Item, float>(
                "<castProgress>k__BackingField"
            );
        }
        // ArgumentException: the field exists with another type.
        catch (Exception e) when (e is MissingFieldException or ArgumentException)
        {
            Plugin.Log.LogWarning("[selftest] Item.castProgress not writable: " + e.Message);
        }
        SelfTestRunner.TornadoCaughtRef = GameMember.Field<Tornado, List<Character>>(
            "caughtCharacters"
        );
        SelfTestRunner.SpawnTornadoMethod = GameMember.Method(
            typeof(TornadoSpawner),
            "SpawnTornado"
        );

        SandboxActions.Forced = true;
        var go = new GameObject("PeakXR.SelfTest") { hideFlags = HideFlags.HideAndDontSave };
        go.AddComponent<SelfTestRunner>();
    }
}

/// <summary>
/// Keeps a self-test run from granting the player's real profile anything. Every unlock goes through four
/// <c>AchievementManager</c> entry points (decomp Assembly-CSharp/AchievementManager.cs): achievements
/// (<c>ThrowAchievement</c>, :570, the only <c>Platform.UnlockAchievement</c> call, :596), stats such as MaxAscent,
/// BestTime, guidebook pages and cosmetic picks (<c>SetSteamStat</c>, :447, and <c>IncrementSteamStat</c>, :500, the
/// only <c>SetStat</c>/<c>SetProgress</c> calls, :518-524), and ascent completion (<c>TryCompleteAscent</c>, :957, which
/// also queues the end screen's promotion popups). Badges and cosmetics follow from achievements earned this run
/// (EndScreen.cs:480-492, :508-570). The game's own guard, a custom run (<c>RunSettings.blockingAchievements</c>,
/// RunSettings.cs:136-146), covers the same four but never in the airport, where the self-test also reads the
/// guidebook and uses items, so the self-test blocks them itself for the whole run.
/// <para>The player's quicksave (<c>quicksave.peak</c> in the persistent data path, Peak/Quicksave.cs:272-284) is
/// kept too: a campfire light writes it (<c>SaveNow</c>, :352-366, from Campfire.cs:505) and the run's end deletes it
/// (<c>DestroySaveData</c>, :459-469, from Character.cs:936). Both are skipped and logged; nothing in a test run loads
/// the save back. <see cref="Arm"/> records the file's fingerprint so the run's last step can prove it unchanged, and
/// <see cref="ReadProfile"/> the achievements and stats, in case the game gains a way to write them past these methods.
/// Used by <c>sandbox.selftest</c> and <c>sandbox.mptest</c>, by <c>sandbox.room</c> while the item room is open
/// (<see cref="Room"/>), and by <c>sandbox</c> for a run that used any sandbox action
/// (<see cref="SandboxActions.RunMark"/>): the patches let everything through otherwise.</para>
/// </summary>
static class SelfTestProgressGuard
{
    /// <summary>Every guard patch; a feature applies them all in its Install.</summary>
    internal static readonly Type[] Patches =
    {
        typeof(Achievement),
        typeof(StatSet),
        typeof(StatIncrement),
        typeof(AscentComplete),
        typeof(SaveWrite),
        typeof(SaveDelete),
    };

    /// <summary>All guards are patched: steps that would grant progress or touch the save may run.</summary>
    internal static bool Active;

    /// <summary>The item room is open (<see cref="ItemRoom"/>); the guards block only then, when armed, or in a
    /// sandbox run.</summary>
    internal static bool Room;

    // Its own Harmony: on a feature's, the guards would go with that feature's rollback (a failed Install unpatches
    // its Harmony) while the next feature believed them applied.
    static readonly Harmony harmony = new(MyPluginInfo.PLUGIN_GUID + ".progress-guard");
    static bool patched;

    static bool Blocking => Active || Room || SandboxActions.RunMark.Marked;

    /// <summary>Applies every <see cref="Patches"/> class once, whichever feature installs first. Throws (and leaves
    /// none applied) when a target is missing, failing the calling feature.</summary>
    internal static void PatchOnce()
    {
        if (patched)
            return;
        try
        {
            foreach (var guard in Patches)
                harmony.CreateClassProcessor(guard).Patch();
        }
        catch
        {
            harmony.UnpatchSelf();
            throw;
        }
        patched = true;
    }

    /// <summary>The quicksave's path and how it looked when the guard was armed.</summary>
    internal static string SavePath;
    internal static FileFingerprint SaveAtStart;

    /// <summary>Called by a feature once all <see cref="Patches"/> are applied.</summary>
    internal static void Arm(string feature)
    {
        SavePath = Quicksave.SaveFile.FullName;
        SaveAtStart = FileFingerprint.Of(SavePath);
        Active = true;
        Plugin.Log.LogInfo(
            UserPath.Redact(
                $"[{feature}] progress and save guard on; quicksave {SavePath}: {SaveAtStart}"
            )
        );
    }

    /// <summary>Calls the guards blocked so far: what the last step's checks had to catch. Plain counters, as the
    /// stat increments can come every frame.</summary>
    static int achievements,
        statSets,
        statIncrements,
        ascents,
        saveWrites,
        saveDeletes;

    internal static int SaveCallsBlocked => saveWrites + saveDeletes;

    /// <summary>Astronomy badge asks blocked so far: the game asks every frame the sun is in view (vr.656).</summary>
    internal static int AstronomyAsks => astronomyAsks;

    static int astronomyAsks;

    internal static string BlockedNote() =>
        $"blocked calls: {achievements} achievement, {statSets} stat set, {statIncrements} stat increment, {ascents} ascent, {saveWrites} save write, {saveDeletes} save delete";

    /// <summary>
    /// Every achievement and stat as Steam has it now, or null while Steam is not initialised or serves none. Only ever
    /// reads: <c>SteamUserStats.GetAchievement</c> and <c>GetStat</c>, never a set, a reset or a store. Straight from
    /// Steam, not through <c>AchievementManager.IsAchievementUnlocked</c>: that answers from a stat for the badges
    /// linked to one (AchievementManager.cs:354-366), so it would miss an unlock that skipped the stat.
    /// </summary>
    internal static ProfileSnapshot ReadProfile()
    {
        var profile = new ProfileSnapshot();
        try
        {
            foreach (ACHIEVEMENTTYPE a in Enum.GetValues(typeof(ACHIEVEMENTTYPE)))
            {
                if (a != ACHIEVEMENTTYPE.NONE && AchievementManager.IsRealAchievement(a))
                    profile.Add(
                        "achievement " + a,
                        SteamUserStats.GetAchievement(a.ToString(), out bool got)
                            ? (got ? 1 : 0)
                            : null
                    );
            }
            foreach (STEAMSTATTYPE s in Enum.GetValues(typeof(STEAMSTATTYPE)))
            {
                if (s != STEAMSTATTYPE.NONE)
                    profile.Add(
                        "stat " + s,
                        SteamUserStats.GetStat(s.ToString(), out int value) ? value : null
                    );
            }
        }
        // Steamworks.NET throws it until SteamAPI.Init has run.
        catch (InvalidOperationException)
        {
            return null;
        }
        return profile.Read > 0 ? profile : null;
    }

    /// <summary>The profile at the first moment Steam served it; the guards were armed before that. Null until then.
    /// </summary>
    internal static ProfileSnapshot ProfileAtStart;

    [HarmonyPatch]
    internal static class SaveWrite
    {
        static MethodBase TargetMethod() => GameMember.Method(typeof(Quicksave), "SaveNow");

        static bool Prefix()
        {
            if (!Blocking)
                return true;
            saveWrites++;
            Plugin.Log.LogInfo(
                "[progress-guard] guarded Quicksave.SaveNow: the player's quicksave is kept"
            );
            return false;
        }
    }

    [HarmonyPatch]
    internal static class SaveDelete
    {
        static MethodBase TargetMethod() => GameMember.Method(typeof(Quicksave), "DestroySaveData");

        static bool Prefix()
        {
            if (!Blocking)
                return true;
            saveDeletes++;
            // The rest of DestroySaveData's effect that a test run relies on: no load from the save.
            Quicksave.ShouldUseSaveData = false;
            Plugin.Log.LogInfo(
                "[progress-guard] guarded Quicksave.DestroySaveData: the player's quicksave is kept"
            );
            return false;
        }
    }

    [HarmonyPatch]
    internal static class Achievement
    {
        static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(AchievementManager),
                "ThrowAchievement",
                new[] { typeof(ACHIEVEMENTTYPE) }
            );

        static bool Prefix(ACHIEVEMENTTYPE type)
        {
            if (!Blocking)
                return true;
            achievements++;
            if (type == ACHIEVEMENTTYPE.AstronomyBadge)
                astronomyAsks++;
            return false;
        }
    }

    [HarmonyPatch]
    internal static class StatSet
    {
        static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(AchievementManager),
                "SetSteamStat",
                new[] { typeof(STEAMSTATTYPE), typeof(int) }
            );

        static bool Prefix()
        {
            if (!Blocking)
                return true;
            statSets++;
            return false;
        }
    }

    [HarmonyPatch]
    internal static class StatIncrement
    {
        static MethodBase TargetMethod() =>
            GameMember.Method(
                typeof(AchievementManager),
                "IncrementSteamStat",
                new[] { typeof(STEAMSTATTYPE), typeof(int) }
            );

        static bool Prefix(ref int __result)
        {
            if (!Blocking)
                return true;
            statIncrements++;
            __result = 0;
            return false;
        }
    }

    [HarmonyPatch]
    internal static class AscentComplete
    {
        static MethodBase TargetMethod() =>
            GameMember.Method(typeof(AchievementManager), "TryCompleteAscent");

        static bool Prefix()
        {
            if (!Blocking)
                return true;
            ascents++;
            return false;
        }
    }
}

/// <summary>
/// Lets vr.26 finish a campfire light hold without the run moving on. A finished hold on an unlit campfire sends
/// <c>Light_Rpc(true)</c> (decomp Assembly-CSharp/Campfire.cs:321-337), which advances the map segment and quicksaves
/// (:491-506). While <see cref="Hold"/> is set the fire is lit the way <c>LightWithoutReveal</c> (:468) lights it
/// instead, so the step still sees the game's own hold complete and the fire go <c>Lit</c>.
/// </summary>
[HarmonyPatch]
static class SelfTestCampfirePatch
{
    internal static bool Hold;

    static MethodBase TargetMethod() =>
        GameMember.Method(typeof(Campfire), "Interact_CastFinished", new[] { typeof(Character) });

    static bool Prefix(Campfire __instance)
    {
        if (!Hold || __instance.Lit)
            return true;
        __instance.LightWithoutReveal();
        return false;
    }
}

/// <summary>
/// Counts the local character's backflips that the game starts: CharacterAnimations.RPCA_PlayRemove calls
/// BackflipRoutine only past its gate (CharacterAnimations.cs:425-427, not emoting, not falling, fully conscious), and
/// the routine is what launches the body (:435-450). vr.583's mid-emote leg reads it: the backflip animation alone lifts
/// the body off the ground with no flip, so leaving the ground tells nothing.
/// </summary>
[HarmonyPatch]
static class SelfTestBackflipProbe
{
    internal static int Count;

    static MethodBase TargetMethod() =>
        GameMember.Method(typeof(CharacterAnimations), "BackflipRoutine", new[] { typeof(bool) });

    static void Prefix(CharacterAnimations __instance)
    {
        if (__instance.GetComponent<Character>() == Character.localCharacter)
            Count++;
    }
}

/// <summary>
/// Keeps the HUD mute icon on for ui.05's shot. GUIManager.LateUpdate sets it every frame to
/// <c>!transmitting &amp;&amp; !PhotonNetwork.OfflineMode</c> (decomp Assembly-CSharp/GUIManager.cs:383, :407), which the
/// offline self-test never meets; a postfix runs after that line whatever the script order, and canvases build after
/// every LateUpdate, so the icon is drawn. While <see cref="Hold"/> is off it does nothing.
/// </summary>
[HarmonyPatch]
static class SelfTestMuteIconPatch
{
    internal static bool Hold;

    static MethodBase TargetMethod() => GameMember.Method(typeof(GUIManager), "LateUpdate");

    static void Postfix(GUIManager __instance)
    {
        if (Hold && __instance.muteIcon != null)
            __instance.muteIcon.SetActive(true);
    }
}

/// <summary>
/// Counts afflictions an item action gave the local character, by type, so a judge sees one that is gone the frame it
/// lands: Chaos removes itself in its own <c>OnApplied</c> (Peak.Afflictions/Affliction_Chaos.cs:87), and a polled
/// <c>HasAfflictionType</c> never sees it. Postfix on <c>CharacterAfflictions.AddAffliction(Affliction, bool)</c>
/// (decomp Assembly-CSharp/CharacterAfflictions.cs:532), which drops a carried or remote character's (:534-548).
/// Only adds with an <c>ItemActionBase</c> (ItemActionBase.cs:3) on the call stack count: an item's own
/// <c>RunAction</c> (Action_ApplyAffliction.cs:18-24) or its mass RPC (Action_ApplyMassAffliction.cs:41-55), not a
/// campfire, a scorpion or the weather giving the same type while a J4 window is open.
/// </summary>
[HarmonyPatch]
static class SelfTestAfflictionPatch
{
    static readonly Dictionary<Peak.Afflictions.Affliction.AfflictionType, int> Added = new();
    static readonly Dictionary<Peak.Afflictions.Affliction.AfflictionType, string> Sources = new();

    /// <summary>How many times an item action gave <paramref name="type"/> to the local character since the game
    /// started.</summary>
    internal static int Count(Peak.Afflictions.Affliction.AfflictionType type) =>
        Added.TryGetValue(type, out int n) ? n : 0;

    /// <summary>The item action class whose code last gave <paramref name="type"/>, for the note; null when none has. A
    /// subclass running its base's <c>RunAction</c> names the base (Action_SuperJumpAmulet: Action_ApplyAffliction).</summary>
    internal static string Source(Peak.Afflictions.Affliction.AfflictionType type) =>
        Sources.TryGetValue(type, out var s) ? s : null;

    static MethodBase TargetMethod() =>
        GameMember.Method(
            typeof(CharacterAfflictions),
            "AddAffliction",
            new[] { typeof(Peak.Afflictions.Affliction), typeof(bool) }
        );

    static void Postfix(CharacterAfflictions __instance, Peak.Afflictions.Affliction affliction)
    {
        var c = __instance.character;
        if (affliction == null || c == null || c != Character.localCharacter || c.data.isCarried)
            return;
        var action = ItemAction();
        if (action == null)
            return;
        var type = affliction.GetAfflictionType();
        Added[type] = Count(type) + 1;
        Sources[type] = action.Name;
    }

    /// <summary>The nearest <c>ItemActionBase</c> type on the call stack; null when no item action is calling.
    /// Self-test only, and an affliction lands a few times a minute, so the stack walk is fine.</summary>
    static Type ItemAction()
    {
        var frames = new System.Diagnostics.StackTrace(false).GetFrames();
        if (frames == null)
            return null;
        foreach (var f in frames)
        {
            var type = f.GetMethod()?.DeclaringType;
            if (type != null && typeof(ItemActionBase).IsAssignableFrom(type))
                return type;
        }
        return null;
    }
}

/// <summary>
/// Holds back the solo game over while a self-test death step runs. <c>Character.CheckEndGame</c> (decomp
/// Assembly-CSharp/Character.cs:878) ends the run the moment every character is dead, which solo is the moment the
/// step kills the player, and <c>RPCEndGame</c> (:933) then deletes the quicksave and opens the end screen for good.
/// </summary>
[HarmonyPatch]
static class SelfTestEndGamePatch
{
    internal static bool Hold;

    static MethodBase TargetMethod() => GameMember.Method(typeof(Character), "CheckEndGame");

    static bool Prefix() => !Hold;
}

/// <summary>
/// The boarding card steps (vr.623, vr.624): while <see cref="Stub"/> is set, the kiosk's start (decomp
/// Assembly-CSharp/AirportCheckInKiosk.cs:117 <c>StartGame(int)</c>, which sends <c>LoadIslandMaster</c> to the master,
/// :119-123) is counted and skipped, so a passing insert stays in the airport. Everything up to that call runs as in play.
/// </summary>
[HarmonyPatch]
static class SelfTestStartGamePatch
{
    internal static bool Stub;
    internal static int Calls;
    internal static int LastAscent = -1;

    static MethodBase TargetMethod() =>
        GameMember.Method(typeof(AirportCheckInKiosk), "StartGame", new[] { typeof(int) });

    static bool Prefix(int ascent)
    {
        if (!Stub)
            return true;
        Calls++;
        LastAscent = ascent;
        return false;
    }
}

/// <summary>
/// Scripted primary-use hold and one-frame drop, written the way the mod's own input features do it: a
/// postfix on <c>CharacterInput.Sample(bool)</c> (internal, decomp Assembly-CSharp/CharacterInput.cs:212, which
/// starts with <c>ResetInput()</c> at :214), OR-merged into usePrimary* (:101-105) and drop* (:95-99) so
/// <c>CharacterItems.DoUsing</c> (CharacterItems.cs:201) and <c>DoDropping</c> (:252) read them the same frame.
/// <c>HoldPrimary</c> is flat play's use button only: it ORs in after the mod's VR bindings, so in VR a step drives
/// the scripted controller instead (<c>SelfTestRunner.UseWay</c>) and the mod's gates run.
/// Only the self-test installs it: on an MP run (<see cref="MpTestFeature"/>) nothing reads these fields (#309).
/// </summary>
[HarmonyPatch]
static class SelfTestInputPatch
{
    internal static bool HoldPrimary;
    internal static bool DropOnce;

    /// <summary>vr.504: no use reaches the game, whatever asked for it (a face, mouth or body gesture from the sweep's
    /// resting hold would eat, inflate or cast the item: the Cursed Skull killed the holder in the first run, #221).
    /// The sweep reads what asked first (<see cref="SelfTestRunner.SweepGestureSample"/>) and reports it.</summary>
    internal static bool BlockUse;

    /// <summary>Until this <c>Time.realtimeSinceStartup</c>, the move stick is full forward with sprint held (a
    /// deadline, so a dropped step cannot leave the player running). vr.274.</summary>
    internal static float SprintUntil;

    /// <summary>Until this <c>Time.realtimeSinceStartup</c>, the move stick is full forward. vr.390.</summary>
    internal static float WalkUntil;

    /// <summary>One frame of the jump button. vr.274.</summary>
    internal static bool JumpOnce;

    /// <summary>One frame of the use button pressed with no release after it (vr.177). A release would end a grip
    /// climb at CharacterClimbing.cs:152 (<c>usePrimaryWasReleased &amp;&amp; !climbToggledOn</c>), and a held press
    /// keeps <c>sincePressClimb</c> at 0 (Character.cs:1239-1241), restarting the game's head-aimed climb once the
    /// grip opens. Cleared once written, so a step can wait for it.</summary>
    internal static bool UsePressOnce;

    /// <summary>Interact held down while set (04c-flat-pack-wheel): the game's backpack wheel stays open, and its
    /// Update chooses and closes the moment interact is up (BackpackWheel.cs:96-100). Close the wheel before
    /// clearing it.</summary>
    internal static bool InteractHeld;

    static readonly ButtonEdge primary = new();

    static MethodBase TargetMethod() =>
        GameMember.Method(typeof(CharacterInput), "Sample", new[] { typeof(bool) });

    [HarmonyPriority(Priority.Last)]
    static void Postfix(CharacterInput __instance)
    {
        var c = Character.localCharacter;
        if (c == null || c.input != __instance)
            return;

        primary.Update(HoldPrimary, Time.unscaledDeltaTime);
        __instance.usePrimaryWasPressed |= primary.Pressed;
        __instance.usePrimaryIsPressed |= primary.Held;
        __instance.usePrimaryWasReleased |= primary.Released;

        // movementInput, sprintIsPressed and jump* (CharacterInput.cs:222-228), after the mod's VR bindings.
        if (Time.realtimeSinceStartup < SprintUntil)
        {
            __instance.movementInput = Vector2.up;
            __instance.sprintIsPressed = true;
        }
        if (Time.realtimeSinceStartup < WalkUntil)
            __instance.movementInput = Vector2.up;
        if (JumpOnce)
        {
            JumpOnce = false;
            __instance.jumpWasPressed = true;
            __instance.jumpIsPressed = true;
        }
        if (UsePressOnce)
        {
            UsePressOnce = false;
            __instance.usePrimaryWasPressed = true;
            __instance.usePrimaryIsPressed = true;
        }
        if (InteractHeld)
            __instance.interactIsPressed = true;

        if (DropOnce)
        {
            // Press and release in one frame: DoDropping drops with no throw charge.
            DropOnce = false;
            __instance.dropWasPressed = true;
            __instance.dropWasReleased = true;
            __instance.dropIsPressed = false;
        }

        if (BlockUse)
        {
            SelfTestRunner.SweepGestureSample(__instance);
            __instance.usePrimaryWasPressed = __instance.usePrimaryIsPressed = false;
            __instance.usePrimaryWasReleased = false;
            __instance.useSecondaryWasPressed = __instance.useSecondaryIsPressed = false;
            __instance.useSecondaryWasReleased = false;
        }
    }
}

/// <summary>
/// vr.12 diagnosis: while scripted hands run, logs (Debug, at most 120 lines per run) every
/// <c>Item.StartUsePrimary</c> (Item.cs:849) and every cancel that zeroes a running primary cast:
/// <c>CancelUsePrimary</c> (:918) and <c>CancelUseSecondary</c> (:1062, it resets castProgress too), with the caller.
/// </summary>
[HarmonyPatch]
static class SelfTestUseProbe
{
    static int lines;

    /// <summary>Every <c>Item.StartUsePrimary</c> so far, logged or not: a refused use must start none (vr.62).</summary>
    internal static int Starts;

    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return GameMember.Method(typeof(Item), "StartUsePrimary");
        yield return GameMember.Method(typeof(Item), "CancelUsePrimary");
        yield return GameMember.Method(typeof(Item), "CancelUseSecondary");
    }

    static void Prefix(Item __instance, MethodBase __originalMethod)
    {
        bool start = __originalMethod.Name == "StartUsePrimary";
        if (start)
            Starts++;
        var hands = VR.VRInput.TestOverride;
        if (hands == null || hands == SelfTestRunner.IdleHands || lines >= 120)
            return;
        if (!start && !__instance.isUsingPrimary)
            return;
        lines++;
        Plugin.Log.LogDebug(
            $"[selftest.use] f{Time.frameCount} {__originalMethod.Name} {__instance.name} using {__instance.isUsingPrimary} "
                + $"cast {__instance.castProgress:0.000} from {Callers()}"
        );
    }

    static string Callers()
    {
        var frames = new System.Diagnostics.StackTrace(2, false).GetFrames();
        var names = new List<string>(3);
        for (int i = 0; frames != null && i < frames.Length && names.Count < 3; i++)
        {
            var m = frames[i].GetMethod();
            if (m != null)
                names.Add(m.DeclaringType?.Name + "." + m.Name);
        }
        return string.Join(" < ", names);
    }
}
