using BepInEx.Configuration;

namespace PeakXR.UI.Menu;

/// <summary>Config entries for the title stage and the loading space.</summary>
internal sealed class UIMenuSettings
{
    public ConfigEntry<bool> TitleOnBeach;
    public ConfigEntry<float> TitleMenuDistance;
    public ConfigEntry<float> TitleReach;
    public ConfigEntry<bool> LoadingSpace;
    public ConfigEntry<bool> PauseOnDashboard;

    public static UIMenuSettings Bind(ConfigFile cfg) =>
        new()
        {
            TitleOnBeach = cfg.Bind(
                "UI",
                "TitleOnBeach",
                true,
                "Stand on the beach where the title camera is, with the main menu floating in front of you."
            ),
            TitleMenuDistance = cfg.Bind(
                "UI",
                "TitleMenuDistance",
                3f,
                new ConfigDescription(
                    "Distance of the title screen on the beach, in metres; it grows with distance, so it always looks as big.",
                    new AcceptableValueRange<float>(1.2f, 4f)
                )
            ),
            TitleReach = cfg.Bind(
                "UI",
                "TitleReach",
                4f,
                new ConfigDescription(
                    "Distance of the title menu's buttons from your eyes, in metres; bring them close to press with a fingertip.",
                    new AcceptableValueRange<float>(0.35f, 4f)
                )
            ),
            PauseOnDashboard = cfg.Bind(
                "UI",
                "PauseOnDashboard",
                true,
                "Open the pause menu when the SteamVR dashboard opens or you take the headset off."
            ),
            LoadingSpace = cfg.Bind(
                "UI.Loading",
                "LoadingSpace",
                true,
                "Show loading screens as a 3D space around you instead of a black screen."
            ),
        };
}
