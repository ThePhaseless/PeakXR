using BepInEx.Configuration;
using PeakXR.Framework;

namespace PeakXR.UI.Lobby;

/// <summary>Config entries for the airport kiosks: the boarding pass as a card in the free hand, where the pass and
/// run options dock, and the in-world note shown by the invite kiosk.</summary>
internal sealed class UILobbySettings
{
    private const string Section = "UI.Lobby";

    public ConfigEntry<bool> PassInHand;
    public ConfigEntry<float> CardWidth;
    public ConfigEntry<bool> DockAtKiosk;
    public ConfigEntry<float> PassWidth;
    public ConfigEntry<float> OptionsWidth;
    public ConfigEntry<float> MaxDistance;
    public ConfigEntry<bool> InviteNote;

    public static UILobbySettings Bind(ConfigFile cfg)
    {
        string seconds = ConfigMigration.Removed(cfg, Section, "InviteNoteSeconds");
        // BepInEx saves the float as "8"; a differing text means the player had tuned it.
        if (seconds != null && seconds != "8")
            Plugin.Log.LogInfo("[config] UI.Lobby.InviteNoteSeconds is removed: PeakXR uses 8");
        return new()
        {
            PassInHand = cfg.Bind(
                Section,
                "PassInHand",
                true,
                "Hold the boarding pass as a card in your free hand and board by putting it on the kiosk's card pad."
            ),
            CardWidth = cfg.Bind(
                Section,
                "CardWidth",
                Core.BoardingCard.DefaultWidth,
                new ConfigDescription(
                    "Width of the boarding pass card in your hand, in metres; a narrow card gets hard to read.",
                    new AcceptableValueRange<float>(0.25f, 0.5f)
                )
            ),
            DockAtKiosk = cfg.Bind(
                Section,
                "DockAtKiosk",
                true,
                "Show the run options, and the boarding pass when it is not in your hand, at the kiosk that opened them."
            ),
            PassWidth = cfg.Bind(
                Section,
                "PassWidth",
                0.9f,
                new ConfigDescription(
                    "Width of the boarding pass panel at the kiosk, in metres.",
                    new AcceptableValueRange<float>(0.5f, 1.6f)
                )
            ),
            OptionsWidth = cfg.Bind(
                Section,
                "OptionsWidth",
                1.1f,
                new ConfigDescription(
                    "Width of the custom run options panel at the kiosk, in metres.",
                    new AcceptableValueRange<float>(0.6f, 1.8f)
                )
            ),
            MaxDistance = cfg.Bind(
                Section,
                "MaxDistance",
                1.3f,
                new ConfigDescription(
                    "Farthest a kiosk panel floats from your eyes, in metres; farther kiosks bring the panel toward you.",
                    new AcceptableValueRange<float>(0.7f, 2.5f)
                )
            ),
            InviteNote = cfg.Bind(
                Section,
                "InviteNote",
                true,
                "With hint text on, show a note at the invite kiosk, as Steam's invite dialog may open only on the desktop."
            ),
        };
    }
}
