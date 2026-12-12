namespace PeakXR.Core.Tests;

public class HandScriptTests
{
    static readonly Vector3 A = new(0f, 1f, 0f);
    static readonly Vector3 B = new(0f, 1f, 2f);

    [Fact]
    public void Along_StartsAndEndsOnTheEndpoints()
    {
        TestUtil.Near(A, HandScript.Along(A, B, 0f));
        TestUtil.Near(B, HandScript.Along(A, B, 1f));
        TestUtil.Near(B, HandScript.Along(A, B, 3f));
        TestUtil.Near(A, HandScript.Along(A, B, -1f));
    }

    [Fact]
    public void Along_EasesInAndOut()
    {
        // Smoothstep: halfway at the midpoint, slower than linear near the ends.
        TestUtil.Near(new Vector3(0f, 1f, 1f), HandScript.Along(A, B, 0.5f));
        Assert.True(HandScript.Along(A, B, 0.1f).Z < 0.2f);
        Assert.True(HandScript.Along(A, B, 0.9f).Z > 1.8f);
    }

    [Theory]
    [InlineData(1f / 72f)]
    [InlineData(1f / 144f)]
    public void BandSpeed_BringsALaggingItemIntoTheBandFromFarWithoutPassingIt(float dt)
    {
        // #119, MP run 19: a standoff wound 1 cm a frame on the measured gap ran ahead of the arm, and the food met the
        // mouth. The hand's speed comes from the gap, so an item slower than any seen arm settles inside the band.
        const float low = 0.32f;
        const float high = 0.42f;
        const float armLag = 0.4f;
        float hand = 0.9f;
        float item = hand;
        float nearest = item;
        for (float t = 0f; t < 6f; t += dt)
        {
            hand -= HandScript.BandSpeed(item, low, high) * dt;
            item += (hand - item) * (dt / armLag);
            nearest = MathF.Min(nearest, item);
        }
        Assert.True(nearest > low, $"came within {nearest:0.000} m");
        Assert.InRange(item, low, high);
    }

    [Fact]
    public void BandSpeed_BacksOutOfAGapInsideTheBand()
    {
        Assert.True(HandScript.BandSpeed(0.2f, 0.32f, 0.42f) < 0f);
        Assert.True(HandScript.BandSpeed(0.9f, 0.32f, 0.42f) > 0f);
        Assert.Equal(0f, HandScript.BandSpeed(0.37f, 0.32f, 0.42f), 4);
    }

    [Fact]
    public void Approach_MovesThePointOntoTheTargetWithoutOvershoot()
    {
        var p = A;
        for (int i = 0; i < 200; i++)
        {
            p = HandScript.Approach(p, B, 8f, 1f / 90f);
            Assert.True(p.Z <= B.Z + 1e-5f);
        }
        TestUtil.Near(B, p, 1e-3f);
    }

    [Theory]
    [InlineData(350f, 20f, 30f)]
    [InlineData(20f, 350f, -30f)]
    [InlineData(90f, 60f, -30f)]
    [InlineData(0f, 180f, 180f)]
    public void YawDelta_WrapsAroundNorth(float from, float to, float expected)
    {
        TestUtil.Near(expected, SelfTestChecks.YawDelta(from, to));
    }

    [Fact]
    public void MaxThrowRange_FlatGroundIsVSquaredOverG()
    {
        TestUtil.Near(10f, SelfTestChecks.MaxThrowRange(10f, 0f, 10f));
    }

    [Fact]
    public void MaxThrowRange_GrowsWithLaunchHeight()
    {
        Assert.True(
            SelfTestChecks.MaxThrowRange(6f, 1.5f, 9.81f)
                > SelfTestChecks.MaxThrowRange(6f, 0f, 9.81f)
        );
        TestUtil.Near(0f, SelfTestChecks.MaxThrowRange(0f, 1.5f, 9.81f));
    }

    [Fact]
    public void BandGap_IsTheNearerOfTheItemAndItsPlace()
    {
        // #119, b48: the host's body kept the apple 0.72 m off while its place on the controller came to 0.22 m.
        TestUtil.Near(0.22f, HandScript.BandGap(0.72f, 0.22f));
        TestUtil.Near(0.30f, HandScript.BandGap(0.30f, 0.40f));
        // No held pose: the place is unknown, so the item's own gap.
        TestUtil.Near(0.72f, HandScript.BandGap(0.72f, float.PositiveInfinity));
    }

    [Fact]
    public void BandGap_SteeringNeverDrivesAKeptItemsPlaceIntoTheZone()
    {
        // The item stuck at 0.72 m on the host's body, its place following the hand from 0.9 m: steered by the item
        // alone the hand ran on to the full hold and the place reached the 0.22 m zone (b48); by BandGap it settles in
        // the band.
        const float low = 0.32f,
            high = 0.42f;
        float place = 0.9f;
        for (int i = 0; i < 600; i++)
            place -= HandScript.BandSpeed(HandScript.BandGap(0.72f, place), low, high) / 60f;
        Assert.InRange(place, low, high);
    }

    [Theory]
    [InlineData(1f / 25f, 0.3f)]
    [InlineData(1f / 72f, 0.3f)]
    [InlineData(1f / 45f, 0.1f)]
    public void Steer_BringsALaggingItemOntoItsTargetAndKeepsItThere(float dt, float lag)
    {
        // #149: a step of 5 cm a frame on the measured error wound up against the arm's lag, and the Compass ended
        // 0.12 to 0.42 m from the hand by chance.
        var hand = new Vector3(0.3f, -0.6f, 0f);
        var item = hand;
        var target = new Vector3(-0.1f, 0f, 0.5f);
        for (float t = 0f; t < 4f; t += dt)
        {
            hand += HandScript.Steer(target - item, dt);
            item += (hand - item) * MathF.Min(1f, dt / lag);
            if (t > 3f)
                Assert.True(Vector3.Distance(item, target) < 0.03f, $"{t:0.0} s");
        }
    }

    [Fact]
    public void Steer_NeverRunsFasterThanAPlayersHand()
    {
        Assert.Equal(0.6f * 0.02f, HandScript.Steer(new Vector3(0f, 0f, 9f), 0.02f).Length(), 5);
    }
}
