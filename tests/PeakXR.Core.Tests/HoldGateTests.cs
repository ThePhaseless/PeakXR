namespace PeakXR.Core.Tests;

public class HoldGateTests
{
    [Theory]
    // A dropped or held item rolling under the foot: the game stands no body on it (CharacterMovement.StandableRig).
    [InlineData(1f, false, false)]
    [InlineData(500f, false, false)]
    // What it does stand on: anything heavier, and what the level moves itself.
    [InlineData(501f, false, true)]
    [InlineData(1f, true, true)]
    public void OnlyWhatTheGameStandsOn_CarriesTheBody(float mass, bool kinematic, bool carries)
    {
        Assert.Equal(carries, HoldGate.Carries(mass, kinematic));
    }

    [Fact]
    public void AnOutsideForce_ClosesTheGate()
    {
        // Wind under BodyHold's cap never reads as a kick, so only this gate keeps the hold off it (#139).
        var i = Calm();
        i.Outside = true;
        Assert.False(HoldGate.Free(i));
        Assert.Equal("outside", HoldGate.Why(i));
    }

    [Theory]
    // #378: the player's own arms never move the body. What the still world pushes them with (ArmGround.Push: no climb
    // grip, ledge walk or friend body feeds it) is answered while the hold is not holding: idle, in its cooldown, with
    // the gate shut by a landing's shove or another outside force, in the air, in water.
    [InlineData(null)]
    [InlineData("shove")]
    [InlineData("outside")]
    [InlineData("airborne")]
    [InlineData("not upright")]
    [InlineData("water")]
    [InlineData("slide")]
    [InlineData("slope")]
    public void TheArmsWallPush_IsAnsweredWhileTheHoldIsAway(string gateWhy)
    {
        var arms = new System.Numerics.Vector2(0f, -3f);
        Assert.Equal(-arms, HoldGate.ArmsCounter(gateWhy, holding: false, arms));
    }

    [Theory]
    // The hold holds its anchor itself: answered on top, the counter pressed the body into the wall and the wall's
    // push on the arms grew fivefold (vr.309d after the snap: 9.3 m/s^2 against 1.8).
    [InlineData(null, true)]
    // A walk into a wall with the arms in front: the wall stops the walk through them, as in vanilla (vr.309d: arms'
    // push 27-40 m/s^2 against 14-21, stick share 0.03 m against 0.15-0.18).
    [InlineData(HoldGate.MoveInputReason, false)]
    // Carried by a friend or a moving rig, the body goes where the carrier takes it (HoldGate.Carries).
    [InlineData("carried", false)]
    // A warp lands the arms overlapping the geometry: one step's overlap impulse (143.6 m/s^2 at vr.623's warp) is no
    // push of the player's, and answered it threw the body 1.5 m up.
    [InlineData("warping", false)]
    public void TheArmsWallPush_IsLeftAlone_WhileHeldWalkingCarriedOrWarping(
        string gateWhy,
        bool holding
    )
    {
        var arms = new System.Numerics.Vector2(0f, -3f);
        Assert.Equal(System.Numerics.Vector2.Zero, HoldGate.ArmsCounter(gateWhy, holding, arms));
    }

    [Fact]
    public void AnOverlapSpike_IsAnsweredOnlyUpToTheCap()
    {
        // The real pushes logged peak at 33.7 m/s^2; an overlap impulse (143.6) is clamped, its direction kept.
        var spike = new System.Numerics.Vector2(143.6f, 0.5f);
        var counter = HoldGate.ArmsCounter(null, holding: false, spike);
        Assert.Equal(HoldGate.ArmsCounterMost, counter.Length(), 3);
        Assert.True(
            System.Numerics.Vector2.Dot(counter, -spike) / (counter.Length() * spike.Length())
                > 0.9999f
        );
    }

    [Fact]
    public void ARealPush_PassesUnderTheCap()
    {
        var push = new System.Numerics.Vector2(0f, -40f);
        Assert.Equal(-push, HoldGate.ArmsCounter("shove", holding: false, push));
    }

    static HoldInputs Calm() =>
        new()
        {
            Grounded = true,
            Upright = true,
            WaterBlend = 1f,
            SinceFallSlide = 10f,
            SinceBounce = 10f,
            SlopeDeg = 5f,
            MaxSlopeDeg = 50f,
        };

    [Fact]
    public void TurnFree_AStanceStepUnderTwoHands_IgnoresItsOwnMoveInput()
    {
        // The room-scale step writes the move input; squaring the chest to the head swung the item's hands off (#269).
        var i = Calm();
        i.MoveInput = true;
        Assert.True(HoldGate.TurnFree(i, true));
        Assert.False(HoldGate.TurnFree(i, false));
        Assert.False(HoldGate.Free(i));
    }

    [Fact]
    public void TurnFree_AStepInTheAir_StaysClosed()
    {
        var i = Calm();
        i.MoveInput = true;
        i.Grounded = false;
        i.SinceGrounded = 1f;
        Assert.False(HoldGate.TurnFree(i, true));
        Assert.Equal("airborne", HoldGate.Why(i));
    }

    [Fact]
    public void TurnFree_WithNoStep_IsFree()
    {
        var calm = Calm();
        var outside = Calm();
        outside.Outside = true;
        foreach (var i in new[] { calm, outside })
        {
            Assert.Equal(HoldGate.Free(i), HoldGate.TurnFree(i, false));
            Assert.Equal(HoldGate.Free(i), HoldGate.TurnFree(i, true));
        }
    }

