using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The game's backpack wheel drawn in the world (#257): a copy of its ring, sized so it spans
/// <see cref="WheelDegrees"/> at the eye, its slices picked by a laser on their drawn wedges. Lengths here are in
/// wheel diameters (the drawn ring's outer edge is <see cref="OuterRadius"/>); wheel local +X is right, +Y up, +Z away
/// from the eye (as <see cref="BookPose"/>). Slice angles are degrees CCW from +Y, as <see cref="WheelSegment"/>.
/// </summary>
public static class PackWheelLayout
{
    /// <summary>The backpack wheel's width before VR panels, degrees: <c>UI.Wheels.WheelSize</c>'s default 0.3 m
    /// diameter at <see cref="WheelPlane.HandDistance"/>, drawn <see cref="WheelPlane.ViewDrawScale"/> larger at
    /// <see cref="WheelPlane.ViewDistance"/> (0.5 m at 0.75 m): 2 atan(1/3).</summary>
    public const float WheelDegrees = 36.87f;

    /// <summary>The drawn wedge's inner edge, in diameters.</summary>
    public const float InnerRadius = WheelSegment.InnerFraction / (2f * WheelSegment.OuterFraction);

    /// <summary>The drawn wedge's outer edge, the disc's rim, in diameters.</summary>
    public const float OuterRadius = 0.5f;

    /// <summary>A kept slice holds this many degrees past its angular edges, so a laser in the 3.3-degree gap between
    /// two slices does not flicker.</summary>
    public const float KeepDegrees = 2f;

    /// <summary>A kept slice holds this far (diameters) inward of its inner edge, into the hole. Never outward: the
    /// disc's rim is the wheel's edge.</summary>
    public const float KeepRadius = 0.05f;

    const float Rad = MathF.PI / 180f;

    /// <summary>The drawn ring's diameter in metres seen from <paramref name="distance"/>: it spans
    /// <see cref="WheelDegrees"/>, grown with <c>UI.TextScale</c>.</summary>
    public static float Diameter(float distance, float textScale) =>
        SpatialMath.SpanMeters(distance, WheelDegrees) * ReadableText.Scale(textScale);

    /// <summary>The smallest centre-text size, in the units of a wheel <paramref name="diameterUnits"/> across that
    /// spans <see cref="WheelDegrees"/>, so the text reads at <see cref="ReadableText.PromptDegrees"/> plus 10 %.
    /// The game's 18 pt autosize floor would draw it near 0.8 degrees.</summary>
    public static float TextFloor(float diameterUnits) =>
        1.1f
        * diameterUnits
        * MathF.Tan(ReadableText.PromptDegrees * 0.5f * Rad)
        / MathF.Tan(WheelDegrees * 0.5f * Rad);

    /// <summary>The middle of the drawn wedge of the slice whose up is <paramref name="upDegrees"/>, on a wheel
    /// <paramref name="diameter"/> across.</summary>
    public static Vector2 SliceCentre(float upDegrees, float diameter)
    {
        float a = (upDegrees + WheelSegment.MidDegrees) * Rad;
        float r = WheelSegment.MidFraction / (2f * WheelSegment.OuterFraction) * diameter;
        return new Vector2(-MathF.Sin(a), MathF.Cos(a)) * r;
    }

    /// <summary>
    /// The slice the ray points at (an index into <paramref name="upDegrees"/>), or -1. <paramref name="hit"/> is
    /// whether it crosses the disc (hole included) in front of <paramref name="origin"/>, at
    /// <paramref name="distance"/> metres along it. <paramref name="keep"/> (last frame's slice, -1 none) holds within
    /// <see cref="KeepDegrees"/> of its angular edges and <see cref="KeepRadius"/> inward of its inner edge.
    /// </summary>
    public static int Pick(
        Vector3 origin,
        Vector3 dir,
        Vector3 centre,
        Quaternion rotation,
        float diameter,
        ReadOnlySpan<float> upDegrees,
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
        if (MathF.Abs(d.Z) < 1e-6f || diameter <= 0f)
            return -1;
        float t = -o.Z / d.Z;
        if (t <= 0f)
            return -1;
        float x = o.X + d.X * t;
        float y = o.Y + d.Y * t;
        float r = MathF.Sqrt(x * x + y * y) / diameter;
        if (r > OuterRadius)
            return -1;
        hit = true;
        distance = t * d.Length();
        float angle = MathF.Atan2(-x, y) / Rad;
        if (
            keep >= 0
            && keep < upDegrees.Length
            && r >= InnerRadius - KeepRadius
            && OnWedge(angle, upDegrees[keep], KeepDegrees)
        )
            return keep;
        if (r < InnerRadius)
            return -1;
        for (int i = 0; i < upDegrees.Length; i++)
        {
            if (OnWedge(angle, upDegrees[i], 0f))
                return i;
        }
        return -1;
    }

