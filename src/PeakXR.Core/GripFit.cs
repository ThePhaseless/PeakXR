using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// Moves a held item's grip toward the fist on the few items whose game grip is clearly wrong: the game holds them a
/// hand's width off or with the fingers pointing away (docs/research/hold-points.md, "Top suspected problems" 4-9).
/// The table names items only; the shift itself is measured at runtime on the item's drawn surface (the table;
/// colliders when the item has no matching entry), so a future game
/// version that fixes a grip gets no move. The rotation stays the game's.
/// </summary>
public static class GripFit
{
    /// <summary>The fist gap a close-in shift aims for, metres.</summary>
    public const float CloseInGap = 0.03f;

    /// <summary>The wrist keeps at least this gap to the drawn surface (or its game gap, if smaller), metres.</summary>
    public const float WristClear = 0.005f;

    /// <summary>How much deeper than the game's hold the right forearm may sit after a shift, metres.</summary>
    public const float ForearmGrace = 0.005f;

    /// <summary>The forearm depth a close-in shift may reach, metres: the game hold's own (<paramref name="gameDepth"/>)
    /// plus <see cref="ForearmGrace"/>, and at least the item's surface (0). A forearm the game holds clear may come up
    /// to the item: capped at its own depth plus the grace, ScoutsHonor's (0.062 m clear) stopped the shift at 0.005 m
    /// (vr.504). NaN (unmeasured) refuses nothing.</summary>
    public static float ForearmCap(float gameDepth) =>
        float.IsNaN(gameDepth) ? float.NaN : Math.Max(gameDepth + ForearmGrace, 0f);

    /// <summary>A fist this little past <see cref="CloseInGap"/> is left where the game put it, metres.</summary>
    private const float MinExcess = 0.02f;

    private const int CoarseSteps = 8;
    private const int Bisections = 6;

    private static readonly HashSet<string> Items = new(StringComparer.Ordinal)
    {
        "ScoutsHonor", // fist 0.179: held a hand's width off the medal
        "ScoutmasterSoul", // fist 0.119: fingers point away, the hand rests on it
        "Stone", // fist 0.092: fingers point away, the fist 5 cm farther off than the wrist
        "ClimbingChalk", // fist 0.142: fingers point away from the bag
        // The round pawns take GripMove's neck grip, which wins over close-in; they stay here for the second grip
        // and for the fit the forearm guard falls back to when it drops the move.
        "C_Pawn B", // fist 0.124: held off, the hand resting on the piece's side
        "C_Pawn W", // fist 0.124: same as C_Pawn B
        "C_Pawn_m Variant", // fist 0.124: same as C_Pawn B
        "C_Knight", // fist 0.124 (mesh 0.122): same as C_Pawn B
        "ScoutCookies_Vanilla", // fist 0.126: its Hand_R sits 0.045 m farther out than ScoutCookies' on the same mesh
    };

    /// <summary>Prefab names of the items that get a close-in shift.</summary>
    public static IReadOnlyCollection<string> CloseInItems => Items;

    /// <summary>Whether the item named <paramref name="name"/> (an instance or prefab name) gets a close-in shift.</summary>
    public static bool CloseIn(string name)
    {
        var key = ItemFront.Key(name);
        return key != null && Items.Contains(key);
    }

    /// <summary>
    /// How far to move a grip along the direction from the fist to the nearest point of the drawn surface: the largest <c>s</c> in
    /// [0, <paramref name="fistGap"/> - <see cref="CloseInGap"/>] that <paramref name="allowed"/> accepts, found by an
    /// <see cref="CoarseSteps"/>-step scan from 0 and <see cref="Bisections"/> bisections after the first refused
    /// step. Zero when the fist is already within <see cref="CloseInGap"/> + 0.02 of the item. Runs once per equip.
    /// </summary>
    /// <param name="fistGap">The game grip's fist gap to the drawn surface, metres.</param>
    /// <param name="allowed">Whether a shift of <c>s</c> keeps the wrist and forearm clear.</param>
    public static float CloseInShift(float fistGap, Func<float, bool> allowed)
    {
        if (allowed == null)
            throw new ArgumentNullException(nameof(allowed));
        // Negated so a NaN gap also means no move.
        if (!(fistGap > CloseInGap + MinExcess))
            return 0f;
        var max = fistGap - CloseInGap;
        var lo = 0f;
        for (var i = 1; i <= CoarseSteps; i++)
        {
            var s = max * i / CoarseSteps;
            if (!allowed(s))
            {
                var hi = s;
                for (var j = 0; j < Bisections; j++)
                {
                    var mid = (lo + hi) * 0.5f;
                    if (allowed(mid))
                        lo = mid;
                    else
                        hi = mid;
                }
                return lo;
            }
            lo = s;
        }
        return lo;
    }
}
