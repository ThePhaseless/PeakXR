namespace PeakXR.Core.Tests;

public class SweepContactTests
{
    // A mid capsule (a torso or leg) and a foot sphere, swept forward; the game's 50 degree walk limit.
    private static readonly Vector3 MidA = new(0f, 1f, 0f);
    private static readonly Vector3 MidB = new(0f, 1.5f, 0f);
    private static readonly Vector3 Foot = new(0f, 0.1f, 0f);
    private static readonly Vector3 Forward = new(0f, 0f, 1f);
    private static readonly Vector3 Facing = new(0f, 0f, -1f);
    private const float Radius = 0.1f;
    private const float MaxAngle = 50f;

    private static string Mid(Vector3 point, Vector3 normal) =>
        SweepContact.Ignored(MidA, MidB, Radius, point, normal, Forward, MaxAngle);

    private static string OnFoot(Vector3 point, Vector3 normal) =>
        SweepContact.Ignored(Foot, Foot, Radius, point, normal, Forward, MaxAngle);

    [Fact]
    public void AWallFacingTheMove_Refuses() =>
        Assert.Null(Mid(new Vector3(0f, 1.2f, 0.1f), Facing));

    // #196: limbs reach a wall before the head, so a foot at a wall refuses like any other part.
    [Fact]
    public void AFootAgainstAWallOverItsSole_Refuses() =>
        Assert.Null(OnFoot(new Vector3(0f, 0.08f, 0.098f), Facing));

    [Fact]
    public void TheFloorUnderTheFoot_IsGround() =>
        Assert.Equal("ground", OnFoot(Vector3.Zero, new Vector3(0f, 1f, 0f)));

    [Fact]
    public void AWalkableSlopeAhead_IsGround()
    {
        float rad = 40f * MathF.PI / 180f;
        var n = new Vector3(0f, MathF.Cos(rad), -MathF.Sin(rad));
        Assert.Equal("ground", OnFoot(Foot - n * Radius, n));
    }

    [Fact]
    public void ASteepBankFacingTheMove_Refuses() =>
        Assert.Null(Mid(new Vector3(0f, 1.2f, 0.1f), new Vector3(0f, 0.5f, -0.866f)));

    [Fact]
    public void ASteepContactJustOverTheSole_IsLow() =>
        Assert.Equal("low", OnFoot(new Vector3(0f, 0.02f, 0.06f), Facing));

    [Theory]
    [InlineData(0.029f, "low")]
    [InlineData(0.031f, null)]
    public void TheSoleBand_EndsThreeCentimetresUp(float overSole, string expected) =>
        Assert.Equal(expected, OnFoot(new Vector3(0f, overSole, 0.06f), Facing));

    [Fact]
    public void AWallAcrossTheMove_IsGrazing() =>
        Assert.Equal("grazing", Mid(new Vector3(0f, 1.2f, 0.1f), new Vector3(1f, 0f, 0f)));

    [Theory]
    [InlineData(0.957027f, -0.29f, "grazing")]
    [InlineData(0.9539392f, -0.3f, "grazing")]
    [InlineData(0.9506314f, -0.31f, null)]
    public void OnlyAContactPastThirtyPercentIntoTheMove_Refuses(
        float x,
        float z,
        string expected
    ) => Assert.Equal(expected, Mid(new Vector3(0f, 1.2f, 0.1f), new Vector3(x, 0f, z)));

    [Fact]
    public void AWallBehind_IsGrazing() =>
        Assert.Equal("grazing", Mid(new Vector3(0f, 1.2f, 0.1f), new Vector3(0f, 0f, 1f)));

    [Fact]
    public void AnOverhangFacingDownAndTowardTheMove_Refuses() =>
        Assert.Null(Mid(new Vector3(0f, 1.2f, 0.1f), new Vector3(0f, -0.6f, -0.8f)));

    // #196: the head's cast reported the beach and luggage metres away; such a hit never refuses.
    [Fact]
    public void AHitFarOffTheShape_IsStray() =>
        Assert.Equal("stray", Mid(new Vector3(0f, 1.2f, 2f), Facing));

    [Fact]
    public void AFarHitOnAWalkableNormal_IsStillStray() =>
        Assert.Equal("stray", Mid(new Vector3(0f, 1.2f, 2f), new Vector3(0f, 1f, 0f)));

    [Theory]
    [InlineData(0.119f, null)]
    [InlineData(0.121f, "stray")]
    public void TheStrayGap_IsTwoCentimetresPastTheRadius(float off, string expected) =>
        Assert.Equal(expected, Mid(new Vector3(0f, 1.2f, off), Facing));

    [Fact]
    public void ANaNPoint_IsStray() => Assert.Equal("stray", Mid(new Vector3(float.NaN), Facing));

    [Fact]
    public void ANaNPose_IsStray()
    {
        var nan = new Vector3(float.NaN);
        Assert.Equal(
            "stray",
            SweepContact.Ignored(
                nan,
                nan,
                Radius,
                new Vector3(0f, 1.2f, 0.1f),
                Facing,
                Forward,
                MaxAngle
            )
        );
    }
}
