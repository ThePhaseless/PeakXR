using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// One physical inventory anchor on the body. <see cref="Offset"/> is in the body frame (x right, y up,
/// z forward, metres from the neck pivot), so it follows body yaw and height but never head pitch.
/// </summary>
public readonly struct BodySlot
{
    /// <summary>Game slot index for <c>CharacterItems.EquipSlot</c>: 0-2 hotbar, 3 backpack.</summary>
    public readonly byte GameSlot;
    public readonly Vector3 Offset;
    public readonly float Radius;

    /// <summary>Body-frame heading (degrees, 0 straight ahead, positive right) the slot faces out along.</summary>
    public readonly float Heading;

    /// <summary>A shoulder anchor: behind you, reached blind, and only by a hand no further forward than the neck
    /// (<see cref="BodySlotLayout.BackGateForward"/>). The pack's belt slot shares its game slot and is none.</summary>
    public readonly bool Back;

    public BodySlot(
        byte gameSlot,
        Vector3 offset,
        float radius,
        float heading = 0f,
        bool back = false
    )
    {
        GameSlot = gameSlot;
        Offset = offset;
        Radius = radius;
        Heading = heading;
        Back = back;
    }

    /// <summary>The same place on the body for another game slot: a belt position keeps its spot when what it shows
    /// changes (<see cref="BeltOrder"/>).</summary>
    public BodySlot With(byte gameSlot) => new BodySlot(gameSlot, Offset, Radius, Heading, Back);
}

/// <summary>
/// Layouts and geometry of the body-anchored hotbar. A layout is the hotbar slots (game slots 0..n-1, left to
/// right) on an arc around the body, followed by two back anchors over the left and right shoulder and the pack's belt
/// slot (#464), which all map to the backpack slot (3), so either hand can reach the pack.
/// </summary>
public static class BodySlotLayout
{
    public const string Belt = "Belt";
    public const string Chest = "Chest";

    /// <summary>Layout names for the settings list. Belt is first: a stored value that is no longer listed
    /// (the old Mixed and Hips layouts) is clamped to it.</summary>
    public static readonly string[] Names = { Belt, Chest };

    /// <summary>Hotbar keys the game reads: <c>CharacterItems.DoSwitching</c> polls 0-3 with 3 the backpack.</summary>
    public const int MaxHotbar = 3;

    /// <summary>Closest neighbour centres ever sit (metres): a hand reaching one slot clears the next.</summary>
    public const float MinSpacing = 0.22f;

    /// <summary>Widest angle between neighbours, so a large slot radius does not wrap the belt behind the hips.</summary>
    const float MaxStepDeg = 70f;

    /// <summary>Default head-local offset from the eyes to the neck pivot (down and back): <see cref="HeadNeck.Offset"/>
    /// and the <c>Avatar.NeckBack</c>/<c>NeckDrop</c> defaults start here. Pose code reads
    /// <see cref="HeadNeck.Offset"/>, the player's set neck, not this.</summary>
    public static readonly Vector3 NeckFromHead = new Vector3(0f, -0.1f, -0.09f);

    /// <summary>Back anchors are larger than the hotbar slots: the hand reaches there blind.</summary>
    public const float BackRadius = 0.2f;

    /// <summary>A back anchor takes a hand only this far (metres, body forward) in front of the neck pivot or
    /// behind it: a hand at the mouth or beside the ear is not reaching over the shoulder.</summary>
    public const float BackGateForward = 0.02f;

    /// <summary>Belt arc axis (body frame, below and just behind the neck pivot) and radius: the front slot
    /// rides a forearm's length out from the belly, where a glance down sees it.</summary>
    public static readonly Vector3 BeltCenter = new Vector3(0f, -0.55f, -0.05f);
    public const float BeltRadius = 0.37f;

    static readonly Vector3 ChestCenter = new Vector3(0f, -0.3f, -0.05f);
    const float ChestRadius = 0.28f;

