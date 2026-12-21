using BepInEx.Configuration;

namespace PeakXR.Interact.Tools;

/// <summary>Tool gesture settings, bound by <see cref="ToolsFeature"/>.</summary>
internal sealed class ToolsConfig
{
    private const string Section = "Interaction.Tools";

    public static ToolsConfig Instance { get; private set; } = new();

    private ConfigEntry<bool> twistScroll,
        pullRope,
        hammerSpikes,
        handSteerGlider;
    private ConfigEntry<float> twistStepDegrees;
    private ConfigEntry<int> hammerStrikes;

    public bool TwistScroll => twistScroll?.Value ?? true;
    public float TwistStepDegrees => twistStepDegrees?.Value ?? 30f;
    public bool PullRope => pullRope?.Value ?? true;
    public bool HammerSpikes => hammerSpikes?.Value ?? true;
    public int HammerStrikes => hammerStrikes?.Value ?? 3;
    public bool HandSteerGlider => handSteerGlider?.Value ?? true;

    public static void Bind(ConfigFile file)
    {
        Instance = new ToolsConfig
        {
            twistScroll = file.Bind(
                Section,
                "TwistScroll",
                true,
                new ConfigDescription(
                    "Twist your wrist like a knob to pay rope out of a spool or tilt a scout cannon's barrel."
                )
            ),
            twistStepDegrees = file.Bind(
                Section,
                "TwistStepDegrees",
                30f,
                new ConfigDescription(
                    "How far to twist your wrist for one scroll step.",
                    new AcceptableValueRange<float>(10f, 90f)
                )
            ),
            pullRope = file.Bind(
                Section,
                "PullRope",
                true,
                new ConfigDescription(
                    "Grip a held rope spool with your free hand and pull away to pay rope out, or push back to reel it in."
                )
            ),
            hammerSpikes = file.Bind(
                Section,
                "HammerSpikes",
                true,
                new ConfigDescription(
                    "While you hold use, strike a climbing spike's preview with a hand to drive it in sooner."
                )
            ),
            hammerStrikes = file.Bind(
                Section,
                "HammerStrikes",
                3,
                new ConfigDescription(
                    "How many strikes drive a climbing spike in.",
                    new AcceptableValueRange<int>(1, 8)
                )
            ),
            handSteerGlider = file.Bind(
                Section,
                "HandSteerGlider",
                true,
                new ConfigDescription(
                    "While gliding with both grips closed, you head where your spread arms face instead of your body."
                )
            ),
        };
    }
}
