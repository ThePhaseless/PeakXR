using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class BodyHoldTests
{
    const float Dt = 1f / 50f;
    static readonly Vector2 Start = new(22.7f, -373.1f);

    [Fact]
    public void NotLeaning_NoForce_AnchorFollows()
    {
        var h = new BodyHold();
        Assert.Equal(Vector2.Zero, h.Update(Start, Vector2.Zero, false, true, Dt));
        Assert.Equal(
            Vector2.Zero,
            h.Update(Start + new Vector2(0.05f, 0f), Vector2.Zero, false, true, Dt)
        );
        Assert.False(h.Holding);
    }

    [Fact]
    public void Leaning_PullsTheCreepBack()
    {
        // Run 30: the body crept 0.02-0.03 m sideways during a held lean.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var a = h.Update(Start + new Vector2(0.01f, 0f), Vector2.Zero, true, true, Dt);
        Assert.True(a.X < 0f && MathF.Abs(a.Y) < 1e-6f, $"accel {a}");
        TestUtil.Near(-h.Stiffness * 0.01f, a.X, 1e-4f);
    }

    [Fact]
    public void AnchorOffset_ReadsTheCentreFromTheAnchor()
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        h.Update(Start + new Vector2(0.04f, 0f), Vector2.Zero, true, true, Dt);
        Assert.True(h.Holding);
        TestUtil.Near(0.04f, h.AnchorOffset, 1e-3f);
    }

    [Fact]
    public void Leaning_DampsTheCreepSpeed()
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var a = h.Update(Start, new Vector2(0f, 0.03f), true, true, Dt);
        Assert.True(a.Y < 0f, $"accel {a}");
    }

    [Fact]
    public void ForceIsClamped()
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var a = h.Update(Start + new Vector2(0.09f, 0f), new Vector2(3f, 0f), true, true, Dt);
        Assert.True(a.Length() <= h.MaxAccel + 1e-5f);
    }

    [Fact]
    public void APush_IsLetGo()
    {
        // Past MaxOffset it is a real push or a slide: let go for the rest of this lean, never re-anchor and pull
        // again (run 32: re-anchoring under a steady push made a sawtooth the body rocked on).
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var far = Start + new Vector2(h.MaxOffset + 0.05f, 0f);
        Assert.Equal(Vector2.Zero, h.Update(far, Vector2.Zero, true, true, Dt));
        for (int i = 0; i < 100; i++)
            Assert.Equal(
                Vector2.Zero,
                h.Update(far + new Vector2(0.02f, 0f), Vector2.Zero, true, true, Dt)
            );
        Assert.False(h.Holding);
    }

    /// <summary>
    /// The standing body with the tracked head held off the avatar's eyes (after a warp or turn without a recenter),
    /// at 50 Hz: vanilla drag (0.85 per 1/60 s, CharacterMovement.cs:48), the lean's contact creep pulling the body
    /// toward a displaced rest point (0.2 of the lean, 20/s^2, built up over 0.3 s; run 28's 0.06 m at a 0.3 m lean,
    /// run 32's 1.3 m/s^2), and room-scale absorbing travel toward the head, which shrinks the lean (want) itself.
    /// Returns the body's speed per tick.
    /// </summary>
    static List<float> OffCentreHead(float head, bool absorbed, float seconds)
    {
        var h = new BodyHold();
        var speeds = new List<float>();
        float x = 0f,
            v = 0f,
            f = 0f;
        float drag = MathF.Log(0.85f) * 60f;
        for (float t = 0f; t < seconds; t += Dt)
        {
            float want = absorbed
                ? head - Math.Clamp(x, MathF.Min(0f, head), MathF.Max(0f, head))
                : head;
            bool leaning = MathF.Abs(want) >= 0.017f;
            var a = h.Update(Start + new Vector2(x, 0f), new Vector2(v, 0f), leaning, true, Dt);
            f += (20f * (0.2f * want - x) - f) * (Dt / 0.3f);
            v += (f + a.X) * Dt;
            v *= MathF.Exp(drag * Dt);
            x += v * Dt;
            speeds.Add(MathF.Abs(v));
        }
        return speeds;
    }

    [Theory]
    [InlineData(0.05f, true)]
    [InlineData(0.15f, true)]
    [InlineData(-0.2f, true)]
    [InlineData(0.3f, true)]
    [InlineData(0.15f, false)]
    [InlineData(0.3f, false)]
    public void OffCentreHead_HeldStill_TheBodyComesToRest(float head, bool absorbed)
    {
        // Run 32 vr.26-vr.143: a standing body rocked at 0.05-0.12 m/s while the head sat off the eyes.
        var speeds = OffCentreHead(head, absorbed, 20f);
        float late = speeds.Skip(7 * 50).Take(3 * 50).Max();
        Assert.True(late < 0.02f, $"still moving {late:0.000} m/s after 7-10 s");
        // No lurch when the per-lean budget runs out, however long the head stays off.
        float after = speeds.Skip(2 * 50).Max();
        Assert.True(after < 0.02f, $"moved {after:0.000} m/s between 2 and 20 s");
    }

    [Fact]
    public void NotFree_Releases_AndReanchors()
    {
        // Stick input or the room-scale follow walks the body: never fight it, and hold the new spot after.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var walked = Start + new Vector2(0f, 0.3f);
        Assert.Equal(Vector2.Zero, h.Update(walked, new Vector2(0f, 1f), true, false, Dt));
        Assert.False(h.Holding);
        h.Update(walked, Vector2.Zero, true, true, Dt);
        TestUtil.Near(walked.Y, h.Anchor.Y);
    }

    [Fact]
    public void KeepsHoldingBriefly_AfterStandingUp()
    {
        // Run 28/30: the body crept 0.07 m while and after standing up from a lean.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        for (float t = 0f; t < h.ReleaseSeconds * 0.9f; t += Dt)
            h.Update(Start, Vector2.Zero, false, true, Dt);
        Assert.True(h.Holding);
        Assert.NotEqual(
            Vector2.Zero,
            h.Update(Start + new Vector2(0.02f, 0f), Vector2.Zero, false, true, Dt)
        );
        for (float t = 0f; t < h.ReleaseSeconds; t += Dt)
            h.Update(Start, Vector2.Zero, false, true, Dt);
        Assert.False(h.Holding);
    }

    /// <summary>A body on <paramref name="h"/> under a steady contact push (m/s^2, x), 50 Hz; returns its x.</summary>
    static List<float> Creep(
        BodyHold h,
        float push,
        float v0,
        float seconds,
        bool free = true,
        bool hold = true
    )
    {
        var x = new List<float>();
        float pos = 0f,
            vel = v0;
        for (float t = 0f; t < seconds; t += Dt)
        {
            var a = hold
                ? h.Update(Start + new Vector2(pos, 0f), new Vector2(vel, 0f), true, free, Dt)
                : Vector2.Zero;
            vel += (push + a.X) * Dt;
            pos += vel * Dt;
            x.Add(pos);
        }
        return x;
    }

    [Fact]
    public void SteadyCreep_HeldWithinACentimetre()
    {
        // Run 32: a back bend's contact creep held the old spring 0.064 m off (about 1.3 m/s^2).
        var x = Creep(new BodyHold(), 1.3f, 0f, 3f);
        Assert.True(x.Max(MathF.Abs) < 0.012f, $"crept {x.Max(MathF.Abs):0.000} m");
    }

    /// <summary>Like <see cref="Creep"/> but with the lean ending at once; returns x per tick.</summary>
    static List<float> AfterLean(BodyHold h, float push, float seconds, bool start = true)
    {
        var x = new List<float>();
        if (start)
            h.Update(Start, Vector2.Zero, true, true, Dt);
        float pos = 0f,
            vel = 0f;
        for (float t = 0f; t < seconds; t += Dt)
        {
            var a = h.Update(Start + new Vector2(pos, 0f), new Vector2(vel, 0f), false, true, Dt);
            vel += (push + a.X) * Dt;
            pos += vel * Dt;
            x.Add(pos);
        }
        return x;
    }

    [Fact]
    public void CreepThatOutlastsTheLean_HeldForABoundedTime()
    {
        // Run 32: released 1 s after standing up, the body slid another 0.026 m: the feet the lean planted were not
        // under the hip yet. The hold rides that out while its push is busy, but never past MaxAfterLean, so a
        // standing VR player is not anchored against the world indefinitely.
        var h = new BodyHold();
        var x = AfterLean(h, 1.3f, h.MaxAfterLean * 0.9f);
        Assert.True(h.Holding);
        Assert.True(MathF.Abs(x[^1]) < 0.012f, $"crept {x[^1]:0.000} m after the lean");
        AfterLean(h, 1.3f, h.MaxAfterLean * 0.2f, start: false);
        Assert.False(h.Holding);
    }

    [Fact]
    public void AnImpulse_SuspendsTheHold_AndItReanchorsAfter()
    {
        // Knockback, a shove, a bounce: the body moves as for a flat player, and the hold starts again from there.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var kicked = new Vector2(1.5f, 0f);
        Assert.Equal(Vector2.Zero, h.Update(Start, kicked, true, true, Dt));
        float pos = 0f;
        for (float t = 0f; t < h.Cooldown * 0.9f; t += Dt)
        {
            pos += 0.3f * Dt;
            Assert.Equal(
                Vector2.Zero,
                h.Update(Start + new Vector2(pos, 0f), new Vector2(0.01f, 0f), true, true, Dt)
            );
        }
        for (float t = 0f; t < h.Cooldown; t += Dt)
            h.Update(Start + new Vector2(pos, 0f), Vector2.Zero, true, true, Dt);
        Assert.True(h.Holding);
        TestUtil.Near(Start.X + pos, h.Anchor.X, 1e-4f);
    }

    [Fact]
    public void ASteadyOutsideForce_MovesTheBodyLikeAFlatPlayers()
    {
        // Wind or a tornado pull (5 m/s^2) on a leaning player: HoldGate closes on the outside force, and the hold gives
        // the body all of its travel back to the wind.
        var held = Creep(new BodyHold(), 5f, 0f, 1.5f, free: false);
        var loose = Creep(new BodyHold(), 5f, 0f, 1.5f, free: false, hold: false);
        Assert.Equal(loose[^1], held[^1]);
        Assert.True(held[^1] > 1f, $"moved {held[^1]:0.00} m");
    }

    [Fact]
    public void ASteadyOutsideForce_TheGateMisses_StillMovesTheBody()
    {
        // The same pull with the gate open (HoldGate missed it): Budget and the clamp keep the hold from resisting it.
        var held = Creep(new BodyHold(), 5f, 0f, 1.5f);
        float free = 0.5f * 5f * 1.5f * 1.5f;
        Assert.True(held[^1] > 0.85f * free, $"moved {held[^1]:0.00} m of {free:0.00} m");
    }

    [Fact]
    public void CorrectiveImpulse_PerLean_IsBudgeted()
    {
        // A push the lean cannot explain (just under the cap, held for ten seconds) gets no more than Budget.
        var h = new BodyHold();
        float spent = 0f,
            pos = 0f,
            vel = 0f;
        for (float t = 0f; t < 10f; t += Dt)
        {
            var a = h.Update(Start + new Vector2(pos, 0f), new Vector2(vel, 0f), true, true, Dt);
            spent += a.Length() * Dt;
            vel += (1.9f + a.X) * Dt;
            pos += vel * Dt;
        }
        Assert.True(spent <= h.Budget + 0.05f, $"spent {spent:0.00} m/s of {h.Budget:0.00}");
    }

    [Fact]
    public void ACoastingBody_IsBrakedWhereItStops_NotPulledBack()
    {
        // Run 32: the far lean's walk was still coasting at 1 m/s when the hold began; anchored there, it pulled
        // the body 0.08 m back once it stopped.
        var x = Creep(new BodyHold(), 0f, 1f, 3f);
        float peak = x.Max();
        Assert.True(
            peak - x[^1] < 0.01f,
            $"pulled back {peak - x[^1]:0.000} m from {peak:0.000} m"
        );
    }

    [Fact]
    public void Run36FastLean_TheLeansOwnJolt_IsNotAKick()
    {
        // Run 36: the 0.15 s fast lean (16.6 deg) jolted the mass centre past 2.5 m/s^2, the detector took it for an
        // outside force, and the hold sat in cooldown through the lean (view 0.020 m). A jolt while the bend is
        // changing fast, or just after, is the lean's own.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt, bendRate: 0f);
        var v = Vector2.Zero;
        for (int i = 0; i < 8; i++)
        {
            v += new Vector2(0f, i % 2 == 0 ? 0.08f : -0.08f);
            h.Update(Start, v, true, true, Dt, bendRate: 16.6f / 0.15f);
            Assert.True(h.Holding, h.Why);
        }
        for (int i = 0; i < 5; i++)
        {
            v += new Vector2(0f, i % 2 == 0 ? 0.08f : -0.08f);
            h.Update(Start, v, true, true, Dt, bendRate: 0f);
            Assert.True(h.Holding, h.Why);
        }
    }

    [Fact]
    public void SteadyBend_AJolt_IsStillAKick()
    {
        var h = new BodyHold();
        for (float t = 0f; t < 1f; t += Dt)
            h.Update(Start, Vector2.Zero, true, true, Dt, bendRate: 0f);
        h.Update(Start, new Vector2(0.5f, 0f), true, true, Dt, bendRate: 0f);
        Assert.False(h.Holding);
        Assert.Equal("kick", h.Why);
    }

    /// <summary>A body turn with nothing bent (the heading coming round to a rested head, a snap, a catch-up): the
    /// heading turns for <paramref name="swing"/> s, the turn's contacts creep the body at <paramref name="creep"/>
    /// m/s^2 and on after it. Returns the body's x per tick.</summary>
    static List<float> Turn(BodyHold h, float swing, float seconds, float creep = 1.3f)
    {
        var x = new List<float>();
        float pos = 0f,
            vel = 0f;
        for (float t = 0f; t < seconds; t += Dt)
        {
            var a = h.Update(
                Start + new Vector2(pos, 0f),
                new Vector2(vel, 0f),
                false,
                true,
                Dt,
                lookRate: t < swing ? 200f : 0f
            );
            vel += (creep + a.X) * Dt;
            pos += vel * Dt;
            x.Add(pos);
        }
        return x;
    }

    /// <summary>A crouch with nothing bent: the game's head height falls at <paramref name="crouchRate"/> for 0.3 s while
    /// the crouch's own pose pushes the body level at 1.2 m/s^2 under the game's drag of 0.15 a step
    /// (CharacterMovement.cs:331), which slides it about 0.05 m, as vr.40 read it (#380). The most the hold lets the mass
    /// centre go from where it stood.</summary>
    static float CrouchSlip(float crouchRate)
    {
        var h = new BodyHold();
        var at = Start;
        var v = Vector2.Zero;
        var a = Vector2.Zero;
        float most = 0f;
        h.Update(at, v, false, true, Dt);
        for (int i = 0; i < 100; i++)
        {
            var push = new Vector2(i < 15 ? 1.2f : 0f, 0f);
            v = (v + (push + a) * Dt) * 0.85f;
            at += v * Dt;
            most = MathF.Max(most, Vector2.Distance(at, Start));
            a = h.Update(at, v, false, true, Dt, crouchRate: i < 15 ? crouchRate : 0f);
        }
        return most;
    }

    [Fact]
    public void ACrouch_HoldsTheBodyWithNothingBent()
    {
        // vr.40 (#380): the crouch's own target sits 0.66 m under the eyes, where no bend reaches, so nothing armed the
        // hold and the view rode the body's slip, 0.007-0.018 m a frame. A lean's lag behind the pose had armed it.
        float free = CrouchSlip(0f);
        float held = CrouchSlip(-0.8f);
        Assert.True(free > 0.03f, $"unheld {free:0.000} m");
        Assert.True(held < 0.5f * free, $"held {held:0.000} m against {free:0.000} m");
        Assert.True(CrouchSlip(0.8f) < 0.5f * free, "standing back up");
    }

    [Fact]
    public void ACrouchAfterALongLean_HoldsWithAFreshBudget()
    {
        // A held lean or a held chest twist spends the budget; a crouch that comes on top of it is a move of its own.
        var h = new BodyHold();
        var at = Start;
        for (int i = 0; i < 2000 && !h.GaveUp && h.Spent < h.Budget - 0.01f; i++)
        {
            at += new Vector2(0.002f, 0f);
            h.Update(at, Vector2.Zero, true, true, Dt);
        }
        h.Update(at, Vector2.Zero, false, true, Dt);
        // Its speed passes CrouchSpeed after 3 steps of CrouchSeconds' average.
        for (int i = 1; i < 4; i++)
            h.Update(
                at + new Vector2(0.01f * i, 0f),
                Vector2.Zero,
                false,
                true,
                Dt,
                crouchRate: -0.8f
            );
        var a = h.Update(
            at + new Vector2(0.04f, 0f),
            Vector2.Zero,
            false,
            true,
            Dt,
            crouchRate: -0.8f
        );
        Assert.True(h.Holding, h.Why);
        Assert.True(a.X < 0f, $"accel {a}");
    }

    [Fact]
    public void ACrouchJoltInItsFirstSteps_IsNoKick()
    {
        // The crouch's own jolt (3.2-3.9 m/s^2 on the rig) may land before the averaged rate reads a crouch: read as a
        // kick it would start the Cooldown, and the crouch would slide the view again (vr.40).
        var h = new BodyHold();
        var v = Vector2.Zero;
        for (int i = 0; i < 20; i++)
        {
            if (i == 1)
                v += new Vector2(4f * Dt, 0f);
            h.Update(Start, v, false, true, Dt, crouchRate: -0.5f);
            Assert.NotEqual("kick", h.Why);
            Assert.NotEqual("cooldown", h.Why);
        }
        Assert.True(h.Holding, h.Why);
    }

    [Fact]
    public void AKnockbackInACrouch_LetsGo()
    {
        // A crouch takes its own jolts, not a knockback's (15.6-16.7 m/s^2, vr.304).
        var h = new BodyHold();
        for (int i = 0; i < 10; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: -0.8f);
        Assert.True(h.Holding, h.Why);
        h.Update(Start, new Vector2(15f * Dt, 0f), false, true, Dt, crouchRate: -0.8f);
        Assert.False(h.Holding);
        Assert.Equal("kick", h.Why);
    }

    [Fact]
    public void ALeanDeepening_IsNoCrouch()
    {
        // The lean bends the animated spine, so the game's head height falls with it (1.114 m upright, 0.956 m at
        // 40-45 degrees on the rig): 20 to 45 degrees in 0.25 s reads about 0.4 m/s. That lean's spent budget or give-up
        // stays, as a lean of its own never resets them.
        var h = new BodyHold();
        var at = Start;
        for (int i = 0; i < 2000 && !h.GaveUp && h.Spent < h.Budget - 0.01f; i++)
        {
            at += new Vector2(0.002f, 0f);
            h.Update(at, Vector2.Zero, true, true, Dt);
        }
        h.Update(at, Vector2.Zero, true, true, Dt);
        Assert.False(h.Holding, h.Why);
        // 25 degrees in 0.25 s: the bend changes at 100 deg/s, a lean's own rate, past BendRateQuiet.
        for (int i = 0; i < 13; i++)
        {
            h.Update(at, Vector2.Zero, true, true, Dt, bendRate: 100f, crouchRate: -0.4f);
            Assert.False(h.Crouching);
            Assert.False(h.Holding, $"step {i}");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACrouchFromAHeldBend_HoldsWithAFreshBudget(bool twist)
    {
        // A held twist or a small lean keeps the bend at 1 degree or more as the crouch starts: its budget may be
        // spent, and the crouch's own jolt (3.2-3.9 m/s^2) comes while it still reads as leaning.
        var h = new BodyHold();
        var at = Start;
        for (int i = 0; i < 2000 && !h.GaveUp && h.Spent < h.Budget - 0.01f; i++)
        {
            at += new Vector2(0.002f, 0f);
            h.Update(at, Vector2.Zero, true, true, Dt, twistOnly: twist);
        }
        var v = Vector2.Zero;
        for (int i = 0; i < 20; i++)
        {
            if (i == 3)
                v += new Vector2(3.5f * Dt, 0f);
            h.Update(at, v, true, true, Dt, twistOnly: twist, crouchRate: -0.6f);
            Assert.NotEqual("kick", h.Why);
            Assert.NotEqual("cooldown", h.Why);
        }
        Assert.True(h.Holding, h.Why);
    }

    [Fact]
    public void AOneStepDip_OpensNoKickWindow()
    {
        // vr.318's reach dipped the head height 0.015 m for one step (0.75 m/s): no crouch, so a jolt after it is a kick.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, false, true, Dt);
        h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: -0.75f);
        h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: 0.75f);
        h.Update(Start, new Vector2(3.5f * Dt, 0f), false, true, Dt);
        Assert.Equal("kick", h.Why);
    }

    [Fact]
    public void AJoltWellAfterTheCrouch_IsAKickAgain()
    {
        var h = new BodyHold();
        for (int i = 0; i < 10; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: -0.8f);
        for (int i = 0; i < 25; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt);
        h.Update(Start, new Vector2(3.5f * Dt, 0f), false, true, Dt);
        Assert.Equal("kick", h.Why);
    }

    [Fact]
    public void AGapOrASkip_StartsTheCrouchRateAgain()
    {
        // After steps the hold did not see, an old crouch is no crouch now.
        var h = new BodyHold();
        for (int i = 0; i < 10; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: -0.8f);
        Assert.True(h.Crouching);
        h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: float.NaN);
        Assert.False(h.Crouching);
        for (int i = 0; i < 10; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: -0.8f);
        h.Skip();
        Assert.False(h.Crouching);
        h.Update(Start, Vector2.Zero, false, true, Dt);
        Assert.False(h.Crouching);
    }

    [Fact]
    public void HeadHeightSway_ArmsNothing()
    {
        // Standing, the game's head height wanders a few millimetres a step.
        var h = new BodyHold();
        for (int i = 0; i < 100; i++)
            Assert.Equal(
                Vector2.Zero,
                h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: 0.1f * MathF.Sin(i))
            );
        Assert.False(h.Holding);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AReachJolt_ArmsNothing(int steps)
    {
        // vr.318's one-frame reach jolted the ragdoll: the game's head height dipped 0.015 m and came back, a 0.75 m/s
        // step that armed the hold as a crouch and took the reach's jump the step looks for.
        const float Dip = 0.025f;
        var h = new BodyHold();
        for (int i = 0; i < 60; i++)
        {
            float rate =
                i < 10 ? 0f
                : i < 10 + steps ? -Dip / (steps * Dt)
                : i < 10 + 2 * steps ? Dip / (steps * Dt)
                : 0f;
            h.Update(Start, Vector2.Zero, false, true, Dt, crouchRate: rate);
            Assert.False(h.Holding, $"step {i}: {h.Why}");
        }
    }

    [Fact]
    public void ABodyTurn_HoldsTheBodyWithNothingBent()
    {
        // A body turn leaves the body where it stood: the game spins the ragdoll to the new heading, its contacts creep
        // it, and no lean is there to arm the hold (vr.302 while the heading kept to the look, #123: 0.067-0.164 m of
        // slide over 3.4 s).
        var h = new BodyHold();
        var x = Turn(h, 1f, 2.5f);
        Assert.True(h.Holding, h.Why);
        Assert.True(MathF.Abs(x[^1]) < 0.012f, $"slid {x[^1]:0.000} m after the turn");
    }

    [Theory]
    [InlineData(-200f)]
    [InlineData(40f)]
    public void ABodyTurn_Arms_EitherWayFromItsSpeed(float lookRate)
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: lookRate);
        Assert.True(h.Holding, h.Why);
    }

    [Theory]
    [InlineData(7.5f, false)]
    [InlineData(8.5f, true)]
    public void ATurnsJolt_IsAKickOnlyPastItsLimit(float jolt, bool kick)
    {
        // Turns reach 5.1 m/s^2 standing, vr.304's knockback 15.6-16.7.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        h.Update(Start, new Vector2(jolt * Dt, 0f), false, true, Dt, lookRate: 200f);
        Assert.Equal(!kick, h.Holding);
        if (kick)
            Assert.Equal("kick", h.Why);
    }

    [Theory]
    // vr.319: both hands at 3 m/s over a held lean jolted the body by up to 6.3 m/s^2; vr.304's knockback is 15.6.
    [InlineData(3f, 0, 6.3f, false)]
    [InlineData(3f, 10, 6.3f, false)]
    [InlineData(3f, 0, 15.6f, true)]
    // Slow hands, or ones that have rested since: the jolt is someone else's.
    [InlineData(0.5f, 0, 6.3f, true)]
    [InlineData(3f, 20, 6.3f, true)]
    public void AnArmSwingsJolt_IsAKickOnlyPastTheTurnsLimit(
        float handSpeed,
        int stepsSince,
        float jolt,
        bool kick
    )
    {
        var h = new BodyHold();
        for (float t = 0f; t < 1f; t += Dt)
            h.Update(Start, Vector2.Zero, true, true, Dt);
        h.Update(Start, Vector2.Zero, true, true, Dt, handSpeed: handSpeed);
        for (int i = 0; i < stepsSince; i++)
            h.Update(Start, Vector2.Zero, true, true, Dt);
        h.Update(Start, new Vector2(0f, jolt * Dt), true, true, Dt);
        Assert.Equal(!kick, h.Holding);
        if (kick)
            Assert.Equal("kick", h.Why);
    }

    [Fact]
    public void AJoltAfterTheTurnHasRungOut_IsAKick()
    {
        // The turn's higher limit lasts its episode, MaxAfterLean after the last swing: past it, held by a lean, a
        // turn's own jolt is a shove.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        for (float t = 0f; t < h.MaxAfterLean + 0.1f; t += Dt)
            h.Update(Start, Vector2.Zero, true, true, Dt);
        Assert.True(h.Holding, h.Why);
        h.Update(Start, new Vector2(5f * Dt, 0f), true, true, Dt);
        Assert.False(h.Holding);
        Assert.Equal("kick", h.Why);

        var inside = new BodyHold();
        inside.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        for (int i = 0; i < 25; i++)
            inside.Update(Start, Vector2.Zero, false, true, Dt);
        inside.Update(Start, new Vector2(5f * Dt, 0f), false, true, Dt);
        Assert.True(inside.Holding, inside.Why);
    }

    [Fact]
    public void ASecondBodyTurn_AfterLettingGo_HoldsAgainWithAFreshBudget()
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        // Pushed past MaxOffset: this turn gives up.
        h.Update(Start + new Vector2(0.2f, 0f), Vector2.Zero, false, true, Dt);
        Assert.Equal("offset", h.Why);
        for (float t = 0f; t < h.MaxAfterLean + Dt; t += Dt)
            h.Update(Start, Vector2.Zero, false, true, Dt);
        Assert.Equal("no lean", h.Why);
        h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        Assert.True(h.Holding, h.Why);
        Assert.Equal(0f, h.Spent);
    }

    [Fact]
    public void AShoveDuringABodyTurn_IsAKick()
    {
        // vr.304's knockback reads 15.6-16.7 m/s^2 on the mass centre; a standing turn's own jolts reach 5.1.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        Assert.True(h.Holding, h.Why);
        Assert.Equal(
            Vector2.Zero,
            h.Update(Start, new Vector2(15.6f * Dt, 0f), false, true, Dt, lookRate: 200f)
        );
        Assert.False(h.Holding);
        Assert.Equal("kick", h.Why);
    }

    [Fact]
    public void ABodyTurnsOwnJolt_IsNotAKick()
    {
        // vr.302: the turn's own spin jolts the mass centre past ExternalAccel, and the hold sat in cooldown through it.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        var v = Vector2.Zero;
        for (int i = 0; i < 8; i++)
        {
            v += new Vector2(0f, i % 2 == 0 ? 0.08f : -0.08f);
            h.Update(Start, v, false, true, Dt, lookRate: 200f);
            Assert.True(h.Holding, h.Why);
        }
        for (int i = 0; i < 5; i++)
        {
            v += new Vector2(0f, i % 2 == 0 ? 0.08f : -0.08f);
            h.Update(Start, v, false, true, Dt, lookRate: 0f);
            Assert.True(h.Holding, h.Why);
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(10f)]
    [InlineData(-25f)]
    [InlineData(float.NaN)]
    public void IdleHeadingSway_ArmsNothing(float lookRate)
    {
        var h = new BodyHold();
        for (float t = 0f; t < 1f; t += Dt)
            Assert.Equal(
                Vector2.Zero,
                h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: lookRate)
            );
        Assert.False(h.Holding);
        Assert.Equal("no lean", h.Why);
    }

    [Fact]
    public void ABodyTurnOverAQuietBody_LetsGo()
    {
        // A player turning once is not anchored against the world: nothing to hold, so the hold ends.
        var h = new BodyHold();
        Turn(h, 0.5f, 0.5f + h.ReleaseSeconds + h.QuietSeconds + Dt * 2f, creep: 0f);
        Assert.False(h.Holding);
    }

    [Fact]
    public void ABodyTurnThatCreepsOn_IsHeldForABoundedTime()
    {
        var h = new BodyHold();
        Turn(h, 0.5f, 0.5f + h.MaxAfterLean * 0.9f);
        Assert.True(h.Holding, h.Why);
        Turn(h, 0f, h.MaxAfterLean * 0.2f);
        Assert.False(h.Holding);
    }

    [Fact]
    public void AGate_StopsABodyTurnsHold()
    {
        // The stick, a slide, a carry: the hold stays off for a turn as for a lean.
        var h = new BodyHold();
        Assert.Equal(Vector2.Zero, h.Update(Start, Vector2.Zero, false, false, Dt, lookRate: 200f));
        Assert.False(h.Holding);
        Assert.Equal("gate", h.Why);
    }

    /// <summary>A free standing body on flat ground, with <paramref name="outside"/> for <see cref="HoldInputs.Outside"/>.</summary>
    static bool Free(bool outside) =>
        HoldGate.Free(
            new HoldInputs
            {
                Grounded = true,
                Upright = true,
                WaterBlend = 1f,
                SinceFallSlide = 10f,
                SinceBounce = 10f,
                SlopeDeg = 5f,
                MaxSlopeDeg = 50f,
                Outside = outside,
            }
        );

    [Fact]
    public void AShortFriendContact_IsOutsideForThreeSeconds()
    {
        // A friend brushing past marks once: an impulse, which keeps the hold off for 3 s, then a lean
        // holds again.
        var share = new OutsideShare();
        var h = new BodyHold();
        share.Mark(0f);
        for (float t = 0f; t < share.ImpulseSeconds - Dt; t += Dt)
        {
            Assert.True(HoldGate.OutsideActs(share, t), $"not outside at {t:0.00} s");
            h.Update(Start, Vector2.Zero, true, Free(HoldGate.OutsideActs(share, t)), Dt);
            Assert.False(h.Holding, $"held at {t:0.00} s");
        }
        float end = share.ImpulseSeconds + Dt;
        Assert.False(HoldGate.OutsideActs(share, end));
        for (float t = end; t < end + h.Cooldown + 0.1f; t += Dt)
            h.Update(Start, Vector2.Zero, true, Free(HoldGate.OutsideActs(share, t)), Dt);
        Assert.True(h.Holding, h.Why);
    }

    [Fact]
    public void ASteadyForce_KeepsTheHoldClosed()
    {
        // Wind marks every physics step (WindChillZone.cs:250): once steady with its baseline the walk runs again, but
        // the hold stays off for all of it and 3 s after, or it would hold the body against the wind.
        var share = new OutsideShare();
        var h = new BodyHold();
        float pos = 0f,
            vel = 0f;
        float t = 0f;
        for (; t < 10f; t += Dt)
        {
            share.Mark(t);
            share.Sample(Dt, new Vector2(vel * Dt, 0f), peakXRMoving: false, stickIdle: true);
            var a = h.Update(
                Start + new Vector2(pos, 0f),
                new Vector2(vel, 0f),
                true,
                Free(HoldGate.OutsideActs(share, t)),
                Dt
            );
            Assert.False(h.Holding, $"held at {t:0.00} s");
            vel += (2f + a.X) * Dt;
            vel *= 0.95f;
            pos += vel * Dt;
        }
        Assert.False(share.ImpulseRule(t - Dt), "the wind never became steady");
        Assert.Equal("gate", h.Why);
        Assert.True(HoldGate.OutsideActs(share, t + 2.9f));
    }

    [Fact]
    public void NonFinite_NoForce()
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        Assert.Equal(
            Vector2.Zero,
            h.Update(new Vector2(float.NaN, 0f), Vector2.Zero, true, true, Dt)
        );
        var a = h.Update(Start, new Vector2(float.NaN, 0f), true, true, Dt);
        Assert.True(float.IsFinite(a.X) && float.IsFinite(a.Y));
    }

    [Fact]
    public void Shift_MovesTheAnchor_SoTheHoldPullsNothingBack()
    {
        // A pivot piece moves the held body 0.05 m; the hold's anchor follows on the next step.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var piece = new Vector2(0.03f, -0.04f);
        h.Shift(piece);
        var a = h.Update(Start + piece, Vector2.Zero, true, true, Dt);
        Assert.True(a.Length() < 1e-4f, $"pulled back with {a}");
        TestUtil.Near(0f, Vector2.Distance(Start + piece, h.Anchor), 1e-5f);

        var unshifted = new BodyHold();
        unshifted.Update(Start, Vector2.Zero, true, true, Dt);
        unshifted.Update(Start, Vector2.Zero, true, true, Dt);
        var back = unshifted.Update(Start + piece, Vector2.Zero, true, true, Dt);
        Assert.True(Vector2.Dot(back, piece) < 0f, $"without the shift it pulls back: {back}");
    }

    [Fact]
    public void HoldBody_TwiceInOneFixedTime_StepsTheSpringOnce()
    {
        // CharacterItems.Equip runs the ragdoll's FixedUpdate by hand in a tick that already ran: HoldBody's second call
        // in that fixedTime is turned away, so the spring and its budget step once, as a hold called once does.
        var twice = new BodyHold();
        var once = new BodyHold();
        float t = 10f;
        var centre = Start;
        for (int s = 0; s < 20; s++)
        {
            centre += new Vector2(0.002f, 0f);
            var a = Vector2.Zero;
            for (int call = 0; call < 2; call++)
            {
                if (twice.TryStep(t))
                    a += twice.Update(centre, new Vector2(0.1f, 0f), true, true, Dt);
            }
            Assert.True(once.TryStep(t));
            var b = once.Update(centre, new Vector2(0.1f, 0f), true, true, Dt);
            TestUtil.Near(b.X, a.X, 1e-6f);
            TestUtil.Near(b.Y, a.Y, 1e-6f);
            t += Dt;
        }
        TestUtil.Near(once.Spent, twice.Spent, 1e-6f);
        Assert.False(twice.TryStep(t - Dt));
    }

    /// <summary>A free standing body on <paramref name="h"/>, 50 Hz from rest and not leaning: tick i turns the heading
    /// at look(i) deg/s and drives the mass centre at drive(i) m/s^2. <paramref name="check"/> runs after each update.
    /// Returns x per tick.</summary>
    static List<float> Driven(
        BodyHold h,
        int ticks,
        Func<int, float> look,
        Func<int, float> drive,
        Action<int> check = null
    )
    {
        var x = new List<float>();
        float pos = 0f,
            vel = 0f;
        for (int i = 0; i < ticks; i++)
        {
            var a = h.Update(
                Start + new Vector2(pos, 0f),
                new Vector2(vel, 0f),
                false,
                true,
                Dt,
                lookRate: look(i)
            );
            check?.Invoke(i);
            vel += (a.X + drive(i)) * Dt;
            pos += vel * Dt;
            x.Add(pos);
        }
        return x;
    }

    /// <summary>vr.308: the heading came round 0.6 s at 120 deg/s, and the spin's contacts drove
    /// the body at about 2 m/s^2 for 2.6 s.</summary>
    static List<float> TurnCreep(BodyHold h) =>
        Driven(h, (int)MathF.Round(2.6f / Dt), i => i * Dt < 0.6f ? 120f : 0f, _ => 2f);

    [Fact]
    public void ABodyTurnsCreep_IsHeldWithTheSwingCap()
    {
        var x = TurnCreep(new BodyHold());
        Assert.True(x.Max(MathF.Abs) <= 0.03f, $"slid {x.Max(MathF.Abs):0.000} m");
    }

    [Fact]
    public void TheSameCreep_UnderTheOldCap_GetsAway()
    {
        // The root cause of vr.308's 0.15-0.22 m/s slide: a 2 m/s^2 cap cannot brake a 2 m/s^2 creep.
        var x = TurnCreep(new BodyHold { SwingMaxAccel = 2f });
        Assert.True(MathF.Abs(x[^1]) > 0.1f, $"ended {x[^1]:0.000} m off");
    }

    /// <summary>A body turn at rest, then 0.4 s held still (past <see cref="BodyHold.BendSettleSeconds"/>, inside the
    /// turn's episode), then the body 0.03 m off its anchor, so the hold pushes about 4.5 m/s^2. Returns the x the body
    /// is set to.</summary>
    static float SetUpAPush(BodyHold h)
    {
        h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        for (int i = 0; i < 20; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt);
        Assert.True(h.Holding, h.Why);
        return 0.03f;
    }

    /// <summary>Integrates <paramref name="ticks"/> updates of <paramref name="h"/> from x, with
    /// <paramref name="drive"/>(i) on top; <paramref name="check"/> runs after each update.</summary>
    static void Integrate(BodyHold h, float x, int ticks, Func<int, float> drive, Action<int> check)
    {
        float v = 0f;
        for (int i = 0; i < ticks; i++)
        {
            var a = h.Update(Start + new Vector2(x, 0f), new Vector2(v, 0f), false, true, Dt);
            check(i);
            v += (a.X + drive(i)) * Dt;
            x += v * Dt;
        }
    }

    [Fact]
    public void TheHoldsOwnPush_IsNoKick()
    {
        // The push goes to every part, so the mass centre feels it in full: 4.5 m/s^2 is past ExternalAccel, and read
        // as a jolt it would put the hold in cooldown.
        var h = new BodyHold();
        float x = SetUpAPush(h);
        Integrate(
            h,
            x,
            25,
            _ => 0f,
            i =>
            {
                Assert.NotEqual("kick", h.Why);
                Assert.True(h.Holding, $"{h.Why} at {i}");
            }
        );
    }

    [Fact]
    public void AnOutsideJolt_OnTopOfThePush_StillKicks()
    {
        var h = new BodyHold();
        float x = SetUpAPush(h);
        int kickedAt = -1;
        Integrate(
            h,
            x,
            25,
            // Past SwingKickAccel: the turn's episode raises the limit, it does not switch it off.
            i => i == 5 ? 9f : 0f,
            i =>
            {
                if (kickedAt < 0 && h.Why == "kick")
                    kickedAt = i;
            }
        );
        Assert.InRange(kickedAt, 6, 7);
        Assert.False(h.Holding);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASkippedTick_NeverReadsAsAKick(bool skip)
    {
        // A stale pose, no rig or no mass: the caller applied none of the last push, so the next update must not
        // take its absence for a jolt. Inside the turn's episode the missing push (past ExternalAccel, under
        // SwingKickAccel) is no kick either way, so the read jolt shows it.
        var h = new BodyHold();
        var at = Start + new Vector2(SetUpAPush(h), 0f);
        var push = h.Update(at, Vector2.Zero, false, true, Dt);
        Assert.True(push.Length() > h.ExternalAccel, $"push {push}");
        h.TakeJolt();
        if (skip)
            h.Skip();
        h.Update(at, Vector2.Zero, false, true, Dt);
        float jolt = h.TakeJolt();
        if (skip)
            Assert.True(jolt < 0.01f, $"jolt {jolt}");
        else
            TestUtil.Near(push.Length(), jolt, 1e-3f);
        Assert.True(h.Holding, h.Why);
    }

    [Fact]
    public void SnapsASecondApart_EachGetAFreshBudget()
    {
        // vr.311: snaps a second apart keep one episode alive, and each turn's creep spends about 5 m/s of the budget.
        var h = new BodyHold();
        var x = Driven(
            h,
            7 * 50,
            i => i % 50 == 0 && i < 6 * 50 ? 1800f : 0f,
            i => i < 6 * 50 ? 2f : 0f,
            _ =>
            {
                Assert.False(h.GaveUp);
                Assert.NotEqual("budget", h.Why);
            }
        );
        Assert.True(x.Max(MathF.Abs) <= 0.03f, $"slid {x.Max(MathF.Abs):0.000} m");
    }

    [Fact]
    public void AGiveUp_HoldsThroughTheNextTurn()
    {
        // Past MaxOffset something real moves the body; a later turn in the same episode must not pull it back.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var far = Start + new Vector2(0.15f, 0f);
        h.Update(far, Vector2.Zero, true, true, Dt);
        Assert.True(h.GaveUp);
        for (int i = 0; i < 20; i++)
            h.Update(far, Vector2.Zero, true, true, Dt);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(Vector2.Zero, h.Update(far, Vector2.Zero, true, true, Dt, lookRate: 200f));
            Assert.True(h.GaveUp);
        }
    }

    /// <summary>The swing of <see cref="TurnCreep"/> in ticks: 0.6 s at 120 deg/s.</summary>
    const int SwingTicks = 30;

    [Fact]
    public void ATurnsCreepJolts_AreNoKick_ThroughItsEpisode()
    {
        // vr.311: past BendSettleSeconds the creep's own 2.6-3.6 m/s^2 jolts read as kicks, and
        // each put the hold in a second's cooldown while the body slid. Read against the 2 m/s^2 drive the integral
        // holds, each step to 3 is about 1, under ExternalAccel too (the raw 3 read past it).
        var h = new BodyHold();
        int[] jolts = [SwingTicks + 25, SwingTicks + 75, SwingTicks + 125];
        Driven(
            h,
            160,
            i => i < SwingTicks ? 120f : 0f,
            i => jolts.Contains(i) ? 3f : 2f,
            i =>
            {
                float jolt = h.TakeJolt();
                if (jolts.Contains(i - 1))
                    Assert.InRange(jolt, 0.5f, h.ExternalAccel);
                Assert.True(h.Holding, $"{h.Why} at {i}");
                Assert.Null(h.Why);
            }
        );

        // A knockback is still one: 9 m/s^2 on top of the creep's drive.
        var kicked = new BodyHold();
        const int at = SwingTicks + 50;
        Driven(
            kicked,
            at + 2,
            i => i < SwingTicks ? 120f : 0f,
            i => i == at ? 2f + 9f : 2f,
            i => Assert.Equal(i == at + 1 ? "kick" : null, kicked.Why)
        );
    }

    [Fact]
    public void ALongSmoothTurn_IsHeldToItsEnd()
    {
        // vr.300: the 3 s smooth 180 spent the budget mid-turn, the hold faded and the mass centre
        // went 0.388 m out. A turn's episode spends none.
        var h = new BodyHold();
        int swing = (int)MathF.Round(3f / Dt);
        int after = (int)MathF.Round((h.MaxAfterLean + 0.1f) / Dt);
        float peak = 0f;
        Driven(
            h,
            swing + after,
            i => i < swing ? 60f : 0f,
            _ => 2f,
            i =>
            {
                Assert.Equal(0f, h.Spent);
                if (i < swing)
                    Assert.True(h.Holding, $"{h.Why} at {i}");
                if (!h.Holding)
                    return;
                peak = MathF.Max(peak, h.AnchorOffset);
                if (i >= 50)
                    Assert.True(h.AnchorOffset < 0.01f, $"{h.AnchorOffset:0.0000} m off at {i}");
            }
        );
        Assert.True(peak < 0.015f, $"peak {peak:0.0000} m");
        Assert.False(h.Holding);
        Assert.Equal("no lean", h.Why);
    }

    [Fact]
    public void ASteadyDrive_IsHeldOnTheAnchor()
    {
        // vr.300: the spring-damper alone sat drive / Stiffness (0.013 m) off under the turn's
        // 2 m/s^2; the integral brings it back without rocking.
        var x = TurnCreep(new BodyHold());
        Assert.True(MathF.Abs(x[^1]) < 0.003f, $"ended {x[^1]:0.0000} m off");
        Assert.True(x.Max(MathF.Abs) < 0.015f, $"peak {x.Max(MathF.Abs):0.0000} m");
        Assert.True(x.Min() > -0.005f, $"overshot to {x.Min():0.0000} m");
    }

    /// <summary>A lean held a second under a 1.3 m/s^2 drive, so the integral holds the drive. Returns the centre.</summary>
    static Vector2 BuildTheIntegral(BodyHold h)
    {
        float pos = 0f,
            vel = 0f;
        Vector2 centre = Start,
            velocity = Vector2.Zero,
            push = Vector2.Zero;
        for (int i = 0; i < 50; i++)
        {
            centre = Start + new Vector2(pos, 0f);
            velocity = new Vector2(vel, 0f);
            push = h.Update(centre, velocity, true, true, Dt);
            vel += (push.X + 1.3f) * Dt;
            pos += vel * Dt;
        }
        var spring = -h.Stiffness * (centre - h.Anchor) - h.Damping * velocity;
        Assert.True(Vector2.Distance(push, spring) > 0.05f, $"push {push}, spring-damper {spring}");
        Assert.True(h.Holding, h.Why);
        return centre;
    }

    /// <summary>The two updates after a new anchor at <paramref name="centre"/>: the first pushes the damper's term
    /// alone, the next (3 mm on) the spring-damper's, so a leftover integral would show in either.</summary>
    static void PushesFresh(BodyHold h, Vector2 centre, Vector2 v0, Vector2 v1, float bendRate = 0f)
    {
        var a = h.Update(centre, v0, true, true, Dt, bendRate: bendRate);
        Assert.True(h.Holding, h.Why);
        Assert.Null(h.Why);
        Assert.True(Vector2.Distance(-h.Damping * v0, a) <= 1e-5f, $"push {a}");
        var off = h.Anchor + new Vector2(0.003f, 0f);
        var e = off - h.Anchor;
        TestUtil.Near(0.003f, e.X, 1e-5f);
        a = h.Update(off, v1, true, true, Dt, bendRate: bendRate);
        Assert.True(h.Holding, h.Why);
        Assert.Null(h.Why);
        Assert.True(Vector2.Distance(-h.Stiffness * e - h.Damping * v1, a) <= 1e-5f, $"push {a}");
    }

    [Fact]
    public void TheIntegral_StartsOverAtEachAnchor()
    {
        var v = new Vector2(0.02f, 0f);

        // A closed gate, then its cooldown.
        var gate = new BodyHold();
        var c = BuildTheIntegral(gate);
        gate.Update(c, Vector2.Zero, true, false, Dt);
        Assert.Equal("gate", gate.Why);
        for (float t = 0f; t < gate.Cooldown + Dt; t += Dt)
            gate.Update(c, Vector2.Zero, false, true, Dt);
        Assert.Equal("no lean", gate.Why);
        PushesFresh(gate, c + new Vector2(0.04f, 0f), v, v);

        // The lean let go.
        var release = new BodyHold();
        BuildTheIntegral(release);
        for (int i = 0; i < 500 && release.Holding; i++)
            release.Update(release.Anchor, Vector2.Zero, false, true, Dt);
        Assert.Equal("no lean", release.Why);
        PushesFresh(release, release.Anchor + new Vector2(0.04f, 0f), v, v);

        // A coast re-anchors: uncapped, and the bend's rate keeps the 10 m/s^2 jump in speed out of the kick test.
        var coast = new BodyHold { MaxAccel = 10f };
        c = BuildTheIntegral(coast);
        PushesFresh(coast, c, new Vector2(0.2f, 0f), new Vector2(0.05f, 0f), bendRate: 30f);
    }

    [Fact]
    public void TheIntegral_NeverPushesPastTheCap()
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        for (float t = 0f; t < 2f; t += Dt)
        {
            var a = h.Update(Start + new Vector2(0.01f, 0f), Vector2.Zero, true, true, Dt);
            Assert.True(a.Length() <= h.MaxAccel + 1e-5f, $"push {a}");
        }
        for (float t = 0f; t < 1f; t += Dt)
        {
            var a = h.Update(Start, Vector2.Zero, true, true, Dt);
            Assert.True(a.Length() <= h.MaxAccel + 1e-5f, $"integral alone {a}");
        }
    }

    [Fact]
    public void AFadingHold_DoesNotGiveUpForTheOffset()
    {
        // vr.300: the faded push let the creep drift past MaxOffset, the hold gave up, and the
        // view rode the creep as an outside force. A fading hold eases out on the budget instead.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        for (int i = 0; i < 1000 && h.Spent <= h.Budget - h.FadeBudget + 0.5f; i++)
            h.Update(Start + new Vector2(0.012f, 0f), Vector2.Zero, true, true, Dt);
        Assert.True(h.Spent > h.Budget - h.FadeBudget + 0.5f, $"spent {h.Spent:0.00}");
        Assert.True(h.Holding, h.Why);
        for (float t = 0f; t < 15f && h.Holding; t += Dt)
        {
            h.Update(Start + new Vector2(0.15f, 0f), Vector2.Zero, true, true, Dt);
            Assert.False(h.GaveUp);
        }
        Assert.False(h.Holding);
        Assert.Equal("budget", h.Why);
    }

    [Fact]
    public void ASnapAfterAFadedLean_HoldsWhereTheBodyIs()
    {
        // vr.310 (b27 q2, b30 ar1): a long lean faded the push and the creep drifted the body 0.114-0.120 m off the
        // anchor; a snap's fresh budget then read that drift as a give-up on the old anchor (hold gave up view hold lean).
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        for (int i = 0; i < 1000 && h.Spent <= h.Budget - h.FadeBudget + 0.5f; i++)
            h.Update(Start + new Vector2(0.012f, 0f), Vector2.Zero, true, true, Dt);
        var drifted = Start + new Vector2(-0.117f, 0f);
        h.Update(drifted, Vector2.Zero, true, true, Dt);
        Assert.True(h.Holding, h.Why);
        var a = h.Update(drifted, Vector2.Zero, true, true, Dt, lookRate: 2700f);
        Assert.False(h.GaveUp);
        Assert.True(h.Holding, h.Why);
        TestUtil.Near(drifted.X, h.Anchor.X, 1e-4f);
        TestUtil.Near(drifted.Y, h.Anchor.Y, 1e-4f);
        Assert.True(a.Length() < 0.01f, $"push {a}");
    }

    /// <summary>A chest twisted over the hips stands bent until the hold has spent its budget on that stand; the body
    /// then rests at the centre <see cref="Start"/>.</summary>
    static BodyHold TwistedStand()
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt, twistOnly: true);
        for (int i = 0; i < 5000 && h.Holding; i++)
            h.Update(
                Start + new Vector2(0.012f, 0f),
                Vector2.Zero,
                true,
                true,
                Dt,
                twistOnly: true
            );
        Assert.Equal("budget", h.Why);
        h.Update(Start, Vector2.Zero, true, true, Dt, twistOnly: true);
        return h;
    }

    [Fact]
    public void ALeanOverAHeldTwist_GetsAFreshBudget()
    {
        // vr.45 (#356): the twist's own lean had spent 5.3-8 m/s before the head leaned, so the lean's creep moved the
        // body 0.015-0.045 m; leans that started with under 4.8 spent moved it at most 0.009 m.
        var x = Creep(TwistedStand(), 1.3f, 0f, 1f);
        Assert.True(x.Max(MathF.Abs) < 0.012f, $"crept {x.Max(MathF.Abs):0.000} m");
    }

    [Fact]
    public void ALeanOverAHeldTwist_HoldsAgainAfterAGiveUp()
    {
        // The twist outlasts the push that moved the body, and so would the give-up.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt, twistOnly: true);
        var pushed = Start + new Vector2(h.MaxOffset + 0.05f, 0f);
        for (float t = 0f; t < 2f; t += Dt)
            h.Update(pushed, Vector2.Zero, true, true, Dt, twistOnly: true);
        Assert.True(h.GaveUp);
        h.Update(pushed, Vector2.Zero, true, true, Dt);
        Assert.False(h.GaveUp);
        Assert.True(h.Holding, h.Why);
        TestUtil.Near(pushed.X, h.Anchor.X, 1e-4f);
    }

    [Fact]
    public void ASecondLeanWithNoTwist_StaysInTheFirstOnesBudget()
    {
        // Standing up for over a second while the hold still pushes ends no lean's budget: only a twist's stand does.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var off = Start + new Vector2(0.012f, 0f);
        for (int i = 0; i < 50; i++)
            h.Update(off, Vector2.Zero, true, true, Dt);
        for (float t = 0f; t < 1.5f; t += Dt)
            h.Update(off, Vector2.Zero, false, true, Dt, twistOnly: true);
        Assert.True(h.Holding, h.Why);
        float spent = h.Spent;
        h.Update(off, Vector2.Zero, true, true, Dt);
        Assert.True(h.Spent >= spent, $"spent {h.Spent:0.00} after {spent:0.00}");
    }

    [Fact]
    public void ALeanThatDipsIntoTheTwist_IsStillOneLean()
    {
        // A head swaying over the lean's dead band is one lean: only a second back over the body ends it.
        var h = TwistedStand();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        Assert.True(h.Holding, h.Why);
        for (int i = 0; i < 5000; i++)
        {
            h.Update(
                Start + new Vector2(0.012f, 0f),
                Vector2.Zero,
                true,
                true,
                Dt,
                twistOnly: i % 10 == 9
            );
            if (!h.Holding)
                break;
        }
        Assert.Equal("budget", h.Why);
    }

    [Fact]
    public void ASnapDuringAFullHold_KeepsItsAnchor()
    {
        // Only a faded hold starts over where the body is: a full one keeps pulling back to its anchor.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var off = Start + new Vector2(0.03f, 0f);
        h.Update(off, Vector2.Zero, true, true, Dt);
        h.Update(off, Vector2.Zero, true, true, Dt, lookRate: 2700f);
        Assert.False(h.GaveUp);
        TestUtil.Near(Start.X, h.Anchor.X, 1e-4f);
        TestUtil.Near(Start.Y, h.Anchor.Y, 1e-4f);
    }

    [Fact]
    public void AnEquipSnap_MovesTheAnchorWithTheTeleport()
    {
        // vr.319 (#299): the equip's SnapToAnimation put the lagging arms 0.12 m forward with no velocity; the hold read
        // that as an offset and gave up (b35 t1, t2: hold 0 (offset), spent 8.00).
        var h = new BodyHold();
        for (int i = 0; i < 10; i++)
            h.Update(Start, Vector2.Zero, true, true, Dt);
        Assert.True(h.Holding, h.Why);
        h.Snapped();
        var jumped = Start + new Vector2(0f, 0.12f);
        var a = h.Update(jumped, Vector2.Zero, true, true, Dt);
        Assert.False(h.GaveUp);
        Assert.True(h.Holding, h.Why);
        TestUtil.Near(jumped.X, h.Anchor.X, 1e-4f);
        TestUtil.Near(jumped.Y, h.Anchor.Y, 1e-4f);
        Assert.True(a.Length() < 0.01f, $"push {a}");
    }

    [Fact]
    public void AnEquipSnapReadAStepLate_StillMovesTheAnchor()
    {
        // SnapToAnim writes the parts' transforms after a physics step (CharacterItems.cs:603-623, Bodypart.cs:159); the
        // centre the hold reads may show the jump one step later.
        var h = new BodyHold();
        for (int i = 0; i < 10; i++)
            h.Update(Start, Vector2.Zero, true, true, Dt);
        h.Snapped();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        var jumped = Start + new Vector2(0f, 0.12f);
        h.Update(jumped, Vector2.Zero, true, true, Dt);
        Assert.False(h.GaveUp);
        Assert.True(h.Holding, h.Why);
        TestUtil.Near(jumped.Y, h.Anchor.Y, 1e-4f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEquipSnapsVelocityReset_IsNoKick(bool snapped)
    {
        // SnapToAnim zeroes every part's velocity (Bodypart.cs:164-168): b35 read 19-21 m/s^2 on the grab's trace.
        var h = new BodyHold();
        var v = new Vector2(0f, 0.12f);
        for (int i = 0; i < 10; i++)
            h.Update(Start, v, true, true, Dt);
        Assert.True(h.Holding, h.Why);
        if (snapped)
            h.Snapped();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        if (snapped)
            Assert.True(h.Holding, h.Why);
        else
            Assert.Equal("kick", h.Why);
    }

    [Fact]
    public void AJumpAfterTheSnapsSteps_StillGivesUp()
    {
        // The window is the snap's own: a jump after it is still something real moving the body.
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        h.Snapped();
        for (int i = 0; i < h.SnapSteps; i++)
            h.Update(Start, Vector2.Zero, true, true, Dt);
        h.Update(Start + new Vector2(0f, 0.12f), Vector2.Zero, true, true, Dt);
        Assert.True(h.GaveUp);
        Assert.Equal("offset", h.Why);
    }

    [Fact]
    public void AGiveUpPastMaxOffset_ReadsOffset()
    {
        var h = new BodyHold();
        h.Update(Start, Vector2.Zero, true, true, Dt);
        h.Update(Start + new Vector2(0.15f, 0f), Vector2.Zero, true, true, Dt);
        Assert.True(h.GaveUp);
        Assert.Equal("offset", h.Why);
    }

    [Fact]
    public void ASteadyDrive_PastTheTurnsEpisode_IsNoKick()
    {
        // vr.300: the hold cancelled a 2.8 m/s^2 drive through a snap's
        // episode; when the episode ran out the drive read as a kick, and the next turn started in the cooldown.
        var h = new BodyHold();
        int ticks = (int)MathF.Round((0.6f + h.MaxAfterLean + 0.6f) / Dt);
        int ended = SwingTicks + (int)MathF.Round(h.MaxAfterLean / Dt) + 1;
        var x = Driven(
            h,
            ticks,
            i => i < SwingTicks ? 120f : 0f,
            _ => 2.8f,
            i =>
            {
                Assert.NotEqual("kick", h.Why);
                Assert.NotEqual("cooldown", h.Why);
                if (i >= ended)
                    Assert.Equal("no lean", h.Why);
            }
        );
        var velocity = new Vector2((x[^1] - x[^2]) / Dt, 0f);
        h.Update(Start + new Vector2(x[^1], 0f), velocity, false, true, Dt, lookRate: 120f);
        Assert.True(h.Holding, h.Why);
    }

    [Fact]
    public void ADriveThatStops_IsNoKick()
    {
        // Held, the steady drive reads as the integral's own; stopped, the integral still pushes a while, and that is
        // the drive's end, not a jolt. Neither reads as one, inside the turn's episode or after it.
        var h = new BodyHold();
        int stop = (int)MathF.Round(2.6f / Dt);
        int settled = (int)MathF.Round(1.6f / Dt);
        Driven(
            h,
            (int)MathF.Round(4.5f / Dt),
            i => i < SwingTicks ? 120f : 0f,
            i => i < stop ? 1.8f : 0f,
            i =>
            {
                Assert.NotEqual("kick", h.Why);
                float jolt = h.TakeJolt();
                if (i >= settled)
                    Assert.True(jolt < 0.5f, $"jolt {jolt:0.00} at {i}");
            }
        );

        // After the hold has let go (the episode ends at 3.6 s) the drive acts alone: the integral's last push still
        // explains it, and its stop then reads as no jolt either.
        var late = new BodyHold();
        int lateStop = (int)MathF.Round(4.2f / Dt);
        Driven(
            late,
            lateStop + 25,
            i => i < SwingTicks ? 120f : 0f,
            i => i < lateStop ? 1.8f : 0f,
            i =>
            {
                Assert.NotEqual("kick", late.Why);
                float jolt = late.TakeJolt();
                if (i >= lateStop)
                    Assert.True(
                        !late.Holding && jolt < 0.5f,
                        $"{late.Why}, jolt {jolt:0.00} at {i}"
                    );
            }
        );
    }

    [Fact]
    public void AJoltOnASteadyDrive_StillKicks()
    {
        var h = new BodyHold();
        int at = SwingTicks + (int)MathF.Round(1f / Dt);
        Driven(
            h,
            at + 2,
            i => i < SwingTicks ? 120f : 0f,
            i => i == at ? 2.8f + 9f : 2.8f,
            i => Assert.Equal(i == at + 1 ? "kick" : null, h.Why)
        );
    }

    [Fact]
    public void AWindOnsetOutsideATurn_StillKicks()
    {
        // A lean with nothing to hold: a wind the gate missed steps in past ExternalAccel.
        var h = new BodyHold();
        int onset = (int)MathF.Round(1f / Dt);
        float pos = 0f,
            vel = 0f;
        int kickedAt = -1;
        for (int i = 0; i < onset + 5 && kickedAt < 0; i++)
        {
            var a = h.Update(Start + new Vector2(pos, 0f), new Vector2(vel, 0f), true, true, Dt);
            if (h.Why == "kick")
                kickedAt = i;
            else
                Assert.True(h.Holding, $"{h.Why} at {i}");
            vel += (a.X + (i >= onset ? 3f : 0f)) * Dt;
            pos += vel * Dt;
        }
        Assert.InRange(kickedAt, onset + 1, onset + 2);
    }

    static readonly Vector2 Piece = new(0.05f, 0f);
    static readonly Vector2 Jolt = new(10f * Dt, 0f);

    [Fact]
    public void ALandedPiecesJolt_IsNoKick()
    {
        // A run's pivot piece jolted past SwingKickAccel and switched the hold off as a kick.
        var h = new BodyHold();
        h.Shift(Piece);
        for (int i = 0; i < 5; i++)
            h.Update(Start + Piece, Vector2.Zero, false, true, Dt, lookRate: 200f);
        Assert.True(h.Holding, h.Why);
        h.Update(Start + Piece, Jolt, false, true, Dt, lookRate: 200f);
        Assert.True(h.Holding, h.Why);
        Assert.Null(h.Why);
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(0, false)]
    public void APiecesSettleWindow_RestartsMidHold_AndRunsOut(int after, bool kick)
    {
        var h = new BodyHold();
        for (int i = 0; i < 5; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt, lookRate: 200f);
        h.Shift(Piece);
        for (int i = 0; i < after; i++)
        {
            h.Shift(Vector2.Zero);
            h.Update(Start + Piece, Vector2.Zero, false, true, Dt, lookRate: 200f);
        }
        h.Update(Start + Piece, Jolt, false, true, Dt, lookRate: 200f);
        Assert.Equal(!kick, h.Holding);
        if (kick)
            Assert.Equal("kick", h.Why);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APieceWhileNotHolding_StillRestartsTheWindow(bool shifted)
    {
        var h = new BodyHold();
        for (int i = 0; i < 5; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt);
        Assert.False(h.Holding);
        if (shifted)
            h.Shift(Piece);
        h.Update(Start + Piece, Jolt, false, true, Dt, lookRate: 200f);
        Assert.Equal(shifted, h.Holding);
        if (!shifted)
            Assert.Equal("kick", h.Why);
    }

    /// <summary>A standing body, an arm against a wall at 0.5 s (#378): the bump gives it <paramref name="bump"/> m/s, then the
    /// arm's drive presses on with <paramref name="press"/> m/s^2 after <paramref name="bounce"/> steps off the wall; the game
    /// drags the last step's speed to 0.85, then adds the forces (CharacterMovement.cs:331-332). The contacts tell
    /// <paramref name="told"/> of the push. How far the mass centre went after the bump in <paramref name="seconds"/>, and the
    /// hold; with <paramref name="walk"/> the player walked up to the wall until then.</summary>
    static (float Moved, BodyHold Hold) ArmOnAWall(
        float told,
        bool leaning,
        float lookRate,
        float bump = 0.38f,
        float press = 2f,
        float seconds = 12f,
        int bounce = 0,
        bool walk = false
    )
    {
        const float dt = 1f / 60f;
        var h = new BodyHold();
        var centre = Start;
        var velocity = Vector2.Zero;
        var arms = Vector2.Zero;
        for (int i = 0; i < (int)(seconds / dt); i++)
        {
            var a = h.Update(
                centre,
                velocity,
                leaning,
                !walk || i > 30,
                dt,
                lookRate: i is >= 29 and < 35 ? lookRate : 0f,
                arms: told * arms,
                walking: walk && i <= 30
            );
            arms = new Vector2(
                i < 30 ? 0f
                    : i == 30 ? bump / dt
                    : i <= 30 + bounce ? 0f
                    : press,
                0f
            );
            velocity = 0.85f * velocity + (a + arms) * dt;
            centre += velocity * dt;
        }
        return (Vector2.Distance(centre, Start), h);
    }

    [Theory]
    [InlineData(false, 0f)]
    [InlineData(true, 0f)]
    [InlineData(false, 400f)]
    [InlineData(true, 400f)]
    public void AnArmOnAWall_PushesNoStandingBody(bool leaning, float lookRate)
    {
        // Kiosk and test wall: the bump read as a kick, and the arm pushed the body 0.14-0.27 m in the cooldown; a hold that
        // stayed on ran out of the lean's budget after 5 s.
        var (moved, hold) = ArmOnAWall(1f, leaning, lookRate);
        Assert.InRange(moved, 0f, 0.03f);
        Assert.True(hold.Holding);
        Assert.True(ArmOnAWall(0f, leaning, lookRate).Moved > 0.2f);
    }

    [Theory]
    // The walls' bumps were 0.38 to 0.43 m/s: off the wall for a step, the drag alone reads as 9 times the speed (m/s^2).
    [InlineData(0.38f, 1, 1f)]
    [InlineData(0.43f, 2, 1f)]
    // And contacts that tell less than the push.
    [InlineData(0.43f, 0, 0.75f)]
    public void AnArmThatBouncesOffAWall_IsNoKick(float bump, int bounce, float told)
    {
        // Short of the budget, which what the contacts do not tell still spends.
        var (moved, hold) = ArmOnAWall(told, false, 0f, bump, seconds: 4f, bounce: bounce);
        Assert.InRange(moved, 0f, 0.04f);
        Assert.True(hold.Holding);
    }

    [Fact]
    public void AnArmOnTheWallAWalkEndedAt_PushesNobodyBack()
    {
        // The walk's own closed gate kept the hold away for its cooldown: the arm pushed the body 0.07-0.09 m back.
        var (moved, hold) = ArmOnAWall(1f, false, 0f, bump: 0f, walk: true);
        Assert.InRange(moved, 0f, 0.03f);
        Assert.True(hold.Holding);
    }

    [Theory]
    [InlineData(0.5f, 0f)]
    [InlineData(0.5f, 0.02f)]
    [InlineData(1f, 0.05f)]
    [InlineData(2f, 0.05f)]
    public void AWalkThatCoastsIntoAWall_IsPushedBackByNoArm(float speed, float gap)
    {
        // The gate opens as the input ends, and the body coasts on the game's drag alone, 9 times its speed (m/s^2): read as
        // a kick, that brought the cooldown back before the arm met the wall.
        const float dt = 1f / 60f;
        var h = new BodyHold();
        float at = 0f,
            velocity = speed,
            arms = 0f,
            furthest = 0f;
        for (int i = 0; i < 360; i++)
        {
            bool walk = i < 30;
            var a = h.Update(
                new Vector2(at, 0f),
                new Vector2(velocity, 0f),
                false,
                !walk,
                dt,
                arms: new Vector2(arms, 0f),
                walking: walk
            );
            // The arm's spring stops the body over 0.02 m past the gap, then presses on with 3 m/s^2.
            arms =
                walk || at < gap ? 0f : -MathF.Min(3f + MathF.Max(velocity, 0f) / dt * 0.5f, 60f);
            velocity = walk ? speed : 0.85f * velocity + (a.X + arms) * dt;
            at = walk ? 0f : at + velocity * dt;
            furthest = MathF.Max(furthest, at);
        }
        Assert.True(h.Holding);
        Assert.InRange(furthest - at, 0f, 0.03f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterAnOutsideForceOrAKick_TheCooldownStays_ArmOrNot(bool kick)
    {
        var h = new BodyHold();
        var arms = new Vector2(2f, 0f);
        // A walk, and in its last step the wind or a knockback.
        for (int i = 0; i < 30; i++)
            h.Update(Start, Vector2.Zero, false, false, Dt, arms: arms, walking: true);
        h.Update(Start, new Vector2(0f, kick ? 16f * Dt : 0f), false, kick, Dt, arms: arms);
        for (float t = 2f * Dt; t < h.Cooldown - Dt; t += Dt)
        {
            h.Update(Start, new Vector2(0f, kick ? 16f * Dt : 0f), false, true, Dt, arms: arms);
            Assert.False(h.Holding);
        }
    }

    [Fact]
    public void TheArmGone_TheHoldEndsAsItDid()
    {
        var h = new BodyHold();
        for (int i = 0; i < 60; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt, arms: new Vector2(2f, 0f));
        Assert.True(h.Holding);
        for (int i = 0; i < 200; i++)
            h.Update(Start, Vector2.Zero, false, true, Dt);
        Assert.False(h.Holding);
        Assert.Equal("no lean", h.Why);
    }

    [Theory]
    // A knockback across the arm's push, along it but past it, and against it.
    [InlineData(0f, 16f)]
    [InlineData(16f, 0f)]
    [InlineData(-16f, 0f)]
    public void AShoveWithAnArmOnAWall_StillKicks(float x, float y)
    {
        var h = new BodyHold();
        var arms = new Vector2(2f, 0f);
        for (int i = 0; i < 60; i++)
            h.Update(Start, Vector2.Zero, true, true, Dt, arms: arms);
        Assert.True(h.Holding);
        h.Update(Start, new Vector2(x, y) * Dt, true, true, Dt, arms: arms);
        Assert.False(h.Holding);
        Assert.Equal("kick", h.Why);
    }

    [Fact]
    public void AnArmAtRestOnAWall_IsNoKick()
    {
        // The feet take what the wall gives: nothing moves, and the push alone may not read as a jolt.
        var h = new BodyHold();
        for (int i = 0; i < 120; i++)
            h.Update(Start, Vector2.Zero, true, true, Dt, arms: new Vector2(9f, 0f));
        Assert.True(h.Holding);
    }

    [Fact]
    public void AClosedGate_HoldsNoBodyAgainstItsArm()
    {
        var h = new BodyHold();
        for (int i = 0; i < 60; i++)
            Assert.Equal(
                Vector2.Zero,
                h.Update(Start, Vector2.Zero, true, false, Dt, arms: new Vector2(5f, 0f))
            );
    }
}
