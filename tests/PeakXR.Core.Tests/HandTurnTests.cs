namespace PeakXR.Core.Tests;

public class HandTurnTests
{
    const string Frame = "Steam Frame Controller OpenXR";
    const string Index = "Index Controller OpenXR";
    const string Touch = "Oculus Touch Controller OpenXR";

    /// <summary>A turn about X as SteamVR's render models give it: their Z points the other way, so the sign
    /// flips.</summary>
    static Quaternion X(float degrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitX, -degrees * UnityQuat.Deg2Rad);

    static Quaternion Yaw(float degrees) => UnityQuat.Euler(0f, degrees, 0f);

    static float Degrees(Vector3 a, Vector3 b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f))
        * UnityQuat.Rad2Deg;

    static float LiftOf(Quaternion turn) =>
        HandTurn.Above(UnityQuat.Rotate(turn, GripFrame.Fingers));

    // SteamVR's frame_controller render models: openxr_grip, openxr_aim, openxr_handmodel.
    static readonly Quaternion FrameGrip = X(2.8091f);
    static readonly Quaternion FrameAim = X(-40f);
    static readonly Quaternion FramePalm = X(-39.4f);

    static float OffTheAim(Quaternion turn) =>
        Degrees(
            UnityQuat.Rotate(FrameGrip * turn, GripFrame.Fingers),
            UnityQuat.Rotate(FrameAim, Vector3.UnitZ)
        );

    /// <summary>Reads the same poses until the turn settles; the number of reads that took.</summary>
    static int Settle(HandTurn hand, string device, Quaternion grip, Quaternion? palm)
    {
        for (int i = 1; i <= HandTurn.GiveUpReads; i++)
        {
            if (hand.Read(device, grip, palm))
                return i;
        }
        Assert.Fail("never settled");
        return 0;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SteamFrame_TheHandPointsAlongTheAim(bool palm)
    {
        // #423: both point where the player's hand points, and the bare grip leaves them 47 degrees apart.
        TestUtil.Near(47.2f, OffTheAim(Quaternion.Identity), 0.1f);

        var hand = new HandTurn();
        Settle(hand, Frame, FrameGrip, palm ? FramePalm : null);
        Assert.Equal(palm, hand.FromRuntime);
        float off = OffTheAim(hand.Turn);
        Assert.True(off < 1f, $"the hand's fingers point {off:0.0} deg off the aim");
    }

    [Fact]
    public void SteamFrame_TheConstantAppliesFromTheFirstRead()
    {
        var hand = new HandTurn();
        Assert.False(hand.Read(Frame, FrameGrip, null));
        Assert.True(hand.SteamFrame);
        TestUtil.Near(HandTurn.SteamFrameLift, LiftOf(hand.Turn), 0.01f);
        Assert.True(float.IsNaN(hand.PalmLift));
    }

    [Theory]
    [InlineData(2.8091f, -39.4f, 0f, 47.8f)] // Steam Frame
    [InlineData(20.6f, -39.4f, 0f, 30f)] // Touch
    [InlineData(15.392f, -40f, 5f, 34.6f)] // Index
    public void FromPalm_LiftsTheFingersOntoTheHandModel(
        float grip,
        float palm,
        float yaw,
        float lift
    )
    {
        var turn = HandTurn.FromPalm(X(grip), Yaw(yaw) * X(palm));
        TestUtil.Near(lift, LiftOf(turn), yaw == 0f ? 0.1f : 4f);
        Assert.True(HandTurn.Sane(turn));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SteamFrame_ThePalmKeepsFacingTheSameWay(bool left)
    {
        var palm = GripFrame.Palm(left);
        TestUtil.Near(palm, UnityQuat.Rotate(HandTurn.Lift(HandTurn.SteamFrameLift), palm));
        TestUtil.Near(palm, UnityQuat.Rotate(HandTurn.FromPalm(FrameGrip, FramePalm), palm));
    }

    [Fact]
    public void FromPalm_DoesNotDependOnHowTheControllerIsHeld()
    {
        var held = UnityQuat.Euler(35f, -120f, 70f);
        TestUtil.SameRotation(
            HandTurn.FromPalm(FrameGrip, FramePalm),
            HandTurn.FromPalm(held * FrameGrip, held * FramePalm),
            0.1f
        );
    }

    public static TheoryData<string, Quaternion> BadPalms =>
        new()
        {
            { "equal to the grip", FrameGrip },
            { "a Vive wand's, 86 degrees up", FrameGrip * X(-3.755f) },
            { "all zero", default },
            { "yawed 50 degrees", FramePalm * Yaw(50f) },
            { "20 degrees below the fingers", FrameGrip * X(-110f) },
        };

    [Theory]
    [MemberData(nameof(BadPalms))]
    public void SteamFrame_ARejectedPalmKeepsTheConstant(string why, Quaternion palm)
    {
        var hand = new HandTurn();
        Assert.Equal(HandTurn.GiveUpReads, Settle(hand, Frame, FrameGrip, palm));
        Assert.False(hand.FromRuntime, why);
        TestUtil.SameRotation(HandTurn.Lift(HandTurn.SteamFrameLift), hand.Turn);
    }

    [Theory]
    [InlineData(Touch, 20.6f, -39.4f, 30f)]
    [InlineData(Index, 15.392f, -40f, 34.6f)]
    public void OtherControllers_KeepTheirGripAndOnlyReportTheAngle(
        string device,
        float grip,
        float palm,
        float lift
    )
    {
        var hand = new HandTurn();
        Settle(hand, device, X(grip), X(palm));
        Assert.False(hand.SteamFrame);
        Assert.False(hand.FromRuntime);
        Assert.Equal(Quaternion.Identity, hand.Turn);
        TestUtil.Near(lift, hand.PalmLift, 0.1f);
    }

    [Fact]
    public void SteamFrame_ASwingingPalmIsNeverTaken()
    {
        var hand = new HandTurn();
        bool settled = false;
        for (int i = 0; i < HandTurn.GiveUpReads; i++)
            settled = hand.Read(Frame, FrameGrip, FramePalm * X(i % 8 < 4 ? 0f : 3f));
        Assert.True(settled);
        Assert.False(hand.FromRuntime);
        TestUtil.SameRotation(HandTurn.Lift(HandTurn.SteamFrameLift), hand.Turn);
    }

    [Fact]
    public void SteamFrame_AMissedPalmStartsTheSteadyRunOver()
    {
        var hand = new HandTurn();
        for (int i = 1; i < HandTurn.SteadyReads; i++)
            Assert.False(hand.Read(Frame, FrameGrip, FramePalm));
        Assert.False(hand.Read(Frame, FrameGrip, null));
        Assert.Equal(HandTurn.SteadyReads, Settle(hand, Frame, FrameGrip, FramePalm));
    }

    [Fact]
    public void SteamFrame_TenSteadyReadsSettleItOnce()
    {
        var palm = X(-30f);
        var hand = new HandTurn();
        Assert.Equal(HandTurn.SteadyReads, Settle(hand, Frame, FrameGrip, palm));
        Assert.True(hand.Settled);
        Assert.True(hand.FromRuntime);

        for (int i = 0; i < 2 * HandTurn.GiveUpReads; i++)
            Assert.False(hand.Read(Frame, FrameGrip, FramePalm));
        TestUtil.SameRotation(HandTurn.FromPalm(FrameGrip, palm), hand.Turn);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoNameChangesNothingAndAnotherControllerStartsOver(string none)
    {
        var hand = new HandTurn();
        Assert.False(hand.Read(none, FrameGrip, FramePalm));
        Assert.Equal(Quaternion.Identity, hand.Turn);

        Settle(hand, Frame, FrameGrip, X(-30f));
        var turn = hand.Turn;
        Assert.False(hand.Read(none, FrameGrip, null));
        Assert.False(hand.Read(Frame, FrameGrip, null));
        Assert.Equal(turn, hand.Turn);
        Assert.True(hand.FromRuntime);

        Assert.False(hand.Read(Index, X(15.392f), null));
        Assert.Equal(Quaternion.Identity, hand.Turn);
        Assert.False(hand.Settled);
        Assert.False(hand.FromRuntime);
        Assert.False(hand.SteamFrame);
    }

    [Fact]
    public void HandPitch_NegativeRaisesTheFingers()
    {
        // HandRig puts Avatar.HandPitch between the grip and the hand frame.
        var tweak = GripFrame.FromHand * UnityQuat.Euler(-10f, 0f, 0f);
        TestUtil.Near(10f, HandTurn.Above(UnityQuat.Rotate(tweak, Vector3.UnitZ)), 0.01f);
    }
}