    // The angle from the slice's up, wrapped to [-180, 180) so a keep reaching below 0 degrees still matches.
    static bool OnWedge(float angle, float up, float margin)
    {
        float a = angle - up;
        a -= 360f * MathF.Floor((a + 180f) / 360f);
        return a >= WheelSegment.StartDegrees - margin && a <= WheelSegment.EndDegrees + margin;
    }
}

/// <summary>
/// Where a backpack wheel sits in VR: above the carrying hand for your carried pack (the passport's <see cref="BookPose"/>, so
/// it reads and never covers the pack hanging below the fist), lifted over the item the free hand holds when that
/// item is under it (<see cref="ItemFloor"/>, vr.588: the wheel is drawn over everything and hid it), or on the eye's
/// line to a pointed pack, <see cref="PackFraction"/> of the way out. Both face the eyes and size the wheel by
/// <see cref="PackWheelLayout.Diameter"/> where they end up.
/// </summary>
public static class PackPanelPose
{
    static readonly Vector3 Up = new(0f, 1f, 0f);

    /// <summary>A pointed pack's wheel sits this fraction of the way from the eye to the pack's centre, on that line: over
    /// the pack as the eye sees it (the flat game draws its wheel over the pack), and in front of it: 0.45 m (the
    /// Backpack's drawn half-height) before the centre for any pack 1 m or more out, its lower rim off the ground
    /// across the 2.2 m reach, and a hand pointing 0.55 m out on the eye's side of it.</summary>
    public const float PackFraction = 0.55f;

    /// <summary>Degrees between the top of the free hand's item and the carried panel's lower edge, as the eye sees
    /// them.</summary>
    public const float ItemMarginDegrees = 2f;

    /// <summary>The highest the carried panel's lower edge is lifted for an item, degrees above the eyes' horizon: an
    /// item at the mouth or overhead would otherwise send the panel out of view.</summary>
    public const float HighestFloorDegrees = 0f;

    const float Rad = MathF.PI / 180f;

    // The wheel's size depends on the distance, which depends on the size: a few passes settle it well under 0.05 degrees
    // (each pass cuts the error about fivefold at the wheel's width).
    const int Passes = 5;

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
        if (MathF.Atan2(y, flat) >= Need(y) - 1e-5f)
            return false;
        // The iterates swing about the answer, so run them all rather than stop at the first one over the floor
        // (with a wheel's half height that overshoot reached 0.12 degrees).
        for (int i = 0; i < 6; i++)
            y = flat * MathF.Tan(Need(y));
        position = new Vector3(position.X, eye.Y + y, position.Z);
        return true;

