using System;
using System.Collections.Generic;

namespace PeakXR.Core;

/// <summary>
/// Layout maths for the VR tab in a headset: the settings rows in one column about <see cref="ColumnDegrees"/> wide at
/// the distance the menu stands, scrolled vertically, and the category rail as its own small panel beside it, turned
/// toward the eye. Sizes are in the settings window's local units, converted with its metres per unit.
/// </summary>
public static class VRTabColumn
{
    /// <summary>Width of the row column as seen from the eye.</summary>
    public const float ColumnDegrees = 30f;

    /// <summary>Widest the VR tab may look (the self-test's bound).</summary>
    public const float MaxColumnDegrees = 35f;

    /// <summary>How far the rail turns toward the eye about its edge next to the column.</summary>
    public const float RailDegrees = 18f;

    /// <summary>Farthest off the view, sideways, a setting's preview card may reach: run 4's card beside the right
    /// edge of a menu turned off the view ran out of the frame. At 40 deg the card keeps about 0.15 of the nearer eye's
    /// half-width inside it (b54), so a head turned 10 deg further away carries its far edge out of that eye: the card
    /// stays with the menu, as the menu's own edges do.</summary>
    public const float CardComfortDegrees = 40f;

    /// <summary>Whether a preview card goes on the panel's right: yes when the whole card (<paramref name="full"/>
    /// metres) fits in the room right of it (<see cref="CardRoom(System.Numerics.Vector3, System.Numerics.Vector3,
    /// System.Numerics.Vector3, System.Numerics.Vector3, System.Numerics.Vector3)"/>), else on the side with more
    /// room, the right on a tie.</summary>
    public static bool CardSide(float roomRight, float roomLeft, float full) =>
        roomRight >= full || roomRight >= roomLeft;

    /// <summary>The room a card has from both where the head looks (<paramref name="forward"/>) and where the menu
    /// stands (<paramref name="home"/>): the lesser, so a card picked with the head turned toward it still ends inside
    /// <see cref="CardComfortDegrees"/> once the head is back on the menu (#316 b54: 0.04 past the right eye).</summary>
    public static float CardRoom(
        System.Numerics.Vector3 eye,
        System.Numerics.Vector3 forward,
        System.Numerics.Vector3 home,
        System.Numerics.Vector3 inner,
        System.Numerics.Vector3 outward
    ) => MathF.Min(CardRoom(eye, forward, inner, outward), CardRoom(eye, home, inner, outward));

    /// <summary>The room a card has whose inner edge runs from <paramref name="below"/> to <paramref name="above"/>
    /// metres along the menu's <paramref name="up"/>: the lesser of its two ends. The menu leans back, so the card's
    /// bottom sits nearer the eye than its row's line; fitted on that line, b55's card reached 44.4 deg there.</summary>
    public static float CardRoom(
        System.Numerics.Vector3 eye,
        System.Numerics.Vector3 forward,
        System.Numerics.Vector3 home,
        System.Numerics.Vector3 inner,
        System.Numerics.Vector3 outward,
        System.Numerics.Vector3 up,
        float below,
        float above
    ) =>
        MathF.Min(
            CardRoom(eye, forward, home, inner + up * below, outward),
            CardRoom(eye, forward, home, inner + up * above, outward)
        );

    /// <summary>Metres a preview card may run from its inner edge <paramref name="inner"/> along
    /// <paramref name="outward"/> before its far edge passes <see cref="CardComfortDegrees"/> of yaw from
    /// <paramref name="forward"/>: 0 when the inner edge is already past it, infinite when the card never gets there.
    /// A fixed-width card beside the rail and column ran to about 51 deg, past the left eye's view (#316 b52).</summary>
    public static float CardRoom(
        System.Numerics.Vector3 eye,
        System.Numerics.Vector3 forward,
        System.Numerics.Vector3 inner,
        System.Numerics.Vector3 outward
    )
    {
        var p = inner - eye;
        float ahead = MathF.Atan2(forward.X, forward.Z);
        float side =
            MathF.IEEERemainder(MathF.Atan2(outward.X, outward.Z) - ahead, 2f * MathF.PI) < 0f
                ? -1f
                : 1f;
        float limit = CardComfortDegrees * UnityQuat.Deg2Rad;
        if (side * MathF.IEEERemainder(MathF.Atan2(p.X, p.Z) - ahead, 2f * MathF.PI) >= limit)
            return 0f;
        // Where the card's line meets the ray at the comfort yaw, in the horizontal plane.
        float a = ahead + side * limit;
        float dx = MathF.Sin(a),
            dz = MathF.Cos(a);
        float across = outward.X * dz - outward.Z * dx;
        float t = MathF.Abs(across) < 1e-6f ? -1f : -(p.X * dz - p.Z * dx) / across;
        return t < 0f || (p.X + t * outward.X) * dx + (p.Z + t * outward.Z) * dz <= 0f
            ? float.PositiveInfinity
            : t;
    }

