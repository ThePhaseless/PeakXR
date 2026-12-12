namespace PeakXR.Core;

/// <summary>
/// Which hand an OpenVR controller is, before and after SteamVR gives it a role. SteamVR gives a controller that has
/// been idle since before the game started no role until its first button press, and Unity's OpenVR plugin then lists
/// it without a side, so PeakXR showed neither hand (#349). The controller names its own side all along.
/// </summary>
public static class ControllerSide
{
    // ETrackedControllerRole, openvr_api.cs: the role and Prop_ControllerRoleHint_Int32 share its values.
    private const int None = 0;
    private const int LeftHand = 1;
    private const int RightHand = 2;

    /// <summary>The controller with SteamVR's <paramref name="role"/> and its own <paramref name="hint"/> is the
    /// <paramref name="left"/> hand: by the role once it has one, else by the hint. One with neither (a Vive wand, made
    /// for either hand) is no hand until SteamVR decides.</summary>
    public static bool Is(bool left, int role, int hint) =>
        (role == None ? hint : role) == (left ? LeftHand : RightHand);
}
