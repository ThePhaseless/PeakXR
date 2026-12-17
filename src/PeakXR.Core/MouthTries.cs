using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The two-client test's hold of an item at a friend's mouth (#112, #224): how long the item itself rested in the feed
/// zone, told from one the friend's body keeps off it, and when to draw back and bring it in another way, as a player
/// whose item caught on a friend's shoulder does.
/// <para>The way in is from a little below. A scout's head collider is a ball of <see cref="WitnessSight.HeadRadius"/> with its middle
/// <see cref="WitnessSight.HeadOver"/> over the head bone, which is the mouth's spot (the Character prefab's RigCollider under Head). An
/// item 0.2 m across brought in level with the spot meets the ball 0.26 m off, outside the zone's 0.22 m; 0.12 m lower it
/// comes to 0.13 m.</para>
/// </summary>
public sealed class MouthTries
{
    /// <summary>How long (s) the hand stays at the mouth with the item kept off it before it draws back: past the mouth
    /// dwell and its cue.</summary>
    public const float KeptFor = 1.5f;

    /// <summary>How long (s) it draws back: out of the zone, so the next try is a new visit.</summary>
    public const float BackFor = 0.8f;

    /// <summary>Where each try aims off the mouth's height (m): all from below. On it or over it the head's ball keeps an
    /// item as big as a Compass off, 0.28 and 0.36 m away, so the second and third try of b66 could not get in (#112). Less
    /// than the zone's radius, so the place on the controller still counts as at the mouth.</summary>
    static readonly float[] Heights = { FirstHeight, -0.2f, -0.16f };

    /// <summary>The first try's height (m): the others' heights off it move a spot found another way
    /// (<see cref="Across"/>) as they move the mouth's.</summary>
    public const float FirstHeight = -0.12f;

    /// <summary>How each try turns a blade laid across (<see cref="Across"/>) off the level line across the view (deg). The
    /// feed zone measures a box along the world's axes, which grows round a blade that lies askew to them: of two turns
    /// 30 degrees apart one always does.</summary>
    static readonly float[] Skews = { 15f, -15f, 0f };

    /// <summary>How long (s) a blade laid across gets to come to the zone: the way in, then <see cref="KeptFor"/>.</summary>
    const float AcrossFor = KeptFor + 1f;

    private readonly bool across;

    /// <param name="across">The item is laid across under their chin: tries differ by its turn, not its height, and one
    /// that does not reach the zone counts as kept off, wherever its place is.</param>
    public MouthTries(bool across = false) => this.across = across;

    private bool inZone;
    private float keptFor;
    private float backFor;

    /// <summary>Which try this is, from 0.</summary>
    public int Try { get; private set; }

    /// <summary>No try is left after this one.</summary>
    public bool Last => Try == Heights.Length - 1;

    /// <summary>The hand draws back now.</summary>
    public bool Back => backFor > 0f;

    /// <summary>How far over the mouth this try aims (m).</summary>
    public float Height => across ? 0f : Heights[Try];

    /// <summary>This try's turn of a blade laid across (deg about up); 0 for any other item.</summary>
    public float Skew => across ? Skews[Try] : 0f;

    /// <summary>Seconds the item itself has rested in the zone, on end.</summary>
    public float Rested { get; private set; }

    /// <summary>The longest such rest.</summary>
    public float Longest { get; private set; }

    /// <param name="gap">The item's nearest point from the mouth (m).</param>
    /// <param name="place">The same at its place on the controller.</param>
    /// <param name="dt">Seconds since the last update.</param>
    public void Update(float gap, float place, float dt)
    {
        bool held = place <= HandOver.PlaceRadius;
        inZone = held && gap <= (inZone ? ExitRadius : HandOver.PlaceRadius);
        Rested = inZone ? Rested + dt : 0f;
        Longest = Math.Max(Longest, Rested);
        if (Back)
        {
            backFor -= dt;
            return;
        }
        keptFor = (held || across) && !inZone ? keptFor + dt : 0f;
        if (keptFor >= (across ? AcrossFor : KeptFor))
            GiveUp();
    }

    /// <summary>Draws back for the next try; does nothing on the last.</summary>
    public void GiveUp()
    {
        if (Last || Back)
            return;
        Try++;
        keptFor = 0f;
        backFor = BackFor;
    }

    /// <summary>Food whose place is carried on past a friend's mouth (feed-fetch-front) comes in under it too: this far
    /// down (m) at first, and at most.</summary>
    public const float UnderFrom = 0.12f,
        UnderMost = 0.4f;

    /// <summary>How fast (m/s) it goes lower while their head still keeps it out of the zone.</summary>
    public const float UnderSpeed = 0.1f;

    /// <summary>The next <paramref name="under"/>: lower until the item is in the zone, and there it stays.</summary>
    public static float Lower(float under, bool inZone, float dt) =>
        inZone ? under : Math.Min(UnderMost, under + UnderSpeed * dt);

    /// <summary>The chest: the Character prefab's RigCollider under Torso, a capsule from side to side (m), and how far its
    /// line lies under the mouth's spot.</summary>
    public const float ChestRadius = 0.125f;
    public const float ChestUnder = 0.147f;

    /// <summary>
    /// Where an item longer than a head goes so that it rests nearest a friend's mouth (#224). The ritual dagger is 1.44 m
    /// long, and its collider keeps that size while it is drawn at 0.75. Held upright it stands against the ball of the
    /// head, its middle on the mouth or 0.12 m under it alike: 0.40 m off in two rounds. Pointed at the mouth, the tip
    /// meets the chest 0.26 m before the drawn one is there. Laid across, its broad side upright, it passes under the
    /// chin and before the chest, 0.12 m off at worst whichever way they face; flat side up it stays 0.19 m off. Gives the
    /// nearest such place, seen from the side.
    /// </summary>
    /// <param name="wide">Half the item's size level and toward the friend (m).</param>
    /// <param name="thin">Half its size up and down (m).</param>
    /// <param name="drawn">How much smaller the item is drawn, and measured by the feed zone, than it collides.</param>
    /// <param name="ahead">How far before the mouth its middle goes (m).</param>
    /// <param name="under">How far under it (m).</param>
    /// <returns>How near the drawn item then is to the mouth (m), by its box about its own middle.</returns>
    public static float Across(
        float wide,
        float thin,
        float drawn,
        out float ahead,
        out float under
    )
    {
        const float Step = 0.01f;
        // Unity's contact offset. The sweep that keeps an item off a body takes the same off the item's box
        // (ItemFollow.ProbeSkin), so the two leave 0.02 m.
        const float Clear = ItemFollow.ProbeSkin;
        float best = float.PositiveInfinity;
        ahead = under = 0f;
        for (int i = 0; i <= 60; i++)
        for (int k = 0; k <= 60; k++)
        {
            float z = i * Step;
            float h = k * Step;
            if (
                Gap(z, h + WitnessSight.HeadOver, wide, thin) < WitnessSight.HeadRadius + Clear
                || Gap(z, h - ChestUnder, wide, thin) < ChestRadius + Clear
            )
                continue;
            float near = Gap(z, h, wide * drawn, thin * drawn);
            if (near >= best)
                continue;
            best = near;
            ahead = z;
            under = h;
        }
        return best;
    }

    /// <summary>How much farther ahead (m) a blade laid across goes when it is turned <paramref name="skew"/> degrees, so the
    /// end turned toward the friend still passes before their arm, 0.35 m to the side.</summary>
    public static float SkewAhead(float skew) =>
        0.35f * MathF.Tan(MathF.Abs(skew) * MathF.PI / 180f);

    /// <summary>How far a point <paramref name="z"/> along and <paramref name="h"/> up from a box's middle lies off it.</summary>
    static float Gap(float z, float h, float wide, float thin)
    {
        float dz = Math.Max(Math.Abs(z) - wide, 0f);
        float dh = Math.Max(Math.Abs(h) - thin, 0f);
        return MathF.Sqrt(dz * dz + dh * dh);
    }

    /// <summary>How far before the mouth's spot (m, level toward the feeder) <see cref="FromAbove"/> brings an item's place
    /// down: the head's ball reaches 0.38 m out at its middle's height, and a Compass lying level toward them reaches
    /// 0.15-0.2 m past its place. At 0.3-0.52 m it came down onto the ball and lodged there, 0.3-0.37 m over the mouth,
    /// held 0.47-0.52 m off through all three tries (rig runs).</summary>
    public const float AboveOut = 0.65f;

    /// <summary>How far over a try's height (m) an item's place may be and still go straight in: a hand at its reach left
    /// the place 0.07 m over it, and the item never went in (rig runs).</summary>
    public const float AboveSlack = 0.08f;

    /// <summary>
    /// Where an item's place goes next when it is offered from above, to a friend who stands lower (#112, on a slope):
    /// over its try's height (<paramref name="height"/> off the mouth's spot), it goes down at
    /// least <see cref="AboveOut"/> before the mouth, toward the feeder's <paramref name="eye"/>; at that height it goes
    /// straight in. Brought straight to the mouth from above, it met the front of the head's ball, which reaches
    /// 0.38 m out over the mouth, and the friend's head held it 0.26-0.42 m off (dummy runs). Under the ball the way in is
    /// open.
    /// </summary>
    /// <param name="ahead">How far before the mouth (m, toward the feeder) the place ends: <see cref="Across"/>'s spot,
    /// clear of the chest, which kept a Compass 0.25 m off when its place went to the mouth's spot itself (rig runs).</param>
    public static Vector3 FromAbove(
        Vector3 mouth,
        Vector3 eye,
        Vector3 place,
        float height,
        float ahead = 0f
    )
    {
        var toEye = new Vector3(eye.X - mouth.X, 0f, eye.Z - mouth.Z);
        toEye = toEye.LengthSquared() < 1e-6f ? Vector3.Zero : Vector3.Normalize(toEye);
        var target = mouth + new Vector3(0f, height, 0f);
        if (place.Y - target.Y <= AboveSlack)
            return target + toEye * ahead;
        return target
            + toEye * Math.Max(Math.Max(Vector3.Dot(place - mouth, toEye), AboveOut), ahead);
    }

    /// <summary>The most an item is tipped down for <see cref="FromAbove"/> (deg, <see cref="TipToReach"/>).</summary>
    public const float MostTip = 40f;

    /// <summary>
    /// How far down (deg) to tip an item held <paramref name="item"/> m ahead of the hand, so the hand can bring it down
    /// <see cref="AboveOut"/> before a mouth <paramref name="drop"/> m under the eye and <paramref name="level"/> m out
    /// on the level, to within <see cref="AboveSlack"/> of the first try's height, from <paramref name="reach"/> m off the
    /// eye: 0 when it reaches with the item level. Level, the hand goes down and behind the eye there, and on a deep slope
    /// at world scale 1.10 it stopped at its reach with the item 0.45-0.5 m off the mouth (#418). Tipped, the item hangs
    /// under the hand, which then stays higher and nearer. At most <see cref="MostTip"/>, whole degrees.
    /// </summary>
    public static float TipToReach(float drop, float level, float item, float reach)
    {
        float down = drop - FirstHeight - AboveSlack;
        for (float tip = 0f; tip < MostTip; tip++)
        {
            float rad = tip * (MathF.PI / 180f);
            float behind = AboveOut + item * MathF.Cos(rad) - level;
            float under = down - item * MathF.Sin(rad);
            if (behind * behind + under * under <= reach * reach)
                return tip;
        }
        return MostTip;
    }

    /// <summary>The zone's exit radius (m, <c>SocialHands.FeedExitRadius</c>).</summary>
    public const float ExitRadius = 0.3f;
}
