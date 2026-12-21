using BepInEx.Configuration;

namespace PeakXR.Interact.Lights;

/// <summary>Hand-held light settings, bound by <see cref="HandLightsFeature"/>.</summary>
internal sealed class LightsConfig
{
    public static LightsConfig Instance { get; private set; } = new();

    private ConfigEntry<bool> strikeToLight,
        pullToLight,
        heldLightShadows;
    private ConfigEntry<float> strikeSpeed;

    public bool StrikeToLight => strikeToLight?.Value ?? true;
    public bool PullToLight => pullToLight?.Value ?? true;
    public float StrikeSpeed => strikeSpeed?.Value ?? 1.5f;
    public bool HeldLightShadows => heldLightShadows?.Value ?? false;

    public static void Bind(ConfigFile file)
    {
        const string s = "Interaction.Lights";
        Instance = new LightsConfig
        {
            strikeToLight = file.Bind(
                s,
                "StrikeToLight",
                true,
                "Swipe your free hand fast over a held flare to strike it, or over a candle's wick to light or snuff it."
            ),
            pullToLight = file.Bind(
                s,
                "PullToLight",
                true,
                "Close your free hand on an end of a held flare and pull it away to light it, like pulling off a cap."
            ),
            strikeSpeed = file.Bind(
                s,
                "StrikeSpeed",
                1.5f,
                new ConfigDescription(
                    "How fast your free hand must move for a strike to count.",
                    new AcceptableValueRange<float>(0.5f, 4f)
                )
            ),
            heldLightShadows = file.Bind(
                s,
                "HeldLightShadows",
                false,
                "The light in your hand casts shadows, big moving ones of your own arm too, at some GPU cost."
            ),
        };
    }
}
