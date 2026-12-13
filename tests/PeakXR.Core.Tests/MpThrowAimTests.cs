namespace PeakXR.Core.Tests;

public class MpThrowAimTests
{
    [Fact]
    public void RightHandTurnsRightFirstThenAlternatesAndWidens()
    {
        var yaws = new float[MpThrowAim.Count];
        for (int i = 0; i < yaws.Length; i++)
            yaws[i] = MpThrowAim.Heading(i, itemInLeftHand: false);

        Assert.Equal(new[] { 60f, -60f, 90f, -90f, 120f, -120f, 150f, -150f, 180f }, yaws);
        Assert.Equal(MpThrowAim.Most, yaws[^1]);
    }

    [Fact]
    public void LeftHandMirrorsTheRight()
    {
        for (int i = 0; i < MpThrowAim.Count; i++)
            Assert.Equal(-MpThrowAim.Heading(i, false), MpThrowAim.Heading(i, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoHeadingComesNearerTheHostThanAside(bool left)
    {
        for (int i = 0; i < MpThrowAim.Count; i++)
            Assert.InRange(Math.Abs(MpThrowAim.Heading(i, left)), MpThrowAim.Aside, 180f);
    }
}

/// <summary>
/// vr.249b's judge (#30): a client's button throw flies along the hand's aim, not toward where the look turned. The
/// staged throw releases with the look about 55 degrees off the aim and still turning toward it, so the master's copy
/// of the look (one package behind) sits farther off than the client's.
/// </summary>
public class MpThrowAimJudgeTests
{
    // Any force values: the flight's yaw depends on their ratio to the launch, and the launch here is all look speed.
    const float MinForce = 2f;
    const float MaxForce = 30f;
    const float Multiplier = 1f;
    const float Charge = 0.6f;

    static Vector3 Yaw(float degrees) =>
        new(MathF.Sin(degrees * MathF.PI / 180f), 0f, MathF.Cos(degrees * MathF.PI / 180f));

    static float LookSpeed(float charge) =>
        HandThrow.LookSpeed(charge, MinForce, MaxForce, Multiplier);

    /// <summary>The button throw's launch: the charge's force along the hand's aim (InteractPatches.AimButtonThrow),
    /// the item at rest in the hand.</summary>
    static Vector3 Launch(Vector3 aim) => aim * LookSpeed(Charge);

    /// <summary>What lands on the master: the sent velocity plus the sent charge's force along its copy of the look
    /// (CharacterItems.cs:391-395, :426).</summary>
    static Vector3 OnMaster(Vector3 sent, float sentCharge, Vector3 masterLook) =>
        sent + Vector3.Normalize(masterLook) * LookSpeed(sentCharge);

    /// <summary>Before abe301d0: the charge kept, the look force taken off along the client's own look.</summary>
    static Vector3 OldFlight(Vector3 aim, Vector3 look, Vector3 masterLook) =>
        OnMaster(Launch(aim) - Vector3.Normalize(look) * LookSpeed(Charge), Charge, masterLook);

    static Vector3 FixedFlight(Vector3 aim, Vector3 look, Vector3 masterLook)
    {
        float charge = Charge;
        var sent = HandThrow.Release(Launch(aim), look, LookSpeed(charge), ref charge, 0f);
        return OnMaster(sent, charge, masterLook);
    }

    [Fact]
    public void OldFormulaWithTheLookTurningTowardTheAimFails()
    {
        var aim = Yaw(0f);
        var look = Yaw(55f);
        var masterLook = Yaw(75f); // 20 degrees behind a look turning toward the aim
        var flight = OldFlight(aim, look, masterLook);

        Assert.InRange(MpThrowAim.FlatOff(flight, aim), 11f, 13f);
        Assert.False(MpThrowAim.Judge(flight, aim, look));
    }

    [Fact]
    public void ChargeZeroReleasePasses()
    {
        var aim = Yaw(0f);
        var look = Yaw(55f);
        var flight = FixedFlight(aim, look, Yaw(75f));

        Assert.True(MpThrowAim.FlatOff(flight, aim) < 0.01f);
        Assert.True(MpThrowAim.Judge(flight, aim, look));
    }

    [Fact]
    public void OldFormulaWithAStaticLookPassesWhichIsWhyTheFlickIsStaged()
    {
        var aim = Yaw(0f);
        var look = Yaw(55f);

        Assert.True(MpThrowAim.Judge(OldFlight(aim, look, look), aim, look));
    }

    [Fact]
    public void OldFormulaWithTheLookTurningAwayStaysUnderTheLimitWhichIsWhyTheFlickTurnsTowardTheAim()
    {
        // Look 50 degrees off and flicked farther away: by the frame the master's copy is 20 degrees behind, the look
        // is 70 off, and the error stays under 8 degrees.
        var aim = Yaw(0f);
        var look = Yaw(70f);
        var flight = OldFlight(aim, look, Yaw(50f));

        Assert.True(MpThrowAim.FlatOff(flight, aim) < 8f);
        Assert.True(MpThrowAim.Judge(flight, aim, look));
    }

    [Fact]
    public void GravityDropIsIgnored()
    {
        var aim = Yaw(0f);
        var flight = Yaw(5f) * 10f + new Vector3(0f, -20f, 0f);

        Assert.Equal(5f, MpThrowAim.FlatOff(flight, aim), 3);
        Assert.True(MpThrowAim.Judge(flight, aim, Yaw(55f)));
    }

    [Fact]
    public void ALevelLessDirectionIsOffEverything()
    {
        Assert.Equal(180f, MpThrowAim.FlatOff(Vector3.UnitY, Yaw(0f)));
        Assert.Equal(180f, MpThrowAim.FlatOff(Yaw(0f), Vector3.Zero));
    }
}