    /// <summary>Ends of the size, height (used both ways) and distance settings, metres. At every combination, in both
    /// layouts, the slots stay apart, in reach and in view, and clear of the mouth and the shoulder anchors
    /// (BodySlotsTests, #462). The Chest layout bounds the large and the near end: 1 cm more of either puts a high side
    /// slot out of view or on a shoulder anchor.</summary>
    public const float MinRadius = 0.08f;
    public const float MaxRadius = 0.13f;
    public const float MaxHeightOffset = 0.15f;
    public const float MinDistanceOffset = -0.03f;
    public const float MaxDistanceOffset = 0.1f;

    /// <summary>Extra room (metres) between the last item slot and the pack's: it is no fourth item slot.</summary>
    const float PackGap = 0.05f;

    /// <summary>Farthest the pack's slot sits from the shoulder on its side, metres: an arm's length.</summary>
    const float PackReach = 0.72f;

    // Where a palm lands reaching over a shoulder for the pack: on top of the shoulder and just behind it, about
    // 0.2 m below the eyes. The old spot (0.27 m behind the eyes at ear height) was further back than an arm
    // bends over the shoulder.
    static readonly Vector3 BackLeft = new Vector3(-0.16f, -0.12f, -0.12f);
    static readonly Vector3 BackRight = new Vector3(0.16f, -0.12f, -0.12f);

    /// <summary>
    /// Builds a layout by name (unknown names fall back to <see cref="Belt"/>) for a hotbar of
    /// <paramref name="hotbarCount"/> slots (capped at <see cref="MaxHotbar"/>). Neighbours sit at least
    /// <see cref="MinSpacing"/> and two radii apart; when the arc cannot fit that, the radius shrinks instead,
    /// so catch spheres never overlap. <paramref name="heightOffset"/> (up) and
    /// <paramref name="distanceOffset"/> (away from the body) move the hotbar slots and the pack's belt slot, which
    /// comes last, beside the outermost item slot: on the right, or with <paramref name="packLeft"/> on the left.
    /// </summary>
    public static BodySlot[] Create(
        string name,
        int hotbarCount,
        float radius,
        float heightOffset,
        float distanceOffset = 0f,
        bool packLeft = false
    )
    {
        var center = name == Chest ? ChestCenter : BeltCenter;
        float arc = (name == Chest ? ChestRadius : BeltRadius) + distanceOffset;
        int n = Math.Max(0, Math.Min(hotbarCount, MaxHotbar));

        float spacing = Math.Max(MinSpacing, 2f * radius);
        float step = 2f * MathF.Asin(Math.Min(1f, spacing / (2f * arc)));
        float r = radius;
        if (step > MaxStepDeg * UnityQuat.Deg2Rad)
        {
            step = MaxStepDeg * UnityQuat.Deg2Rad;
            r = Math.Min(radius, arc * MathF.Sin(step / 2f));
        }

        var slots = new BodySlot[n + 3];
        for (int i = 0; i < n; i++)
        {
            float a = (i - (n - 1) / 2f) * step;
            var offset = center + new Vector3(arc * MathF.Sin(a), heightOffset, arc * MathF.Cos(a));
            slots[i] = new BodySlot((byte)i, offset, r, a * UnityQuat.Rad2Deg);
        }
        slots[n] = new BodySlot(MaxHotbar, BackLeft, BackRadius, back: true);
        slots[n + 1] = new BodySlot(MaxHotbar, BackRight, BackRadius, back: true);
        var outer =
            n > 0
                ? slots[packLeft ? 0 : n - 1]
                : new BodySlot(0, center + new Vector3(0f, heightOffset, arc), r);
        slots[n + 2] = new BodySlot(
            MaxHotbar,
            PackPlace(outer.Offset, spacing, r, packLeft),
            r,
            outer.Heading
        );
        return slots;
    }