    [Fact]
    public void StandingOnFlatGround_Free() => Assert.True(HoldGate.Free(Calm()));

    [Fact]
    public void Airborne_NotFree()
    {
        var i = Calm();
        i.Grounded = false;
        i.SinceGrounded = 1f;
        Assert.False(HoldGate.Free(i));
    }

    [Fact]
    public void AOneStepGroundDrop_KeepsTheGateOpen()
    {
        // isGrounded drops for one physics step (CharacterMovement.cs:757): one 50 Hz step is no airborne body (#169 F8).
        var i = Calm();
        i.Grounded = false;
        i.SinceGrounded = 0.02f;
        Assert.True(HoldGate.Free(i), HoldGate.Why(i));
    }

    [Fact]
    public void PastTheGrace_ItCloses()
    {
        var i = Calm();
        i.Grounded = false;
        i.SinceGrounded = 0.12f;
        Assert.False(HoldGate.Free(i));
        Assert.Equal("airborne", HoldGate.Why(i));
    }

    [Fact]
    public void AShove_ClosesTheGate()
    {
        // A fast unflagged push: the hold never pulls the body back against it.
        var i = Calm();
        i.Shove = true;
        Assert.False(HoldGate.Free(i));
        Assert.Equal("shove", HoldGate.Why(i));
    }

    [Fact]
    public void RagdolledOrClimbing_NotFree()
    {
        // Upright is rig.camera's: ragdoll control, climbing, rope, vine, climb handle, gliding.
        var i = Calm();
        i.Upright = false;
        Assert.False(HoldGate.Free(i));
    }

    [Fact]
    public void MoveInput_NotFree()
    {
        var i = Calm();
        i.MoveInput = true;
        Assert.False(HoldGate.Free(i));
    }

    [Fact]
    public void Carried_NotFree()
    {
        var i = Calm();
        i.Carried = true;
        Assert.False(HoldGate.Free(i));
    }

    [Fact]
    public void InWater_NotFree()
    {
        // CharacterData.inWater is the animator's blend: WaterZone writes 0.25 deep or 0.3 shallow (WaterZone.cs:126,
        // :130), and CharacterAnimations puts 1 back every frame (CharacterAnimations.cs:283-284).
        var i = Calm();
        i.WaterBlend = 0.25f;
        Assert.False(HoldGate.Free(i));
        i.WaterBlend = 0.3f;
        Assert.False(HoldGate.Free(i));
        Assert.Equal("water", HoldGate.Why(i));
    }

    [Fact]
    public void Run34PlainLean_Holds()
    {
        // Run 34 vr.45 forward lean: grounded, upright, no input, dry (inWater 1), flat sand, no slide or bounce
        // since the session started; bend 16.8 deg. The hold must act.
        var i = new HoldInputs
        {
            Grounded = true,
            Upright = true,
            WaterBlend = 1f,
            SinceFallSlide = 500f,
            SinceBounce = 529f,
            SlopeDeg = 3f,
            MaxSlopeDeg = 50f,
        };
        Assert.True(HoldGate.Free(i));
        var h = new BodyHold();
        var start = new Vector2(22.7f, -373.1f);
        h.Update(start, Vector2.Zero, true, HoldGate.Free(i), 1f / 50f);
        var a = h.Update(
            start + new Vector2(0.01f, 0f),
            new Vector2(0.01f, 0f),
            true,
            HoldGate.Free(i),
            1f / 50f
        );
        Assert.True(h.Holding, h.Why);
        Assert.True(a.X < 0f);
    }

    [Fact]
    public void DryLand_IsNotWater()
    {
        // Run 34: every plain lean read inWater 1 (dry) as water and the hold never ran (hold 0 all through vr.45).
        var i = Calm();
        i.WaterBlend = 1f;
        Assert.True(HoldGate.Free(i));
        Assert.Null(HoldGate.Why(i));
    }

    [Fact]
    public void Warping_NotFree()
    {
        var i = Calm();
        i.Warping = true;
        Assert.False(HoldGate.Free(i));
    }

    [Fact]
    public void SlidingOrJustSlid_NotFree()
    {
        var i = Calm();
        i.SinceFallSlide = 0f;
        Assert.False(HoldGate.Free(i));
        i.SinceFallSlide = HoldGate.SlideCooldown * 0.9f;
        Assert.False(HoldGate.Free(i));
        i.SinceFallSlide = HoldGate.SlideCooldown;
        Assert.True(HoldGate.Free(i));
    }

    [Fact]
    public void JustBounced_NotFree()
    {
        var i = Calm();
        i.SinceBounce = HoldGate.BounceCooldown * 0.5f;
        Assert.False(HoldGate.Free(i));
    }

    [Fact]
    public void SlopeAtTheGamesMaxAngle_NotFree()
    {
        var i = Calm();
        i.SlopeDeg = 50f;
        Assert.False(HoldGate.Free(i));
        i.SlopeDeg = 49f;
        Assert.True(HoldGate.Free(i));
    }

    [Fact]
    public void NonFinite_NotFree()
    {
        var i = Calm();
        i.SlopeDeg = float.NaN;
        Assert.False(HoldGate.Free(i));
        i = Calm();
        i.SinceFallSlide = float.NaN;
        Assert.False(HoldGate.Free(i));
        i = Calm();
        i.Grounded = false;
        i.SinceGrounded = float.NaN;
        Assert.False(HoldGate.Free(i));
    }
}
