using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The pocket panel's rows in its own plane (#257): one row per pocket, top-down, plus a padding band above and below.
/// A row's height (<c>scale</c>, metres) comes from the angle the panel must span at the eye, so it reads the same at
/// the hand and at a pack 2 m away. Panel local +X is right, +Y up, +Z away from the eye (as <see cref="BookPose"/>).
/// </summary>
public static class PackPanelLayout
{
    /// <summary>The backpack wheel the panel replaced, degrees across: <c>UI.Wheels.WheelSize</c>'s default 0.3 m
    /// diameter at <see cref="WheelPlane.HandDistance"/>, drawn <see cref="WheelPlane.ViewDrawScale"/> larger at
    /// <see cref="WheelPlane.ViewDistance"/> (0.5 m at 0.75 m): 2 atan(1/3). The panel is never narrower, so it reads
    /// at least as large as the wheel did (the 2-degree rows it first had made it a 14-degree plate).</summary>
    public const float WheelDegrees = 36.87f;

    /// <summary>The name text's em height as a part of a row: about 2.7 degrees at the wheel's width, over
    /// <see cref="ReadableText.PromptDegrees"/> even at the panel's corners, leaving room for about 17 letters.</summary>
    public const float EmFraction = 0.5f;

    /// <summary>Panel width in rows: the icon, the name and the uses ring.</summary>
    public const float WidthRows = 7f;

    /// <summary>The padding band above the first row and below the last, in rows.</summary>
    public const float PadRows = 0.25f;

    /// <summary>A kept row holds this far (in rows) past its edges, so a laser on the line between two rows does not
    /// flip the pick each frame.</summary>
    public const float KeepMargin = 0.1f;

    /// <summary>A row's height in metres seen from <paramref name="distance"/>: the panel spans
    /// <see cref="WheelDegrees"/> and its text at least <see cref="ReadableText.PromptDegrees"/>, all grown with
    /// <c>UI.TextScale</c>.</summary>
    public static float RowHeight(float distance, float textScale)
    {
        float across = SpatialMath.SpanMeters(distance, WheelDegrees) / WidthRows;
        float em = SpatialMath.SpanMeters(distance, ReadableText.PromptDegrees) / EmFraction;
        return MathF.Max(across, em) * ReadableText.Scale(textScale);
    }

    /// <summary>Width and height in metres of a panel of <paramref name="rows"/> rows each <paramref name="scale"/> tall.</summary>
    public static Vector2 Size(int rows, float scale) =>
        new(WidthRows * scale, (rows + 2f * PadRows) * scale);

    /// <summary>A row's centre in the panel plane; row 0 is the top.</summary>
    public static Vector2 RowCentre(int row, int rows, float scale) =>
        new(0f, ((rows - 1) * 0.5f - row) * scale);

    /// <summary>The row the ray points at, or -1. <paramref name="hit"/> is whether it crosses the panel at all
    /// (padding included) in front of <paramref name="origin"/>, at <paramref name="distance"/> along it.
    /// <paramref name="keep"/> (last frame's row, -1 none) holds within <see cref="KeepMargin"/> of its edges.</summary>
    public static int Pick(
        Vector3 origin,
        Vector3 dir,
        Vector3 centre,
        Quaternion rotation,
        int rows,
        float scale,
        int keep,
        out bool hit,
        out float distance
    )
    {
        hit = false;
        distance = 0f;
        var inverse = Quaternion.Inverse(rotation);
        var o = UnityQuat.Rotate(inverse, origin - centre);
        var d = UnityQuat.Rotate(inverse, dir);
        if (MathF.Abs(d.Z) < 1e-6f || rows <= 0 || scale <= 0f)
            return -1;
        float t = -o.Z / d.Z;
        if (t <= 0f)
            return -1;
        float x = o.X + d.X * t;
        float y = o.Y + d.Y * t;
        var size = Size(rows, scale);
        if (MathF.Abs(x) > size.X * 0.5f || MathF.Abs(y) > size.Y * 0.5f)
            return -1;
        hit = true;
        distance = t * d.Length();
        // Rows down from the top of the first row.
        float down = (rows * 0.5f * scale - y) / scale;
        if (keep >= 0 && keep < rows && down >= keep - KeepMargin && down <= keep + 1 + KeepMargin)
            return keep;
        return down >= 0f && down < rows ? (int)down : -1;
    }
}

