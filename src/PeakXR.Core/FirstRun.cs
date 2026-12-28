namespace PeakXR.Core;

/// <summary>What the title screen opens by itself on a VR launch.</summary>
public enum FirstRunStep
{
    None,

    /// <summary>The VR setup page in the VR tab.</summary>
    Setup,

    /// <summary>The offer to try the training island.</summary>
    IslandOffer,
}

/// <summary>
/// The order of the first-run screens: setup first, then the training island offer, each once. A config from before the
/// setup page (offer already seen) still gets the setup once. Test launches get neither, so self-tests start clean.
/// </summary>
public static class FirstRun
{
    public static FirstRunStep Next(
        bool vr,
        bool testLaunch,
        bool titleMainPage,
        bool setupDone,
        bool islandOffered
    )
    {
        if (!vr || testLaunch || !titleMainPage)
            return FirstRunStep.None;
        if (!setupDone)
            return FirstRunStep.Setup;
        return islandOffered ? FirstRunStep.None : FirstRunStep.IslandOffer;
    }
}
