namespace PeakXR.Core.Tests;

public class MouthTriesTests
{
    const float Dt = 0.02f;

    static void Run(MouthTries t, float gap, float place, float seconds)
    {
        for (float s = 0f; s < seconds; s += Dt)
            t.Update(gap, place, Dt);
    }

    [Fact]
    public void AnItemInTheZone_CountsItsRest_AndNeverDrawsBack()
    {
        var t = new MouthTries();
        Run(t, 0.15f, 0f, 2f);
        Assert.InRange(t.Rested, 1.9f, 2.1f);
        Assert.False(t.Back);
        Assert.Equal(0, t.Try);
    }

    [Fact]
    public void AnItemTheFriendsBodyKeepsOff_IsNoRest_AndIsBroughtInAgain()
    {
        // #112, #224: the Compass 0.83 m from the mouth with its place on it counted as "at the mouth".
        var t = new MouthTries();
        Run(t, 0.83f, 0f, MouthTries.KeptFor + 2f * Dt);
        Assert.Equal(0f, t.Rested);
        Assert.True(t.Back);
        Assert.Equal(1, t.Try);
        Run(t, 0.9f, 0.6f, MouthTries.BackFor + 2f * Dt);
        Assert.False(t.Back);
        Run(t, 0.18f, 0f, 1f);
        Assert.True(t.Rested > 0.9f);
    }

    [Fact]
    public void TheLastTry_StaysAtTheMouth()
    {
        var t = new MouthTries();
        Run(t, 0.5f, 0f, 20f);
        Assert.True(t.Last);
        Assert.False(t.Back);
    }

    [Fact]
    public void TheZone_IsEnteredAtItsRadius_AndLeftPastItsExit()
    {
        var t = new MouthTries();
        Run(t, 0.26f, 0f, 0.5f);
        Assert.Equal(0f, t.Rested);
        Run(t, 0.2f, 0f, 0.5f);
        Run(t, 0.26f, 0f, 0.5f);
        Assert.InRange(t.Rested, 0.9f, 1.1f);
        Run(t, 0.35f, 0f, 2f * Dt);
        Assert.Equal(0f, t.Rested);
        Assert.InRange(t.Longest, 0.9f, 1.1f);
    }

    [Fact]
    public void AnItemWithItsPlaceElsewhere_IsNotAtTheMouth()
    {
        // #119: the food on the friend with the controller 0.63 m off.
        var t = new MouthTries();
        Run(t, 0.1f, 0.63f, 1f);
        Assert.Equal(0f, t.Rested);
        Assert.False(t.Back);
    }

    /// <summary>How near (m) the mouth's spot a ball-shaped item of <paramref name="radius"/> comes, its middle held
    /// <paramref name="height"/> over the spot, before it meets the friend's head.</summary>
    static float NearestGap(float height, float radius)
    {
        float apart = WitnessSight.HeadRadius + radius;
        float up = WitnessSight.HeadOver - height;
        float level = MathF.Sqrt(MathF.Max(0f, apart * apart - up * up));
        return MathF.Max(0f, MathF.Sqrt(level * level + height * height) - radius);
    }

    [Fact]
    public void TheFirstTry_IsTheOneTheHeadLeavesOpen()
    {
        // #112: a Compass brought in level with the mouth stopped 0.27 m off it in b62.
        var t = new MouthTries();
        Assert.InRange(NearestGap(0f, 0.1f), 0.25f, 0.28f);
        Assert.True(NearestGap(t.Height, 0.1f) < HandOver.PlaceRadius - 0.05f);
        for (; !t.Last; Run(t, 0.9f, 0.6f, MouthTries.BackFor + 2f * Dt))
        {
            Assert.True(Math.Abs(t.Height) < HandOver.PlaceRadius);
            t.GiveUp();
        }
        Assert.True(Math.Abs(t.Height) < HandOver.PlaceRadius);
    }

    [Fact]
    public void EveryTry_AimsWhereACompassGetsIn()
    {
        // #112, b66: 0.23 and 0.26 m from the mouth after three tries, two of which the head's ball shuts.
        const float Compass = 0.17f;
        Assert.True(NearestGap(0f, Compass) > HandOver.PlaceRadius);
        Assert.True(NearestGap(0.12f, Compass) > HandOver.PlaceRadius);
        for (var t = new MouthTries(); ; Run(t, 0.9f, 0.6f, MouthTries.BackFor + 2f * Dt))
        {
            Assert.True(NearestGap(t.Height, Compass) < HandOver.PlaceRadius - 0.03f);
            if (t.Last)
                break;
            t.GiveUp();
        }
    }

    /// <summary>The food of feed-fetch-front with its place past the friend, lowered frame by frame until it is in the
    /// zone; how far under the mouth that took, or null when it never came.</summary>
    static float? LoweredInto(float radius)
    {
        float under = MouthTries.UnderFrom;
        for (float s = 0f; s < 5f; s += Dt)
        {
            bool inZone = NearestGap(-under, radius) <= HandOver.PlaceRadius;
            if (inZone)
                return under;
            under = MouthTries.Lower(under, inZone, Dt);
        }
        return null;
    }