/// <summary>
/// Where a pocket panel sits: above the carrying hand for your carried pack (the passport's <see cref="BookPose"/>, so
/// it reads and never covers the pack hanging below the fist), lifted over the item the free hand holds when that
/// item is under it (<see cref="ItemFloor"/>, vr.588: the panel is drawn over everything and hid it), or above a pointed pack's top,
/// nudged toward the eye. Both face the eyes, world-stable, and size their rows by
/// <see cref="PackPanelLayout.RowHeight"/> where they end up.
/// </summary>
public static class PackPanelPose
{
    static readonly Vector3 Up = new(0f, 1f, 0f);

    /// <summary>Gap between a pointed pack's top and the panel's lower edge, metres.</summary>
    public const float TopGap = 0.05f;

    /// <summary>A pointed pack's panel comes this far toward the eye (on the level), metres, so the pack's own top does
    /// not cut into it.</summary>
    public const float TowardEye = 0.15f;

    /// <summary>Degrees between the top of the free hand's item and the carried panel's lower edge, as the eye sees
    /// them.</summary>
    public const float ItemMarginDegrees = 2f;

    /// <summary>The highest the carried panel's lower edge is lifted for an item, degrees above the eyes' horizon: an
    /// item at the mouth or overhead would otherwise send the panel out of view.</summary>
    public const float HighestFloorDegrees = 0f;

    const float Rad = MathF.PI / 180f;

    // The row size depends on the distance, which depends on the size: a few passes settle it well under 0.05 degrees
    // (each pass cuts the error about fivefold at the wheel's width).
    const int Passes = 5;

    /// <param name="hand">The carrying hand's grip position.</param>
    /// <param name="left">The left hand carries: the panel extends to the right.</param>
    /// <param name="scale">Row height in metres (<see cref="PackPanelLayout.RowHeight"/>).</param>
    /// <param name="floorDegrees">The lowest the panel's lower edge may sit, degrees above the eyes' horizon
    /// (<see cref="ItemFloor"/>; at most <see cref="HighestFloorDegrees"/>). The panel only ever goes up for it.</param>
    public static void Held(
        Vector3 hand,
        Vector3 eye,
        Vector3 headForward,
        bool left,
        int rows,
        float textScale,
        out Vector3 position,
        out Quaternion rotation,
        out float scale,
        float floorDegrees = float.NegativeInfinity
    )
    {
        float floor = MathF.Min(floorDegrees, HighestFloorDegrees) * Rad;
        float distance = MathF.Max(Vector3.Distance(hand, eye), BookPose.MinReach);
        position = hand;
        rotation = Quaternion.Identity;
        scale = 0f;
        for (int i = 0; i < Passes; i++)
        {
            scale = PackPanelLayout.RowHeight(distance, textScale);
            var size = PackPanelLayout.Size(rows, scale);
            BookPose.Compute(
                hand,
                eye,
                headForward,
                left,
                0f,
                size.X * 0.5f,
                out position,
                out rotation,
                size.Y * 0.5f
            );
            if (Lift(ref position, eye, size.Y * 0.5f, floor))
                rotation = UnityQuat.LookRotation(position - eye, Up);
            distance = Vector3.Distance(position, eye);
        }
    }

