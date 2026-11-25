using System;

namespace PeakXR.Core;

/// <summary>
/// The petrify an item use would add, and whether it would turn you to stone. A use that takes petrify to 100 kills
/// after a 5 s ramp (Character.cs:1078-1096), yet the game refuses an amulet only once petrify is already 100
/// (Peak/AmuletBase.cs:27-34), so the VR guard has to see the crossing coming (#223).
/// </summary>
public static class PetrifyCost
{
    /// <summary>Petrify at which you turn to stone (CharacterData.cs:373).</summary>
    public const int Full = 100;

    /// <summary>True when a use costing <paramref name="cost"/> takes petrify from below <see cref="Full"/> to it.
    /// At <see cref="Full"/> already the game's own refusal is in charge.</summary>
    public static bool Kills(int current, int cost) =>
        cost > 0 && current < Full && current + cost >= Full;

    /// <summary>Petrify points <c>AddStatus(Petrify, amount)</c> adds: the floor of a hundredth, nothing when that is
    /// not positive (CharacterAfflictions.cs:761-768).</summary>
    public static int FromStatus(float amount)
    {
        int n = (int)MathF.Floor(amount * 100f);
        return n > 0 ? n : 0;
    }

    /// <summary>The healing gem's cost to its feeder: potential heal times ratio, clamped like <c>Mathf.Clamp</c>
    /// (min wins when min &gt; max; <c>Math.Clamp</c> would throw) (Peak/Action_HealingGem.cs:34-39).</summary>
    public static int HealingGem(float potentialHeal, float ratio, float min, float max)
    {
        float v = potentialHeal * ratio;
        if (v < min)
            v = min;
        else if (v > max)
            v = max;
        return FromStatus(v);
    }

    /// <summary>The clone amulet's cost: nothing unless the target can be cloned, more for a mystical one
    /// (Peak/Action_CloneSelectedItem.cs:33-40).</summary>
    public static int Clone(bool cloneable, bool mystical, int petrify, int petrifyMystical) =>
        !cloneable ? 0
        : mystical ? petrifyMystical
        : petrify;
}
