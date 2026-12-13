namespace PeakXR.Core.Tests;

public class ViewHoldTests
{
    const float Dt = 1f / 90f;
    static readonly Vector3 Base = new(10f, 2f, -5f);

    /// <summary>Run 43's idle sway on 3.0: about 0.07 m/s at 1 Hz, with a 0.037 m peak-to-peak vertical bob.</summary>
    static Vector3 Sway(float t)
    {
        float w = 2f * MathF.PI;
        float a = 0.07f / w;
        return Base
            + new Vector3(
                a * MathF.Sin(w * t),
                0.0185f * MathF.Sin(w * t + 1f),
                a * MathF.Cos(w * t)
            );
    }

    /// <summary>The view's level peak-to-peak: the bob passes through, since the height belongs to ViewHeight.</summary>
    static float PeakToPeak(
        ViewHold hold,
        Func<float, Vector3> raw,
        bool still,
        float from,
        float to
    )
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (float t = 0f; t < to; t += Dt)
        {
            var o = hold.Update(raw(t), still, Dt);
            if (t < from)
                continue;
            min = Vector3.Min(min, o);
            max = Vector3.Max(max, o);
        }
        return Level(max - min);
    }

    static float Level(Vector3 v) => new Vector2(v.X, v.Z).Length();

    [Fact]
    public void AVerticalDrop_LeavesTheHeldLevelOffsetWhole()
    {
        // vr.40: a 3D offset took the crouch's drop and its 3D clamp shrank the level part, sliding the view.
        var hold = new ViewHold();
        float t = 0f;
        Vector3 o = default;
        for (; t < 3f; t += Dt)
            o = hold.Update(Sway(t), true, Dt);
        Assert.True(hold.Holding);
        var last = Sway(t);
        var level = o;
        for (float d = 0f; d <= 0.3f; d += Dt)
        {
            var body = last - new Vector3(0f, 0.6f * d / 0.3f, 0f);
            var view = hold.Update(body, true, Dt);
            Assert.True(
                Level(view - level) < 0.001f,
                $"level view moved {Level(view - level):0.0000} m"
            );
            Assert.Equal(body.Y, view.Y);
        }
    }

    [Fact]
    public void TheHeightRidesTheBody()
    {
        var hold = new ViewHold();
        for (float t = 0f; t < 1f; t += Dt)
            hold.Update(Base, true, Dt);
        Assert.Equal(Base.Y + 0.03f, hold.Update(Base + new Vector3(0f, 0.03f, 0f), true, Dt).Y);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    [InlineData(0.75f)]
    public void IdleSway_StandingStill_ViewMovesUnder5mm(float phase)
    {
        var hold = new ViewHold();
        // The whole standing window after the engage delay, whatever phase the hold starts in.
        float p2p = PeakToPeak(
            hold,
            t => Sway(t + phase),
            true,
            ViewHold.EngageSeconds + 0.05f,
            12f
        );
        Assert.True(p2p < 0.005f, $"view moved {p2p:0.0000} m");
    }

    [Fact]
    public void IdleSway_LongStand_StaysUnder5mm()
    {
        var hold = new ViewHold();
        PeakToPeak(hold, Sway, true, 0f, 60f);
        float p2p = PeakToPeak(hold, t => Sway(t + 60f), true, 0f, 10f);
        Assert.True(p2p < 0.005f, $"view moved {p2p:0.0000} m");
    }

    [Fact]
    public void Walk_PassesThroughUnchanged()
    {
        var hold = new ViewHold();
        for (float t = 0f; t < 3f; t += Dt)
        {
            var raw = Base + new Vector3(1.5f * t, 0.02f * MathF.Sin(9f * t), 0f);
            Assert.Equal(raw, hold.Update(raw, false, Dt));
        }
    }

    [Fact]
    public void Fall_PassesThroughUnchanged()
    {
        var hold = new ViewHold();
        for (float t = 0f; t < 1f; t += Dt)
        {
            var raw = Base - new Vector3(0f, 4.9f * t * t, 0f);
            Assert.Equal(raw, hold.Update(raw, false, Dt));
        }
    }

    [Fact]
    public void HoldReleases_SmoothlyOntoTheBody()
    {
        var hold = new ViewHold();
        for (float t = 0f; t < 5f; t += Dt)
            hold.Update(Sway(t), true, Dt);
        // The player starts walking: the view joins the body within half a second, without a jump.
        var last = hold.Update(Sway(5f), true, Dt);
        Vector3 raw = default;
        for (float t = 0f; t < 0.5f; t += Dt)
        {
            raw = Sway(5f) + new Vector3(1.5f * t, 0f, 0f);
            var o = hold.Update(raw, false, Dt);
            Assert.True((o - last).Length() < 1.5f * Dt + 0.01f, "the release jumped");
            last = o;
        }
        Assert.True(
            (last - raw).Length() < 0.002f,
            $"still {(last - raw).Length():0.0000} m off the body"
        );
    }

    [Fact]
    public void SlowCreepPastTheDeadband_IsFollowed()
    {
        var hold = new ViewHold();
        Vector3 o = Base;
        // A body sliding 2 cm/s without crossing any gate: the view never trails it by more than the deadband.
        for (float t = 0f; t < 10f; t += Dt)
        {
            var raw = Base + new Vector3(0.02f * t, 0f, 0f);
            o = hold.Update(raw, true, Dt);
            Assert.True((raw - o).Length() <= ViewHold.Deadband + 1e-4f);
        }
        Assert.True(o.X > Base.X + 0.1f);
    }

    [Theory]
    [InlineData(30f, 0f)]
    [InlineData(30f, 0.37f)]
    [InlineData(30f, 0.71f)]
    [InlineData(-30f, 0.2f)]
    [InlineData(90f, 0.55f)]
    public void SnapTurn_EyeStaysPut_UnderSwayAndAHeldOffset(float snap, float phase)
    {
        // rig.camera's first-person frame, in its order: the eye anchor over the swaying mass centre with no yaw term,
        // so the snap itself (about the head, VRRig.RotateYaw) moves nothing here. The body then swings 3 cm onto its new
        // heading in pieces that each land as a rigid shift: the held point moves with the body (Shift) and the room
        // anchor takes the piece, so the view is the held output less the pieces so far. The hold stays on throughout.
        var eyes = new Vector2(0.244f, 0.98f);
        var up = new Vector3(0f, eyes.Y, 0f);
        var hold = new ViewHold();
        Vector3 view = default;
        float t = phase;
        for (; t < phase + 3f; t += Dt)
            view = hold.Update(Sway(t) + up, true, Dt);
        Assert.True(hold.Holding && hold.Offset > 0.003f, "no held offset to keep");
        var eye = view;
        float slide = 0f;

        // The turn window: the pivot's pieces swing the body 3 cm onto the new heading while it sways.
        var shifted = Vector3.Zero;
        var swing = Vector3.Zero;
        float end = t + 0.6f;
        for (float s = 0f; t < end; t += Dt, s += Dt)
        {
            var now = new Vector3(0.03f, 0f, -0.01f) * MathF.Min(s / 0.3f, 1f) * MathF.Sign(snap);
            var piece = now - swing;
            swing = now;
            hold.Shift(piece);
            shifted += piece;
            slide = MathF.Max(
                slide,
                Slide(hold.Update(Sway(t) + up + swing, true, Dt) - shifted, eye)
            );
            Assert.True(hold.Holding, "a rigid shift released the hold");
        }
        Assert.True(slide < 0.002f, $"eye slid {slide:0.0000} m in the turn");
        // Standing on after the window: still held.
        float after = 0f;
        for (end = t + 1f; t < end; t += Dt)
            after = MathF.Max(
                after,
                Slide(hold.Update(Sway(t) + up + swing, true, Dt) - shifted, eye)
            );
        Assert.True(after < 0.01f, $"eye moved {after:0.0000} m standing after the turn");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Shift_MovesTheHeldPointWithTheBody(bool holding)
    {
        // Two holds with one history; one gets a rigid shift as its body moves by it. Holding or releasing, it gives the
        // other's view moved by the shift: the shift neither holds nor releases anything.
        var shifted = new ViewHold();
        var plain = new ViewHold();
        float t = 0f;
        for (; t < 1f; t += Dt)
        {
            var body = Sway(t) + new Vector3(0.03f * t, 0f, 0f);
            shifted.Update(body, true, Dt);
            plain.Update(body, true, Dt);
        }
        Assert.True(plain.Holding && plain.Offset > 0.01f);
        var shift = new Vector3(-0.04f, 0f, 0.025f);
        shifted.Shift(shift);
        for (float end = t + 0.5f; t < end; t += Dt)
        {
            var body = Sway(t) + new Vector3(0.03f, 0f, 0f);
            var a = shifted.Update(body + shift, holding, Dt);
            var b = plain.Update(body, holding, Dt);
            TestUtil.Near(b + shift, a, 1e-5f);
            Assert.Equal(plain.Holding, shifted.Holding);
            TestUtil.Near(plain.Offset, shifted.Offset, 1e-5f);
        }
        Assert.Equal(holding, plain.Holding);
    }

    static float Slide(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    [Fact]
    public void Teleport_Snaps()
    {
        var hold = new ViewHold();
        for (float t = 0f; t < 2f; t += Dt)
            hold.Update(Base, true, Dt);
        var far = Base + new Vector3(30f, 5f, 0f);
        Assert.Equal(far, hold.Update(far, true, Dt));
    }

    static ViewHoldInputs Calm() =>
        new()
        {
            BodyFree = true,
            LeanSpeed = 0.01f,
            Speed = 0.07f,
        };

    [Fact]
    public void Gate_StandingStill_Holds() => Assert.Null(ViewHoldGate.Why(Calm()));

    [Fact]
    public void Gate_ClosesOnMotion()
    {
        var i = Calm();
        i.BodyFree = false;
        Assert.NotNull(ViewHoldGate.Why(i));
        i = Calm();
        i.LeanSpeed = 0.5f;
        Assert.NotNull(ViewHoldGate.Why(i));
        i = Calm();
        i.Speed = 1f;
        Assert.NotNull(ViewHoldGate.Why(i));
        i = Calm();
        i.Jumping = true;
        Assert.NotNull(ViewHoldGate.Why(i));
        i = Calm();
        i.RoomWalking = true;
        Assert.NotNull(ViewHoldGate.Why(i));
    }

    /// <summary>The body gate (<see cref="HoldGate"/>) a standing body on flat ground passes.</summary>
    static HoldInputs Standing() =>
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

    static ViewHoldInputs ViewGate(in HoldInputs body, bool outside = false)
    {
        var i = Calm();
        i.BodyFree = HoldGate.Free(body);
        i.Outside = outside;
        return i;
    }

    [Fact]
    public void AOneStepGroundDrop_KeepsTheGateOpen()
    {
        // #169 F8: one physics step off the ground releases neither the view hold nor the view height.
        var body = Standing();
        body.Grounded = false;
        body.SinceGrounded = 0.02f;
        Assert.Null(ViewHoldGate.Why(ViewGate(body)));
    }

    [Fact]
    public void PastTheGrace_ItCloses()
    {
        var body = Standing();
        body.Grounded = false;
        body.SinceGrounded = 0.12f;
        Assert.Equal("body", ViewHoldGate.Why(ViewGate(body)));
    }

    [Fact]
    public void AShove_ClosesTheGate()
    {
        var body = Standing();
        body.Shove = true;
        Assert.Equal("body", ViewHoldGate.Why(ViewGate(body)));
    }

    [Fact]
    public void AShortFriendContact_IsOutsideForThreeSeconds()
    {
        var share = new OutsideShare();
        share.Mark(0f);
        for (float t = 0f; t < share.ImpulseSeconds - Dt; t += Dt)
            Assert.Equal(
                "outside",
                ViewHoldGate.Why(ViewGate(Standing(), HoldGate.OutsideActs(share, t)))
            );
        float end = share.ImpulseSeconds + Dt;
        Assert.Null(ViewHoldGate.Why(ViewGate(Standing(), HoldGate.OutsideActs(share, end))));
    }

    [Fact]
    public void ASteadyForce_KeepsTheHoldClosed()
    {
        // A steady wind at 0.2 m/s, slower than the gate's speed limit: the view still rides the body all through it,
        // never held against the wind.
        var share = new OutsideShare();
        var hold = new ViewHold();
        var body = Base;
        for (float t = 0f; t < 10f; t += Dt)
        {
            share.Mark(t);
            share.Sample(Dt, new Vector2(0.2f * Dt, 0f), peakXRMoving: false, stickIdle: true);
            body.X += 0.2f * Dt;
            var i = ViewGate(Standing(), HoldGate.OutsideActs(share, t));
            i.Speed = 0.2f;
            Assert.Equal("outside", ViewHoldGate.Why(i));
            var view = hold.Update(body, ViewHoldGate.Why(i) == null, Dt);
            Assert.True(
                (view - body).Length() < 1e-4f,
                $"view {(view - body).Length():0.0000} m off at {t:0.00} s"
            );
        }
    }

    [Fact]
    public void BodySpringingBackAfterAPush_TakesTheViewAlong()
    {
        // Run 11, vr.304: a push slid the standing body 0.18 m, and over the next 2.5 s it crept 0.13 m back toward its
        // planted feet at 0.03-0.09 m/s, slower than idle sway closes the gate. The hold kept the view off it up to the
        // deadband: view and body ended 0.051 m apart. Outside forces move body and view together, the tail too.
        var hold = new ViewHold();
        var body = Vector3.Zero;
        float dt = 1f / 72f;
        hold.Update(body, true, dt);
        float worst = 0f;
        for (float t = 0f; t < 2.6f; t += dt)
        {
            var i = Calm();
            i.Outside = t < ViewHoldGate.OutsideSeconds;
            body.X -= 0.05f * MathF.Exp(-t / 2f) * dt;
            var view = hold.Update(body, ViewHoldGate.Why(i) == null, dt);
            worst = MathF.Max(worst, (view - body).Length());
        }
        Assert.True(worst < 0.01f, $"view {worst:0.000} m off the body");
    }

    [Fact]
    public void Gate_SteadyHeldLean_Holds()
    {
        // A lean held still bends the body but moves nothing: the bend alone no longer closes the gate.
        var i = Calm();
        i.LeanSpeed = 0.02f;
        Assert.Null(ViewHoldGate.Why(i));
    }

    /// <summary>Eye shift (m) per degree of bend: run 43's held leans, 0.152 m at 15.7 degrees.</summary>
    const float ShiftPerDegree = 0.0097f;

    /// <summary>The eye's lean shift (m): a 0.15 m lean (about 16 degrees) eased in over 0.25 s at
    /// <paramref name="on"/>, held, eased out over 0.25 s at <paramref name="off"/>. It is computed on the 50 Hz
    /// animation tick, with run 43's half-millimetre jitter and a slow 2 mm sway while leaning.</summary>
    static Vector3 LeanShift(float t, float on, float off)
    {
        static float Ease(float s) =>
            s <= 0f ? 0f
            : s >= 1f ? 1f
            : s * s * (3f - 2f * s);
        float tick = MathF.Floor(t * 50f) / 50f;
        float amount = Ease((tick - on) / 0.25f) - Ease((tick - off) / 0.25f);
        return amount
            * new Vector3(
                0.15f + 0.0005f * MathF.Sin(tick * 377f),
                0.0005f * MathF.Sin(tick * 53f),
                0.002f * MathF.Sin(2f * MathF.PI * tick)
            );
    }

    /// <summary>rig.camera's chain at 90 Hz: the eye's lean shift through <see cref="LeanMotion"/> into the gate,
    /// the swaying body through the hold. The view, the gate's verdict and the shift, per frame.</summary>
    static (Vector3 view, string why, Vector3 shift)[] RunLean(float on, float off, float end)
    {
        var hold = new ViewHold();
        var motion = new LeanMotion();
        var frames = new (Vector3, string, Vector3)[(int)(end / Dt)];
        for (int f = 0; f < frames.Length; f++)
        {
            float t = f * Dt;
            var shift = LeanShift(t, on, off);
            var i = Calm();
            i.LeanSpeed = motion.Update(shift, Dt);
            string why = ViewHoldGate.Why(i);
            frames[f] = (hold.Update(Sway(t), why == null, Dt), why, shift);
        }
        return frames;
    }

    [Fact]
    public void SteadyHeldLean_ViewHeldStill()
    {
        // Run 43: "leans: view moved 0.038 m" while the head held each lean still on 3.0's idle bob.
        var frames = RunLean(1f, 6f, 7f);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (int f = (int)(1.9f / Dt); f < (int)(6f / Dt); f++)
        {
            Assert.Null(frames[f].why);
            min = Vector3.Min(min, frames[f].view);
            max = Vector3.Max(max, frames[f].view);
        }
        // Level only: the bob belongs to ViewHeight.
        float p2p = Level(max - min);
        Assert.True(p2p < 0.005f, $"view moved {p2p:0.0000} m during the held lean");
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(6f)]
    public void LeanOnsetAndOffset_ReleaseNoLaterThanTheBendGate(float start)
    {
        // The bend gate closed at 1 degree: a moving lean must release the view at least as early, and keep it
        // released while the lean moves, so the view is on the body as the lean carries it.
        var frames = RunLean(1f, 6f, 7f);
        int from = (int)(start / Dt);
        var rest = frames[from].shift;
        int closed = -1;
        int bendGate = -1;
        for (int f = from; f < frames.Length && (closed < 0 || bendGate < 0); f++)
        {
            if (closed < 0 && frames[f].why != null)
                closed = f;
            if (bendGate < 0 && (frames[f].shift - rest).Length() >= ShiftPerDegree)
                bendGate = f;
        }
        Assert.True(closed >= 0, "the moving lean never released the view");
        Assert.True(
            closed <= bendGate,
            $"released {(closed - bendGate) * Dt:0.000} s after the bend gate would have"
        );
        for (int f = closed; f < (int)((start + 0.25f) / Dt); f++)
            Assert.Equal("lean", frames[f].why);
    }

    [Fact]
    public void WalkFromAHeldLean_Releases()
    {
        // Pushing the stick or the body speeding up closes the gate however still the lean is.
        var i = Calm();
        i.LeanSpeed = 0.01f;
        i.BodyFree = false;
        Assert.Equal("body", ViewHoldGate.Why(i));
        i = Calm();
        i.LeanSpeed = 0.01f;
        i.Speed = 1.5f;
        Assert.Equal("moving", ViewHoldGate.Why(i));
    }

    [Fact]
    public void LeanMotion_SteadyLeanJitter_StaysUnderTheGate()
    {
        var motion = new LeanMotion();
        for (float t = 0f; t < 10f; t += Dt)
        {
            float speed = motion.Update(LeanShift(t, -1f, 100f), Dt);
            Assert.True(speed < ViewHoldGate.MaxLeanSpeed, $"{speed:0.000} m/s at {t:0.00} s");
        }
    }

    [Fact]
    public void LeanMotion_PausedFrame_KeepsItsSpeed()
    {
        var motion = new LeanMotion();
        motion.Update(Vector3.Zero, Dt);
        float moving = motion.Update(new Vector3(0.01f, 0f, 0f), Dt);
        Assert.Equal(moving, motion.Update(new Vector3(0.02f, 0f, 0f), 0f));
    }

    [Fact]
    public void LeanInMotion_WithoutAFollowWalk_CarriesTheOffsetWhole()
    {
        // vr.45: releasing during a slow lean slid the view by the held offset (3.3 cm) on top of the lean;
        // bleeding it added the offset's change to the view (3.8 cm against 2.5 cm carried). A lean keeps its offset
        // whole, and the hold resumes on it. A held offset never reaches the debt (H = V - lag), so none is walked back.
        Assert.True(ViewHoldGate.CarriesThrough(ViewHoldGate.LeanReason));
        Assert.False(ViewHoldGate.CarriesThrough("moving"));
        Assert.False(ViewHoldGate.CarriesThrough(null));
        var hold = new ViewHold();
        float t = 0f;
        for (; t < 3f; t += Dt)
            hold.Update(Sway(t) + new Vector3(0.01f * t, 0f, 0f), true, Dt);
        var body0 = Sway(t) + new Vector3(0.03f, 0f, 0f);
        var off0 = hold.Update(body0, true, Dt) - body0;
        var lean = new Vector3(0f, 0f, 0.15f);
        float start = t;
        float worst = 0f;
        for (; t < start + 2f; t += Dt)
        {
            var body = Sway(t) + new Vector3(0.03f, 0f, 0f) + lean * (t - start);
            worst = MathF.Max(worst, ((hold.Lean(body, Vector3.Zero) - body) - off0).Length());
        }
        Assert.True(worst < 0.001f, $"held offset moved {worst:0.000} m during the lean");
    }

    [Fact]
    public void LeanStarting_TakesTheViewOverWhereTheHoldKeptIt()
    {
        // vr.45c (#318, b62): the body went back 2.5 mm on the frame a nod turned the hold into a lean, and the view
        // stepped by all of it. The hold kept the view still up to that frame, so the lean starts from there.
        var hold = new ViewHold();
        for (float t = 0f; t < 1f; t += Dt)
            hold.Update(Base, true, Dt);
        var held = hold.Update(Base + new Vector3(0f, 0f, -0.002f), true, Dt);
        var body = Base + new Vector3(0f, 0f, -0.0045f);
        Assert.Equal(0f, Level(hold.Lean(body, Vector3.Zero) - held), 5);
        // From there on it rides the body.
        var on = body + new Vector3(0f, 0.01f, 0.02f);
        Assert.Equal(0.02f, Level(hold.Lean(on, Vector3.Zero) - held), 5);
    }

    [Fact]
    public void LeanStarting_PastTheBand_IsCarriedAlong()
    {
        var hold = new ViewHold();
        for (float t = 0f; t < 1f; t += Dt)
            hold.Update(Base, true, Dt);
        var body = Base + new Vector3(0.2f, 0.1f, 0f);
        var view = hold.Lean(body, Vector3.Zero);
        Assert.Equal(ViewHold.Deadband, Level(view - body), 5);
        Assert.Equal(body.Y, view.Y, 5);
    }

    [Fact]
    public void LeanStarting_BeforeTheHoldEngaged_RidesTheBody()
    {
        var hold = new ViewHold();
        hold.Update(Base, true, Dt);
        var body = Base + new Vector3(0.004f, 0f, 0f);
        Assert.Equal(body, hold.Lean(body, Vector3.Zero));
    }

    [Fact]
    public void FirstUpdate_StartsOnTheBody_AndDoesNotHoldUntilEngaged()
    {
        var hold = new ViewHold();
        Assert.Equal(Base, hold.Update(Base, true, Dt));
        Assert.False(hold.Holding);
        for (float t = Dt; t < ViewHold.EngageSeconds - 2f * Dt; t += Dt)
            hold.Update(Base, true, Dt);
        Assert.False(hold.Holding);
        // Not still: the timer starts over.
        hold.Update(Base, false, Dt);
        Assert.False(hold.Holding);
    }

    [Fact]
    public void Lean_BeforeAnyUpdate_StartsOnTheBody()
    {
        var b = new ViewHold();
        Assert.Equal(Base, b.Lean(Base, Vector3.Zero));
        Assert.Equal(0f, b.Offset);
        Assert.False(b.Holding);
    }

    static ViewHold HeldOffBody()
    {
        var hold = new ViewHold();
        for (float t = 0f; t < 1f; t += Dt)
            hold.Update(Base, true, Dt);
        hold.Update(Base + new Vector3(0.03f, 0f, 0f), true, Dt);
        Assert.True(hold.Holding && hold.Offset > 0.02f);
        return hold;
    }

    [Fact]
    public void Lean_AWarp_SnapsOntoTheBody()
    {
        var hold = HeldOffBody();
        var far = Base + new Vector3(0f, 0f, 2f);
        Assert.Equal(far, hold.Lean(far, Vector3.Zero));
        Assert.Equal(0f, hold.Offset);
        Assert.False(hold.Holding);
    }

    [Fact]
    public void Reset_ForgetsTheHeldPoint()
    {
        var hold = HeldOffBody();
        hold.Reset();
        Assert.False(hold.Holding);
        Assert.Equal(0f, hold.Offset);
        // The next update starts on the body, not on the old held point, even within the deadband.
        var body = Base + new Vector3(0.04f, 0f, 0f);
        Assert.Equal(body, hold.Update(body, true, Dt));
    }

    // #290: the arms and the held item move the mass centre the view rides with no body travel.
    const float RigDt = 1f / 35f;

    // #285's rig run of vr.311's give (f2451-f2457): the root's level path while the left arm swung forward 0.69 m and
    // an apple was welded to it; the trunk moved under 5 mm, so the whole move is reach.
    static readonly Vector3 GrabFrom = new(18.237f, 0f, -377.537f);
    static readonly Vector3[] GrabPath =
    [
        new(18.222f, 0f, -377.488f),
        new(18.224f, 0f, -377.478f),
        new(18.224f, 0f, -377.481f),
        new(18.225f, 0f, -377.483f),
        new(18.225f, 0f, -377.484f),
        new(18.225f, 0f, -377.484f),
    ];

    /// <summary>An engaged hold taken through the rig's grab; <paramref name="worst"/> is its largest level view step.</summary>
    static ViewHold Grabbed(out Vector3 view, out float worst)
    {
        var hold = new ViewHold();
        view = hold.Update(GrabFrom, Vector3.Zero, true, RigDt);
        for (int i = 0; i < 60; i++)
            view = hold.Update(GrabFrom, Vector3.Zero, true, RigDt);
        Assert.True(hold.Holding);
        worst = 0f;
        foreach (var body in GrabPath)
        {
            var o = hold.Update(body, body - GrabFrom, true, RigDt);
            worst = MathF.Max(worst, Level(o - view));
            view = o;
        }
        return hold;
    }

    static ViewHold Engaged()
    {
        var hold = new ViewHold();
        for (float t = 0f; t < 1f; t += Dt)
            hold.Update(Base, Vector3.Zero, true, Dt);
        Assert.True(hold.Holding);
        return hold;
    }

    [Fact]
    public void AnArmSwing_LeavesTheHeldViewStill()
    {
        // Before #290 the 0.062 m root jump went 0.012 m past the deadband and the view was carried by it.
        Grabbed(out _, out float worst);
        Assert.True(worst < 0.0005f, $"the view stepped {worst:0.0000} m");
    }

    [Fact]
    public void TheTrunkWanderingAfterAReach_IsCarriedPastTheDeadband()
    {
        var hold = Grabbed(out var view, out _);
        var reach = GrabPath[^1] - GrabFrom;
        var start = view;
        // Body and trunk move 0.08 m together along the reach: the trunk passed the deadband by 0.03 m.
        for (int i = 1; i <= 35; i++)
            view = hold.Update(
                GrabPath[^1] + Vector3.Normalize(reach) * (0.08f * i / 35f),
                reach,
                true,
                RigDt
            );
        float carried = Level(view - start);
        Assert.True(MathF.Abs(carried - 0.03f) <= 0.005f, $"carried {carried:0.0000} m");
    }

    [Fact]
    public void WavingArms_DoNotKeepACreepingBodyFromBeingCarried()
    {
        var hold = Engaged();
        var start = hold.Update(Base, Vector3.Zero, true, Dt);
        var view = start;
        float band = 0f;
        for (float t = 0f; t <= 3f; t += Dt)
        {
            var trunk = new Vector3(0.05f * t, 0f, 0f);
            var reach = new Vector3(0.03f * MathF.Sin(2f * MathF.PI * t), 0f, 0f);
            view = hold.Update(Base + trunk + reach, reach, true, Dt);
            band = MathF.Max(band, hold.Band);
        }
        float carried = Level(view - start);
        Assert.True(carried >= 0.06f, $"carried {carried:0.0000} m of a 0.15 m creep");
        Assert.True(band <= ViewHold.Deadband + 0.061f, $"band reached {band:0.000} m");
    }

    [Theory]
    [InlineData(0.04f)]
    // The trunk 0.08 m against the reach: the held offset ends above the deadband, so only the earned width holds it.
    [InlineData(-0.08f)]
    public void TheReachComingBack_DoesNotYankTheView(float trunk)
    {
        var hold = Engaged();
        var view = hold.Update(Base, Vector3.Zero, true, Dt);
        float worst = 0f;
        void Step(float t, float r)
        {
            var reach = new Vector3(r, 0f, 0f);
            var o = hold.Update(Base + new Vector3(t, 0f, 0f) + reach, reach, true, Dt);
            worst = MathF.Max(worst, Level(o - view));
            view = o;
        }
        for (int i = 1; i <= 10; i++)
            Step(0f, 0.06f * i / 10f);
        for (int i = 1; i <= 90; i++)
            Step(trunk * i / 90f, 0.06f);
        for (int i = 9; i >= 0; i--)
            Step(trunk, 0.06f * i / 10f);
        Assert.True(worst < 0.0005f, $"the view stepped {worst:0.0000} m");
    }

    [Fact]
    public void ARelease_PutsTheBandBackToTheDeadband()
    {
        var hold = Grabbed(out _, out _);
        Assert.True(hold.Band > ViewHold.Deadband);
        hold.Update(GrabPath[^1], GrabPath[^1] - GrabFrom, false, RigDt);
        Assert.Equal(ViewHold.Deadband, hold.Band);
    }

    [Fact]
    public void NoReach_IsTodaysHold()
    {
        var withReach = new ViewHold();
        var without = new ViewHold();
        for (float t = 0f; t < 10f; t += Dt)
        {
            // Sway, then a creep past the deadband from 3 s, then a release at 8 s.
            var body = Sway(t) + new Vector3(0.02f * MathF.Max(0f, t - 3f), 0f, 0f);
            bool still = t < 8f;
            Assert.Equal(
                without.Update(body, still, Dt),
                withReach.Update(body, Vector3.Zero, still, Dt)
            );
            Assert.Equal(ViewHold.Deadband, withReach.Band);
        }
    }

    /// <summary>A recenter's settle after the reset: idle sway plus an arm settling 0.014 m onto its controller over
    /// 0.2 s (the reach). Returns the largest level view step after the first update.</summary>
    static float SettleAfterReset(bool holdAtOnce)
    {
        var hold = HeldOffBody();
        hold.Reset(holdAtOnce);
        Vector3 view = default;
        float worst = 0f;
        for (int i = 0; i <= 7; i++)
        {
            float t = i * RigDt;
            var reach = new Vector3(0.014f * MathF.Min(1f, t / 0.2f), 0f, 0f);
            var o = hold.Update(Sway(t) + reach, reach, true, RigDt);
            if (i > 0)
                worst = MathF.Max(worst, Level(o - view));
            view = o;
        }
        return worst;
    }

    [Fact]
    public void ResetHoldingAtOnce_HoldsFromTheFirstUpdate()
    {
        float atOnce = SettleAfterReset(true);
        Assert.True(atOnce < 0.0005f, $"held at once, the view stepped {atOnce:0.0000} m");
        // The gap it closes: a plain reset rides the settle until the engage.
        float plain = SettleAfterReset(false);
        Assert.True(plain > 0.0015f, $"a plain reset stepped only {plain:0.0000} m");
    }

    [Fact]
    public void ResetHoldingAtOnce_AClosedGateStillReleases()
    {
        var hold = HeldOffBody();
        hold.Reset(holdAtOnce: true);
        // The restart update keeps the armed timer, so the gate is read from the next one.
        var body = Base + new Vector3(0.04f, 0f, 0f);
        Assert.Equal(body, hold.Update(body, false, Dt));
        body += new Vector3(0.01f, 0f, 0f);
        Assert.Equal(body, hold.Update(body, false, Dt));
        Assert.False(hold.Holding);
    }

    [Fact]
    public void ALeanAfterAHoldAtOnceReset_KeepsTheReach()
    {
        // The last black frame of a recenter is a lean in motion; the arms stay forward all through.
        var reach = new Vector3(0f, 0f, 0.06f);
        var hold = HeldOffBody();
        hold.Reset(holdAtOnce: true);
        hold.Lean(Base + reach, reach);
        for (int i = 1; i <= 90; i++)
        {
            var body = Base + reach + new Vector3(0.1f * i / 90f, 0f, 0f);
            hold.Update(body, reach, true, Dt);
            Assert.Equal(ViewHold.Deadband, hold.Band);
        }
    }

    [Fact]
    public void AWarpAfterAHoldAtOnceReset_StartsTheEngageOver()
    {
        var hold = HeldOffBody();
        hold.Reset(holdAtOnce: true);
        hold.Update(Base, true, Dt);
        Assert.True(hold.Holding);
        var far = Base + new Vector3(0f, 0f, 2f);
        Assert.Equal(far, hold.Update(far, true, Dt));
        Assert.False(hold.Holding);
    }
}
