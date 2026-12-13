using System;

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

    /// <summary>Where each try aims off the mouth's height (m): from a little below, on it, from a little above. Less than
    /// the zone's radius, so the place on the controller still counts as at the mouth.</summary>
    static readonly float[] Heights = { -0.12f, 0f, 0.12f };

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
    public float Height => Heights[Try];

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
        keptFor = held && !inZone ? keptFor + dt : 0f;
        if (keptFor >= KeptFor)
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

    /// <summary>The zone's exit radius (m, <c>SocialHands.FeedExitRadius</c>).</summary>
    public const float ExitRadius = 0.3f;
}