    [Fact]
    public void FoodCarriedPastTheMouth_IsKeptOffLevelWithIt_AndComesInFromUnderIt()
    {
        // feed-fetch-front in b62: a TrailMix (half its box 0.16 m) level with the mouth stopped 0.23 and 0.40 m off.
        Assert.True(NearestGap(0f, 0.16f) > HandOver.PlaceRadius + 0.04f);
        Assert.Equal(MouthTries.UnderFrom, LoweredInto(0.16f));
        // A bigger one, as a box lying across, needs the hand lower still.
        Assert.True(LoweredInto(0.3f) > MouthTries.UnderFrom);
    }

    [Fact]
    public void Lowering_StopsInTheZone_AndAtItsMost()
    {
        Assert.Equal(0.2f, MouthTries.Lower(0.2f, true, 1f));
        Assert.Equal(0.2f + MouthTries.UnderSpeed * Dt, MouthTries.Lower(0.2f, false, Dt), 5);
        Assert.Equal(MouthTries.UnderMost, MouthTries.Lower(0.2f, false, 60f));
    }

    // The ritual dagger's blade as its idle animation holds it, in the blade's own frame (RitualDagger's
    // StoneDagger/Blade mesh and the RitualDaggerIdle clip, resources.assets): half length, width and thickness, and the
    // grip from the blade's middle, as LayAcross lays it: broad side upright, the fist to the side and above.
    static readonly Vector3 Half = new(0.718f, 0.197f, 0.104f);
    static readonly Vector3 Grip = new(0.33f, 0.157f, 0.006f);

    // The same blade boxed along the item's axes, 19 degrees off it: what the step read in b66.
    static readonly Vector3 LeaningHalf = new(0.725f, 0.328f, 0.409f);

    /// <summary>The friend's colliders about the mouth's spot, A toward +Z: head, chest, waist and hanging upper arms (the
    /// Character prefab's RigColliders).</summary>
    static readonly (Vector3 A, Vector3 B, float Radius)[] Friend =
    {
        (new(0f, 0.317f, 0f), new(0f, 0.317f, 0f), WitnessSight.HeadRadius),
        (new(-0.116f, -0.147f, 0f), new(0.116f, -0.147f, 0f), MouthTries.ChestRadius),
        (new(-0.15f, -0.396f, 0f), new(0.15f, -0.396f, 0f), 0.1225f),
        (new(-0.28f, -0.15f, 0f), new(-0.36f, -0.5f, 0f), 0.1f),
        (new(0.28f, -0.15f, 0f), new(0.36f, -0.5f, 0f), 0.1f),
    };

    /// <summary>How deep (m) the dagger's box, its middle at <paramref name="at"/>, is in the friend; 0 clear.</summary>
    static float Depth(Vector3 at, Quaternion turn)
    {
        float worst = 0f;
        foreach (var part in Friend)
            for (int i = 0; i <= 8; i++)
            {
                var p = Vector3.Transform(
                    Vector3.Lerp(part.A, part.B, i / 8f) - at,
                    Quaternion.Conjugate(turn)
                );
                var off = Vector3.Max(Vector3.Abs(p) - Half, Vector3.Zero);
                worst = MathF.Max(worst, part.Radius - off.Length());
            }
        return worst;
    }