        float Need(float h) => floor + MathF.Atan(half / MathF.Sqrt((flat * flat) + (h * h)));
    }

    /// <summary>A carried pack's wheel above the carrying hand, a square <paramref name="diameter"/> m across
    /// (<see cref="PackWheelLayout.Diameter"/> where it ends up).</summary>
    /// <param name="hand">The carrying hand's grip position.</param>
    /// <param name="left">The left hand carries: the wheel extends to the right.</param>
    /// <param name="floorDegrees">The lowest the wheel's lower edge may sit, degrees above the eyes' horizon
    /// (<see cref="ItemFloor"/>; at most <see cref="HighestFloorDegrees"/>). The wheel only ever goes up for it.</param>
    public static void Held(
        Vector3 hand,
        Vector3 eye,
        Vector3 headForward,
        bool left,
        float textScale,
        out Vector3 position,
        out Quaternion rotation,
        out float diameter,
        float floorDegrees = float.NegativeInfinity
    )
    {
        float floor = MathF.Min(floorDegrees, HighestFloorDegrees) * Rad;
        float distance = MathF.Max(Vector3.Distance(hand, eye), BookPose.MinReach);
        position = hand;
        rotation = Quaternion.Identity;
        diameter = 0f;
        for (int i = 0; i < Passes; i++)
        {
            diameter = PackWheelLayout.Diameter(distance, textScale);
            float half = diameter * 0.5f;
            BookPose.Compute(
                hand,
                eye,
                headForward,
                left,
                0f,
                half,
                out position,
                out rotation,
                half
            );
            if (Lift(ref position, eye, half, floor))
                rotation = UnityQuat.LookRotation(position - eye, Up);
            distance = Vector3.Distance(position, eye);
        }
    }

    /// <summary>Where a carried wheel's <paramref name="centre"/> sits from the carrying hand's grip (#296): X toward
    /// the free hand, Y up, Z out from the eye on its level line to the hand. The frame is the one
    /// <see cref="BookPose.Compute"/> builds (PassportBook.cs:56-66), coded again here so a self-test judging the
    /// drawn wheel with it does not share a regression with <see cref="Held"/>.</summary>
    public static Vector3 HeldOffset(
        Vector3 hand,
        Vector3 eye,
        Vector3 headForward,
        bool left,
        Vector3 centre
    )
    {
        var away = new Vector3(hand.X - eye.X, 0f, hand.Z - eye.Z);
        if (away.LengthSquared() < 1e-4f)
            away = new Vector3(headForward.X, 0f, headForward.Z);
        away = away.LengthSquared() > 1e-8f ? Vector3.Normalize(away) : Vector3.UnitZ;
        var toFree = Vector3.Normalize(Vector3.Cross(Up, away)) * (left ? 1f : -1f);
        var c = centre - hand;
        return new Vector3(Vector3.Dot(c, toFree), c.Y, Vector3.Dot(c, away));
    }

    /// <summary>The <see cref="HeldOffset"/> range <see cref="Held"/>'s placement allows for a wheel
    /// <paramref name="diameter"/> m across, from its constants rather than a call to it (#296). Exact
    /// (<paramref name="min"/> equals <paramref name="max"/>) unless <paramref name="itemMayLift"/>: an item under the
    /// wheel only raises it, so then the up limit is one-sided. A hand within 1 cm of straight under the eyes makes
    /// the side and out limits approximate (the frame turns to the head's forward there).</summary>
    public static void HeldOffsetRange(
        Vector3 hand,
        Vector3 eye,
        float diameter,
        bool itemMayLift,
        out Vector3 min,
        out Vector3 max
    )
    {
        float half = diameter * 0.5f;
        // Held's side is half; BookPose lifts the lower edge HandClearance over the grip (PassportBook.cs:57, :66).
        var offset = new Vector3(half, half + BookPose.HandClearance, 0f);
        float f = MathF.Sqrt(
            ((hand.X - eye.X) * (hand.X - eye.X)) + ((hand.Z - eye.Z) * (hand.Z - eye.Z))
        );
        // Out and side are at right angles, so this is the unclamped centre's level reach from the eye.
        float reach = MathF.Sqrt((f * f) + (half * half));
        if (reach < BookPose.MinReach)
        {
            // Readable pushes it straight out from the eye to MinReach (PassportBook.cs:256), scaling both.
            float k = BookPose.MinReach / reach;
            offset = new Vector3(half * k, offset.Y, f * (k - 1f));
            reach = BookPose.MinReach;
        }
        // Readable raises it to MaxBelowDegrees under the eyes (PassportBook.cs:257-261).
        float lowest = eye.Y - (MathF.Tan(BookPose.MaxBelowDegrees * Rad) * reach) - hand.Y;
        offset.Y = MathF.Max(offset.Y, lowest);
        min = offset;
        max = offset;
        // Lift only raises it, until its lower edge sits at most HighestFloorDegrees above the horizon; the edge lies
        // under atan(half / reach) below the centre, so the centre stays under the angle of the two.
        if (itemMayLift)
            max.Y = MathF.Max(
                offset.Y,
                eye.Y
                    - hand.Y
                    + (reach * MathF.Tan((HighestFloorDegrees * Rad) + MathF.Atan(half / reach)))
            );
    }

    /// <summary>A pointed pack's wheel on the eye's line to the pack, <see cref="PackFraction"/> of the way out, facing
    /// the eye, a square <paramref name="diameter"/> m across; it follows that line as the head moves.</summary>
    /// <param name="packCenter">The centre of the pointed pack in world.</param>
    public static void AtPack(
        Vector3 packCenter,
        Vector3 eye,
        float textScale,
        out Vector3 position,
        out Quaternion rotation,
        out float diameter
    )
    {
        // shortcut: a pack (ground or a friend's worn one) nearer than about 1.2 m puts the wheel within reach of an
        // outstretched arm (0.6-0.7 m), whose laser then starts past it and cannot hit it; self-tests cannot show this
        // (their laser starts at the grip, 0.12 m short of the slice). Add a floor, max(PackFraction * D, 0.75 m)
        // capped before the pack, if the headset check shows it.
        position = eye + ((packCenter - eye) * PackFraction);
        diameter = PackWheelLayout.Diameter(Vector3.Distance(position, eye), textScale);
        var look = position - eye;
        rotation =
            look.LengthSquared() > 1e-6f ? UnityQuat.LookRotation(look, Up) : Quaternion.Identity;
    }
}

