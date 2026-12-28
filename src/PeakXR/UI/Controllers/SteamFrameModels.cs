using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using PeakXR.Core;

namespace PeakXR.UI.Controllers;

/// <summary>
/// The Steam Frame controllers' own models, read from the player's installed SteamVR (#467): they are Valve's, so PeakXR
/// ships none. About 3 MB of text, so one worker reads both hands once a session while a stand-in shows. Both hands load
/// or neither does.
/// </summary>
internal static class SteamFrameModels
{
    private static bool asked;

    /// <summary>Left, right; null until read, and for good when that failed.</summary>
    private static volatile ControllerGhostModel[] models;

    /// <summary>The read has ended: what <see cref="Get"/> gives from now on is final.</summary>
    public static bool Done => done;

    private static volatile bool done;

    /// <summary>What a hand that draws the model has loaded, as <see cref="ControllerProfile.Key"/>.</summary>
    public static string Key(bool left) => left ? "steam-frame/left" : "steam-frame/right";

    /// <summary>The hand's model, or null while there is none. Main thread; the first call starts the read.</summary>
    public static ControllerGhostModel Get(bool left)
    {
        if (!asked)
        {
            asked = true;
            ThreadPool.QueueUserWorkItem(_ => Load());
        }
        return models?[left ? 0 : 1];
    }

    /// <summary>Worker. Nothing may escape: an exception on this thread would end the game.</summary>
    private static void Load()
    {
        try
        {
            var clock = Stopwatch.StartNew();
            var candidates = SteamVRFolder.Candidates(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetEnvironmentVariable("PROTON_VR_RUNTIME"),
                MpDir.UnixHome(
                    Environment.GetEnvironmentVariable("HOME"),
                    Environment.GetEnvironmentVariable("WINEHOMEDIR")
                ),
                Path.DirectorySeparatorChar == '\\',
                path => ReadText(path)
            );
            foreach (var folder in candidates)
            {
                var json = ReadModelJson(folder, left: true);
                if (json == null)
                    continue;
                models = new[]
                {
                    Build(folder, left: true, json),
                    Build(folder, left: false, ReadModelJson(folder, left: false)),
                };
                Plugin.Log.LogInfo(
                    UserPath.Redact(
                        $"[ui.controllers] Steam Frame controller model read from {folder} in {clock.ElapsedMilliseconds} ms"
                    )
                );
                return;
            }
            Warn("not found");
        }
        catch (Exception e)
        {
            // The parsers' own reasons name no path; other errors might, so only their kind is logged.
            Warn(e is FormatException ? e.Message : e.GetType().Name);
        }
        finally
        {
            done = true;
        }
    }

    private static ControllerGhostModel Build(string folder, bool left, string json) =>
        ControllerGhostModel.FromSteamVR(
            json,
            file => ReadText(folder, SteamVRFolder.FrameModels, Name(left), file)
        );

    private static string ReadModelJson(string folder, bool left) =>
        ReadText(folder, SteamVRFolder.FrameModels, Name(left), Name(left) + ".json");

    /// <summary>Each hand's folder, and its JSON in it.</summary>
    private static string Name(bool left) =>
        left ? "frame_controller_left" : "frame_controller_right";

    /// <summary>A text file, or null on any error: a missing folder is normal here, and a path from a file may be
    /// anything.</summary>
    private static string ReadText(params string[] path)
    {
        try
        {
            return File.ReadAllText(Path.Combine(path));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void Warn(string reason) =>
        Plugin.Log.LogWarning(
            $"[ui.controllers] no Steam Frame controller model from SteamVR: {reason}; a stand-in shows"
        );
}
