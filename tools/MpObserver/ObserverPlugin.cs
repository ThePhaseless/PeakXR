using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using ExitGames.Client.Photon;
using HarmonyLib;
using PeakXR.Core;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace MpObserver;

/// <summary>
/// Client B of the two-client multiplayer test: a vanilla PEAK peer that hosts a lobby through the title menu (or,
/// with <c>-mprole a-host</c>, joins the lobby A hosts) and records what it sees of the PeakXR player. It sends nothing a vanilla player could not: it clicks the game's own
/// menu and turns its own camera, and on the VR side's request (<see cref="MpRequest"/>) uses only the game's own
/// methods on its own character: <c>Character.PassOut</c> (Starve, then the RPCA_PassOut RPC), AddStatus Injury or Web,
/// ClearAllStatus, the RPCA_ReviveAtPosition and WarpPlayerRPC RPCs on its own view (the
/// full table is in docs/testing.md). No custom RPC, event or property, and nothing called on the VR player. B's profile is kept (<see cref="ProgressGuard"/>): it refuses to start unguarded. Idle unless
/// the game starts with <c>-mpobs</c>, or with <c>-flatbench</c> for the frame-time bench (<see cref="FlatBench"/>). When B also runs PeakXR flat (the modded-B mode), it records PeakXR's side of
/// the pose sync as well (Observer.PeakXR.cs), still without referencing PeakXR.
/// </summary>
[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public sealed class ObserverPlugin : BaseUnityPlugin
{
    public const string Flag = "-mpobs";

    internal static ManualLogSource Log;

    private void Awake()
    {
        Log = Logger;
        var args = Environment.GetCommandLineArgs();
        bool bench = Array.IndexOf(args, FlatBench.Flag) >= 0;
        if (!bench && Array.IndexOf(args, Flag) < 0)
        {
            Log.LogInfo($"idle: no {Flag} flag");
            return;
        }
        var dir = MpDir.ToNative(
            MpDir.Resolve(
                args,
                MpDir.UnixHome(
                    Environment.GetEnvironmentVariable("HOME"),
                    Environment.GetEnvironmentVariable("WINEHOMEDIR")
                ),
                Path.Combine(Paths.BepInExRootPath, "peakxr-mp")
            ),
            Path.DirectorySeparatorChar == '\\'
        );
        // B's real profile stays as it was (achievements, stats, quicksave); never run unguarded.
        var guarded = ProgressGuard.Targets(out var missing);
        if (guarded == null)
        {
            Log.LogError($"refusing to observe: progress guard targets missing ({missing})");
            return;
        }
        // Mod errors from here on; an error PeakXR logs in its own Awake before this one runs still shows as a Failed
        // feature in Observer's PeakXR report.
        BepInEx.Logging.Logger.Listeners.Add(ModLog.Instance);
        var harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        ProgressGuard.Arm(harmony, guarded);
        if (bench)
        {
            var host = new GameObject("FlatBench") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(host);
            host.AddComponent<FlatBench>();
            return;
        }
        Harmony.CreateAndPatchAll(typeof(RpcProbe), MyPluginInfo.PLUGIN_GUID);
        Harmony.CreateAndPatchAll(typeof(SendProbe), MyPluginInfo.PLUGIN_GUID);
        Harmony.CreateAndPatchAll(typeof(RideProbe), MyPluginInfo.PLUGIN_GUID);
        var go = new GameObject("MpObserver") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(go);
        var observer = go.AddComponent<Observer>();
        observer.Dir = dir;
        // -mprole a-host: A hosts and B joins A's lobby (docs/testing.md, Launch); without it B hosts as before.
        observer.AHosts = MpRole.AHosts(args);
        // -mprole c: the third client of the three-client run (docs/testing.md, "Three clients"), vanilla C.
        int role = Array.IndexOf(args, MpRole.Flag);
        observer.Third = role >= 0 && role + 1 < args.Length && args[role + 1] == "c";
        observer.StartsIsland =
            !observer.AHosts && !observer.Third && Array.IndexOf(args, Observer.StartFlag) >= 0;
        Log.LogInfo(
            $"observing, files in {dir}; {(observer.Third ? "C joins the lobby in the folder, observes only" : observer.AHosts ? "A hosts, B joins" : "B hosts")}"
        );
    }
}

/// <summary>
/// Postfixes on the vanilla RPC receivers that carry what the VR player does. They only report the call; the game
/// has already applied it. Decomp lines (Assembly-CSharp): CharacterAnimations.cs:417, PointPinger.cs:84,
/// CharacterItems.cs:385 and :546, CharacterClimbing.cs:349, Item.cs:996 and :1096, Character.cs:993, :1646 and :1752,
/// Luggage.cs:72, CharacterMovement.cs:626 (JumpRpc, true for a pal jump), CharacterCarrying.cs:56 and :92,
/// Campfire.cs:462, TriggerRelay.cs:14, CharacterBackpackHandler.cs:181. The pack carry (#257): CharacterItems.cs:349
/// (<c>DropItemFromSlotRPC</c>, a pack let go beside a held item or on a pass-out) and Item.cs:606
/// (<c>RequestPickup</c>, a ground pack gripped; the master's, so only a hosting B sees it, logged on the item with
/// actor -1 since its argument is the asking view). Writes to a player's inventory (vr.673, #444): Player.cs:174
/// (<c>SyncInventoryRPC</c>, from the master) and :206 (<c>RPCRemoveItemFromSlot</c>, to the master).
/// </summary>
[HarmonyPatch]
static class RpcProbe
{
    internal static Action<string, Component, object[]> Seen;

    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(CharacterAnimations), "RPCA_PlayRemove");
        yield return AccessTools.Method(typeof(PointPinger), "ReceivePoint_Rpc");
        yield return AccessTools.Method(typeof(CharacterItems), "DropItemRpc");
        yield return AccessTools.Method(typeof(CharacterItems), "EquipSlotRpc");
        yield return AccessTools.Method(typeof(CharacterItems), "DropItemFromSlotRPC");
        yield return AccessTools.Method(typeof(Item), "RequestPickup");
        yield return AccessTools.Method(typeof(CharacterClimbing), "StartClimbRpc");
        yield return AccessTools.Method(typeof(Item), "SendFeedDataRPC");
        yield return AccessTools.Method(typeof(Item), "Consume");
        yield return AccessTools.Method(typeof(Character), "RPCA_PassOut");
        yield return AccessTools.Method(typeof(Character), "RPCA_UnPassOut");
        yield return AccessTools.Method(typeof(Character), "GetFedItemRPC");
        yield return AccessTools.Method(typeof(Character), "RPCA_Fall");
        yield return AccessTools.Method(typeof(Luggage), "OpenLuggageRPC");
        yield return AccessTools.Method(typeof(CharacterMovement), "JumpRpc");
        yield return AccessTools.Method(typeof(CharacterCarrying), "RPCA_StartCarry");
        yield return AccessTools.Method(typeof(CharacterCarrying), "RPCA_Drop");
        yield return AccessTools.Method(typeof(Campfire), "Light_Rpc");
        yield return AccessTools.Method(typeof(TriggerRelay), "RPCA_Trigger");
        yield return AccessTools.Method(typeof(Player), nameof(Player.SyncInventoryRPC));
        yield return AccessTools.Method(typeof(Player), nameof(Player.RPCRemoveItemFromSlot));
        yield return AccessTools.Method(
            typeof(CharacterBackpackHandler),
            "RPCAddItemToCharacterBackpack"
        );
    }

    static void Postfix(MethodBase __originalMethod, object __instance, object[] __args)
    {
        try
        {
            Seen?.Invoke(__originalMethod.Name, __instance as Component, __args);
        }
        catch (Exception e)
        {
            ObserverPlugin.Log.LogWarning($"probe {__originalMethod.Name}: {e.Message}");
        }
    }
}

