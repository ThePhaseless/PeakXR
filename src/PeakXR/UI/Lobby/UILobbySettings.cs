using BepInEx.Configuration;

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
    public ConfigEntry<float> InviteNoteSeconds;

    public static UILobbySettings Bind(ConfigFile cfg) =>
        new()
        {
            PassInHand = cfg.Bind(
                Section,
                "PassInHand",
                true,
                "Hold the boarding pass in your free hand as a card; put it on the kiosk's card pad to board. The Start button on it still works with the laser or a fingertip. Off, with both hands full, or with your fixed laser hand the only free one: the pass shows at the kiosk (DockAtKiosk)."
            ),
            CardWidth = cfg.Bind(
                Section,
                "CardWidth",
                Core.BoardingCard.DefaultWidth,
                new ConfigDescription(
                    "Width of the boarding pass card in your hand, in metres. Below 0.34 its small text drops under the readable size at arm's length.",
                    new AcceptableValueRange<float>(0.25f, 0.5f)
                )
            ),
            DockAtKiosk = cfg.Bind(
                Section,
                "DockAtKiosk",
                true,
                "Show the custom run options, and the boarding pass when it is not in your hand (PassInHand off or no free hand), at the check-in kiosk that opened them. Off: in front of your head like other menus."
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
                    "Farthest a kiosk panel floats from your eyes, in metres. Farther kiosks bring the panel toward you.",
                    new AcceptableValueRange<float>(0.7f, 2.5f)
                )
            ),
            InviteNote = cfg.Bind(
                Section,
                "InviteNote",
                true,
                "With UI.ActionHintText on, also show a written note at the invite kiosk after a press: the Steam invite dialog opens on the desktop overlay, which may not appear in the headset. The press always gets a cue: a notice when the dialog opened, the Blocked refusal when not in a Steam lobby."
            ),
            InviteNoteSeconds = cfg.Bind(
                Section,
                "InviteNoteSeconds",
                8f,
                new ConfigDescription(
                    "How long the invite kiosk note stays up, in seconds.",
                    new AcceptableValueRange<float>(2f, 30f)
                )
            ),
        };
}
