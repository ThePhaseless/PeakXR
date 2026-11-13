using PeakXR.Core;
using PeakXR.UI.World;

namespace PeakXR.UI.Common;

/// <summary>Short UI ticks (menus, wheels, keyboard, hand widgets, guide). They go through <see cref="Interact.Haptics"/>,
/// which works whether or not the interaction feature installed, so they follow the same mute
/// (<c>Interaction.Haptics</c>, decision D9), the same strength slider and the same per-hand priority as every other
/// vibration, plus their own switch <c>UI.TickHaptics</c>. Does nothing without impulse support and never throws.
/// Without ui.world, which binds <c>UI.TickHaptics</c>, the ticks stay on.</summary>
internal static class UIHaptics
{
    /// <summary>Plays <paramref name="pulse"/> (a <see cref="HapticVocabulary"/> TICK or THUNK, felt) at Cue unless
    /// <c>UI.TickHaptics</c> is off.</summary>
    public static void Play(bool left, HapticPulse pulse)
    {
        if (UIWorldFeature.Settings?.TickHaptics?.Value ?? true)
            Interact.Haptics.Play(left, pulse);
    }
}
