using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>How the first pass of a main-line walk is aimed (<see cref="GripAlong"/>).</summary>
public enum LineSeed
{
    /// <summary>The drawn box's diagonal across its two longest sides (<see cref="GripAlong.BoxDiagonal"/>): a skewer
    /// lies diagonally in its box, low end to food.</summary>
    BoxDiagonal,

    /// <summary><c>Hand_R</c> to <c>Hand_L</c>: the checkpoint flag, whose bounds give no stick axis.</summary>
    Span,

    /// <summary>The bounds' long axis (<see cref="HoldSweep.StickAxis"/>).</summary>
    StickAxis,
}

/// <summary>One <see cref="GripAlong"/> table entry.</summary>
public readonly struct GripAlongEntry
{
    public GripAlongEntry(LineSeed seed, bool atPickup, bool secondAbove)
    {
        Seed = seed;
        AtPickup = atPickup;
        SecondAbove = secondAbove;
    }

    /// <summary>How the walk's first pass is aimed.</summary>
    public LineSeed Seed { get; }

    /// <summary>Whether the main fist takes the line where the grabbing hand closed at pickup; every entry slides at a
    /// hand change.</summary>
    public bool AtPickup { get; }

    /// <summary>Whether the second hand may also take the stick above the main fist (a parasol's shaft toward the
    /// canopy).</summary>
    public bool SecondAbove { get; }
}

/// <summary>
/// Stick items whose main fist may sit anywhere along a line (docs/research/extra-grips.md, candidates 4, 8 and 9): a
/// skewer choked up below its food, a flag or torch kept where the new hand closed at a hand change. The choice travels
/// as centimetres from the default grip in one signed byte, so holder and peers agree to the centimetre within the range
/// both measure (each clamps to its own fit's guarded range). Items a future game version adds keep the game's grip.
/// </summary>
public static class GripAlong
{
    /// <summary>Metres per wire step.</summary>
    public const float WireStep = 0.01f;

    private static readonly Dictionary<string, GripAlongEntry> Lines = new(StringComparer.Ordinal)
    {
        ["Glizzy"] = new(LineSeed.BoxDiagonal, true, false),
        ["Glizzy_CattailVariant"] = new(LineSeed.BoxDiagonal, true, false),
        ["Marshmallow"] = new(LineSeed.BoxDiagonal, true, false),
        ["Flag_Plantable_Checkpoint"] = new(LineSeed.Span, false, false),
        ["Parasol"] = new(LineSeed.StickAxis, false, true),
        ["Parasol_Roots Variant"] = new(LineSeed.StickAxis, false, true),
        ["Torch"] = new(LineSeed.StickAxis, false, false),
        ["FireWood"] = new(LineSeed.StickAxis, false, false),
    };

    /// <summary>Prefab names of the items in the table.</summary>
    public static IReadOnlyCollection<string> Items => Lines.Keys;

    /// <summary>The entry for the item named <paramref name="name"/> (an instance or prefab name).</summary>
    public static bool TryGet(string name, out GripAlongEntry line)
    {
        line = default;
        var key = ItemFront.Key(name);
        return key != null && Lines.TryGetValue(key, out line);
    }

    /// <summary>How far along unit <paramref name="u"/> from the default grip <paramref name="g"/> the point
    /// <paramref name="point"/> lies, kept in [<paramref name="lo"/>, <paramref name="hi"/>].</summary>
    // Min/Max, not Math.Clamp, which throws on an inverted range.
    public static float Along(Vector3 point, Vector3 g, Vector3 u, float lo, float hi) =>
        MathF.Min(MathF.Max(Vector3.Dot(point - g, u), lo), hi);

    /// <summary>Metres along the line as wire centimetres, saturating; NaN is the default grip (0).</summary>
    public static sbyte ToWire(float metres) =>
        float.IsNaN(metres)
            ? (sbyte)0
            : (sbyte)Math.Clamp(MathF.Round(metres / WireStep), sbyte.MinValue, sbyte.MaxValue);

    /// <summary>Wire centimetres as metres along the line.</summary>
    public static float FromWire(sbyte cm) => cm * WireStep;

    /// <summary>
    /// Where along the stick [<paramref name="lo"/>, <paramref name="hi"/>] the second hand closing at
    /// <paramref name="handT"/> holds: the nearest point at least <paramref name="clear"/> from the main fist at
    /// <paramref name="mainT"/>, on the hand's side of it (a hand level with the fist counts as above). NaN when that
    /// side has no room.
    /// </summary>
    public static float SecondOnStick(float handT, float lo, float hi, float mainT, float clear)
    {
        float from = handT >= mainT ? MathF.Max(lo, mainT + clear) : lo;
        float to = handT >= mainT ? hi : MathF.Min(hi, mainT - clear);
        return from <= to ? MathF.Min(MathF.Max(handT, from), to) : float.NaN;
    }

    /// <summary>The second walk pass's direction: from the first pass's low seated end to its high one, so the walk
    /// follows the stick rather than its seed. Zero when the seats are closer than
    /// <see cref="TwoHandPose.LineMinLength"/> (keep the seed).</summary>
    public static Vector3 ReAim(Vector3 seatLo, Vector3 seatHi)
    {
        var d = seatHi - seatLo;
        float len = d.Length();
        return len >= TwoHandPose.LineMinLength ? d / len : Vector3.Zero;
    }

    /// <summary>The unit diagonal across the two longest sides of a box of <paramref name="size"/> that runs nearest
    /// <paramref name="toward"/> (the stick's lean, low end to food), signed toward it; zero for a zero hint.</summary>
    public static Vector3 BoxDiagonal(Vector3 size, Vector3 toward)
    {
        var s = Vector3.Abs(size);
        // Drop the shortest side: the stick lies across the other two.
        var keep =
            s.X <= s.Y && s.X <= s.Z ? new Vector3(0f, 1f, 1f)
            : s.Y <= s.Z ? new Vector3(1f, 0f, 1f)
            : new Vector3(1f, 1f, 0f);
        var d = s * keep;
        // The other diagonal flips the second kept side's sign.
        var flip = keep.Z == 0f ? new Vector3(1f, -1f, 1f) : new Vector3(1f, 1f, -1f);
        var e = d * flip;
        var pick = MathF.Abs(Vector3.Dot(d, toward)) >= MathF.Abs(Vector3.Dot(e, toward)) ? d : e;
        float sign = MathF.Sign(Vector3.Dot(pick, toward));
        return sign == 0f || pick.LengthSquared() < 1e-12f
            ? Vector3.Zero
            : sign * Vector3.Normalize(pick);
    }

    /// <summary><paramref name="v"/> in cells of <paramref name="step"/> metres, rounded per axis: a key that one
    /// grip pose keeps under small numeric drift.</summary>
    public static (int, int, int) Cell(Vector3 v, float step) =>
        ((int)MathF.Round(v.X / step), (int)MathF.Round(v.Y / step), (int)MathF.Round(v.Z / step));
}