    /// <summary>
    /// The floor <see cref="Held"/> takes for an item drawn within <paramref name="radius"/> m of
    /// <paramref name="centre"/>: its top as the eye sees it (the sphere's outline) plus <see cref="ItemMarginDegrees"/>,
    /// degrees above the eyes' horizon; 90 plus the margin when the eye is inside it. None (negative infinity) when it
    /// cannot be under the panel: off to the side of the panel at <paramref name="panel"/>,
    /// <paramref name="panelHalfWidth"/> m half wide (their spans in azimuth from the eye do not meet), or at the face,
    /// nearer than <see cref="BookPose.MinReach"/> (eaten, drunk, looked through), where it fills the view whatever
    /// the panel does and a lift would only put the panel in front of the eyes.
    /// </summary>
    public static float ItemFloor(
        Vector3 eye,
        Vector3 centre,
        float radius,
        Vector3 panel,
        float panelHalfWidth
    )
    {
        var to = centre - eye;
        float d = to.Length();
        float flat = MathF.Sqrt((to.X * to.X) + (to.Z * to.Z));
        var toPanel = panel - eye;
        float panelFlat = MathF.Sqrt((toPanel.X * toPanel.X) + (toPanel.Z * toPanel.Z));
        if (d < BookPose.MinReach || panelFlat < 1e-4f)
            return float.NegativeInfinity;
        // The panel faces the eye with a level right edge, so its half width spans atan(half / flat) in azimuth.
        float itemHalf = flat <= radius ? MathF.PI : MathF.Asin(radius / flat);
        float panelHalf = MathF.Atan(panelHalfWidth / panelFlat);
        float apart = MathF.Atan2(to.X, to.Z) - MathF.Atan2(toPanel.X, toPanel.Z);
        apart = MathF.Abs(MathF.Atan2(MathF.Sin(apart), MathF.Cos(apart)));
        if (apart >= itemHalf + panelHalf)
            return float.NegativeInfinity;
        float top = d <= radius ? 90f : (MathF.Atan2(to.Y, flat) + MathF.Asin(radius / d)) / Rad;
        return top + ItemMarginDegrees;
    }

    /// <summary>Raises <paramref name="position"/> (a panel facing the eye, <paramref name="half"/> m half tall) straight
    /// up until its lower edge's middle sits <paramref name="floor"/> radians above the horizon; true when it moved.
    /// The edge lies atan(half / distance) under the centre's direction, and the distance shrinks as the panel rises
    /// toward the eye line, so a few passes settle it.</summary>
    static bool Lift(ref Vector3 position, Vector3 eye, float half, float floor)
    {
        var to = position - eye;
        float flat = MathF.Sqrt((to.X * to.X) + (to.Z * to.Z));
        // BookPose keeps MinReach, so a panel straight above or below the eye never comes here.
        if (flat < 1e-4f || float.IsNegativeInfinity(floor))
            return false;
        float y = to.Y;
        bool moved = false;
        for (int i = 0; i < 4; i++)
        {
            float need = floor + MathF.Atan(half / MathF.Sqrt((flat * flat) + (y * y)));
            if (MathF.Atan2(y, flat) >= need - 1e-5f)
                break;
            y = flat * MathF.Tan(need);
            moved = true;
        }
        position = new Vector3(position.X, eye.Y + y, position.Z);
        return moved;
    }

    /// <param name="packTop">The top of the pointed pack in world.</param>
    public static void AtPack(
        Vector3 packTop,
        Vector3 eye,
        int rows,
        float textScale,
        out Vector3 position,
        out Quaternion rotation,
        out float scale
    )
    {
        var flat = new Vector3(eye.X - packTop.X, 0f, eye.Z - packTop.Z);
        var toward = flat.LengthSquared() > 1e-8f ? Vector3.Normalize(flat) * TowardEye : default;
        position = packTop;
        scale = 0f;
        float distance = Vector3.Distance(packTop, eye);
        for (int i = 0; i < Passes; i++)
        {
            scale = PackPanelLayout.RowHeight(distance, textScale);
            float half = PackPanelLayout.Size(rows, scale).Y * 0.5f;
            position = packTop + toward + Up * (TopGap + half);
            distance = Vector3.Distance(position, eye);
        }
        var look = position - eye;
        rotation =
            look.LengthSquared() > 1e-6f ? UnityQuat.LookRotation(look, Up) : Quaternion.Identity;
    }
}