/// <summary>
/// Counts what B itself raises, per event code: <c>PhotonNetwork.RaiseEvent</c> (PhotonUnityNetworking.dll), the call
/// PeakXR's net.pose sends event 151 with (src/PeakXR/Net/NetPoseSync.cs). A flat PeakXR peer must never send 151.
/// Prefix that only counts; the call goes on unchanged.
/// </summary>
[HarmonyPatch]
static class SendProbe
{
    internal static readonly Dictionary<byte, int> Sent = new();

    static MethodBase TargetMethod() =>
        AccessTools.Method(
            typeof(PhotonNetwork),
            nameof(PhotonNetwork.RaiseEvent),
            new[] { typeof(byte), typeof(object), typeof(RaiseEventOptions), typeof(SendOptions) }
        );

    static void Prefix(byte eventCode)
    {
        Sent.TryGetValue(eventCode, out int n);
        Sent[eventCode] = n + 1;
    }
}

/// <summary>
/// PeakXR's verdict on each pose packet it receives: postfix on <c>PeakXR.Core.RemotePoseStream.Accept</c>
/// (src/PeakXR.Core/PeerTable.cs), which returns a <c>PoseAccept</c> (Accepted, RateLimited, Malformed, OutOfOrder).
/// Found by name, because the observer never references PeakXR; patched only when PeakXR is loaded. Read only.
/// <see cref="Window"/> times every verdict, so the pose rate covers both paths (event 151 and the ride).
/// </summary>
static class AcceptProbe
{
    internal static readonly Dictionary<string, int> Results = new(StringComparer.Ordinal);
    internal static readonly RateWindow Window = new(1.0);

