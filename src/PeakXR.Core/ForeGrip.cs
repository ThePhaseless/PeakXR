using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>One <see cref="ForeGrip"/> table entry, metres along the item's +Z.</summary>
public readonly struct ForeGripEntry
{
    public ForeGripEntry(float aheadNear, float aheadFar, float muzzleZ, GripSide? side = null)
    {
        Side = side ?? GripHands.Second;
        AheadNear = aheadNear;
        AheadFar = aheadFar;
        MuzzleZ = muzzleZ;
    }

    /// <summary>The fore line's hand option, <see cref="GripHands.Second"/> unless tagged: only the
    /// <see cref="GripTake.None"/> gate, since the line is measured per hand.</summary>
    public GripSide Side { get; }

    /// <summary>Where the fore line starts, ahead of the main fist.</summary>
    public float AheadNear { get; }

    /// <summary>Where the fore line ends, ahead of the main fist.</summary>
    public float AheadFar { get; }

    /// <summary>The muzzle's z in the item frame; NaN when none is recorded (the drawn barrel's front stands in).</summary>
    public float MuzzleZ { get; }
}

/// <summary>
/// The span of a launcher's barrel ahead of the main fist where the support hand takes it, as people hold a rifle's
/// fore-end (docs/research/extra-grips.md). The game gives launchers one <c>Hand_L</c> point; this gives a line, kept
/// behind the muzzle. Launchers a future game version adds keep the game's point.
/// </summary>
public static class ForeGrip
{
    /// <summary>How far (metres) behind the muzzle the fore line stops.</summary>
    public const float MuzzleClear = 0.05f;

    // Muzzle z from each prefab's muzzle transform (HandAim.TryBarrel's notes); RopeShooterAnti has none recorded.
    private static readonly Dictionary<string, ForeGripEntry> Grips = new(StringComparer.Ordinal)
    {
        ["AntiZooka"] = new(0.25f, 0.60f, 0.46f),
        ["RescueHook"] = new(0.24f, 0.50f, 0.43f),
        ["RescueHook_Infinite"] = new(0.24f, 0.50f, 0.43f),
        ["RopeShooter"] = new(0.12f, 0.40f, 1.05f),
        ["RopeShooterAnti"] = new(0.12f, 0.40f, float.NaN),
        ["ChainShooter"] = new(0.18f, 0.48f, 0.54f),
        ["HealingDart Variant"] = new(0.16f, 0.71f, 0.81f),
    };

    /// <summary>Prefab names of the launchers in the table.</summary>
    public static IReadOnlyCollection<string> Items => Grips.Keys;

    /// <summary>The entry for the launcher named <paramref name="name"/> (an instance or prefab name).</summary>
    public static bool TryGet(string name, out ForeGripEntry grip)
    {
        grip = default;
        var key = ItemFront.Key(name);
        return key != null && Grips.TryGetValue(key, out grip);
    }

    /// <summary>
    /// The fore line's z range [<paramref name="lo"/>, <paramref name="hi"/>]: the ahead span from the main fist at
    /// <paramref name="fistZ"/>, moved back by the barrel's <paramref name="slide"/>, stopped
    /// <see cref="MuzzleClear"/> short of the muzzle (a NaN <paramref name="muzzleZ"/> uses <paramref name="barrelHi"/>),
    /// and clipped to the drawn barrel [<paramref name="barrelLo"/>, <paramref name="barrelHi"/>]. False when what is
    /// left is shorter than <see cref="TwoHandPose.LineMinLength"/>.
    /// </summary>
    public static bool Range(
        float fistZ,
        float slide,
        float aheadNear,
        float aheadFar,
        float muzzleZ,
        float barrelLo,
        float barrelHi,
        out float lo,
        out float hi
    )
    {
        float start = fistZ - slide;
        float cap = float.IsNaN(muzzleZ) ? barrelHi : muzzleZ - MuzzleClear;
        // Min/Max, not Math.Clamp, which throws on an inverted barrel.
        lo = MathF.Min(MathF.Max(start + aheadNear, barrelLo), barrelHi);
        hi = MathF.Max(MathF.Min(MathF.Min(start + aheadFar, cap), barrelHi), barrelLo);
        return hi - lo >= TwoHandPose.LineMinLength;
    }
}