/// <summary>
/// What a pocket panel row would do, as a refusal or None (#257, decision 10). The order follows the fix the player
/// needs first: a busy hand, then the pack, then the pocket.
/// </summary>
public static class PackPanelRules
{
    /// <summary>A take from a filled pocket. <paramref name="otherHolds"/>: the other hand holds an item (not the held
    /// carry pack), so the take pockets and needs a free hotbar pocket (<paramref name="hotbarFree"/>), as a free
    /// hand's grab does. <paramref name="hasEmptySlot"/> is the game's <c>HasEmptySlot</c> (slot 250 counts).
    /// <paramref name="notReady"/>: a pointed pack's item has not spawned, or the 0.25 s equip cooldown runs
    /// (Item.cs:580).</summary>
    public static DenyReason Take(
        bool switchBlocked,
        DenyReason blockReason,
        bool climbing,
        bool canPocket,
        bool otherHolds,
        bool hotbarFree,
        bool hasEmptySlot,
        bool notReady
    ) =>
        switchBlocked ? blockReason
        : climbing && !canPocket ? DenyReason.NotWhileClimbing
        : otherHolds && !hotbarFree ? DenyReason.PocketsFull
        : !hasEmptySlot ? DenyReason.PocketsFull
        : notReady ? DenyReason.TooSoon
        : DenyReason.None;

    /// <summary>A put into the pocket under the laser. <see cref="PackDrop.Refusal"/> first, with no selected slot
    /// (<paramref name="slotSelected"/>) refused as <see cref="DenyReason.CantHolster"/>, then
    /// <see cref="DenyReason.PocketFull"/> when this pocket is filled while <paramref name="freePocket"/> is not.</summary>
    public static DenyReason Put(
        bool switchBlocked,
        DenyReason blockReason,
        bool canBackpack,
        bool slotSelected,
        int freePocket,
        bool pocketFilled,
        bool fromBehind = true
    )
    {
        var pack = PackDrop.Refusal(
            switchBlocked,
            blockReason,
            canBackpack && slotSelected,
            freePocket,
            fromBehind
        );
        return pack != DenyReason.None ? pack
            : pocketFilled ? DenyReason.PocketFull
            : DenyReason.None;
    }

    /// <summary>The jetpack's Fuel row takes any held item in a selected slot, as the wheel's Fuel slice does
    /// (BackpackWheel.cs:203-216); the game works out how much.</summary>
    public static DenyReason Fuel(bool hasItem, bool slotSelected) =>
        hasItem && slotSelected ? DenyReason.None : DenyReason.CantHolster;

    /// <summary>First empty pocket among the pack's first <paramref name="count"/> (its <c>slotCount</c>), or -1.</summary>
    public static int FreePocket(ReadOnlySpan<bool> filled, int count)
    {
        int n = Math.Min(count, filled.Length);
        for (int i = 0; i < n; i++)
        {
            if (!filled[i])
                return i;
        }
        return -1;
    }
}

/// <summary>One non-carrying hand's pointing this frame, for <see cref="PackPanelFocus"/>.</summary>
public readonly struct FocusHand
{
    /// <summary>A hand that points at nothing (or carries the pack). Use this, not <c>default</c>, whose
    /// <see cref="Armed"/> is pack 0.</summary>
    public static readonly FocusHand None = new(-1, 0f, false, false);

    /// <param name="armed">The armed pick (a pack id, the reach-out tracker's own grace included), -1 none.</param>
    /// <param name="distance">Eye to the armed pack, metres.</param>
    /// <param name="allowed">The armed pack may open: live, unoccluded, and a friend's seen from behind.</param>
    /// <param name="onPanel">The hand's ray crosses the open panel.</param>
    public FocusHand(int armed, float distance, bool allowed, bool onPanel)
    {
        Armed = armed;
        Distance = distance;
        Allowed = allowed;
        OnPanel = onPanel;
    }

    public int Armed { get; }
    public float Distance { get; }
    public bool Allowed { get; }
    public bool OnPanel { get; }
}