    /// <summary>The pack's belt slot: straight out to the side from the outermost item slot, since the next step along
    /// the arc is beside the hip, where a hanging hand would stash its item (#464). Where the sliders put that out of
    /// the arm's reach it comes in toward the item slot, up to touching it, then back toward the body.</summary>
    static Vector3 PackPlace(Vector3 outer, float spacing, float radius, bool left)
    {
        float side = left ? -1f : 1f;
        var from = outer - ReachOut.ShoulderFromNeck * new Vector3(side, 1f, 1f);
        static float Within(float a, float b) =>
            MathF.Sqrt(MathF.Max(0f, PackReach * PackReach - a * a - b * b));
        float gap = Math.Min(spacing + PackGap, Within(from.Y, from.Z) - side * from.X);
        gap = Math.Max(gap, 2f * radius);
        float back = Math.Max(0f, from.Z - Within(from.Y, side * from.X + gap));
        return outer + new Vector3(side * gap, 0f, -back);
    }

    /// <summary>World position of a slot for a neck pivot and a body yaw (degrees, Unity heading). The pivot is the
    /// player's tracked neck, never the drawn body, which can stand 0.2 m and more off the view (#441, #442).</summary>
    public static Vector3 Anchor(Vector3 neck, float bodyYawDeg, in BodySlot slot)
    {
        float r = bodyYawDeg * UnityQuat.Deg2Rad;
        float s = MathF.Sin(r);
        float c = MathF.Cos(r);
        var o = slot.Offset;
        return neck + new Vector3(o.X * c + o.Z * s, o.Y, o.Z * c - o.X * s);
    }