    /// <summary>The highest a preview card spanning <paramref name="left"/>..<paramref name="right"/> may reach in the
    /// menu's plane: <paramref name="gap"/> under the lowest header item above it (each its span across, bottom and
    /// top), counting only items that rise above the rows' area top <paramref name="areaTop"/>; infinite with none.
    /// Each side its own: Back and the title held b54's right card 84 units under the tab row it had to clear.</summary>
    public static float CardCeiling(
        float areaTop,
        IReadOnlyList<(float Left, float Right, float Bottom, float Top)> header,
        float left,
        float right,
        float gap
    )
    {
        float ceiling = float.PositiveInfinity;
        foreach (var item in header)
            if (item.Top > areaTop && item.Left < right && item.Right > left)
                ceiling = MathF.Min(ceiling, item.Bottom - gap);
        return ceiling;
    }

    /// <summary>A preview card's centre height: level with its row's centre <paramref name="rowCentre"/>, lowered
    /// until its top (<paramref name="reach"/> above the centre) is under <paramref name="ceiling"/>.</summary>
    public static float CardCentre(float rowCentre, float reach, float ceiling) =>
        MathF.Min(rowCentre, ceiling - reach);

    /// <summary>Local units spanning <paramref name="degrees"/> at <paramref name="distance"/> metres, for a panel of
    /// <paramref name="metersPerUnit"/>.</summary>
    public static float Width(float degrees, float distance, float metersPerUnit) =>
        2f
        * distance
        * MathF.Tan(degrees * 0.5f * UnityQuat.Deg2Rad)
        / MathF.Max(metersPerUnit, 1e-6f);

    /// <summary>Scale for a panel whose smallest text is <paramref name="fontUnits"/> tall, so it meets
    /// <see cref="ReadableText.MinDegrees"/> at <paramref name="distance"/>; never below 1, at most 4.</summary>
    public static float TextScale(float fontUnits, float distance, float metersPerUnit) =>
        ReadableText.Grow(fontUnits * metersPerUnit, distance, 4f);

    /// <summary>Distance from the eye to the corner of a panel <paramref name="width"/> by <paramref name="height"/>
    /// metres centred <paramref name="distance"/> ahead: the farthest text on it, so a panel scaled for this distance
    /// meets the floor all over (VR run 56: the far end of a tall rail read 1.09 deg).</summary>
    public static float FarDistance(float distance, float width, float height) =>
        MathF.Sqrt(distance * distance + 0.25f * (width * width + height * height));

    /// <summary>Yaw of the rail about the edge it shares with the column. The window's forward points away from the
    /// eye, so a rail on the left turns by a negative yaw to bring its outer edge closer.</summary>
    public static float RailYaw(bool left) => left ? -RailDegrees : RailDegrees;

    /// <summary>A scroll offset (down from the top of the rows) kept between the first and the last row.</summary>
    public static float ClampScroll(float offset, float content, float viewport) =>
        Math.Clamp(offset, 0f, MathF.Max(0f, content - viewport));

    /// <summary>A row spanning <paramref name="top"/>..<paramref name="bottom"/> (down from the top of the rows) lies
    /// wholly inside the viewport at <paramref name="scroll"/>.</summary>
    public static bool Shows(float top, float bottom, float scroll, float viewport) =>
        top >= scroll - 0.5f && bottom <= scroll + viewport + 0.5f;
}
