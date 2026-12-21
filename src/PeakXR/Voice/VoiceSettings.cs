using BepInEx.Configuration;
using PeakXR.Core;

namespace PeakXR.Voice;

/// <summary>Config entries for VR voice chat. Read live every frame, so changes apply at once.</summary>
internal sealed class VoiceSettings
{
    public ConfigEntry<bool> HandToMouthTalk;
    public ConfigEntry<bool> PalmMute;
    public ConfigEntry<string> PushToTalkButton;
    public ConfigEntry<bool> PreferHeadsetMic;
    public ConfigEntry<bool> SpeakingIcons;
    public ConfigEntry<float> SpeakingIconRange;
    public ConfigEntry<float> SpeakingIconSize;

    public static VoiceSettings Bind(ConfigFile cfg)
    {
        const string section = "Voice";
        return new VoiceSettings
        {
            HandToMouthTalk = cfg.Bind(
                section,
                "HandToMouthTalk",
                // The main way to talk (D4): it needs no button, and every button already has a job.
                true,
                "Hold a free hand at your mouth like a walkie-talkie to talk, when the game's mic mode is push to talk."
            ),
            PalmMute = cfg.Bind(
                section,
                "PalmMute",
                true,
                "Cover your mouth with a flat, open palm to mute your microphone."
            ),
            PushToTalkButton = cfg.Bind(
                section,
                "PushToTalkButton",
                "None",
                new ConfigDescription(
                    "A button that works as the game's push-to-talk key while held; it gives up its own job.",
                    new AcceptableValueList<string>(ButtonName.All)
                )
            ),
            PreferHeadsetMic = cfg.Bind(
                section,
                "PreferHeadsetMic",
                true,
                "In VR, uses your headset microphone unless you picked a microphone in the game yourself."
            ),
            SpeakingIcons = cfg.Bind(
                section,
                "SpeakingIcons",
                true,
                "Shows a small speaking icon above other players while they talk."
            ),
            SpeakingIconRange = cfg.Bind(
                section,
                "SpeakingIconRange",
                40f,
                new ConfigDescription(
                    "How far away a talking player still shows a speaking icon.",
                    new AcceptableValueRange<float>(5f, 200f)
                )
            ),
            SpeakingIconSize = cfg.Bind(
                section,
                "SpeakingIconSize",
                1.5f,
                new ConfigDescription(
                    "How big a speaking icon looks, the same at any distance.",
                    new AcceptableValueRange<float>(0.5f, 5f)
                )
            ),
        };
    }
}