    /// <summary>The feed zone's measure (SocialHands.ItemBounds): the box along the world's axes, 0.75 the size about the
    /// grip, from the mouth, for a friend who faces <paramref name="yaw"/> degrees off them.</summary>
    static float Zone(Vector3 at, Quaternion turn, float yaw)
    {
        var world = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180f);
        var q = world * turn;
        var grip = at + Vector3.Transform(Grip, turn);
        var middle = Vector3.Transform(grip + (at - grip) * 0.75f, world);
        var extent =
            0.75f
            * (
                Vector3.Abs(Vector3.Transform(Vector3.UnitX * Half.X, q))
                + Vector3.Abs(Vector3.Transform(Vector3.UnitY * Half.Y, q))
                + Vector3.Abs(Vector3.Transform(Vector3.UnitZ * Half.Z, q))
            );
        return Vector3.Max(Vector3.Abs(middle) - extent, Vector3.Zero).Length();
    }

    [Fact]
    public void AnUprightDagger_StopsOnTheHead_OutsideTheZone()
    {
        // #224: at every height a try used, the nearest place clear of the friend. Two rounds read 0.40 m.
        var up = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        foreach (float height in new[] { -0.12f, 0f, 0.12f })
        {
            float z = 0f;
            while (Depth(new Vector3(0f, height, z), up) > 0f)
                z += 0.005f;
            Assert.True(Zone(new Vector3(0f, height, z), up, 0f) > HandOver.PlaceRadius);
        }
    }

    [Fact]
    public void ADaggerLaidAcross_ReachesTheZone_WhicheverWayTheFriendFaces()
    {
        float near = MouthTries.Across(Half.Z, Half.Y, 0.75f, out float ahead, out float under);
        Assert.InRange(near, 0f, HandOver.PlaceRadius);
        for (float yaw = -90f; yaw <= 90f; yaw += 5f)
        {
            float best = float.MaxValue;
            for (var t = new MouthTries(across: true); ; )
            {
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, t.Skew * MathF.PI / 180f);
                var at = new Vector3(0f, -under, ahead + MouthTries.SkewAhead(t.Skew));
                Assert.Equal(0f, Depth(at, turn));
                best = MathF.Min(best, Zone(at, turn, yaw));
                if (t.Last)
                    break;
                t.GiveUp();
                Run(t, 0.9f, 0.9f, MouthTries.BackFor + 2f * Dt);
            }
            // With room for a swaying friend and an item that lags its hand by up to 0.1 m beside a body (b66).
            Assert.True(best < HandOver.PlaceRadius - 0.09f, $"{best} m at {yaw} deg");
        }
    }

    [Fact]
    public void TheBoxAboutALeaningBlade_HoldsItTooFarOff()
    {
        // #224, b66: 0.55 m before the mouth and 0.38 m under it in five rounds; the blade's own box goes much nearer.
        MouthTries.Across(LeaningHalf.Z, LeaningHalf.Y, 0.75f, out float ahead, out float under);
        Assert.InRange(ahead, 0.5f, 0.6f);
        Assert.InRange(under, 0.33f, 0.43f);
        float near = MouthTries.Across(Half.Z, Half.Y, 0.75f, out ahead, out under);
        Assert.InRange(near, 0f, HandOver.PlaceRadius - 0.02f);
        Assert.True(ahead < 0.4f);
        Assert.True(under < 0.3f);
    }

    [Fact]
    public void ABladeThatDoesNotReachTheZone_IsTurnedForTheNextTry()
    {
        // Its place past the zone too, which any other item waits out on its first try.
        var t = new MouthTries(across: true);
        float first = t.Skew;
        Run(t, 0.24f, 0.24f, 3f);
        Assert.Equal(1, t.Try);
        Assert.Equal(-first, t.Skew);
        Assert.Equal(0f, t.Height);
        var plain = new MouthTries();
        Run(plain, 0.24f, 0.24f, 3f);
        Assert.Equal(0, plain.Try);
        Assert.Equal(0f, plain.Skew);
    }

    // A friend 0.4 m lower on a slope (#112): their mouth at the origin, A's eye up the slope along +z.
    static readonly System.Numerics.Vector3 Eye = new(0f, 0.4f, 0.5f);

    [Theory]
    // A usual slope: the hand reaches with the item level, at either world scale's reach.
    [InlineData(0.45f, 0.55f, 0.754f, 0f)]
    [InlineData(0.45f, 0.55f, 0.662f, 0f)]
    // #418 at 1.10: the mouth 0.57 m under the eye, 0.47 m out; level the hand needed 0.8 m of its 0.66 m.
    [InlineData(0.57f, 0.47f, 0.662f, 28f)]
    [InlineData(0.51f, 0.44f, 0.662f, 25f)]
    // Out of reach even tipped: as far as it goes.
    [InlineData(0.9f, 0.4f, 0.662f, MouthTries.MostTip)]
    public void TipToReach_TipsTheItemOnlyAsFarAsTheHandNeeds(
        float drop,
        float level,
        float reach,
        float expected
    ) => Assert.Equal(expected, MouthTries.TipToReach(drop, level, 0.34f, reach));

    [Fact]
    public void FromAbove_AnItemOverTheMouthGoesOutBeforeTheHeadAndDown()
    {
        // 0.2 m out and 0.3 m up: inside the reach of the head's ball (0.38 m round a point 0.32 m up).
        var to = MouthTries.FromAbove(default, Eye, new(0f, 0.3f, 0.2f), -0.12f);
        Assert.Equal(new System.Numerics.Vector3(0f, -0.12f, MouthTries.AboveOut), to);
    }

    [Fact]
    public void FromAbove_FarOutItGoesStraightDown()
    {
        var to = MouthTries.FromAbove(default, Eye, new(0f, 0.3f, 0.8f), -0.12f);
        Assert.Equal(0.8f, to.Z, 3);
        Assert.Equal(-0.12f, to.Y, 3);
    }

    [Fact]
    public void FromAbove_DownAtItsHeightItGoesIn()
    {
        var to = MouthTries.FromAbove(default, Eye, new(0f, -0.1f, 0.5f), -0.12f);
        Assert.Equal(new System.Numerics.Vector3(0f, -0.12f, 0f), to);
    }

    [Fact]
    public void FromAbove_EndsAtItsSpotBeforeTheMouth()
    {
        // Across's spot for a Compass: its middle before the mouth and under it, clear of the chest and the head's ball.
        var to = MouthTries.FromAbove(default, Eye, new(0f, -0.06f, 0.5f), -0.05f, 0.2f);
        Assert.Equal(new System.Numerics.Vector3(0f, -0.05f, 0.2f), to);
    }

    [Fact]
    public void FromAbove_GoesDownNoNearerThanItsSpot()
    {
        var to = MouthTries.FromAbove(default, Eye, new(0f, 0.3f, 0.2f), -0.05f, 0.9f);
        Assert.Equal(0.9f, to.Z, 3);
        Assert.Equal(-0.05f, to.Y, 3);
    }
}