    /// <summary>
    /// Index of the nearest of the first <paramref name="count"/> anchors whose radius (times
    /// <paramref name="radiusScale"/>) contains <paramref name="point"/>, or -1.
    /// </summary>
    public static int Find(
        Vector3 point,
        Vector3[] anchors,
        BodySlot[] slots,
        int count,
        float radiusScale
    )
    {
        int best = -1;
        float bestSq = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            float r = slots[i].Radius * radiusScale;
            float d = Vector3.DistanceSquared(point, anchors[i]);
            if (d <= r * r && d < bestSq)
            {
                bestSq = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// <see cref="Find(Vector3, Vector3[], BodySlot[], int, float)"/> for a hand, where a back anchor
    /// (<see cref="BodySlot.Back"/>) only counts a hand no further forward than
    /// <see cref="BackGateForward"/> of the neck pivot along the body's heading.
    /// </summary>
    public static int Find(
        Vector3 point,
        Vector3[] anchors,
        BodySlot[] slots,
        int count,
        float radiusScale,
        Vector3 neck,
        float bodyYawDeg
    )
    {
        bool behind = Ahead(point, neck, bodyYawDeg) <= BackGateForward;
        int best = -1;
        float bestSq = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            if (slots[i].Back && !behind)
                continue;
            float rr = slots[i].Radius * radiusScale;
            float dsq = Vector3.DistanceSquared(point, anchors[i]);
            if (dsq <= rr * rr && dsq < bestSq)
            {
                bestSq = dsq;
                best = i;
            }
        }
        return best;
    }

    /// <summary>How far (m) <paramref name="point"/> is in front of the neck pivot along the body's heading.</summary>
    static float Ahead(Vector3 point, Vector3 neck, float bodyYawDeg)
    {
        float r = bodyYawDeg * UnityQuat.Deg2Rad;
        var d = point - neck;
        return d.X * MathF.Sin(r) + d.Z * MathF.Cos(r);
    }

    /// <summary>Past its radius a release still finds a slot this far out (times the radius), ...</summary>
    public const float ReleaseReach = 1.25f;

    /// <summary>... and a holding hand that is in it keeps it this far: 1 cm on the default slot, more than a hand's
    /// tremor, so the light, the stow and the cue do not flicker at the edge (#324).</summary>
    public const float ReleaseExit = 1.35f;

    /// <summary>How much past <see cref="BackGateForward"/> (m) a hand keeps the back anchor it was at.</summary>
    const float BackGateSlack = 0.01f;

    /// <summary>The slot a holding hand at <paramref name="point"/> would release into: the one it was in
    /// (<paramref name="was"/>, -1 for none) until past <see cref="ReleaseExit"/>, else <see cref="Find(Vector3, Vector3[],
    /// BodySlot[], int, float, Vector3, float)"/> at <see cref="ReleaseReach"/>.</summary>
    public static int FindHeld(
        Vector3 point,
        Vector3[] anchors,
        BodySlot[] slots,
        int count,
        int was,
        Vector3 neck,
        float bodyYawDeg
    )
    {
        if (was >= 0 && was < count)
        {
            float r = slots[was].Radius * ReleaseExit;
            bool there =
                !slots[was].Back
                || Ahead(point, neck, bodyYawDeg) <= BackGateForward + BackGateSlack;
            if (there && Vector3.DistanceSquared(point, anchors[was]) <= r * r)
                return was;
        }
        return Find(point, anchors, slots, count, ReleaseReach, neck, bodyYawDeg);
    }

    /// <summary>Ghost opacity: 1 inside the slot radius, fading linearly to 0 at <paramref name="fadeDistance"/>.</summary>
    public static float GhostAlpha(float distance, float radius, float fadeDistance)
    {
        if (distance <= radius)
            return 1f;
        if (distance >= fadeDistance || fadeDistance <= radius)
            return 0f;
        return 1f - (distance - radius) / (fadeDistance - radius);
    }

    /// <summary>Heading of the head in degrees, 0 at +Z, positive toward +X; stable when looking straight down.</summary>
    public static float HeadYawDeg(Quaternion headRotation) =>
        UnityQuat.HeadingRadians(headRotation) * UnityQuat.Rad2Deg;

    /// <summary>Head pitch in degrees, positive looking down (Unity's euler x convention).</summary>
    public static float HeadPitchDeg(Quaternion headRotation)
    {
        var f = UnityQuat.Rotate(headRotation, new Vector3(0f, 0f, 1f));
        float flat = MathF.Sqrt(f.X * f.X + f.Z * f.Z);
        return MathF.Atan2(-f.Y, flat) * UnityQuat.Rad2Deg;
    }

    /// <summary>Unity's <c>Mathf.DeltaAngle</c>: shortest signed difference <paramref name="to"/> - <paramref name="from"/> in degrees, in (-180, 180].</summary>
    public static float DeltaAngle(float from, float to) => LookMath.WrapDegrees(to - from);
}

/// <summary>
/// Body heading for the slot layout. Looking down at the belt must not swing the slots with the head, so
/// while the head pitches down the yaw holds, only clamped to stay within <see cref="Deadzone"/> of the head.
/// Looking level, it follows the head at <see cref="FollowSpeed"/>.
/// </summary>
public sealed class BodyYaw
{
    /// <summary>Largest head-to-body yaw difference, degrees.</summary>
    public float Deadzone = 60f;

    /// <summary>Follow speed while looking level, degrees per second.</summary>
    public float FollowSpeed = 180f;

    /// <summary>Head pitch (degrees, down positive) above which the yaw holds.</summary>
    public float LookDownPitch = 30f;

    bool _started;

    public float Yaw { get; private set; }

    public float Update(float headYawDeg, float headPitchDeg, float dt)
    {
        if (!_started)
        {
            _started = true;
            Yaw = headYawDeg;
            return Yaw;
        }
        float delta = BodySlotLayout.DeltaAngle(Yaw, headYawDeg);
        if (headPitchDeg < LookDownPitch)
        {
            float step = FollowSpeed * dt;
            delta = MathF.Abs(delta) <= step ? 0f : delta - MathF.Sign(delta) * step;
        }
        if (delta > Deadzone)
            Yaw = headYawDeg - Deadzone;
        else if (delta < -Deadzone)
            Yaw = headYawDeg + Deadzone;
        else if (headPitchDeg < LookDownPitch)
            Yaw = headYawDeg - delta;
        return Yaw;
    }

    public void Reset() => _started = false;
}