/// <summary>
/// What a backpack wheel slice would do, as a refusal or None (#257, decision 10). The order follows the fix the player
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

    /// <summary>A grip on a ground pack's Wear slice (#257, D3), checked before the pickup is sent: the back slot is
    /// filled (<paramref name="backFull"/>, <see cref="DenyReason.BackTaken"/>), then climbing with a pack that cannot be pocketed
    /// (<paramref name="climbingNoPocket"/>), then the 0.25 s equip cooldown (<paramref name="cooling"/>). This is
    /// <c>BeginPickup</c>'s order (PhysicalInteraction.cs:1665-1668) and <see cref="Take"/>'s; vanilla
    /// <c>Item.Interact</c> checks the cooldown with the slot, before climbing, and refuses silently (Item.cs:580-588).</summary>
    public static DenyReason Wear(bool backFull, bool climbingNoPocket, bool cooling) =>
        backFull ? DenyReason.BackTaken
        : climbingNoPocket ? DenyReason.NotWhileClimbing
        : cooling ? DenyReason.TooSoon
        : DenyReason.None;

    /// <summary>The jetpack's Fuel row takes any held item in a selected slot, as the wheel's Fuel slice does
    /// (BackpackWheel.cs:203-216); the game works out how much. Fueling empties the slot outside
    /// <c>CharacterItems.DoSwitching</c>, so its switch gate (<paramref name="switchBlocked"/>) refuses first with
    /// <paramref name="blockReason"/>, as in <see cref="Put"/>.</summary>
    public static DenyReason Fuel(
        bool hasItem,
        bool slotSelected,
        bool switchBlocked,
        DenyReason blockReason
    ) =>
        switchBlocked ? blockReason
        : hasItem && slotSelected ? DenyReason.None
        : DenyReason.CantHolster;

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
/// pick is within <see cref="OpenReach"/>; it stays while it is within <see cref="CloseReach"/>, live, and some hand
/// holds it: armed on it, or its ray on the panel after it armed on this pack; plus <see cref="ReachOut.Grace"/>. When nothing holds it, another pointed pack takes
/// over at once. Your carried pack is never here: its panel is always open. Allocation-free.
/// </summary>
public sealed class PackPanelFocus
{
    public const float OpenReach = PackDrop.PointReach;
    public const float CloseReach = 2.2f;

    /// <summary>The open pack's id, -1 none.</summary>
    public int Open { get; private set; } = -1;

    /// <summary>The hand that owns the open panel: 0 left, 1 right, -1 none. The newest hand to arm on the pack; when it
    /// holds nothing, a hand that holds.</summary>
    public int Owner { get; private set; } = -1;

    float heldAt;

    // Each hand was armed on the open pack at the last step: a hand that arms anew takes the panel.
    bool leftArmed,
        rightArmed;

    bool leftHolds,
        rightHolds;

    // Each hand has armed on the open pack since it opened.
    bool leftEngaged,
        rightEngaged;

    /// <summary>The hand (0 left, 1 right) held the open pack at the last step: armed on it, or its ray on the panel
    /// after arming on this pack. The reach-out yields for each such hand, not the owner alone (#257).</summary>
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
                // hand now pointing at it, even with its ray on the wheel, which covers the pack (vr.284). Holding no
                // longer hangs on ownership, so a stray arm that lapses closes nothing under an engaged laser.
                bool lArms = ArmedOnOpen(in left);
                bool rArms = ArmedOnOpen(in right);
                if (lArms && !leftArmed)
                    Owner = 0;
                else if (rArms && !rightArmed)
                    Owner = 1;
                else if (!(Owner == 0 ? l : r))
                    Owner = l ? 0 : 1;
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
        leftEngaged |= leftArmed;
        rightEngaged |= rightArmed;
        leftHolds = Open >= 0 && Holds(in left, 0);
        rightHolds = Open >= 0 && Holds(in right, 1);
    }

    public void Reset()
    {
        Open = -1;
        Owner = -1;
        leftArmed = rightArmed = leftHolds = rightHolds = leftEngaged = rightEngaged = false;
    }

    bool ArmedOnOpen(in FocusHand h) => h.Armed >= 0 && h.Armed == Open;

    // A ray on the panel holds it only for a hand that armed on this pack since it opened: the panel spans the wheel's
    // 36.9 degrees, and a ray that merely crosses it would keep the pack open and a neighbouring pack shut. An engaged
    // hand's laser slipping off for a frame loses nothing.
    bool Holds(in FocusHand h, int hand) =>
        ArmedOnOpen(in h) || (h.OnPanel && (hand == 0 ? leftEngaged : rightEngaged));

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
        leftEngaged = rightEngaged = false;
    }
}
