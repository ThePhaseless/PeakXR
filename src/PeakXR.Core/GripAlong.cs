using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>How the first pass of a main-line walk is aimed (<see cref="GripAlong"/>).</summary>
public enum LineSeed
{
    /// <summary>The drawn box's diagonal across its two longest sides (<see cref="GripAlong.BoxDiagonal"/>). No entry
    /// seeds with it since the skewers took named lines; the walk still tries it when a seed misses.</summary>
    BoxDiagonal,

    /// <summary><c>Hand_R</c> to <c>Hand_L</c>: the checkpoint flag, whose bounds give no stick axis.</summary>
    Span,

    /// <summary>The bounds' long axis (<see cref="HoldSweep.StickAxis"/>).</summary>
    StickAxis,
}

/// <summary>One <see cref="GripAlong"/> table entry.</summary>
public readonly struct GripAlongEntry
{
    public GripAlongEntry(LineSeed seed, bool atPickup, bool secondAbove, GripSide? side = null)
    {
        Side = side ?? GripHands.Main;
        Seed = seed;
        AtPickup = atPickup;
        SecondAbove = secondAbove;
    }

    /// <summary>A named line: the stick measured on the drawn mesh, from <paramref name="low"/> along
    /// <paramref name="u"/> (normalised here) for <paramref name="length"/> metres, item frame at game size.</summary>
    public GripAlongEntry(
        bool atPickup,
        bool secondAbove,
        Vector3 low,
        Vector3 u,
        float length,
        GripSide? side = null
    )
    {
        Side = side ?? GripHands.Main;
        AtPickup = atPickup;
        SecondAbove = secondAbove;
        Named = true;
        Low = low;
        U = Vector3.Normalize(u);
        Length = length;
    }

    /// <summary>The chosen grip's hand option (<see cref="GripHands.Resolve"/>): <see cref="GripHands.Main"/> unless
    /// tagged.</summary>
    public GripSide Side { get; }

    /// <summary>How the walk's first pass is aimed.</summary>
    public LineSeed Seed { get; }

    /// <summary>Whether the main fist takes the line where the grabbing hand closed at pickup; every entry slides at a
    /// hand change.</summary>
    public bool AtPickup { get; }

    /// <summary>Whether the second hand may also take the stick above the main fist (a parasol's shaft toward the
    /// canopy).</summary>
    public bool SecondAbove { get; }

    /// <summary>The line is named (<see cref="Low"/>, <see cref="U"/>, <see cref="Length"/>), not walked: a skewer's
    /// convex hulls cover stick, twig and food alike, and a parasol's cover its folded canopy (#221). The drawn-surface
    /// table does not replace them (#261): Glizzy, Marshmallow and both parasols have no entry, and on
    /// Glizzy_CattailVariant's a seeded walk finds a line 20 degrees off this one (item-left-holds.md).</summary>
    public bool Named { get; }

    /// <summary>A named line's low end, item frame at game size.</summary>
    public Vector3 Low { get; }

    /// <summary>A named line's unit direction, low end to far end.</summary>
    public Vector3 U { get; }

    /// <summary>A named line's length from <see cref="Low"/>, metres.</summary>
    public float Length { get; }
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

    /// <summary>Half a fist's width along the stick, metres: a fist on a named line stays this far inside its ends.</summary>
    public const float FistHalfWidth = 0.04f;

    private static readonly Vector3 SkewerLow = new(-0.076f, -0.200f, 0.009f);
    private static readonly Vector3 SkewerU = new(0.379f, 0.925f, 0.027f);
    private static readonly Vector3 ParasolLow = new(0.002f, -0.093f, 0.068f);
    private static readonly Vector3 ParasolU = new(0.061f, 0.955f, -0.292f);

    private static readonly Dictionary<string, GripAlongEntry> Lines = new(StringComparer.Ordinal)
    {
        // The skewers share one stick (#221, tools/mesh on the drawn mesh): its vertices' long axis from its low end,
        // up to the food's lowest vertex along it (Glizzy 0.746, Marshmallow 0.672, Cattail 0.877 m). No knob: the stick
        // has no vertex between its end cap (0.006) and 0.19.
        ["Glizzy"] = new(true, false, SkewerLow, SkewerU, 0.746f),
        ["Glizzy_CattailVariant"] = new(true, false, SkewerLow, SkewerU, 0.877f),
        ["Marshmallow"] = new(true, false, SkewerLow, SkewerU, 0.672f),
        ["Flag_Plantable_Checkpoint"] = new(LineSeed.Span, false, false),
        // The handle only (#221, tools/mesh): the shaft's axis from its collar centre (0.013, 0.083, 0.014) to its tip
        // cap (0.099, 1.422, -0.395), from the handle's lower vertex ring 0.184 below the collar (the hook bends off
        // there) to the folded canopy's lowest vertex along it, 0.09 above. The shaft's own vertices' long axis,
        // (0.135, 0.948, -0.288), leans 4 degrees into the hook.
        ["Parasol"] = new(false, true, ParasolLow, ParasolU, 0.274f),
        ["Parasol_Roots Variant"] = new(false, true, ParasolLow, ParasolU, 0.274f),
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

    /// <summary>How far along a named <paramref name="line"/> from <paramref name="fist"/> (item frame) a fist may
    /// slide: [<paramref name="lo"/>, <paramref name="hi"/>], the segment less <see cref="FistHalfWidth"/> at each end,
    /// always holding 0, the default grip the game's hold keeps (a parasol's sits right under the canopy).</summary>
    public static void NamedRange(in GripAlongEntry line, Vector3 fist, out float lo, out float hi)
    {
        float at = Vector3.Dot(fist - line.Low, line.U);
        lo = MathF.Min(0f, FistHalfWidth - at);
        hi = MathF.Max(0f, line.Length - FistHalfWidth - at);
    }

    /// <summary>The forearm limit along a main line: never tighter than the default grip's own depth
    /// <paramref name="depth0"/>, a hold kept whatever the line does; a NaN depth (nothing to measure) keeps
    /// <paramref name="limit"/>.</summary>
    // A comparison, not MathF.Max, which returns the NaN.
    public static float LineLimit(float limit, float depth0) => depth0 > limit ? depth0 : limit;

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
