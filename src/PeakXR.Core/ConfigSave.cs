using System;

namespace PeakXR.Core;

/// <summary>
/// When PeakXR may rewrite its config file. BepInEx's <c>ConfigFile.Save</c> writes keys nothing bound this launch
/// (the VR-only features' keys in flat) as bare <c>key = value</c> lines, so a flat save strips their descriptions
/// until the next VR launch saves them back.
/// </summary>
public static class ConfigSave
{
    /// <summary>What the self-test does to the file once its settings are back.</summary>
    public enum PutBack
    {
        /// <summary>The file already holds the player's values.</summary>
        Leave,

        /// <summary>Something saved mid-run and every value is back: the start bytes go back verbatim.</summary>
        WriteBack,

        /// <summary>Saves the values in memory (BepInEx's own format).</summary>
        Save,
    }

    /// <summary>The save after features install: always in VR. A flat startup writes only to create a missing file or
    /// to persist a migration once (its values and markers must stick; the descriptions come back at the next VR
    /// launch), so flat play otherwise leaves the file as vanilla would (#260).</summary>
    /// <param name="fileExisted">The file was on disk before anything bound this launch.</param>
    public static bool AtStartup(bool vrEnabled, bool fileExisted, bool migrated) =>
        vrEnabled || !fileExisted || migrated;

    /// <param name="saveOn">The file's save switch before the run turned it off.</param>
    /// <param name="writes">Values the restore wrote.</param>
    /// <param name="allRestored">Every value is back at its value from before the run.</param>
    /// <param name="start">The file's bytes before the run, null when unread.</param>
    /// <param name="now">The file's bytes now, null when unread or gone.</param>
    public static PutBack AfterRun(
        bool saveOn,
        int writes,
        bool allRestored,
        byte[] start,
        byte[] now
    )
    {
        if (!saveOn)
            return PutBack.Leave;
        // Unread at the start: a file there now may hold a mid-run save's pinned values.
        if (start == null)
            return writes == 0 && now == null ? PutBack.Leave : PutBack.Save;
        if (now != null && start.AsSpan().SequenceEqual(now))
            return PutBack.Leave;
        return allRestored ? PutBack.WriteBack : PutBack.Save;
    }
}
