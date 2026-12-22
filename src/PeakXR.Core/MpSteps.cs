using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// The two-client script's steps in order, and which of them a filtered run needs (<c>-peakxr-selftest-only</c> beside
/// <c>-peakxr-mptest</c>): a round is 20 minutes, and repeating one red step should take five.
/// </summary>
public static class MpSteps
{
    /// <summary>Every step that writes a checkpoint, as <c>tools/mp-check.sh</c> expects them.</summary>
    public static readonly string[] All =
    {
        "join",
        "eyes-airport",
        "walk-to-host",
        "emote",
        "scene-button",
        "board",
        "eyes-beach",
        "regroup",
        "ping",
        "ping-seen",
        "vr.632-peer-gaze",
        "vr.306-glance-peer",
        "vr.316-peer-stance",
        "vr.314-idle-eyes",
        "vr.363-peer-arm-edge",
        "luggage",
        "grab",
        "drop",
        "pickup",
        "throw",
        "vr.249b-mp-button-throw",
        "vr.321b-mp-drop-on-friend",
        "eat",
        "holster",
        "climb",
        "two-hand",
        "vr.509b-mp-free-item-prop",
        "rope-remote-grab",
        "feed",
        "feed-fetch-front",
        "feed-held-ahead",
        "feed-bag-aside",
        "feed-side",
        "feed-refuse",
        "reach-deny",
        "reach-look",
        "reach",
        "vr.586-cannibal-hold",
        "vr.421-reach-out-cone",
        "vr.422-reach-out-idle",
        "vr.423-reach-out-hands-full",
        "vr.425-reach-out-grace-fist",
        "vr.424-reach-out-far",
        "kick-mode",
        "carry",
        "pack",
        "vr.330-pack-stash",
        "vr.434-point-friend-pack",
        "carry-pack",
        "vr.592-mp-pack-carry",
        "vr.593-mp-pack-two-held",
        "vr.317b-mp-jetpack-held",
        "vr.673-mp-belt-order",
        "feed-dagger-dwell",
        "pal-jump",
        "vr.420-reach-out-ledge",
        "campfire-far",
        "spectate",
        "save-untouched",
    };

    /// <summary>Dummy steps with no two-client twin (their ids less <see cref="DummyPrefix"/>): a matrix of scripted poses
    /// against the one-client dummy, which a real B adds nothing to (#451), feeding by look beside a glowing item
    /// (#429), and feeding and healing by aim, at rest and on the ground (#415).</summary>
    public static readonly string[] DummyOnly =
    {
        "vr.451-reach-out-real-arm",
        "vr.451b-pull-up-button",
        "vr.451c-pull-up-right",
        "vr.451d-pull-up-left",
        "vr.451e-pulled-up",
        "vr.451f-pulled-up-still",
        "look-feed",
        "feed-aim",
        "feed-aim-miss",
        "feed-idle",
        "feed-lying",
        "heal",
    };

    /// <summary>The id prefix of the self-test's steps run on the dummy friend instead of a second client.</summary>
    public const string DummyPrefix = "dummy.";

    /// <summary>The suffix of a dummy step run with the friend wearing a pack, which no two-client step does at that
    /// point of the script (the feed steps run before B puts one on, #411).</summary>
    public const string WornPackSuffix = ".worn-pack";

    /// <summary>The two-client id of a step: <paramref name="id"/> without <see cref="DummyPrefix"/>, and a dummy step's
    /// <see cref="WornPackSuffix"/>.</summary>
    public static string MpId(string id)
    {
        if (!id.StartsWith(DummyPrefix, StringComparison.Ordinal))
            return id;
        var mp = id[DummyPrefix.Length..];
        return mp.EndsWith(WornPackSuffix, StringComparison.Ordinal)
            ? mp[..^WornPackSuffix.Length]
            : mp;
    }

    /// <summary>What every run does: meet, learn the eyes on each scene's new body (#346), reach the beach and the host, and
    /// prove the save untouched.</summary>
    static readonly string[] Always =
    {
        "join",
        "eyes-airport",
        "board",
        "eyes-beach",
        "regroup",
        "save-untouched",
    };

    /// <summary>A step and the one whose item or pack it carries on with.</summary>
    static readonly (string Step, string Needs)[] CarriesOn =
    {
        ("throw", "pickup"),
        ("pickup", "drop"),
        ("drop", "grab"),
        ("vr.434-point-friend-pack", "vr.330-pack-stash"),
        ("vr.593-mp-pack-two-held", "vr.592-mp-pack-carry"),
    };

    /// <summary>The steps a filtered run does, in the script's order: those <paramref name="filter"/> names, what they carry on
    /// from, and the ones every run does.</summary>
    public static string[] Chosen(StepFilter filter)
    {
        var chosen = new HashSet<string>(Always, StringComparer.Ordinal);
        foreach (var id in All)
            if (filter.Matches(id))
                chosen.Add(id);
        // Listed from the last link back, so one pass brings a whole chain.
        foreach (var (step, needs) in CarriesOn)
            if (chosen.Contains(step))
                chosen.Add(needs);
        return Array.FindAll(All, chosen.Contains);
    }
}