    internal static MethodBase Target()
    {
        var stream = AccessTools.TypeByName("PeakXR.Core.RemotePoseStream");
        return stream != null ? AccessTools.Method(stream, "Accept") : null;
    }

    // HarmonyX boxes the enum result into an object __result.
    internal static void Postfix(object __result)
    {
        var key = __result?.ToString() ?? "null";
        Results.TryGetValue(key, out int n);
        Results[key] = n + 1;
        Window.Add(Time.realtimeSinceStartupAsDouble);
    }
}

/// <summary>
/// Character updates that carry PeakXR's pose ride: a postfix on <c>PhotonView.DeserializeView(PhotonStream,
/// PhotonMessageInfo)</c> (PUN, PhotonView.cs:364, ilspycmd) counting each update of a Character view that ends with
/// exactly one unread <c>byte[]</c> (<c>Count == currentItem + 1</c>, PhotonStream.cs:14, :20, :82) after the game
/// read its own items. Patched in every mode: a vanilla B or C must see the rides too and ignore them. Read only: it
/// peeks and never advances the stream.
/// </summary>
[HarmonyPatch]
static class RideProbe
{
    internal static int Updates;
    internal static long Bytes;

    /// <summary>The first sender whose update carried a ride, 0 before any.</summary>
    internal static int Actor;

    static readonly AccessTools.FieldRef<PhotonStream, int> CurrentItem =
        AccessTools.FieldRefAccess<PhotonStream, int>("currentItem");

    static MethodBase TargetMethod() =>
        AccessTools.Method(
            typeof(PhotonView),
            nameof(PhotonView.DeserializeView),
            new[] { typeof(PhotonStream), typeof(PhotonMessageInfo) }
        );

    static void Postfix(PhotonView __instance, PhotonStream stream, PhotonMessageInfo info)
    {
        if (
            stream.IsWriting
            || stream.Count != CurrentItem(stream) + 1
            || stream.PeekNext() is not byte[] blob
            || __instance.GetComponent<Character>() == null
        )
            return;
        Updates++;
        Bytes += blob.Length;
#pragma warning disable Harmony003 // false positive: reads info.Sender, never assigns it
        var sender = info.Sender;
#pragma warning restore Harmony003
        if (Actor == 0 && sender != null)
            Actor = sender.ActorNumber;
    }
}

/// <summary>
/// BepInEx log lines from mods, not the game: errors and fatals from any source but Unity's own log (which
/// <see cref="Observer"/> reads itself), and PeakXR's warnings. Logging can come from any thread.
/// </summary>
sealed class ModLog : ILogListener
{
    internal static readonly ModLog Instance = new();

    internal int Errors;
    internal int PeakXRWarnings;
    internal readonly List<string> FirstErrors = new();
    internal readonly List<string> FirstWarnings = new();

    public void LogEvent(object sender, LogEventArgs eventArgs)
    {
        var source = eventArgs.Source?.SourceName ?? "";
        if (source == "Unity Log")
            return;
        var text = eventArgs.Data?.ToString() ?? "";
        int nl = text.IndexOf('\n', StringComparison.Ordinal);
        if (nl >= 0)
            text = text.Substring(0, nl);
        bool peakxr = source.StartsWith("PeakXR", StringComparison.Ordinal);
        lock (FirstErrors)
        {
            if ((eventArgs.Level & (LogLevel.Error | LogLevel.Fatal)) != 0)
            {
                Errors++;
                if (FirstErrors.Count < 20)
                    FirstErrors.Add(source + ": " + text);
            }
            else if (peakxr && (eventArgs.Level & LogLevel.Warning) != 0)
            {
                PeakXRWarnings++;
                if (FirstWarnings.Count < 20)
                    FirstWarnings.Add(source + ": " + text);
            }
        }
    }

    public void Dispose() { }
}