/// <summary>
/// Which pointed pack's panel is open, and which hand owns it (#257, decision 7). A pack opens once a hand's armed
/// pick is within <see cref="OpenReach"/>; it stays while it is within <see cref="CloseReach"/>, live, and some hand's
/// ray is on the pack or the owner's on the panel, plus <see cref="ReachOut.Grace"/>. When nothing holds it, another pointed pack takes
/// over at once. Your carried pack is never here: its panel is always open. Allocation-free.
/// </summary>
public sealed class PackPanelFocus
{
    public const float OpenReach = PackDrop.PointReach;
    public const float CloseReach = 2.2f;

    /// <summary>The open pack's id, -1 none.</summary>
    public int Open { get; private set; } = -1;

    /// <summary>The hand that owns the open panel: 0 left, 1 right, -1 none. The newest hand to arm on the pack, unless
    /// the owner's ray is on the panel.</summary>
    public int Owner { get; private set; } = -1;

    float heldAt;

    // Each hand was armed on the open pack at the last step: a hand that arms anew takes the panel.
    bool leftArmed,
        rightArmed;

    bool leftHolds,
        rightHolds;

    /// <summary>The hand (0 left, 1 right) held the open pack at the last step: armed on it, or the owner's ray on
    /// its panel. The reach-out yields for each such hand, not the owner alone (#257).</summary>
    public bool Holding(int hand) => hand == 0 ? leftHolds : hand == 1 && rightHolds;

    /// <param name="openDistance">Eye to the open pack, metres (ignored when none is open).</param>
    /// <param name="openLive">The open pack still exists, is a target, and (a friend's) is seen from behind.</param>
    public void Step(
        in FocusHand left,
        in FocusHand right,
        float openDistance,
        bool openLive,
        float now
    )
    {
        // A pack closed as gone or too far does not reopen from the same frame's picks.
        int closed = -1;
        if (Open >= 0 && (!openLive || openDistance > CloseReach))
        {
            closed = Open;
            Reset();
        }
        bool held = false;
        if (Open >= 0)
        {
            bool l = Holds(in left, 0);
            bool r = Holds(in right, 1);
            held = l || r;
            if (held)
            {
                heldAt = now;
                // The newest hand to arm on the pack owns it: a resting hand that opened it keeps no claim over the
                // hand now pointing at it (vr.284). An owner whose ray is on the panel keeps it: a resting hand arming
                // and lapsing must not close the panel under the laser on its row.
                bool lArms = ArmedOnOpen(in left);
                bool rArms = ArmedOnOpen(in right);
                bool ownerOnPanel = Owner == 0 ? left.OnPanel : Owner == 1 && right.OnPanel;
                if (!ownerOnPanel)
                {
                    if (lArms && !leftArmed)
                        Owner = 0;
                    else if (rArms && !rightArmed)
                        Owner = 1;
                    else if (!(Owner == 0 ? l : r))
                        Owner = l ? 0 : 1;
                }
            }
            else if (now - heldAt > ReachOut.Grace)
                Reset();
        }
        if (!held)
        {
            if (Opens(in left, closed))
                Take(left.Armed, 0, now);
            else if (Opens(in right, closed))
                Take(right.Armed, 1, now);
        }
        leftArmed = ArmedOnOpen(in left);
        rightArmed = ArmedOnOpen(in right);
        leftHolds = Open >= 0 && Holds(in left, 0);
        rightHolds = Open >= 0 && Holds(in right, 1);
    }

    public void Reset()
    {
        Open = -1;
        Owner = -1;
        leftArmed = rightArmed = leftHolds = rightHolds = false;
    }

    bool ArmedOnOpen(in FocusHand h) => h.Armed >= 0 && h.Armed == Open;

    // Only the owner's ray on the panel holds it: the panel spans the wheel's 36.9 degrees, and any ray crossing it
    // would keep the pack open and a neighbouring pack shut.
    bool Holds(in FocusHand h, int hand) => (h.OnPanel && Owner == hand) || ArmedOnOpen(in h);

    bool Opens(in FocusHand h, int closed) =>
        h.Armed >= 0
        && h.Armed != Open
        && h.Armed != closed
        && h.Allowed
        && h.Distance <= OpenReach;

    void Take(int pack, int hand, float now)
    {
        Open = pack;
        Owner = hand;
        heldAt = now;
    }
}
