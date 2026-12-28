using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PeakXR.UI.Menu;

/// <summary>Leaves the loading space when the game destroys its loading screen mid-load (kick, ban).
/// A/LoadingScreenHandler.cs:46 <c>public static void KillCurrentLoadingScreen()</c>.</summary>
[HarmonyPatch]
internal static class KillLoadingScreenPatch
{
    internal static UIMenuRuntime Runtime;

    private static MethodBase TargetMethod() =>
        GameMember.Method(
            typeof(LoadingScreenHandler),
            "KillCurrentLoadingScreen",
            Type.EmptyTypes
        );

    private static void Postfix()
    {
        if (Runtime != null)
            Runtime.OnLoadingScreenKilled();
    }
}

/// <summary>Learns where a load is heading, so a black or white loading screen gets a room that fits the
/// destination. Callers build this process as a Load argument (A/AirportCheckInKiosk.cs:158, A/GameHandler.cs:388,
/// A/EndScreen.cs:718), so it runs just before the loading screen appears.
/// A/LoadingScreenHandler.cs:132 <c>public IEnumerator LoadSceneProcess(string sceneName, bool networked,
/// bool yieldForCharacterSpawn = false, float extraYieldTimeOnEnd = 3f)</c>.</summary>
[HarmonyPatch]
internal static class LoadSceneProcessPatch
{
    internal static UIMenuRuntime Runtime;

    private static MethodBase TargetMethod() =>
        GameMember.Method(
            typeof(LoadingScreenHandler),
            "LoadSceneProcess",
            new[] { typeof(string), typeof(bool), typeof(bool), typeof(float) }
        );

    private static void Prefix(string sceneName)
    {
        if (Runtime != null)
            Runtime.OnLoadDestination(sceneName);
    }
}

/// <summary>Sees a load the game refuses because one is running (it only logs an error), so the destination
/// built for it is dropped. A/LoadingScreenHandler.cs:87 <c>public void Load(LoadingScreen.LoadingScreenType type,
/// Action runAfter, params IEnumerator[] processes)</c> and :100 <c>LoadWithoutDisablingQueue</c> (same parameters).</summary>
[HarmonyPatch]
internal static class LoadRejectedPatch
{
    internal static UIMenuRuntime Runtime;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        var parameters = new[]
        {
            typeof(LoadingScreen.LoadingScreenType),
            typeof(Action),
            typeof(IEnumerator[]),
        };
        yield return GameMember.Method(typeof(LoadingScreenHandler), "Load", parameters);
        yield return GameMember.Method(
            typeof(LoadingScreenHandler),
            "LoadWithoutDisablingQueue",
            parameters
        );
    }

    private static void Prefix()
    {
        if (Runtime != null && LoadingScreenHandler.loading)
            Runtime.OnLoadRejected();
    }
}

/// <summary>Covers the headset before every synchronous scene load: the leaving void, or black with
/// <c>UI.Loading.LoadingSpace</c> off. UnityEngine.CoreModule <c>SceneManager.LoadScene(string, LoadSceneParameters)</c>
/// loads with <c>mustCompleteNextFrame: true</c>, so the calling frame still renders and what is set up here is
/// the frame the compositor holds while the load blocks. <c>LoadScene(string)</c> calls this overload. Callers:
/// NetworkConnector.cs:222 (OnLeftRoom, the pause menu's Quit), :262 and :288 (the disconnect and join-failed modal
/// OKs), KickedState.cs:27, and PeakXR's offline returns. PUN <c>LoadLevel</c> and Pretitle.cs:24 use
/// <c>LoadSceneAsync</c>, untouched.</summary>
[HarmonyPatch]
internal static class SceneCutPatch
{
    internal static UIMenuRuntime Runtime;

    private static MethodBase TargetMethod() =>
        GameMember.Method(
            typeof(SceneManager),
            nameof(SceneManager.LoadScene),
            new[] { typeof(string), typeof(LoadSceneParameters) }
        );

    private static void Prefix(LoadSceneParameters parameters)
    {
        try
        {
#pragma warning disable Harmony003 // a property read, not an assignment
            if (Runtime != null && parameters.loadSceneMode == LoadSceneMode.Single)
#pragma warning restore Harmony003
                Runtime.OnSceneCut();
        }
        catch (Exception e)
        {
            PatchGuard.Fail<UIMenuFeature>(e);
        }
    }
}

/// <summary>Sees every background scene load as it starts, for <see cref="SceneHold"/>. UnityEngine.CoreModule
/// <c>SceneManager.LoadSceneAsync(string, LoadSceneParameters)</c>: the overloads the game and PUN call by name (string
/// alone, LoadingScreenHandler.cs:218; string and mode, <c>PhotonNetwork.LoadLevel</c>) call this one.</summary>
[HarmonyPatch]
internal static class SceneLoadPatch
{
    internal static UIMenuRuntime Runtime;

    private static MethodBase TargetMethod() =>
        GameMember.Method(
            typeof(SceneManager),
            nameof(SceneManager.LoadSceneAsync),
            new[] { typeof(string), typeof(LoadSceneParameters) }
        );

    private static void Postfix(AsyncOperation __result, LoadSceneParameters parameters)
    {
        try
        {
#pragma warning disable Harmony003 // a property read, not an assignment
            if (
                Runtime != null
                && __result != null
                && parameters.loadSceneMode == LoadSceneMode.Single
            )
#pragma warning restore Harmony003
                Runtime.OnSceneLoadAsync(__result);
        }
        catch (Exception e)
        {
            PatchGuard.Fail<UIMenuFeature>(e);
        }
    }
}

/// <summary>Keeps the local scout still while a loading room, whichever its look, hides it after the load. With
/// <c>UI.RunFlow.BeachWakeup</c> on Skip it is on its feet by then; a flat player's lies on the sand until the
/// screen is gone. <c>Character.CanDoInput()</c> (A/Character.cs:1754) gates the movement and use buttons
/// (A/CharacterMovement.cs:198, A/CharacterInput.cs:212); the pause button still works.</summary>
[HarmonyPatch]
internal static class RoomInputPatch
{
    private static MethodBase TargetMethod() =>
        GameMember.Method(typeof(Character), "CanDoInput", Type.EmptyTypes);

    private static void Postfix(Character __instance, ref bool __result)
    {
        if (
            __result
            && LoadingSpace.RoomUp
            && !LoadingScreenHandler.loading
            && VRSession.Active
            && __instance.IsLocal
        )
            __result = false;
    }
}
