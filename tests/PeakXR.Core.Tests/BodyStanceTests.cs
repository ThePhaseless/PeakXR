namespace PeakXR.Core.Tests;

public class BodyStanceTests
{
    const float Tol = 1e-4f;

    static Vector3 Facing(float yaw)
    {
        var v = YawMath.Rotate(new Vector2(0f, 1f), yaw);
        return new Vector3(v.X, 0f, v.Y);
    }

    /// <summary>What the lean bends for: the debt plus its step back, less what <see cref="BodyStance.LeanSkip"/>
    /// leaves out (rig.camera adds the skip to the view offset the lean ignores).</summary>
    static Vector3 LeanPart(Vector3 debt, Vector3 forward, float back) =>
        debt + forward * back - BodyStance.LeanSkip(debt, forward, back);

    [Fact]
    public void LeanSkip_LevelLook_TheLeanBendsForTheWholeDebt()
    {
        var f = Facing(30f);
        var debt = new Vector3(0.2f, 0f, -0.1f);
        Assert.True(BodyStance.LeanSkip(debt, f, 0f).Length() < Tol);
        Assert.True(Vector3.Distance(debt, LeanPart(debt, f, 0f)) < Tol);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.25f)]
    public void LeanLimit_WhileTheNeckWalks_EasesDownAndBack(float scale)
    {
        // vr.396: with the lean solved onto the eyes, the 0.35 m limit bends about 40 degrees while the head walks away.
        // A held lean bent for 0.3 m when the neck starts walking: it eases down, never snaps. Both limits scale with s.
        float full = 0.35f * scale;
        float walk = BodyStance.WalkLeanLimit * scale;
        float limit = full;
        for (int i = 0; i < 10; i++)
            limit = BodyStance.LeanLimit(limit, full, walk, 0.5f, 0.3f * scale, 0.02f);
        Assert.True(limit < 0.3f * scale && limit > walk, $"jumped to {limit:0.000}");
        for (int i = 0; i < 100; i++)
            limit = BodyStance.LeanLimit(limit, full, walk, 0.5f, 0.3f * scale, 0.02f);
        Assert.Equal(walk, limit);
        for (int i = 0; i < 100; i++)
            limit = BodyStance.LeanLimit(limit, full, walk, 0f, 0.3f * scale, 0.02f);
        Assert.Equal(full, limit);
        // A neck under the walking speed (a lean's own motion, a glance) keeps the whole limit.
        Assert.Equal(full, BodyStance.LeanLimit(full, full, walk, 0.25f, 0.3f * scale, 0.02f));
        // A lower setting stays the limit while walking.
        Assert.Equal(0.04f, BodyStance.LeanLimit(0.04f, 0.04f, walk, 0.5f, 0.04f, 0.02f));
        Assert.Equal(full, BodyStance.LeanLimit(float.NaN, full, walk, 0f, 0f, 0.02f));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(0.75f)]
    public void LeanLimit_AWalkStartingUpright_NeverBendsPastTheWalkLimit(float scale)
    {
        // vr.396 (run 15): the head walked away in the room and the lean took the full 0.35 m (28.6 degrees) before the
        // first push; the cap only eased in after. Walking, the lean may shrink but never grow past what it bends now.
        float full = 0.35f * scale;
        float walk = BodyStance.WalkLeanLimit * scale;
        float limit = full;
        float bent = 0f;
        for (float share = 0f; share < 0.6f; share += 0.01f)
        {
            limit = BodyStance.LeanLimit(limit, full, walk, 0.5f, bent, 1f / 72f);
            bent = MathF.Min(share, limit);
            Assert.True(bent <= walk + 1e-6f, $"share {share:0.00}: bent {bent:0.000}");
        }
        // Stood still again, the lean eases back to the full limit.
        for (int i = 0; i < 200; i++)
            limit = BodyStance.LeanLimit(limit, full, walk, 0f, bent, 1f / 72f);
        Assert.Equal(full, limit);
    }

    const float Band = 0.15f;

    static Vector3 Turned(Vector3 v, float deg)
    {
        var r = YawMath.Rotate(new Vector2(v.X, v.Z), deg);
        return new Vector3(r.X, 0f, r.Y);
    }

    static void Level(Vector3 want, Vector3 got, string why = "")
    {
        Assert.Equal(0f, got.Y);
        Assert.True(Vector3.Distance(want, got) < Tol, $"{why} want {want}, got {got}");
    }

    [Fact]
    public void LeanOffset_ARestedLeftover_BendsNothing()
    {
        // A walk rested on 0.09 m: the rest takes it, the body stands upright inside the band, for as long as it holds.
        var d0 = new Vector3(0.07f, 0f, -0.06f);
        var rest = d0;
        for (int i = 0; i < 900; i++)
        {
            rest = BodyStance.KeepRest(rest, d0);
            Level(
                Vector3.Zero,
                BodyStance.LeanOffset(d0, Vector3.Zero, rest, 0.35f, 1f),
                $"frame {i}"
            );
        }
        Level(d0, rest);
    }

    [Fact]
    public void LeanOffset_LeaningPastTheRest_BendsOnlyTheExcess()
    {
        var f = Facing(30f);
        var rest = f * 0.1f;
        var d0 = f * 0.25f;
        rest = BodyStance.KeepRest(rest, d0);
        Level(f * 0.1f, rest, "the rest");
        Level(f * 0.15f, BodyStance.LeanOffset(d0, Vector3.Zero, rest, 0.35f, 1f));
    }

    [Fact]
    public void LeanOffset_LeaningAgainstTheRest_UsesItUp()
    {
        var f = Facing(-20f);
        var rest = f * 0.1f;
        // The head comes back over the body: the rest shrinks with it, and nothing bends.
        var d0 = f * 0.04f;
        rest = BodyStance.KeepRest(rest, d0);
        Level(d0, rest, "the rest");
        Level(Vector3.Zero, BodyStance.LeanOffset(d0, Vector3.Zero, rest, 0.35f, 1f));
        // Leaning out again, the used-up part bends.
        d0 = f * 0.1f;
        rest = BodyStance.KeepRest(rest, d0);
        Level(f * 0.06f, BodyStance.LeanOffset(d0, Vector3.Zero, rest, 0.35f, 1f));
        // Past the body the other way, none of it is left.
        d0 = -f * 0.05f;
        rest = BodyStance.KeepRest(rest, d0);
        Level(Vector3.Zero, rest, "the rest");
        Level(d0, BodyStance.LeanOffset(d0, Vector3.Zero, rest, 0.35f, 1f));
    }

    [Fact]
    public void KeepRest_OnlyEverShrinks()
    {
        var rng = new Random(169);
        float R() => (float)(rng.NextDouble() * 0.8 - 0.4);
        for (int i = 0; i < 5000; i++)
        {
            var rest = new Vector3(R(), 0f, R());
            var free = new Vector3(R(), R(), R());
            var kept = BodyStance.KeepRest(rest, free);
            Assert.Equal(0f, kept.Y);
            Assert.True(
                kept.Length() <= rest.Length() + 1e-6f,
                $"{rest} on {free}: grew to {kept}"
            );
            var flat = new Vector3(free.X, 0f, free.Z);
            Assert.True(
                kept.Length() <= flat.Length() + 1e-6f,
                $"{rest} on {free}: past it, {kept}"
            );
            Assert.True(Vector3.Dot(kept, flat) >= -1e-6f, $"{rest} on {free}: against it, {kept}");
        }
        Assert.Equal(Vector3.Zero, BodyStance.KeepRest(new Vector3(0.1f, 0f, 0f), Vector3.Zero));
    }

    [Fact]
    public void LeanOffset_TheStepBack_NeverBends()
    {
        // Looking down the body stands back; before, during and after the step back nothing bends, even with the neck
        // model's pitch error moving the debt along the facing, anywhere up to the whole step back.
        var f = Facing(-60f);
        const float back = 0.28f;
        for (float owed = 0f; owed <= back + 1e-4f; owed += back / 4f)
        for (float error = owed - back; error <= owed + 1e-4f; error += back / 8f)
        {
            var d0 = f * (back - owed + error);
            var skip = BodyStance.LeanSkip(d0 - f * back, f, back);
            var offset = BodyStance.LeanOffset(d0, skip, Vector3.Zero, 0.35f, 1f);
            Assert.True(
                offset.Length() < Tol,
                $"owed {owed:0.00} error {error:0.00}: bends {offset}"
            );
        }
    }

    [Fact]
    public void LeanOffset_IsClampedToTheLimit()
    {
        var d0 = new Vector3(0.36f, 0.2f, 0.48f);
        var offset = BodyStance.LeanOffset(d0, Vector3.Zero, Vector3.Zero, 0.35f, 1f);
        Level(new Vector3(0.21f, 0f, 0.28f), offset);
        Level(
            new Vector3(0.105f, 0f, 0.14f),
            BodyStance.LeanOffset(d0, Vector3.Zero, Vector3.Zero, 0.35f, 0.5f)
        );
        Level(
            new Vector3(0.1f, 0f, 0f),
            BodyStance.LeanOffset(new Vector3(0.1f, 0f, 0f), Vector3.Zero, Vector3.Zero, 0.35f, 1f)
        );
    }

    [Theory]
    [InlineData(45f, 0f)]
    [InlineData(-90f, 0.1f)]
    [InlineData(180f, 0.12f)]
    public void LeanOffset_AChordThePivotCouldNotFollow_BendsNothing(float snap, float leftover)
    {
        // A snap with the pivot's gate closed (the stick, a grab): its chord stays on the debt and goes to the rest,
        // with a rested leftover turning round with the body.
        var f = Facing(10f);
        var root = new Vector2(2f, 3f);
        var head = root + new Vector2(f.X, f.Z) * 0.3f;
        var d0 = f * leftover;
        var rest = BodyStance.KeepRest(d0, d0);
        var chord = BodyPivot.RigShift(snap, root, head, new Vector2(d0.X, d0.Z), Band);
        var refused = new Vector3(chord.X, 0f, chord.Y);
        var after = Turned(d0, snap) + refused;
        rest = BodyStance.KeepRest(BodyStance.TurnRest(rest, snap, Band) + refused, after);
        Level(Vector3.Zero, BodyStance.LeanOffset(after, Vector3.Zero, rest, 0.35f, 1f));
        Assert.True(refused.Length() > 0.05f, $"chord {refused}");
    }

    [Theory]
    [InlineData(45f, 0f)]
    [InlineData(-90f, 0.1f)]
    [InlineData(180f, 0.12f)]
    public void LeanOffset_AChordRefusedAStepLater_BendsNothingOnEitherFrame(
        float snap,
        float leftover
    )
    {
        // rig.camera's two frames: on the snap the chord is still pending (subtracted beside the rest, kept out of the
        // rest's projection); on the step after, the refusal books it into the rest.
        var f = Facing(10f);
        var root = new Vector2(2f, 3f);
        var head = root + new Vector2(f.X, f.Z) * 0.3f;
        var d0 = f * leftover;
        var rest = BodyStance.KeepRest(d0, d0);
        var chord = BodyPivot.RigShift(snap, root, head, new Vector2(d0.X, d0.Z), Band);
        var refusing = new Vector3(chord.X, 0f, chord.Y);
        var after = Turned(d0, snap) + refusing;
        rest = BodyStance.KeepRest(BodyStance.TurnRest(rest, snap, Band), after - refusing);
        Level(Vector3.Zero, BodyStance.LeanOffset(after, Vector3.Zero, rest + refusing, 0.35f, 1f));
        rest = BodyStance.KeepRest(rest + refusing, after);
        Level(Vector3.Zero, BodyStance.LeanOffset(after, Vector3.Zero, rest, 0.35f, 1f));
    }

    [Theory]
    [InlineData(0.1f, 30f)]
    [InlineData(0.1f, -90f)]
    [InlineData(0.3f, 90f)]
    [InlineData(0.3f, 180f)]
    [InlineData(0f, 90f)]
    public void Rest_TurnsWithTheKeptPartOnARigTurn(float leftover, float turn)
    {
        // The pivot turns the debt up to the band round with the body (D0 = R(turn)·Dk + (D0 - Dk)); a rest on it turns
        // the same way, so a rested leftover still bends nothing after a snap, and no rest gets none.
        var d0 = Facing(-35f) * leftover;
        var dk = leftover > Band ? d0 * (Band / leftover) : d0;
        var after = Turned(dk, turn) + (d0 - dk);
        var rest = BodyStance.TurnRest(d0, turn, Band);
        Level(after, rest);
        Level(
            Vector3.Zero,
            BodyStance.LeanOffset(after, Vector3.Zero, BodyStance.KeepRest(rest, after), 0.35f, 1f)
        );
        Level(Vector3.Zero, BodyStance.TurnRest(Vector3.Zero, turn, Band));
    }

    [Theory]
    [InlineData(25f, true)]
    [InlineData(72f, true)]
    [InlineData(90f, true)]
    [InlineData(144f, true)]
    [InlineData(25f, false)]
    [InlineData(72f, false)]
    [InlineData(90f, false)]
    [InlineData(144f, false)]
    public void WalkFade_StickStanceAndSettle_FadeOverPointThreeSeconds(float fps, bool stick)
    {
        // The stick, or a stance push or its settle (walking): the lean fades out over 0.3 s, and back in once both stop.
        float dt = 1f / fps;
        float fade = 1f;
        float t = 0f;
        for (; fade > 0f; t += dt)
        {
            float was = fade;
            fade = BodyStance.WalkFade(fade, stick, !stick, dt);
            Assert.True(fade < was && fade >= 0f, $"{t:0.000} s: {was} to {fade}");
        }
        Assert.True(MathF.Abs(t - BodyStance.WalkFadeSeconds) <= dt + 1e-4f, $"out in {t:0.000} s");
        Assert.Equal(0.3f, BodyStance.WalkFadeSeconds);
        Assert.Equal(0f, BodyStance.WalkFade(0f, true, true, dt));
        for (t = 0f; fade < 1f; t += dt)
            fade = BodyStance.WalkFade(fade, false, false, dt);
        Assert.True(
            MathF.Abs(t - BodyStance.WalkFadeSeconds) <= dt + 1e-4f,
            $"back in {t:0.000} s"
        );
        Assert.Equal(1f, BodyStance.WalkFade(1f, false, false, dt));
    }

    [Fact]
    public void LeanSkip_LookingDown_TheBodyNeverBendsForItsStepBack()
    {
        // Before the step (the whole step owed), halfway, and stepped back: no bend at any point.
        var f = Facing(-60f);
        const float back = 0.28f;
        foreach (float owed in new[] { back, back * 0.5f, 0f })
        {
            var part = LeanPart(-f * owed, f, back);
            Assert.True(part.Length() < Tol, $"owed {owed}: bends {part}");
        }
    }

    [Fact]
    public void LeanSkip_LookingDown_KeepsTheRestOfTheDebtForTheLean()
    {
        var f = Facing(0f);
        const float back = 0.28f;
        var side = new Vector3(0.15f, 0f, 0f);
        // Sideways stays the lean's while the step back is still owed.
        var part = LeanPart(side - f * back, f, back);
        Assert.True(Vector3.Distance(side, part) < Tol, $"{part}");
        // A body ahead of its stepped-back place bends toward that place.
        var ahead = LeanPart(f * 0.1f, f, back);
        Assert.True(Vector3.Distance(f * 0.1f, ahead) < Tol, $"{ahead}");
    }

    [Fact]
    public void StepBack_StartsPastTheThresholdAndGrowsWithPitch()
    {
        Assert.Equal(0f, BodyStance.StepBack(0f));
        Assert.Equal(0f, BodyStance.StepBack(BodyStance.StepBackFromPitch));
        Assert.Equal(0f, BodyStance.StepBack(30f));
        float mid = BodyStance.StepBack(-50f);
        Assert.True(mid > 0f && mid < BodyStance.MaxStepBack, $"{mid}");
        // vr.273 looks down 60 degrees: the body stands about 0.28 m back there, at least 0.25 m.
        Assert.True(BodyStance.StepBack(-60f) >= 0.25f, $"{BodyStance.StepBack(-60f)}");
        Assert.True(MathF.Abs(BodyStance.MaxStepBack - BodyStance.StepBack(-85f)) < Tol);
        float last = 0f;
        for (float p = -30f; p >= -85f; p -= 1f)
        {
            float b = BodyStance.StepBack(p);
            Assert.True(b >= last, $"step back shrank at {p}");
            last = b;
        }
    }

    [Fact]
    public void StepBack_LeavesOutTheEyesLead()
    {
        float full = BodyStance.StepBack(-60f);
        Assert.True(MathF.Abs(BodyStance.StepBack(-60f, 0f) - full) < Tol);
        Assert.True(MathF.Abs(BodyStance.StepBack(-60f, 0.1f) - (full - 0.1f)) < Tol);
        // vr.273: the learned eyes (eyes f0.272) put the feet past I12's 0.5 m with the whole 0.278 m step back.
        float learned = BodyStance.StepBack(-60f, 0.272f);
        Assert.True(learned >= 0f && learned <= 0.01f, $"{learned}");
        Assert.Equal(0f, BodyStance.StepBack(-85f, 0.4f));
        Assert.Equal(0f, BodyStance.StepBack(-30f, 0.272f));
        // Eyes behind the mass centre add nothing, and a non-finite term reads as 0.
        Assert.Equal(full, BodyStance.StepBack(-60f, -0.1f));
        Assert.Equal(full, BodyStance.StepBack(-60f, float.NaN));
        foreach (float eye in new[] { 0f, 0.1f, 0.272f })
        {
            float last = 0f;
            for (float p = -30f; p >= -85f; p -= 1f)
            {
                float b = BodyStance.StepBack(p, eye);
                // The feet stand the larger of the two behind the eyes.
                Assert.True(
                    MathF.Abs(eye + b - MathF.Max(eye, BodyStance.StepBack(p))) < Tol,
                    $"eye {eye} pitch {p}: {b}"
                );
                Assert.True(b >= last, $"step back shrank at {p} for eye {eye}");
                last = b;
            }
        }
    }

    // The model neck: 0.09 m back and 0.10 m down from the eyes.
    static readonly Vector3 ModelNeck = BodySlotLayout.NeckFromHead;
    static readonly Vector3 Pivot = new(0.12f, 1.5f, -0.07f);
    static readonly Vector3 BodyEye = new(0.05f, 1.55f, 0.2f);

    /// <summary>D0 for eyes turned by <paramref name="rot"/> about a neck at <see cref="Pivot"/>, the head-local
    /// offset <paramref name="realNeck"/> away, measured with the model neck against a body facing +z.</summary>
    static Vector3 DebtOn(Quaternion rot, Vector3 realNeck) =>
        BodyStance.NeckDebt(
            Pivot - UnityQuat.Rotate(rot, realNeck),
            rot,
            BodyEye,
            Vector3.UnitZ,
            ModelNeck,
            1f
        );

    static void AssertStill(Func<float, Quaternion> rot, float from, float to)
    {
        var d0 = DebtOn(Quaternion.Identity, ModelNeck);
        for (float a = from; a <= to + 0.01f; a += 5f)
        {
            var d = DebtOn(rot(a), ModelNeck);
            Assert.True(Vector3.Distance(d0, d) < Tol, $"{a}: {d} against {d0}");
        }
    }

    [Fact]
    public void Neck_AGlanceOnTheNeck_MovesNoDebt() =>
        AssertStill(yaw => UnityQuat.Euler(0f, yaw, 0f), -80f, 80f);

    [Fact]
    public void Neck_APitchOnTheNeck_MovesNoDebt() =>
        // Up positive, as the look pitch; Unity's x turns down for positive angles.
        AssertStill(pitch => UnityQuat.Euler(-pitch, 0f, 0f), -85f, 40f);

    [Fact]
    public void Neck_ARollOnTheNeck_MovesNoDebt() =>
        AssertStill(roll => UnityQuat.Euler(0f, 0f, roll), -45f, 45f);

    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(90f, 1f)]
    [InlineData(-135f, 0.75f)]
    [InlineData(180f, 1.25f)]
    public void Neck_ALevelHeadFacingTheBody_IsTheEyeDebt(float yaw, float scale)
    {
        var f = Facing(yaw);
        var head = new Vector3(0.3f, 1.62f, -0.4f);
        var eye = new Vector3(-0.1f, 1.5f, 0.15f);
        var d = BodyStance.NeckDebt(head, UnityQuat.Euler(0f, yaw, 0f), eye, f, ModelNeck, scale);
        var eyeDebt = new Vector3(head.X - eye.X, 0f, head.Z - eye.Z);
        Assert.True(Vector3.Distance(eyeDebt, d) < Tol, $"{d} against {eyeDebt}");
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(75f, 0f)]
    [InlineData(-80f, 0f)]
    [InlineData(0f, -60f)]
    [InlineData(40f, -45f)]
    public void Neck_AHeadTurnedOnTheNeck_LeavesTheLeanNothing(float yaw, float pitch)
    {
        // The neck sits on the body's, so nothing is owed.
        const float s = 1.2f;
        var f = Facing(30f);
        var rot = UnityQuat.Euler(-pitch, 30f + yaw, 0f);
        var view =
            BodyStance.BodyNeck(BodyEye, f, ModelNeck, s) - UnityQuat.Rotate(rot, ModelNeck) * s;
        Assert.True(BodyStance.NeckDebt(view, rot, BodyEye, f, ModelNeck, s).Length() < Tol);
    }

    [Fact]
    public void Neck_AHeadOnALowerNeck_MovesTheDebtByTheNecksDifference()
    {
        // A real neck 0.08 m back and 0.15 m down, read through the model's: at -60 the debt moves 0.048 m forward,
        // the error I16 allows for.
        var real = new Vector3(0f, -0.15f, -0.08f);
        var moved = DebtOn(UnityQuat.Euler(60f, 0f, 0f), real) - DebtOn(Quaternion.Identity, real);
        Assert.True(MathF.Abs(moved.Z - 0.048f) <= 0.002f, $"{moved}");
        Assert.True(MathF.Abs(moved.X) < Tol, $"{moved}");
    }

    /// <summary>Where a stance walk at 1 m/s toward a still view 1 m ahead stops: the first frame its debt is
    /// gone. The view follows the body at <paramref name="rate"/> (rig.camera's body follow rate; negative: no lag), up to
    /// rig.camera's 0.1 m.</summary>
    static float WalkStop(bool own, float rate)
    {
        const float dt = 1f / 90f;
        var view = new Vector3(0f, 1.6f, 1f);
        var body = new Vector3(0f, 1.6f, 0f);
        var anchor = body;
        for (int i = 0; i < 400; i++)
        {
            var head = BodyStance.FrameHead(view, anchor - body, Vector3.Zero, own);
            if (
                BodyStance.NeckDebt(head, Quaternion.Identity, body, Vector3.UnitZ, ModelNeck, 1f).Z
                <= 0f
            )
                break;
            body += Vector3.UnitZ * dt;
            anchor = RigMath.Follow(anchor, body, dt, rate, rate, 0.1f);
        }
        return body.Z;
    }

    [Fact]
    public void FrameHead_OwnWalk_StopsWhereItWouldWithNoLag()
    {
        float unlagged = WalkStop(own: true, rate: -1f);
        float lagged = WalkStop(own: true, rate: 5f);
        Assert.True(MathF.Abs(lagged - unlagged) <= 0.02f, $"{lagged} against {unlagged}");
        // Taking the follow lag out of an own walk's head would carry it one lag (0.1 m) past.
        Assert.True(WalkStop(own: false, rate: 5f) - unlagged > 0.05f);
    }

    /// <summary>A stance walk at 0.5 m/s for 60 frames, then still: the largest per-frame change of the debt once the
    /// own motion ends with the follow lag still behind (rate 5), and whether H is back on the whole lag at the end.
    /// Unabsorbed, the view rides the anchor's catch-up. <paramref name="tail"/> false switches H the frame own ends.</summary>
    static (float Step, bool StillOwn) DebtStepAfterWalk(bool tail)
    {
        const float dt = 1f / 90f;
        var view = new Vector3(0f, 1.6f, 1f);
        var body = new Vector3(0f, 1.6f, 0f);
        var anchor = body;
        bool frameOwn = false;
        float prev = 0f,
            step = 0f;
        for (int i = 0; i < 300; i++)
        {
            bool own = i < 60;
            var lag = anchor - body;
            frameOwn = tail ? BodyStance.OwnFrame(own, frameOwn, lag, Vector3.Zero) : own;
            var head = BodyStance.FrameHead(view, lag, Vector3.Zero, frameOwn);
            float d = BodyStance
                .NeckDebt(head, Quaternion.Identity, body, Vector3.UnitZ, ModelNeck, 1f)
                .Z;
            if (i >= 60)
                step = MathF.Max(step, MathF.Abs(d - prev));
            prev = d;
            if (own)
                body += Vector3.UnitZ * (0.5f * dt);
            var next = RigMath.Follow(anchor, body, dt, 5f, 5f, 0.1f);
            if (!own)
                view += next - anchor;
            anchor = next;
        }
        return (step, frameOwn);
    }

    [Fact]
    public void OwnFrame_AWalkEndingWithLag_MovesTheDebtSmoothly()
    {
        var (step, stillOwn) = DebtStepAfterWalk(tail: true);
        Assert.True(step < 0.01f, $"{step}");
        Assert.False(stillOwn);
        // Switching to the whole lag the frame own motion ends jumps H by the lag left (about 0.1 m).
        Assert.True(DebtStepAfterWalk(tail: false).Step > 0.05f);
    }

    [Fact]
    public void FrameHead_APushWithTheSameLag_AddsNoDebt()
    {
        // Outside motion: the view rides the lagging anchor, so H takes the lag out and the debt stays at its start.
        const float dt = 1f / 90f;
        var headOffEye = new Vector3(0f, 0f, 0.1f);
        var body = new Vector3(0f, 1.6f, 0f);
        var anchor = body;
        for (int i = 0; i < 90; i++)
        {
            body += Vector3.UnitX * dt;
            anchor = RigMath.Follow(anchor, body, dt, 5f, 5f, 0.1f);
            var head = BodyStance.FrameHead(
                anchor + headOffEye,
                anchor - body,
                Vector3.Zero,
                false
            );
            var d = BodyStance.NeckDebt(
                head,
                Quaternion.Identity,
                body,
                Vector3.UnitZ,
                ModelNeck,
                1f
            );
            Assert.True(Vector3.Distance(headOffEye, d) < Tol, $"{i}: {d}");
        }
    }
}

public class StanceWalkTests
{
    const float Dt = 1f / 90f;

    /// <summary>Holds <paramref name="debt"/> for <paramref name="seconds"/>; the last request.</summary>
    static Vector2 Hold(StanceWalk w, Vector2 debt, float seconds, float dt = Dt)
    {
        var r = Vector2.Zero;
        for (float t = 0f; t < seconds; t += dt)
            r = w.Update(debt, Vector2.Zero, 0f, canWalk: true, dt);
        return r;
    }

    /// <summary>The frame rates every timed walk case runs at.</summary>
    static readonly float[] Hz = [25f, 33f, 72f, 90f, 144f];

    public static TheoryData<float> Rates => new(Hz);

    public static TheoryData<float, float> StepTimesAtRates => AtRates(0.3f, 0.35f);

    public static TheoryData<float, float> PastStartAtRates => AtRates(0.2f, 0.3f, 0.5f);

    public static TheoryData<float, float> InsideBandAtRates => AtRates(0.05f, 0.1f, 0.14f);

    /// <summary>Each of <paramref name="values"/> at each of <see cref="Hz"/>.</summary>
    static TheoryData<float, float> AtRates(params float[] values)
    {
        var data = new TheoryData<float, float>();
        foreach (float v in values)
        foreach (float hz in Hz)
            data.Add(v, hz);
        return data;
    }

    [Fact]
    public void SmallDebt_StaysPut()
    {
        var w = new StanceWalk();
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(0.04f, 0f), 3f));
        Assert.False(w.Walking);
    }

    [Fact]
    public void HeldDebt_WaitsOutTheDelay_ThenWalks()
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.2f, 0f);
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay - 0.1f));
        Assert.False(w.Walking);
        Assert.NotEqual(Vector2.Zero, Hold(w, debt, 0.2f));
        Assert.True(w.Walking);
    }

    [Fact]
    public void TimeUnderStart_DoesNotCountTowardTheDelay()
    {
        // vr.45: the debt sat inside the band for 4 s, the lean then took it just past and the walk started at once,
        // 0.36 s before the lean's hold began. The delay runs from when the debt is owed.
        var w = new StanceWalk();
        Hold(w, new Vector2(-0.17f, 0f), 0.1f);
        Hold(w, new Vector2(0.14f, 0f), 4f);
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(0.17f, 0f), w.Delay - 0.1f));
        Assert.NotEqual(Vector2.Zero, Hold(w, new Vector2(0.17f, 0f), 0.2f));
    }

    [Fact]
    public void Glance_ReturnsBeforeTheBodyMoves()
    {
        // A look aside and back (the debt swings out to a turned head's 0.2 m and returns within a second): no step,
        // so peers never see the scout shuffle for a glance (#50).
        var w = new StanceWalk();
        for (float t = 0f; t < 1.2f; t += Dt)
        {
            float k = MathF.Sin(MathF.PI * t / 1.2f);
            Assert.Equal(
                Vector2.Zero,
                w.Update(new Vector2(0.2f * k, 0f), Vector2.Zero, 0f, canWalk: true, Dt)
            );
        }
        Assert.Equal(Vector2.Zero, Hold(w, Vector2.Zero, 1f));
        Assert.False(w.Walking);
    }

    [Fact]
    public void MovingDebt_KeepsWaiting()
    {
        // A slow look round: the owed step keeps changing direction, so the body waits for the head to settle.
        var w = new StanceWalk();
        for (float t = 0f; t < 4f; t += Dt)
        {
            var d = YawMath.Rotate(new Vector2(0f, 0.25f), 90f * t);
            Assert.Equal(Vector2.Zero, w.Update(d, Vector2.Zero, 0f, canWalk: true, Dt));
        }
    }

    [Fact]
    public void ADebtPastAtOnce_WalksAtOnce()
    {
        var w = new StanceWalk();
        var far = w.Update(new Vector2(0f, w.AtOnce + 0.5f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.True(w.Walking);
        Assert.True(far.Y > 0f && MathF.Abs(far.X) < 1e-4f, $"{far}");
        // Eased in at the game's rate: full after 1 / InputSlew seconds.
        far = Hold(w, new Vector2(0f, w.AtOnce + 0.5f), 1f / w.InputSlew);
        Assert.True(Vector2.Distance(new Vector2(0f, 1f), far) < 1e-3f, $"{far}");
        // Ramps down as it closes.
        var near = Hold(w, new Vector2(0f, 0.1f), 0.3f);
        Assert.True(MathF.Abs(near.X) < 1e-4f, $"{near}");
        Assert.InRange(near.Y, 0.05f, 0.9f);
    }

    [Fact]
    public void SmallHeldDebt_AsksForEnoughToMoveTheBody()
    {
        // Run 9: a 0.05 m debt asked for 0.1 of the stick, which never moved the standing body, and stalled.
        var w = new StanceWalk();
        var r = Hold(w, new Vector2(w.Start + 0.01f, 0f), w.Delay + 0.1f);
        Assert.True(r.Length() >= w.MinInput - 1e-4f, $"{r.Length():0.00}");
    }

    [Fact]
    public void WalkedBody_ThatIgnoresSmallInput_StillEndsUnderTheView()
    {
        // The standing body does not move for input under the gait's 0.125 snap (CharacterAnimations.cs:189-196): its
        // feet hold it (run 9, 0.08-0.11 of the stick for 1.6 s, no headway).
        var w = new StanceWalk();
        var debt = new Vector2(0.2f, 0f);
        var v = Vector2.Zero;
        for (float t = 0f; t < 4f; t += Dt)
        {
            var request = w.Update(debt, v, 0f, canWalk: true, Dt);
            var drive = request.Length() < 0.15f ? Vector2.Zero : request;
            v += (drive * 1.1f - v) * (1f - MathF.Exp(-Dt / 0.12f));
            debt -= v * Dt;
        }
        Assert.True(debt.Length() < 0.05f, $"left {debt.Length():0.000} m off the view");
        Assert.False(w.Blocked);
        Assert.False(w.Walking);
    }

    [Fact]
    public void Push_HoldsForTheGait_ThenSettlesUntilTheBodyIsStill()
    {
        var w = new StanceWalk();
        w.Update(new Vector2(1f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        // Already under the view, but the gait has not stepped yet: the push holds its request.
        Assert.NotEqual(
            Vector2.Zero,
            w.Update(new Vector2(0.01f, 0f), Vector2.Zero, 0f, canWalk: true, Dt)
        );
        Hold(w, new Vector2(0.01f, 0f), w.MinPush);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        // Settling: the request runs down to nothing, and the body's coast still belongs to the walk until it has
        // been still a while.
        var debt = new Vector2(0.01f, 0f);
        for (float t = 0f; t < 1f / w.InputSlew; t += Dt, debt.X -= 0.1f * Dt)
            w.Update(debt, new Vector2(0.1f, 0f), 0f, canWalk: true, Dt);
        Assert.Equal(Vector2.Zero, w.Update(debt, new Vector2(0.1f, 0f), 0f, canWalk: true, Dt));
        Assert.True(w.Walking);
        Hold(w, debt, w.StillSeconds + Dt);
        Assert.False(w.Walking);
    }

    [Fact]
    public void Push_WouldLandPastTheView_EndsBeforeTheGaitMinimum()
    {
        var w = new StanceWalk();
        w.Update(new Vector2(0.4f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        // 0.1 m to go at 2 m/s: the coast alone carries it more than Stop past.
        Assert.Equal(
            Vector2.Zero,
            w.Update(new Vector2(0.1f, 0f), new Vector2(2f, 0f), 0f, canWalk: true, Dt)
        );
        Assert.Equal(StanceWalkPhase.Settle, w.State);
    }

    [Fact]
    public void HeldDebt_SlidesForPeers()
    {
        // #50: a correction the walk waited out keeps its input out of the character sync, so peers see a slide.
        var w = new StanceWalk();
        Hold(w, new Vector2(0.25f, 0f), w.Delay + 0.1f);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.True(w.Slides);
        Assert.False(w.PushStepped);
    }

    [Fact]
    public void AtOnceDebt_StepsForPeers()
    {
        // A debt the head forced past AtOnce is a real walk in the room: peers see the gait.
        var w = new StanceWalk();
        w.Update(new Vector2(w.AtOnce + 0.1f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.False(w.Slides);
        Assert.True(w.PushStepped);
    }

    [Fact]
    public void HeldDebtPastSlideMax_Steps()
    {
        // A raised lean limit lifts AtOnce, but a held correction past SlideMax still steps.
        var w = new StanceWalk { AtOnce = 0.6f };
        Hold(w, new Vector2(0.45f, 0f), w.Delay + 0.1f);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.False(w.Slides);
        var fresh = new StanceWalk { AtOnce = 0.6f };
        Hold(fresh, new Vector2(0.3f, 0f), fresh.Delay + 0.1f);
        Assert.Equal(StanceWalkPhase.Push, fresh.State);
        Assert.True(fresh.Slides);
    }

    [Fact]
    public void SlidingPush_StepsOnceTheDebtPassesItsBound()
    {
        // One way: the sent bits never flicker within a push.
        var w = new StanceWalk();
        Hold(w, new Vector2(0.25f, 0f), w.Delay + 0.1f);
        Assert.True(w.Slides);
        w.Update(new Vector2(w.SlideBound + 0.05f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.False(w.Slides);
        Hold(w, new Vector2(0.25f, 0f), 0.1f);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.False(w.Slides);
        Assert.True(w.PushStepped);
    }

    [Fact]
    public void SlidingPush_ADebtJumpOnItsEndingFrame_StaysSlid()
    {
        // The switch happens only on a frame that still sends a request.
        var w = new StanceWalk();
        Hold(w, new Vector2(0.25f, 0f), w.Delay + 0.1f);
        Assert.True(w.Slides);
        w.Update(new Vector2(-(w.SlideBound + 0.1f), 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Assert.False(w.PushStepped);
    }

    [Fact]
    public void PushStepped_PersistsUntilTheNextPush()
    {
        // The self-test and the MP window read each push's final value after it ends.
        var w = new StanceWalk();
        w.Update(new Vector2(w.AtOnce + 0.1f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Hold(w, new Vector2(0.01f, 0f), w.MinPush + Dt);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Assert.True(w.PushStepped);
        Assert.False(w.Slides);
    }

    [Fact]
    public void FollowUpPush_DecidesAgain()
    {
        // A stepped first push that springs back short leaves a small follow-up, which slides.
        var w = new StanceWalk();
        var debt = new Vector2(w.AtOnce + 0.1f, 0f);
        w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.True(w.PushStepped);
        PushAndSettle(w, ref debt, back: 0.5f, viewMoves: 0f);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.Equal(2, w.Pushes);
        Assert.InRange(w.PushFrom, w.HoldBand, w.SlideBound);
        Assert.False(w.PushStepped);
        Assert.True(w.Slides);
    }

    [Fact]
    public void Slides_OnlyWhilePushing()
    {
        var idle = new StanceWalk();
        Hold(idle, new Vector2(0.25f, 0f), 0.5f);
        Assert.Equal(StanceWalkPhase.Idle, idle.State);
        Assert.False(idle.Slides);

        var settle = new StanceWalk();
        Hold(settle, new Vector2(0.25f, 0f), settle.Delay + 0.1f);
        settle.Update(new Vector2(-0.2f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Settle, settle.State);
        Assert.False(settle.Slides);

        // The stick takes over: no stance push, so nothing to slide.
        var stick = new StanceWalk();
        Hold(stick, new Vector2(0.25f, 0f), stick.Delay + 0.1f);
        Assert.True(stick.Slides);
        stick.Update(new Vector2(0.25f, 0f), Vector2.Zero, 0f, canWalk: false, Dt);
        Assert.False(stick.Slides);
    }

    [Fact]
    public void CannotWalk_RequestsNothingAndOwnsNoTravel()
    {
        var w = new StanceWalk();
        w.Update(new Vector2(1f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(
            Vector2.Zero,
            w.Update(new Vector2(1f, 0f), Vector2.Zero, 0f, canWalk: false, Dt)
        );
        // Stick walking moves the view with the body: none of that travel is the stance walk's.
        Assert.False(w.Walking);
    }

    [Fact]
    public void BlockedWalk_GivesUpUntilTheDebtChanges()
    {
        var w = new StanceWalk();
        var stuck = new Vector2(0.5f, 0f);
        Hold(w, stuck, w.StallSeconds + 0.1f);
        Assert.True(w.Blocked);
        // The request runs down as the game's input does, then stays at nothing.
        Assert.Equal(Vector2.Zero, Hold(w, stuck, 1f / w.InputSlew + Dt));
        Assert.False(w.Walking);
        // Moving inside the band from where it gave up is still the same debt.
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(0.5f, w.Start - 0.01f), 1f));
        // The head moved on past Start: try again.
        Assert.NotEqual(
            Vector2.Zero,
            w.Update(new Vector2(0.5f, w.Start + 0.01f), Vector2.Zero, 0f, canWalk: true, Dt)
        );
        Assert.False(w.Blocked);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(33f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void WalkedBody_EndsUnderTheView(float hz)
    {
        // A body that walks after its request like the game's driven ragdoll (speed eases toward input x 1.1 m/s
        // with a 0.12 s time constant: movementForce 10 under drag 0.85 a 50 Hz step), its travel paid off the debt.
        float dt = 1f / hz;
        foreach (var start in new[] { new Vector2(0.19f, -0.19f), new Vector2(0f, -0.6f) })
        {
            var w = new StanceWalk();
            var debt = start;
            var v = Vector2.Zero;
            float maxAfter = 0f;
            for (float t = 0f; t < 5f; t += dt)
            {
                var request = w.Update(debt, v, 0f, canWalk: true, dt);
                v += (request * 1.1f - v) * (1f - MathF.Exp(-dt / 0.12f));
                debt -= v * dt;
                if (t > 4f)
                    maxAfter = MathF.Max(maxAfter, debt.Length());
            }
            Assert.True(maxAfter < 0.05f, $"{start}: left {maxAfter:0.000} m off the view");
            Assert.False(w.Walking);
            Assert.False(w.Blocked);
        }
    }

    /// <summary>
    /// Walks <paramref name="d0"/> m off with a game-like body: 2 m/s top speed, 0.12 s time constant, the request
    /// reaching it one update late and eased toward at <paramref name="slew"/> a second (Character.cs:1384,
    /// worldMovementInput_Lerp), <paramref name="hz"/> updates a second. Returns the most it went past the view, the
    /// walks, what is left, whether it gave up or still walks, the pushes, and the least input it asked for.
    /// </summary>
    static (
        float Past,
        int Walks,
        float Left,
        bool Blocked,
        bool Walking,
        int Pushes,
        float Least
    ) WalkBody(float d0, float hz, float slew)
    {
        float dt = 1f / hz;
        var w = new StanceWalk { InputSlew = slew };
        var debt = new Vector2(0f, d0);
        var v = Vector2.Zero;
        var late = Vector2.Zero;
        var eased = Vector2.Zero;
        float past = 0f;
        float least = float.PositiveInfinity;
        int walks = 0;
        bool was = false;
        for (float t = 0f; t < 6f; t += dt)
        {
            var request = w.Update(debt, v, eased.Length(), canWalk: true, dt);
            if (w.Walking && !was)
                walks++;
            was = w.Walking;
            if (request != Vector2.Zero)
                least = MathF.Min(least, request.Length());
            for (int i = 0; i < 10; i++)
            {
                float h = dt / 10f;
                var step = late - eased;
                float most = slew * h;
                eased += step.Length() > most ? step / step.Length() * most : step;
                v += (eased * 2f - v) * (1f - MathF.Exp(-h / 0.12f));
                debt -= v * h;
            }
            late = request;
            past = MathF.Max(past, -debt.Y);
        }
        return (past, walks, debt.Length(), w.Blocked, w.Walking, w.Pushes, least);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(33f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void FastBody_WalksOnce_AndStopsUnderTheView(float hz)
    {
        // cf6aa3e vr.45: the walked body reached about 2 m/s and coasted 0.1-0.16 m past the view after the request
        // stopped, and each overshoot walked again after the delay. Input that reaches the body unslowed. A push holds
        // MinPush for the gait at MinInput or more, so a debt just past the band may end inside it past the view, which
        // a settled walk leaves to the rest.
        var w = new StanceWalk();
        foreach (float d0 in new[] { 0.2f, 0.3f, 0.6f })
        {
            var (past, walks, left, _, walking, _, _) = WalkBody(d0, hz, float.PositiveInfinity);
            Assert.False(walking, $"{d0}: still walking");
            Assert.True(past <= w.Start, $"{d0}: coasted {past:0.000} m past the view");
            Assert.Equal(1, walks);
            Assert.True(left < w.Start, $"{d0}: left {left:0.000} m");
        }
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(33f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void EasedInput_WalksOnce_AndStopsUnderTheView(float hz)
    {
        // The game eases its move input toward the stick at movementTurnSpeed (CharacterMovement.cs:50,
        // Character.cs:1379): 20 a second live, which the driver passes on. A walk stays inside the band past the view,
        // which a settled walk leaves to the rest (a push holds MinPush for the gait).
        var w = new StanceWalk();
        const float slew = 20f;
        foreach (float d0 in new[] { 0.2f, 0.3f, 0.6f, 1f })
        {
            var (past, walks, left, blocked, walking, _, _) = WalkBody(d0, hz, slew);
            string at = $"{slew}/s, {hz} Hz, {d0}";
            Assert.False(walking, $"{at}: still walking");
            Assert.True(past <= w.Start, $"{at}: coasted {past:0.000} m past the view");
            Assert.Equal(1, walks);
            Assert.True(left < w.Start, $"{at}: left {left:0.000} m");
            Assert.False(blocked);
        }
    }

    [Fact]
    public void BodyRunningPastTheDebt_GetsNoInputBack()
    {
        // The body ran 0.05 m past the view and still runs on at 1 m/s: input back would brake it on the spot for peers.
        var w = new StanceWalk();
        w.Update(new Vector2(0f, 0.5f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(
            Vector2.Zero,
            w.Update(new Vector2(0f, -0.05f), new Vector2(0f, 1f), 0f, canWalk: true, Dt)
        );
        // Moving across the walk is not running against it.
        var across = new StanceWalk();
        across.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.True(
            across.Update(new Vector2(0.3f, 0f), new Vector2(0f, 1f), 0f, canWalk: true, Dt).X > 0f
        );
    }

    /// <summary>The body overshot to <paramref name="debt"/> and has stopped: once still the walk pushes back and keeps
    /// pushing, without giving up, while the body is walked back toward the view.</summary>
    static bool WalksBack(StanceWalk w, Vector2 debt)
    {
        var r = Hold(w, debt, w.StillSeconds + 2f * Dt);
        if (!(r.X < 0f) || w.Blocked)
            return false;
        for (float t = 0f; t < w.MinPush; t += Dt)
        {
            r = w.Update(debt, new Vector2(-0.05f, 0f), 0f, canWalk: true, Dt);
            if (!(r.X < 0f) || w.Blocked)
                return false;
            debt.X += 0.05f * Dt;
        }
        return true;
    }

    [Fact]
    public void OvershotWalk_WalksBack_WithoutGivingUp()
    {
        // The body coasted 0.2 m past the view over 1 s (its travel, so the view stood still), then stopped: the same
        // walk walks it back, its headway counted from where it turned, not from the closest the overshoot came.
        var w = new StanceWalk();
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        w.Update(Vector2.Zero, new Vector2(1f, 0f), 0f, canWalk: true, Dt);
        Overshoot(w);
        Assert.True(WalksBack(w, new Vector2(-0.2f, 0f)), "no walk back once still");
    }

    /// <summary>The body coasts on 0.2 m past the view over 1 s at 0.2 m/s, the view still.</summary>
    static void Overshoot(StanceWalk w)
    {
        for (float t = Dt; t <= 1f + 1e-4f; t += Dt)
            w.Update(new Vector2(-0.2f * t, 0f), new Vector2(0.2f, 0f), 0f, canWalk: true, Dt);
    }

    [Fact]
    public void RigTurnedAroundMidWalk_KeepsWalking_AndStillWalksBackOnce()
    {
        // The walk is fed in the world frame (level), so a 180-degree snap or smooth turn of the tracking space mid-walk
        // changes none of its inputs. Fed in tracking space, the turn flipped the debt against the walk's heading: it
        // read as an overshoot, stopped asking and used up its one walk back, so the real overshoot later stalled.
        // (Verified red by negating the debt and velocity after the turn, as the tracking-space feed did.)
        var w = new StanceWalk();
        var debt = new Vector2(0.6f, 0f);
        for (float t = 0f; t < 2f && debt.X > 0.3f; t += Dt)
        {
            var request = w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt);
            debt.X -= request.X * Dt;
        }
        // The rig turns 180 degrees here: the world-frame inputs carry on unchanged.
        var turned = w.Update(debt, new Vector2(1f, 0f), 0f, canWalk: true, Dt);
        Assert.True(turned.X > 0f, "walk stopped at the turn");
        // Then the body coasts 0.2 m past the view for 1 s and is walked back slowly, as in OvershotWalk_WalksBack.
        w.Update(Vector2.Zero, new Vector2(1f, 0f), 0f, canWalk: true, Dt);
        Overshoot(w);
        Assert.True(WalksBack(w, new Vector2(-0.2f, 0f)), "no walk back once still");
    }

    [Fact]
    public void WalkThatKeepsOvershooting_GivesUp()
    {
        // A body that keeps swinging past the view (a coast the walk misjudges) stops being pushed instead of
        // shuffling back and forth for peers: the walk gives up or ends, and no new one starts on the swing.
        var w = new StanceWalk();
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        int pushes = 1;
        var was = w.State;
        for (float t = 0f; t < 15f; t += Dt)
        {
            float x = 0.06f * MathF.Cos(MathF.PI * 2f * t / 1.2f);
            float vx = 0.06f * MathF.PI * 2f / 1.2f * MathF.Sin(MathF.PI * 2f * t / 1.2f);
            w.Update(new Vector2(x, 0f), new Vector2(vx, 0f), 0f, canWalk: true, Dt);
            if (w.State == StanceWalkPhase.Push && was != StanceWalkPhase.Push)
                pushes++;
            was = w.State;
        }
        Assert.False(w.Walking);
        Assert.True(pushes <= 2, $"{pushes} pushes");
    }

    /// <summary>
    /// Walks <paramref name="d0"/> m off with the game-like body of <see cref="WalkBody"/> standing on planted feet.
    /// The gait reads the raw request damped over 0.125 s and snapped to 0 under 0.125 (CharacterAnimations.cs:185-196);
    /// the force reads the eased input (Character.cs:1384). The feet follow the body while that gait input has been over
    /// 0.15 for <paramref name="stepTime"/>, and otherwise stay planted and pull the body back over them at 1.5 m/s per
    /// metre (run 11, vr.301 t994.4-995.3: 0.11 m off came back at 0.1 m/s, falling). A request cut to 0 stops the gait
    /// while the eased force still carries the body on, so it springs back by what it coasted (run 11: about 0.1 m
    /// after a push; a follow-up push of 0.1 m is nearly all coast and springs back whole). Returns the walks, what is
    /// left, whether it gave up, the most the request switched on in one second, the pushes, and whether it still walks
    /// at the end. The step time and that 0.2 of the stick steps the feet are assumptions (#10).
    /// </summary>
    static (
        int Walks,
        float Left,
        bool Blocked,
        int MostOnsInASecond,
        int Pushes,
        bool Walking
    ) WalkPlanted(float d0, float hz, float stepTime = 0.25f)
    {
        float dt = 1f / hz;
        var w = new StanceWalk();
        var head = new Vector2(0f, d0);
        var p = Vector2.Zero;
        var feet = Vector2.Zero;
        var v = Vector2.Zero;
        var late = Vector2.Zero;
        var eased = Vector2.Zero;
        float pushed = 0f;
        float gait = 0f;
        int walks = 0;
        bool was = false;
        bool on = false;
        var ons = new System.Collections.Generic.List<float>();
        int most = 0;
        for (float t = 0f; t < 8f; t += dt)
        {
            var request = w.Update(head - p, v, eased.Length(), canWalk: true, dt);
            if (w.Walking && !was)
                walks++;
            was = w.Walking;
            bool now = request != Vector2.Zero;
            if (now && !on)
            {
                ons.Add(t);
                ons.RemoveAll(x => x < t - 1f);
                most = Math.Max(most, ons.Count);
            }
            on = now;
            for (int i = 0; i < 10; i++)
            {
                float h = dt / 10f;
                gait += (late.Length() - gait) * (1f - MathF.Exp(-h / 0.125f));
                if (gait < 0.125f && late.Length() < 0.125f)
                    gait = 0f;
                pushed = gait > 0.15f ? pushed + h : 0f;
                bool stepping = pushed >= stepTime;
                if (stepping)
                    feet = p;
                var step = late - eased;
                float max = 2f * h;
                eased += step.Length() > max ? step / step.Length() * max : step;
                var target = eased * 2f + (stepping ? Vector2.Zero : (feet - p) * 1.5f);
                v += (target - v) * (1f - MathF.Exp(-h / 0.12f));
                p += v * h;
            }
            late = request;
        }
        return (walks, (head - p).Length(), w.Blocked, most, w.Pushes, w.Walking);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(33f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void BodyOnPlantedFeet_IsWalkedUnderTheView_InOneWalkOfSteadyPushes(float hz)
    {
        // Run 10: the request ended after a frame or two and then flipped on and off every frame, the gait never
        // stepped, and the body sprang back; the walk had ended, so the next one waited another delay (vr.45b +180:
        // 0.259 m still owed at the settle's end).
        // Run 11: a walk's first push from a 0.15-0.38 m debt kept 0.04-0.45 m, but sprang back about 0.1 m, and the
        // pushes after it on the 0.07-0.2 m left mostly sprang back whole. Eased pushes: legs and body stop together,
        // and the walk closes within HoldBand in one push or two (I3).
        var w = new StanceWalk();
        foreach (float d0 in new[] { 0.2f, 0.26f, 0.6f })
        {
            var (walks, left, blocked, ons, pushes, walking) = WalkPlanted(d0, hz);
            // Closed within HoldBand, or out of the walk's two pushes: a rest inside Start, exhausted past it (I3).
            Assert.True(
                left <= w.HoldBand || (pushes == 2 && (left <= w.Start) != blocked),
                $"{hz} Hz, {d0}: left {left:0.000} m after {pushes} pushes"
            );
            Assert.Equal(1, walks);
            Assert.True(pushes <= 2, $"{hz} Hz, {d0}: {pushes} pushes");
            Assert.True(
                ons <= 2,
                $"{hz} Hz, {d0}: the request switched on {ons} times in a second"
            );
            Assert.False(walking, $"{hz} Hz, {d0}: still walking");
        }
    }

    [Theory]
    [MemberData(nameof(StepTimesAtRates))]
    public void SlowerGait_StillWalksUnderTheView_OrGivesUpQuietly(float stepTime, float hz)
    {
        // The feet's step time is a guess (WalkPlanted). A gait slower than MinPush springs every push back; the walk
        // must then end, not twitch on for peers, and never stop in the middle of a walk.
        var w = new StanceWalk();
        foreach (float d0 in new[] { 0.2f, 0.26f, 0.6f })
        {
            var (_, left, blocked, ons, pushes, walking) = WalkPlanted(d0, hz, stepTime);
            Assert.False(walking, $"{stepTime} s, {hz} Hz, {d0}: still walking");
            Assert.True(ons <= 2, $"{stepTime} s, {hz} Hz, {d0}: {ons} pushes in a second");
            Assert.True(pushes <= 2, $"{stepTime} s, {hz} Hz, {d0}: {pushes} pushes");
            Assert.True(
                blocked || left <= w.Start,
                $"{stepTime} s, {hz} Hz, {d0}: left {left:0.000} m"
            );
        }
    }

    [Fact]
    public void NoisyBodySpeed_StillEndsTheWalk()
    {
        // Run 10 t289.4-291.1: the whole-body speed swung 0.06-0.26 m/s with the debt under the stop distance, and the
        // walk never ended (vr.45: a walk "already running" at a lean's start; vr.302: the setup's walk through the glance).
        var w = new StanceWalk();
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        float sign = 1f;
        for (float t = 0f; t < 3f; t += Dt, sign = -sign)
            w.Update(new Vector2(0.01f, 0f), new Vector2(0.2f * sign, 0f), 0f, canWalk: true, Dt);
        Assert.False(w.Walking);
        Assert.False(w.Blocked);
    }

    [Fact]
    public void CoastingBody_EndsTheRequestEarly_AndTheWalkOnceStill()
    {
        var w = new StanceWalk();
        // 0.15 m to go at 2 m/s: the coast alone carries it more than HoldBand past.
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(
            Vector2.Zero,
            w.Update(new Vector2(0.15f, 0f), new Vector2(2f, 0f), 0f, canWalk: true, Dt)
        );
        // Stopped short, past the band: once still, the same walk pushes again, with no new delay.
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(0.17f, 0f), w.StillSeconds - 2f * Dt));
        Assert.NotEqual(Vector2.Zero, Hold(w, new Vector2(0.17f, 0f), 3f * Dt));
        Assert.Equal(2, w.Pushes);
    }

    [Fact]
    public void ALeftoverInsideTheBand_IsTheRest_UntilTheDebtMoves()
    {
        // Follow-up pushes on 0.07-0.2 m mostly sprang back whole. What a settled walk leaves within HoldBand
        // stays with the lean, and a body creeping back over its feet afterwards starts no new walk while the debt
        // stays in the band.
        var rest = new Vector2(0.04f, 0f);
        var w = Settling(rest);
        Hold(w, rest, w.SettleMax + Dt);
        Assert.False(w.Walking);
        Assert.True(w.Rested);
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(0.14f, 0f), w.Delay + 1f));
        Assert.True(w.Rested);
        // Past the band the body is owed, rest or not (#425: under Start from the rest this debt stood for good): a
        // walk after its delay.
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(0.18f, 0f), w.Delay - 0.1f));
        Assert.NotEqual(Vector2.Zero, Hold(w, new Vector2(0.18f, 0f), 0.2f));
        Assert.False(w.Rested);
    }

    [Fact]
    public void ARestedLeftover_StaysRested_ThroughAMomentTheBodyCannotWalk()
    {
        // A push, the stick touched or a mantle stops the walk for a moment: the leftover is still the lean's.
        var rest = new Vector2(0.04f, 0f);
        var w = Settling(rest);
        Hold(w, rest, w.SettleMax + Dt);
        Assert.True(w.Rested);
        w.Update(rest, Vector2.Zero, 0f, canWalk: false, Dt);
        Assert.True(w.Rested);
        // In the warning's stretch for a fresh debt (0.01 m to the step); from the rest it is 0.05 m to it.
        var lean = new Vector2(0.14f, 0f);
        Assert.Equal(Vector2.Zero, Hold(w, lean, w.Delay + 1f));
        Assert.True(w.Holds(lean));
        TestUtil.Near(w.Start - 0.1f, w.ToStep, 1e-5f);
    }

    [Fact]
    public void ARestedLeftoverWhoseDebtMoves_WaitsAFreshDelay()
    {
        // Run 20, vr.273 t231.07: the look was coming back up, the debt left the spot it rested on while the older held
        // spot still read as held, and a push fired at once on a moving debt and ended 0.09 s later.
        // The push ends at 0.03 m, and the body springs back to rest at 0.045 m, within HoldBand.
        var w = Settling(new Vector2(0.03f, 0f));
        Hold(w, new Vector2(0.045f, 0f), w.SettleMax + Dt);
        Assert.True(w.Rested);
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(0.045f, 0f), 1f));
        // Past Start from the rested spot: a new debt, which waits its own delay.
        var moved = new Vector2(0.045f, w.Start + 0.01f);
        Assert.Equal(Vector2.Zero, Hold(w, moved, w.Delay - 0.1f));
        Assert.NotEqual(Vector2.Zero, Hold(w, moved, 0.2f));
    }

    /// <summary>Seconds to the first request on a debt from 0.15 m growing at <paramref name="rate"/> (m/s) with the body
    /// moving at <paramref name="velocity"/>; NaN if none comes in <paramref name="seconds"/>.</summary>
    static float FirstRequest(float rate, Vector2 velocity, float seconds)
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.15f, 0f);
        for (float t = 0f; t < seconds; t += Dt)
        {
            if (w.Update(debt, velocity, 0f, canWalk: true, Dt) != Vector2.Zero)
                return t;
            debt.X += rate * Dt;
        }
        return float.NaN;
    }

    [Fact]
    public void ACreepingDebt_UnderAStillHead_WalksAtTheDelay()
    {
        // Run 23: a creep moved the debt 0.05 m in just under the delay, the hold-still test kept resetting and all three
        // runaways walked only at AtOnce. The body's own travel leaves the view still.
        float at = FirstRequest(0.05f, new Vector2(-0.05f, 0f), 3f);
        Assert.True(at is >= 1.4f and <= 1.6f, $"first request at {at:0.00} s");
    }

    [Fact]
    public void ABodyCarryingTheView_IsNotHeld()
    {
        float at = FirstRequest(0f, new Vector2(0.1f, 0f), 3f);
        Assert.True(float.IsNaN(at), $"first request at {at:0.00} s");
    }

    [Fact]
    public void ADebtMovingWithNoBodyTravel_KeepsWaiting()
    {
        float at = FirstRequest(0.05f, Vector2.Zero, 3f);
        Assert.True(float.IsNaN(at), $"first request at {at:0.00} s");
    }

    [Fact]
    public void Heading_IsAlongThePush()
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        for (float t = 0f; t < w.Delay + 3f * Dt; t += Dt)
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        TestUtil.Near(1f, w.Heading.X, 1e-5f);
        TestUtil.Near(0f, w.Heading.Y, 1e-5f);
    }

    [Fact]
    public void ATurnBeforeTheWalk_LeavesTheFeetLeadWhole()
    {
        // Run 20, vr.300: a stand read before the turn, in world axes, said the feet were 0.15 m ahead when the push
        // began; the lead stayed clamped to 0, pushes stopped on the debt and sprang straight back, on the same debt.
        static float PushAfter(Vector2 creep)
        {
            var w = new StanceWalk();
            var debt = new Vector2(0.3f, 0f);
            var stand = new Vector2(0f, -0.04f);
            for (int i = 0; i < 30; i++)
                w.Update(Vector2.Zero, Vector2.Zero, 0f, canWalk: true, Dt, stand);
            // The turn: the debt arrives and the feet read differently, the body creeping too fast to count as still.
            for (float t = 0f; t < w.Delay + 3f * Dt; t += Dt)
            {
                w.Update(debt, new Vector2(0.1f, 0f), 0f, canWalk: true, Dt, stand + creep);
                debt.X -= 0.1f * Dt;
            }
            Assert.Equal(StanceWalkPhase.Push, w.State);
            float travel = 0f;
            for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
            {
                // The gait steps them: they trail 0.12 m at most.
                var feet = stand + creep - new Vector2(MathF.Min(travel, 0.12f), 0f);
                w.Update(debt, new Vector2(0.5f, 0f), 0f, canWalk: true, Dt, feet);
                debt.X -= 0.5f * Dt;
                travel += 0.5f * Dt;
            }
            return debt.X;
        }
        Assert.Equal(PushAfter(Vector2.Zero), PushAfter(new Vector2(0.15f, 0f)), 3);
    }

    /// <summary>Feet at rest under the hip, 0.07 m behind the mass centre along the body's heading (root-hip, run 21).</summary>
    static Vector2 RestFeet(float yaw) => YawMath.Rotate(new Vector2(0f, -0.07f), yaw);

    /// <summary>A walk that stood at yaw 0 and has turned to <paramref name="yaw"/> on those feet, its debt now past
    /// AtOnce along +z, so it pushes at once.</summary>
    static StanceWalk TurnedAndPushing(float yaw, Vector2 feet, bool stepped = false)
    {
        var w = new StanceWalk();
        w.Update(Vector2.Zero, Vector2.Zero, 0f, canWalk: true, Dt, RestFeet(0f), 0f);
        if (stepped)
            w.Update(Vector2.Zero, Vector2.Zero, 0f, canWalk: false, Dt, feet, yaw);
        w.Update(Vector2.Zero, Vector2.Zero, 0f, canWalk: true, Dt, feet, yaw);
        w.Update(new Vector2(0f, 0.36f), Vector2.Zero, 0f, canWalk: true, Dt, feet, yaw);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        return w;
    }

    [Fact]
    public void AFullTurnOnPlantedFeet_ReadsTheFeetsTrailAtTheFirstPush()
    {
        // Run 21, vr.300: after a smooth 180 the feet still stood for the old heading, read 0 at every push and -0.12 m
        // after every settle: 0.351 -> 0.187 -> 0.188 m, blocked at 0.181 m.
        var w = TurnedAndPushing(180f, RestFeet(0f));
        TestUtil.Near(0.14f, w.FeetBehind, 1e-3f);
    }

    [Fact]
    public void NoTurn_ReadsNoTrail_AtAnyHeading()
    {
        foreach (float yaw in new[] { 0f, 37f, -120f })
        {
            var w = new StanceWalk();
            w.Update(Vector2.Zero, Vector2.Zero, 0f, canWalk: true, Dt, RestFeet(yaw), yaw);
            w.Update(
                new Vector2(0f, 0.36f),
                Vector2.Zero,
                0f,
                canWalk: true,
                Dt,
                RestFeet(yaw),
                yaw
            );
            TestUtil.Near(0f, w.FeetBehind, 1e-4f);
        }
    }

    [Fact]
    public void ABodyThatCouldNotBeWalkedThroughTheTurn_HasNewFeet()
    {
        // The stick walked it there, or it landed there: the feet stand for this heading.
        var w = TurnedAndPushing(180f, RestFeet(180f), stepped: true);
        TestUtil.Near(0f, w.FeetBehind, 1e-4f);
    }

    [Fact]
    public void TheGaitsInput_StepsTheFeetToTheHeading()
    {
        var w = new StanceWalk();
        w.Update(Vector2.Zero, Vector2.Zero, 0f, canWalk: true, Dt, RestFeet(0f), 0f);
        w.Update(
            Vector2.Zero,
            Vector2.Zero,
            w.GaitInput + 0.1f,
            canWalk: true,
            Dt,
            RestFeet(90f),
            90f
        );
        w.Update(new Vector2(0f, 0.36f), Vector2.Zero, 0f, canWalk: true, Dt, RestFeet(90f), 90f);
        TestUtil.Near(0f, w.FeetBehind, 1e-4f);
    }

    [Fact]
    public void AfterATurn_ThePushWalksOnPastWhereTheStaleReadStopped()
    {
        // The feet step along under the body, keeping their offset: the turn's stale read alone holds the push on.
        static (float Debt, float Seconds) Push(float turnedFrom)
        {
            var w = new StanceWalk();
            var feet = RestFeet(turnedFrom);
            w.Update(Vector2.Zero, Vector2.Zero, 0f, canWalk: true, Dt, feet, turnedFrom);
            w.Update(Vector2.Zero, Vector2.Zero, 0f, canWalk: true, Dt, feet, 180f);
            var debt = new Vector2(0f, 0.36f);
            for (int i = 0; i < 500; i++)
            {
                w.Update(debt, new Vector2(0f, 1.2f), 0f, canWalk: true, Dt, feet, 180f);
                if (i > 0 && w.State != StanceWalkPhase.Push)
                    break;
                debt.Y -= 1.2f * Dt;
            }
            return (debt.Y, w.PushSeconds);
        }
        var turned = Push(0f);
        var straight = Push(180f);
        Assert.True(
            turned.Seconds > straight.Seconds + 0.05f,
            $"{turned.Seconds:0.00} s against {straight.Seconds:0.00} s"
        );
        Assert.True(
            turned.Debt < straight.Debt - 0.08f,
            $"{turned.Debt:0.000} m against {straight.Debt:0.000} m"
        );
    }

    [Fact]
    public void AFollowUpPush_ReadsTheFeetItJustSettledOn()
    {
        // However wrong the first read, a settled body stands over its feet: that is the zero, or the same debt loops.
        var w = new StanceWalk();
        var stand = new Vector2(0f, -0.07f);
        var debt = new Vector2(0f, 0.36f);
        w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt, stand);
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            w.Update(debt, new Vector2(0f, 1.2f), 0f, canWalk: true, Dt, stand);
            debt.Y -= 1.2f * Dt;
        }
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        // The body springs back over its feet, the debt with it, and rests 0.12 m off where the walk read its stand.
        var back = new Vector2(0f, -0.8f);
        for (float t = 0f; t < 0.15f; t += Dt)
        {
            w.Update(debt, back, 0f, canWalk: true, Dt, stand);
            debt -= back * Dt;
        }
        var settled = stand + new Vector2(0f, 0.12f);
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Settle; i++)
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt, settled);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.Equal(2, w.Pushes);
        TestUtil.Near(0f, w.FeetBehind, 1e-4f);
    }

    /// <summary>The walk's push ends (the body walks along +x at 0.5 m/s, paying the debt), then the body springs
    /// <paramref name="back"/> of its travel back over 0.3 s while the view moves <paramref name="viewMoves"/> m along
    /// +x, then stands still until the settle is judged.</summary>
    static void PushAndSettle(
        StanceWalk w,
        ref Vector2 debt,
        float back,
        float viewMoves,
        float dt = Dt
    )
    {
        float travel = 0f;
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            w.Update(debt, new Vector2(0.5f, 0f), 0f, canWalk: true, dt);
            debt.X -= 0.5f * dt;
            travel += 0.5f * dt;
        }
        int n = (int)(0.3f / dt);
        for (int i = 0; i < n && w.State == StanceWalkPhase.Settle; i++)
        {
            w.Update(debt, new Vector2(-back * travel / 0.3f, 0f), 0f, canWalk: true, dt);
            debt.X += (back * travel + viewMoves) / n;
        }
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Settle; i++)
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, dt);
    }

    /// <summary>Holds the debt with the feet still under the body, then pushes the body along +x at 0.5 m/s, its
    /// feet planted (<paramref name="planted"/>) or stepping along under it; the debt when the push ends.</summary>
    static float PushOnFeet(bool planted, bool seen)
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        var stand = new Vector2(0f, -0.04f);
        for (float t = 0f; t < w.Delay + 3f * Dt; t += Dt)
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt, seen ? stand : default);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        float travel = 0f;
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            var feet = stand - (planted ? new Vector2(travel, 0f) : Vector2.Zero);
            w.Update(debt, new Vector2(0.5f, 0f), 0f, canWalk: true, Dt, seen ? feet : default);
            debt.X -= 0.5f * Dt;
            travel += 0.5f * Dt;
        }
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        return debt.X;
    }

    [Fact]
    public void FeetLeftBehind_ThePushWalksOnPastTheView_ByAtMostFeetLead()
    {
        // Run 15: follow-up and backward pushes closed to 0.04-0.07 m and sprang back 0.12-0.25 m, each time to the same
        // spot (vr.273: the body back at -373.27, -373.23, -373.23 after three pushes): the feet, which never stepped,
        // and the body settles over them. Walking on while they trail gives the gait time to step them.
        var w = new StanceWalk();
        float coast = 0.5f * (w.CoastSeconds + Dt);
        float stepping = PushOnFeet(planted: false, seen: true);
        Assert.True(stepping > coast - w.Stop - 0.01f, $"feet stepping: ended at {stepping:0.000}");
        Assert.Equal(stepping, PushOnFeet(planted: false, seen: false), 3);
        float behind = PushOnFeet(planted: true, seen: true);
        Assert.True(behind < 0f, $"feet behind: ended at {behind:0.000}, before the view");
        Assert.True(behind > coast - w.FeetLead - 0.01f, $"feet behind: ran on to {behind:0.000}");
    }

    /// <summary>A first push that coasts past the view, then springs <paramref name="springBack"/> m back and rests 0.25 m
    /// past it; then the follow-up push over feet it leaves behind. The debt when that push ends, along the first push:
    /// negative is short of the view, positive past it.</summary>
    static float FollowUpEnd(float springBack)
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        var stand = new Vector2(0f, -0.04f);
        var ahead = new Vector2(0.5f, 0f);
        for (float t = 0f; t < w.Delay + 3f * Dt; t += Dt)
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt, stand);
        while (w.State == StanceWalkPhase.Push || debt.X > -0.25f - springBack)
        {
            w.Update(debt, ahead, 0f, canWalk: true, Dt, stand);
            debt.X -= 0.5f * Dt;
        }
        for (float back = 0f; back < springBack; back += 0.5f * Dt)
        {
            w.Update(debt, -ahead, 0f, canWalk: true, Dt, stand);
            debt.X += 0.5f * Dt;
        }
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Settle; i++)
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt, stand);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.Equal(2, w.Pushes);
        float travel = 0f;
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            w.Update(debt, -ahead, 0f, canWalk: true, Dt, stand + new Vector2(travel, 0f));
            debt.X += 0.5f * Dt;
            travel += 0.5f * Dt;
        }
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        return debt.X;
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.012f)]
    public void AFollowUp_AfterASettleThatKeptItsPlace_HasNoFeetLead(float springBack)
    {
        // vr.45: five pushes over 9 s, swinging about +-0.17 m, each settle just past 0.15 m with 0.000-0.008 m of
        // spring-back and feet-behind 0.21-0.29 m. Those feet pulled nothing back, so walking on for them overshot again.
        float end = FollowUpEnd(springBack);
        Assert.True(end < 0f, $"ended {end:0.000} m past the view, want short of it by the coast");
    }

    [Theory]
    [InlineData(0.03f)]
    [InlineData(0.08f)]
    public void AFollowUp_AfterASpringBack_KeepsTheFeetLead(float springBack)
    {
        float end = FollowUpEnd(springBack);
        Assert.True(end > 0f, $"ended {-end:0.000} m short of the view, want past it by the lead");
    }

    [Fact]
    public void BodyThatSpringsBack_WhileTheHeadDrifts_GivesUp()
    {
        // Every push springs all the way back, while the head drifts 0.035 m toward the body each time: the debt
        // shrinks, so judged by the debt the walk shuffled on for peers. Judged by the body's own headway it gives up.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: -0.035f);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: -0.035f);
        Assert.True(w.Blocked);
        Assert.False(w.Walking);
    }

    [Fact]
    public void HeadThatMovesOn_DuringASettle_IsPushedAfter_OnceItHolds()
    {
        // The maintainer's decision on #123: the body stays under the player, so the settle waits for the head to hold
        // and pushes after it, with no fresh delay. Never while the head still moves.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            w.Update(debt, new Vector2(0.5f, 0f), 0f, canWalk: true, Dt);
            debt.X -= 0.5f * Dt;
        }
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        // The head steps 0.2 m aside, the body still.
        for (float t = 0f; t < 0.2f; t += Dt)
        {
            debt.Y += 0.2f * Dt / 0.2f;
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt);
            Assert.Equal(StanceWalkPhase.Settle, w.State);
        }
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.StillSeconds - 0.1f));
        Assert.NotEqual(Vector2.Zero, Hold(w, debt, 0.1f + 3f * Dt));
        Assert.Equal(2, w.Pushes);
    }

    [Fact]
    public void HeadThatStepsFar_DuringASettle_IsWalkedAtOnce()
    {
        var w = new StanceWalk();
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        w.Update(new Vector2(0.05f, 0f), new Vector2(2f, 0f), 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        // Still coasting, the head steps past the lean limit: no wait for the body to be still.
        var r = w.Update(new Vector2(0f, w.AtOnce + 0.2f), new Vector2(0.5f, 0f), 0f, true, Dt);
        Assert.True(r.Y > 0f, $"{r}");
        Assert.Equal(2, w.Pushes);
    }

    // ---------------------------------------------------------------- a settle follows a moving view (#123)

    /// <summary>Frame rates the settle is judged at: a throttled run, the rig's usual and a headset's.</summary>
    public static TheoryData<float> SettleRates => new(12f, 36f, 90f);

    /// <summary>A scripted head over a game-like body (2 m/s top, 0.12 s time constant, the request an update late and
    /// eased at 20 a second), driven as LocomotionInput drives the walk: the debt and the body point of the same frame,
    /// and the step warning with its neck speed and block gates.</summary>
    sealed class RoomWalker(float hz)
    {
        readonly float _dt = 1f / hz;
        readonly StepWarn _warn = new();
        Vector2 _head;
        Vector2 _body;
        Vector2 _v;
        Vector2 _late;
        Vector2 _eased;

        internal StanceWalk Walk { get; } = new();
        internal float Now { get; private set; }

        /// <summary>The furthest the body gets along x (m): a wall.</summary>
        internal float Wall { get; init; } = float.PositiveInfinity;

        /// <summary>A measured steady wind along x (m/s): it carries body and view alike, and the walk reads the body's
        /// speed and point less it, as LocomotionInput gives them.</summary>
        internal float Wind { get; init; }

        /// <summary>When the walk first blocked (NaN until then), and how long that push had then been held at the
        /// wall: since the wall first stopped the body, or since the push began if later.</summary>
        internal float BlockedAt { get; private set; } = float.NaN;
        internal float HeldFor => BlockedAt - MathF.Max(_wallAt, _pushAt);
        float _wallAt = float.NaN;
        float _pushAt;

        /// <summary>Where the feet pull the body back to once no push runs (m/s per m off it); 0 is none.</summary>
        internal float PullBack { get; init; }

        /// <summary>Speed the body reads but never travels (m/s): a ragdoll's, whose integral drifts.</summary>
        internal Vector2 FalseSpeed { get; set; }
        internal Vector2 Debt => _head - _body;
        internal float BodyX => _body.X;
        internal int Pushes { get; private set; }
        internal int Walks { get; private set; }
        internal int Ticks => _warn.Ticks;
        internal bool EverBlocked { get; private set; }
        internal float LongestSettle { get; private set; }
        internal int Anchors { get; private set; }

        /// <summary>One update with the head moved on by <paramref name="move"/> first.</summary>
        internal void Step(Vector2 move = default)
        {
            var wind = new Vector2(Wind, 0f);
            _head += move + wind * _dt;
            Now += _dt;
            var drift = wind * Now;
            var was = Walk.State;
            int pushes = Walk.Pushes;
            int anchors = Walk.SettleAnchors;
            var request = Walk.Update(
                Debt,
                _v + FalseSpeed,
                _eased.Length(),
                canWalk: true,
                _dt,
                body: _body - drift
            );
            if (
                Walk.State == StanceWalkPhase.Push
                && (was != StanceWalkPhase.Push || Walk.Pushes != pushes)
            )
            {
                Pushes++;
                if (!EverBlocked)
                    _pushAt = Now;
                if (Walk.Pushes == 1)
                    Walks++;
            }
            if (Walk.State == StanceWalkPhase.Settle)
            {
                LongestSettle = MathF.Max(LongestSettle, Walk.PhaseSeconds);
                if (was == StanceWalkPhase.Settle && Walk.SettleAnchors > anchors)
                    Anchors++;
            }
            if (Walk.Blocked && !EverBlocked)
                BlockedAt = Now;
            EverBlocked |= Walk.Blocked;
            bool suppressed =
                move.Length() / _dt > StepWarn.NeckWalkSpeed
                || Walk.Blocked
                || Walk.Reason == StanceBlock.Suppressed;
            _warn.Update(Now, Walk.WarnToStep, suppressed, Walk.Walking);
            for (int i = 0; i < 10; i++)
            {
                float h = _dt / 10f;
                var toward = _late - _eased;
                float most = 20f * h;
                _eased += toward.Length() > most ? toward / toward.Length() * most : toward;
                var pull = Walk.State == StanceWalkPhase.Push ? Vector2.Zero : -_body * PullBack;
                _v += (_eased * 2f + pull - _v) * (1f - MathF.Exp(-h / 0.12f));
                _body += (_v + wind) * h;
                if (_body.X > Wall)
                {
                    if (float.IsNaN(_wallAt))
                        _wallAt = Now;
                    _body.X = Wall;
                    _v.X = -Wind;
                }
            }
            _late = request;
        }

        /// <summary>The head moves at <paramref name="velocity"/> for <paramref name="seconds"/>, the last update
        /// taking what is left of a frame, so the travel is exact at any rate.</summary>
        internal void Move(Vector2 velocity, float seconds)
        {
            for (float left = seconds; left > 1e-5f; left -= _dt)
                Step(velocity * MathF.Min(_dt, left));
        }

        internal void Hold(float seconds) => Move(Vector2.Zero, seconds);

        /// <summary>A rig turn (degrees): the kept debt turns under a still body.</summary>
        internal void Snap(float degrees)
        {
            Walk.Turn(degrees, _body);
            _head = _body + TurnDebt(Walk, Debt, degrees);
        }

        /// <summary>The head walks on at <paramref name="velocity"/> until the walk's first push ends.</summary>
        internal void MoveUntilSettle(Vector2 velocity)
        {
            for (int i = 0; i < 2000 && Walk.State != StanceWalkPhase.Settle; i++)
                Step(velocity * _dt);
            Assert.Equal(StanceWalkPhase.Settle, Walk.State);
            Assert.Equal(1, Pushes);
        }
    }

    static readonly Vector2 StepSpeed = new(0.6f, 0f);

    [Theory]
    [InlineData(12f, 0.05f)]
    [InlineData(12f, 0.065f)]
    [InlineData(12f, 0.08f)]
    [InlineData(36f, 0.05f)]
    [InlineData(36f, 0.065f)]
    [InlineData(36f, 0.08f)]
    [InlineData(90f, 0.05f)]
    [InlineData(90f, 0.065f)]
    [InlineData(90f, 0.08f)]
    public void AHeadStillMovingAsThePushEnds_IsFollowed_AndTheWalkRestsClosed(float hz, float left)
    {
        // vr.301's 0.6 m step: the push ended about 0.1 s before the head stopped, its last 0.05-0.08 m ended the
        // settle as a plain Idle with 0.09-0.145 m owed, inside Start, and the step warning ticked for 9.75 s (b56).
        var r = new RoomWalker(hz);
        r.MoveUntilSettle(StepSpeed);
        r.Move(StepSpeed, left / StepSpeed.X);
        r.Hold(4f);
        Assert.True(r.Walk.Closed, $"{r.Walk.State}, rested {r.Walk.Rested}, {r.Debt.X:0.000} m");
        Assert.True(r.Debt.Length() <= r.Walk.HoldBand, $"left {r.Debt.X:0.000} m");
        Assert.InRange(r.Pushes, 1, 2);
        Assert.Equal(1, r.Walks);
        int pushes = r.Pushes;
        r.Hold(10f);
        Assert.Equal(pushes, r.Pushes);
        Assert.Equal(0, r.Ticks);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void AHeadThatWalksOn_ThroughSeveralSettles_IsFollowed_NeverBlocked(float hz)
    {
        // vr.396's room walk and longer: each push past AtOnce starts a new walk, as it did from Idle, or the pushes of
        // one walk would run out under a head that only walks on.
        var r = new RoomWalker(hz);
        r.Move(StepSpeed, 6f);
        Assert.True(r.Pushes > 3, $"{r.Pushes} pushes");
        // Every push past AtOnce is a walk's first, with its follow-up still to come.
        Assert.Equal(r.Pushes, r.Walks);
        Assert.True(r.Anchors > 1, $"{r.Anchors} re-anchors");
        Assert.False(r.EverBlocked);
        r.Hold(5f);
        Assert.False(r.EverBlocked);
        // Closed, or at 12 fps rested inside Start with both pushes spent: a push there runs on by whole 83 ms frames.
        Assert.True(r.Walk.Rested, $"{r.Walk.State}, {r.Debt.X:0.000} m");
        Assert.True(
            r.Walk.Closed || hz < 20f && r.Walk.Pushes == r.Walk.MaxPushes,
            $"{r.Debt.X:0.000} m after {r.Walk.Pushes} pushes"
        );
        Assert.Equal(0, r.Ticks);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void AGlanceOutAndBack_InASettle_StepsNothing(float hz)
    {
        // The head stops with the push, then swings 0.08 m aside and back within 0.4 s: judged where it came back to.
        var r = new RoomWalker(hz);
        r.MoveUntilSettle(StepSpeed);
        var aside = new Vector2(0f, 0.4f);
        r.Move(aside, 0.2f);
        r.Move(-aside, 0.2f);
        Assert.True(r.Anchors > 0);
        bool owed = r.Debt.Length() > r.Walk.HoldBand + 0.05f;
        r.Hold(5f);
        Assert.True(r.Walk.Closed, $"{r.Walk.State}, {r.Debt}");
        Assert.Equal(owed ? 2 : 1, r.Pushes);
        Assert.Equal(0, r.Ticks);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void AHeadThatStopsWithinHoldBand_RestsWithNoFollowUp(float hz)
    {
        var r = new RoomWalker(hz);
        r.MoveUntilSettle(StepSpeed);
        // The head comes to a stop 0.03 m ahead of where the body coasts to, read off the same walk under a head that
        // stops with the push.
        var coast = new RoomWalker(hz);
        coast.MoveUntilSettle(StepSpeed);
        coast.Hold(0.6f);
        float left = 0.03f - coast.Debt.X;
        r.Move(StepSpeed * MathF.Sign(left), MathF.Abs(left) / StepSpeed.X);
        r.Hold(5f);
        Assert.True(r.Walk.Closed, $"{r.Walk.State}, {r.Debt.X:0.000} m");
        Assert.Equal(1, r.Pushes);
        Assert.Equal(0, r.Ticks);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void ABodyTerm_UnderAStillHead_NeverReAnchors(float hz)
    {
        // 2026-12-02, 12 fps: the head still, the root 0.111 m on and the debt back by the same, and the velocity's
        // integral ended the settle as a head move. The test reads the body point, which such a drift leaves alone.
        var r = new RoomWalker(hz);
        r.MoveUntilSettle(StepSpeed);
        r.FalseSpeed = new Vector2(0.15f, 0f);
        r.Hold(5f);
        Assert.Equal(0, r.Anchors);
        Assert.False(r.Walk.MovedOn);
        Assert.True(r.Walk.Rested, $"{r.Walk.State}, {r.Debt.X:0.000} m");
        Assert.InRange(r.Pushes, 1, 2);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void AHeadThatNeverStops_EndsTheSettleInTime_WithNoMorePushes(float hz)
    {
        // A head that sways 0.15 m across at 0.5 m/s never holds: the settle lets go within SettleMax and the still
        // time, and the leftover inside Start rests, or the warning would tick for it once the head stopped.
        var r = new RoomWalker(hz);
        r.MoveUntilSettle(StepSpeed);
        var sway = new Vector2(0f, 0.5f);
        r.Move(sway, 0.15f);
        for (int i = 0; i < 12; i++)
            r.Move(i % 2 == 0 ? -sway : sway, 0.3f);
        float bound = r.Walk.SettleMax + r.Walk.StillSeconds + 2f / hz;
        Assert.True(r.LongestSettle <= bound, $"settled {r.LongestSettle:0.00} s");
        Assert.False(r.Walk.Walking);
        Assert.True(r.Walk.Rested, $"{r.Walk.State}, {r.Debt}");
        Assert.Equal(1, r.Pushes);
        r.Hold(10f);
        Assert.Equal(1, r.Pushes);
        Assert.Equal(0, r.Ticks);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void AHeadThatStepsOff_WithBothPushesSpent_WaitsADelay_ThenIsWalked(float hz)
    {
        // Past Start with no push left, after the head moved: not a walk that failed, so never Exhausted.
        var r = new RoomWalker(hz);
        r.MoveUntilSettle(StepSpeed);
        r.Move(StepSpeed, 0.15f);
        for (int i = 0; i < 1000 && !(r.Pushes == 2 && r.Walk.State == StanceWalkPhase.Settle); i++)
            r.Step();
        Assert.Equal(2, r.Pushes);
        // To 0.25 m off, wherever the second push left the body.
        float aside = MathF.Sqrt(0.0625f - r.Debt.X * r.Debt.X);
        r.Move(new Vector2(0f, 0.6f), aside / 0.6f);
        r.Hold(0.8f);
        Assert.True(r.Walk.MovedOn, $"{r.Walk.State}, {r.Debt}");
        Assert.False(r.EverBlocked);
        Assert.Equal(2, r.Pushes);
        r.Hold(5f);
        Assert.Equal(2, r.Walks);
        Assert.False(r.EverBlocked);
        Assert.True(r.Walk.Rested, $"{r.Walk.State}, {r.Debt}");
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void ABodyAtAWall_WithAHeadWalkingOn_StillStalls(float hz)
    {
        // The recenter fade waits on a block (LocomotionInput): a settle that follows the head must not put it off.
        var r = new RoomWalker(hz) { Wall = 0.2f };
        r.Move(StepSpeed, 1.5f);
        r.Hold(r.Walk.StallSeconds + r.Walk.SettleMax);
        Assert.True(r.Walk.Blocked, $"{r.Walk.State} after {r.Pushes} pushes");
        Assert.True(r.Debt.Length() > r.Walk.AtOnce);
        int pushes = r.Pushes;
        r.Hold(5f);
        Assert.Equal(pushes, r.Pushes);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void ABodyPulledBackWhole_UnderAStillHead_IsExhausted_HoweverItsSpeedReads(float hz)
    {
        // Pulled back past AtOnce each time, its speed reading a drift: a drift taken for the head's walk would start a
        // new walk at each settle, so the body would shuffle for peers for good and never reach its fade.
        var r = new RoomWalker(hz) { PullBack = 6f, FalseSpeed = new Vector2(0f, 0.2f) };
        r.Move(StepSpeed, 0.75f);
        r.Hold(8f);
        Assert.True(r.Walk.Blocked, $"{r.Walk.State} after {r.Pushes} pushes, {r.Debt.X:0.000} m");
        Assert.Equal(r.Walk.MaxPushes, r.Pushes);
    }

    // ---------------------------------------------------------------- a push's progress (#344)

    public static TheoryData<float, float> WalkSpeedsAtRates
    {
        get
        {
            var data = new TheoryData<float, float>();
            foreach (float hz in new[] { 12f, 36f, 90f })
            foreach (float speed in new[] { 0.6f, 1f, 1.4f })
                data.Add(hz, speed);
            return data;
        }
    }

    /// <summary>A walk whose follow-up push has just begun, from the least debt that gets one.</summary>
    static RoomWalker InAFollowUp(float hz, float wind = 0f)
    {
        for (float on = 0f; on < 0.3f; on += 0.005f)
        {
            var r = new RoomWalker(hz) { Wind = wind };
            r.MoveUntilSettle(StepSpeed);
            r.Move(StepSpeed, on);
            for (int i = 0; i < 2000 && r.Pushes < 2 && r.Walk.Walking; i++)
                r.Step();
            if (r.Pushes == 2 && r.Debt.X > 0f)
                return r;
        }
        throw new InvalidOperationException($"{hz} Hz: no follow-up push");
    }

    [Theory]
    [MemberData(nameof(WalkSpeedsAtRates))]
    public void ABodyInStepWithAWalkingHead_IsNotBlocked(float hz, float speed)
    {
        // The body walks as fast as the head, so the debt holds where it is: nothing is in the way. From a standing
        // start, and from a short follow-up push, which asks less under 40 fps and falls in step at 0.6 m/s.
        foreach (var r in new[] { new RoomWalker(hz), InAFollowUp(hz) })
        {
            r.Move(new Vector2(speed, 0f), 6f);
            Assert.False(
                r.EverBlocked,
                $"blocked at {r.BlockedAt:0.00} s, {r.Debt.X:0.000} m owed"
            );
            r.Hold(5f);
            Assert.False(r.EverBlocked);
            Assert.True(r.Walk.Rested, $"{r.Walk.State}, {r.Debt.X:0.000} m");
        }
    }

    [Theory]
    [MemberData(nameof(WalkSpeedsAtRates))]
    public void ABodyAtAWall_WithAHeadWalkingOn_BlocksStallSecondsAfterItStops(
        float hz,
        float speed
    )
    {
        // However its speed reads: a ragdoll pressed on a wall wobbles, and its integral drifts.
        foreach (float wobble in new[] { 0f, 0.1f })
        {
            var r = new RoomWalker(hz) { Wall = 0.3f, FalseSpeed = new Vector2(wobble, 0f) };
            r.Move(new Vector2(speed, 0f), 5f);
            Assert.True(r.EverBlocked);
            Assert.InRange(r.HeldFor, r.Walk.StallSeconds - 0.2f, r.Walk.StallSeconds + 2f / hz);
        }
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void ABodySlidingAlongAWall_IsBlockedOnlyOnceItStops(float hz)
    {
        // The head walks along a wall 0.45 m past it. The body cannot close that, but it keeps coming along beside the
        // head, so it is not stuck; once the head stops, the body slides level with it and blocks.
        var r = new RoomWalker(hz) { Wall = 0.2f };
        r.Move(new Vector2(0.65f, 0f), 1f);
        r.Move(new Vector2(0f, 0.6f), 5f);
        Assert.False(r.EverBlocked, $"blocked at {r.BlockedAt:0.00} s, {r.Debt}");
        float stopped = r.Now;
        r.Hold(r.Walk.StallSeconds + 1.5f);
        Assert.True(r.Walk.Blocked, $"{r.Walk.State}, {r.Debt}");
        Assert.True(
            r.BlockedAt - stopped >= r.Walk.StallSeconds - 0.5f,
            $"{r.BlockedAt - stopped}"
        );
        Assert.True(MathF.Abs(r.Debt.Y) < 0.1f, $"{r.Debt}");
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void ABodyDraggedToAndFroAlongAWall_IsBlocked(float hz)
    {
        // The head paces 0.2 m either way half a metre past the wall. The debt swings with it, so along the debt both
        // halves of a swing gain; over the ground the body gets nowhere, and it owes the block and its fade.
        var r = new RoomWalker(hz) { Wall = 0.2f };
        r.Move(new Vector2(0.7f, 0f), 1f);
        float y = 0f;
        for (float t = 0f; t < 15f && !r.EverBlocked; t += 1f / hz)
        {
            float next = 0.2f * MathF.Sin(MathF.PI * 2f * 0.3f * t);
            r.Step(new Vector2(0f, next - y));
            y = next;
        }
        Assert.True(r.EverBlocked, $"{r.Walk.State}, {r.Debt}");
        Assert.True(r.HeldFor < 2f * r.Walk.StallSeconds, $"blocked after {r.HeldFor:0.00} s");
    }

    [Theory]
    [MemberData(nameof(WalkSpeedsAtRates))]
    public void ABodyInStepRoundACorner_IsNotBlocked(float hz, float speed)
    {
        // After the corner the body's way from the push's start grows slowest, but it grows.
        var r = new RoomWalker(hz);
        r.Move(new Vector2(speed, 0f), 3f);
        r.Move(new Vector2(0f, speed), 4f);
        Assert.False(r.EverBlocked, $"blocked at {r.BlockedAt:0.00} s, {r.Debt}");
    }

    [Theory]
    [MemberData(nameof(WalkSpeedsAtRates))]
    public void ALongPushInStep_ReachesPeersAsSteps(float hz, float speed)
    {
        // #50: a slide is a few centimetres of correction. A push that follows a head on past its own debt is a walk.
        var r = InAFollowUp(hz);
        float slid = 0f;
        for (float t = 0f; t < 5f; t += 1f / hz)
        {
            var before = r.Walk.Slides;
            float from = r.BodyX;
            r.Step(new Vector2(speed / hz, 0f));
            if (before && r.Walk.Slides)
                slid += r.BodyX - from;
        }
        Assert.True(slid < 0.5f, $"slid {slid:0.00} m");
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void APushUnderAStillHead_NeverStepsOutOfItsSlide(float hz)
    {
        foreach (float d0 in new[] { 0.16f, 0.25f, 0.34f })
        {
            var r = new RoomWalker(hz);
            // Inside AtOnce, so the delay walks it.
            r.Move(new Vector2(d0 / 0.5f, 0f), 0.5f);
            for (float t = 0f; t < 6f; t += 1f / hz)
            {
                r.Step();
                Assert.False(r.Walk.PushStepped, $"{d0}: stepped at {r.Debt.X:0.000} m");
            }
            Assert.True(r.Pushes > 0);
        }
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void InASteadyWind_ABodyInStepWalksOn_AndOneAtAWallStillBlocks(float hz)
    {
        // The wind's drift is out of the body point, so a body it carries makes no headway of its own.
        var r = InAFollowUp(hz, wind: 0.3f);
        r.Move(StepSpeed, 5f);
        Assert.False(r.EverBlocked, $"blocked at {r.BlockedAt:0.00} s, {r.Debt.X:0.000} m owed");
        var held = new RoomWalker(hz) { Wind = 0.3f, Wall = 0.8f };
        held.Move(StepSpeed, 4f);
        Assert.True(held.EverBlocked);
        Assert.InRange(held.HeldFor, 0f, held.Walk.StallSeconds + 2f / hz);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void ABodyRockingAtAWall_StillBlocks(float hz)
    {
        // Back and forth against a wall or a friend is no headway: only new ground counts.
        var w = new StanceWalk();
        float dt = 1f / hz;
        for (float t = 0f; t < w.StallSeconds + 0.2f; t += dt)
        {
            var body = new Vector2(0.04f * MathF.Sin(MathF.PI * 2f * t / 0.5f), 0f);
            w.Update(new Vector2(0.5f, 0f) - body, Vector2.Zero, 0f, canWalk: true, dt, body: body);
        }
        Assert.True(w.Blocked, $"{w.State}");
    }

    // ---------------------------------------------------------------- rig turns (Turn)

    /// <summary>The debt after a rig turn of <paramref name="deg"/>: its kept part turns with the body (TurnRest).</summary>
    static Vector2 TurnDebt(StanceWalk w, Vector2 debt, float deg)
    {
        var r = BodyStance.TurnRest(new Vector3(debt.X, 0f, debt.Y), deg, w.Start);
        return new Vector2(r.X, r.Z);
    }

    /// <summary>A walk pushed from 0.2 m at 1 m/s whose body coasted on 0.06 m into the settle and stopped there,
    /// about 0.04 m off: its settle's reference sits a coast of travel off the debt.</summary>
    static StanceWalk SettledShort(out Vector2 debt, float dt)
    {
        var w = new StanceWalk();
        debt = new Vector2(0.2f, 0f);
        Hold(w, debt, w.Delay + 3f * dt, dt);
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            w.Update(debt, new Vector2(1f, 0f), 0f, canWalk: true, dt);
            debt.X -= dt;
        }
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        float coast = debt.X - 0.04f;
        int n = Math.Max(1, (int)MathF.Round(coast / (0.5f * dt)));
        for (int i = 0; i < n; i++)
        {
            w.Update(debt, new Vector2(coast / (n * dt), 0f), 0f, canWalk: true, dt);
            debt.X -= coast / n;
        }
        w.Update(debt, Vector2.Zero, 0f, canWalk: true, dt);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        return w;
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ASnapDuringTheSettle_IsNoHeadMove(float hz)
    {
        // vr.300: a snap turned the kept debt mid-settle and the walk read it as the head moving on
        // ("Settle 0.13 s -> Idle"). The reference turns with the debt, so the settle is judged as it was.
        float dt = 1f / hz;
        var w = SettledShort(out var debt, dt);
        w.Turn(90f);
        debt = TurnDebt(w, debt, 90f);
        for (int i = 0; i < 500 && !w.Rested; i++)
        {
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, dt);
            Assert.True(w.Rested || w.State == StanceWalkPhase.Settle, $"{w.State} at {i}");
        }
        Assert.True(w.Closed);
        Assert.Equal(0, w.SettleAnchors);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ASnapDuringTheSettle_WithABodyPoint_IsNoHeadMove(float hz)
    {
        // As LocomotionInput drives it: the settle's reference turns about the body point, which has moved since the push.
        var r = new RoomWalker(hz);
        r.MoveUntilSettle(StepSpeed);
        // A speed the body never travels: a reference turned about the velocity's integral would land elsewhere.
        r.FalseSpeed = new Vector2(0.2f, 0f);
        r.Hold(0.5f);
        var w = r.Walk;
        Assert.True(w.SettleBodyPoint.Length() > 0.03f, $"{w.SettleBodyPoint}");
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Assert.Equal(0, w.SettleAnchors);
        r.Snap(90f);
        r.Hold(3f);
        Assert.Equal(0, r.Anchors);
        Assert.True(w.Rested, $"{w.State}, {r.Debt}");
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void AHeadMove_DuringTheSettle_StillReadsAsOne(float hz)
    {
        float dt = 1f / hz;
        var w = SettledShort(out var debt, dt);
        debt.Y += 0.06f;
        w.Update(debt, Vector2.Zero, 0f, canWalk: true, dt);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Assert.Equal(1, w.SettleAnchors);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void AHeadMove_DuringTheSettle_TracesItsTerms(float hz)
    {
        // #123: the trace must say which term moved a settle's view, the head's own travel or the body's. A body point
        // is passed as the product does, so the point's travel reads beside the velocity's integral.
        float dt = 1f / hz;
        var w = new StanceWalk();
        var view = new Vector2(0.2f, 0f);
        var body = Vector2.Zero;
        void Step(Vector2 v)
        {
            w.Update(view - body, v, 0f, canWalk: true, dt, body: body);
            body += v * dt;
        }
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Idle; i++)
            Step(Vector2.Zero);
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
            Step(new Vector2(1f, 0f));
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        var atSettle = body - new Vector2(dt, 0f);
        Step(new Vector2(0.5f, 0f));
        Step(Vector2.Zero);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Assert.Equal(0, w.SettleAnchors);
        // The head steps 0.06 m aside, the body still.
        view.Y += 0.06f;
        Step(Vector2.Zero);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Assert.Equal(1, w.SettleAnchors);
        Assert.False(w.MovedOn);
        Assert.True(w.SettleView.Length() > w.HoldBand, $"{w.SettleView}");
        Assert.Equal(w.SettleDebtChange + w.SettleBodyPoint, w.SettleView);
        Assert.True(
            Vector2.Distance(w.SettleView, new Vector2(0f, 0.06f)) < 1e-4f,
            $"{w.SettleView}"
        );
        Assert.True(Vector2.Distance(w.SettleBody, body - atSettle) < 1e-4f, $"{w.SettleBody}");
        Assert.True(
            Vector2.Distance(w.SettleBodyPoint, body - atSettle) < 1e-4f,
            $"{w.SettleBodyPoint}"
        );
        // The next update reads from the new anchor.
        Step(Vector2.Zero);
        Assert.Equal(Vector2.Zero, w.SettleView);

        // A settle that closes is no head move, and without a body point there is none to trace.
        var closed = SettledShort(out var debt, dt);
        for (int i = 0; i < 500 && !closed.Rested; i++)
            closed.Update(debt, Vector2.Zero, 0f, canWalk: true, dt);
        Assert.True(closed.Closed);
        Assert.False(closed.MovedOn);
        Assert.True(float.IsNaN(closed.SettleBodyPoint.X));
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ASnapWhileHeld_KeepsTheDelay(float hz)
    {
        // The debt's held spot turns with it: the delay runs through the snap instead of starting again.
        float dt = 1f / hz;
        var w = new StanceWalk();
        var debt = new Vector2(0.2f, 0f);
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay - 0.1f, dt));
        w.Turn(45f);
        debt = TurnDebt(w, debt, 45f);
        Assert.NotEqual(Vector2.Zero, Hold(w, debt, 0.2f, dt));
        Assert.Equal(StanceWalkPhase.Push, w.State);
    }

    [Fact]
    public void ASnapAfterARest_KeepsTheRest()
    {
        // Two pushes the head drifts 0.045 m after leave a leftover inside Start: the rest. A snap 180 turns it with
        // the debt; without the turn the debt reads 0.2 m off the rest and the walk re-arms on nothing new.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        for (int i = 0; i < 20 && w.Walking; i++)
            PushAndSettle(w, ref debt, back: 0f, viewMoves: 0.045f);
        Assert.True(w.Rested && !w.Closed, $"rested {w.Rested}, closed {w.Closed}");
        Assert.InRange(debt.Length(), 0.08f, w.Start);
        w.Turn(180f);
        debt = TurnDebt(w, debt, 180f);
        Assert.Equal(Vector2.Zero, Hold(w, debt, 2f));
        Assert.True(w.Rested);
        Assert.False(w.Walking);
    }

    [Fact]
    public void ATinyOrNonFiniteTurn_ChangesNothing()
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.2f, 0f);
        Hold(w, debt, w.Delay - 0.1f);
        w.Turn(float.NaN);
        w.Turn(1e-5f);
        Assert.NotEqual(Vector2.Zero, Hold(w, debt, 0.2f));
    }

    [Fact]
    public void Push_LandingJustPastTheView_HoldsForTheGait()
    {
        // 0.06 m to go at 0.8 m/s: the coast lands 0.037 m past, inside HoldBand. Ending there gave small debts a push
        // too short to step, so the body slid over planted feet and sprang back, a leg twitch for peers.
        var w = new StanceWalk();
        Hold(w, new Vector2(0.2f, 0f), w.Delay + 3f * Dt);
        Assert.NotEqual(
            Vector2.Zero,
            w.Update(new Vector2(0.06f, 0f), new Vector2(0.8f, 0f), 0f, canWalk: true, Dt)
        );
        Assert.Equal(StanceWalkPhase.Push, w.State);
    }

    [Fact]
    public void Pushes_AreCappedPerWalk()
    {
        // Each push makes headway (the body walks and stays), but the head keeps moving away by as much, short of
        // HoldBand each time: the walk stops after MaxPushes instead of shuffling on.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        for (int i = 0; i < 20 && w.Walking; i++)
            PushAndSettle(w, ref debt, back: 0f, viewMoves: 0.045f);
        Assert.False(w.Walking);
        Assert.True(w.Pushes <= 2, $"{w.Pushes} pushes");
    }

    [Fact]
    public void Trace_ReportsThePushLength_AndTheSpringBack()
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        PushAndSettle(w, ref debt, back: 0.5f, viewMoves: 0f);
        Assert.InRange(w.PushSeconds, w.MinPush, 1f);
        Assert.True(w.SpringBack > 0.05f, $"spring-back {w.SpringBack:0.000}");
        Assert.InRange(w.Headway, 0.03f, 0.2f);
    }

    /// <summary>A walk that has just pushed, settling on <paramref name="debt"/>.</summary>
    static StanceWalk Settling(Vector2 debt)
    {
        // At the fixed rate: at 25 Hz the 1.3 m/s frame alone moves the view past HoldBand, a new debt, not a settle.
        var w = new StanceWalk();
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        w.Update(debt, new Vector2(1.3f, 0f), 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        return w;
    }

    static void Coast(StanceWalk w, ref Vector2 debt, float speed, float seconds)
    {
        for (float t = 0f; t < seconds; t += Dt)
        {
            debt.X -= speed * Dt;
            w.Update(debt, new Vector2(speed, 0f), 0f, canWalk: true, Dt);
        }
    }

    [Fact]
    public void ABodyStillMoving_AtSettleMax_IsNotJudgedYet()
    {
        var debt = new Vector2(0.1f, 0f);
        var w = Settling(debt);
        Coast(w, ref debt, 2f * w.StillSpeed, w.SettleMax + 0.5f);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Assert.False(w.Rested);
    }

    [Fact]
    public void ABodyThatKeepsMoving_IsJudgedASecondPastSettleMax()
    {
        var debt = new Vector2(0.1f, 0f);
        var w = Settling(debt);
        // It coasts on to about 0.15 m: a band wide enough that the judge rests it instead of pushing again.
        w.Start = 0.2f;
        w.HoldBand = 0.2f;
        Coast(w, ref debt, 2f * w.StillSpeed, w.SettleMax + 1f + 2f * Dt);
        Assert.True(w.Rested);
    }

    [Fact]
    public void ACreepUnderTwiceStillSpeed_IsJudgedAtSettleMax()
    {
        var debt = new Vector2(0.09f, 0f);
        var w = Settling(debt);
        Coast(w, ref debt, 1.5f * w.StillSpeed, w.SettleMax + 2f * Dt);
        Assert.True(w.Rested);
    }

    [Fact]
    public void ACreepGrowingAcrossSettleMax_IsWalkedAgain_NotLeftToTheLean()
    {
        // Run Z-3 t122.91: the settle judged 0.093 m with the body at -0.153 m/s and called it rested; it went on to
        // 0.167 m with nothing left to walk it, and the lean bent 14.9 degrees.
        var debt = new Vector2(0.03f, 0f);
        var w = Settling(debt);
        Coast(w, ref debt, -0.06f, 1.2f);
        Coast(w, ref debt, -0.153f, 0.8f);
        Assert.False(w.Rested);
        Assert.True(debt.X > w.Start);
        Coast(w, ref debt, 0f, w.StillSeconds + 2f * Dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
    }

    // ---------------------------------------------------------------- the band (#169 M9)

    [Theory]
    [MemberData(nameof(InsideBandAtRates))]
    public void ADebtInsideTheBand_NeverMovesTheBody(float debt, float hz)
    {
        float dt = 1f / hz;
        // The user's decision: standing still, an offset inside the band is tolerated. Nothing walks it.
        foreach (
            var dir in new[]
            {
                new Vector2(0f, 1f),
                new Vector2(-1f, 0f),
                Vector2.Normalize(Vector2.One),
            }
        )
        {
            var w = new StanceWalk();
            for (float t = 0f; t < 10f; t += dt)
                Assert.Equal(
                    Vector2.Zero,
                    w.Update(dir * debt, Vector2.Zero, 0f, canWalk: true, dt)
                );
            Assert.False(w.Walking);
            Assert.Equal(0, w.Pushes);
            Assert.Equal(StanceBlock.None, w.Reason);
        }
    }

    [Theory]
    [MemberData(nameof(PastStartAtRates))]
    public void AHeldDebtPastStart_WalksInOnePush_NeverUnderMinInput(float d0, float hz)
    {
        // Past the band the displacement is a real step: one push of at least MinInput, so a copy's stride (full speed
        // for any input) does not outrun its hip.
        var w = new StanceWalk();
        var run = WalkBody(d0, hz, 20f);
        string at = $"{d0} m, {hz} Hz";
        Assert.Equal(1, run.Walks);
        Assert.Equal(1, run.Pushes);
        Assert.True(run.Least >= w.MinInput - 1e-4f, $"{at}: asked {run.Least:0.00}");
        Assert.True(run.Left <= w.Start, $"{at}: left {run.Left:0.000} m");
        Assert.False(run.Walking, $"{at}: still walking");
        Assert.False(run.Blocked, $"{at}: gave up");
    }

    [Theory]
    [InlineData(0.75f)]
    [InlineData(1f)]
    [InlineData(1.25f)]
    public void AtOnce_IsNeverInsideStartPlusHoldBand(float scale)
    {
        // Locomotion.LeanLimit may be set to its floor, 0.15: an AtOnce that low would walk a debt hovering in the
        // band's noise at once.
        var w = new StanceWalk();
        w.AtOnce = w.AtOnceFor(0.15f * scale);
        Assert.True(w.AtOnce >= w.Start + w.HoldBand - 1e-6f, $"AtOnce {w.AtOnce:0.000}");
        Assert.Equal(
            Vector2.Zero,
            Hold(w, new Vector2(w.Start + w.HoldBand * 0.8f, 0f), w.Delay - 0.1f)
        );
        Assert.False(w.Walking);
        // Past it, at once.
        Assert.NotEqual(
            Vector2.Zero,
            w.Update(new Vector2(w.AtOnce + 0.01f, 0f), Vector2.Zero, 0f, canWalk: true, Dt)
        );
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ARestedLeftover_StaysInTheBand_AndReArmsOnlyPastStart(float hz)
    {
        float dt = 1f / hz;
        // A walk rests 0.04 m off; the head sways 0.12 m out and back over a second, past Start: no push. A debt in the
        // band is still the rest's, wherever it lies from the rest point; only past Start from that point does the walk
        // re-arm. (Past the band and under Start from the point it is owed without a re-arm, #425.)
        var rest = new Vector2(0.04f, 0f);
        var w = Settling(rest);
        Hold(w, rest, w.SettleMax + dt, dt);
        Assert.True(w.Rested);
        for (float t = 0f; t < 3f; t += dt)
        {
            float k = 0.12f * MathF.Sin(MathF.PI * 2f * t);
            Assert.Equal(
                Vector2.Zero,
                w.Update(rest + new Vector2(k, 0f), Vector2.Zero, 0f, canWalk: true, dt)
            );
        }
        var near = new Vector2(0f, w.Start - 0.01f);
        Assert.True(Vector2.Distance(near, rest) < w.Start);
        Assert.Equal(Vector2.Zero, Hold(w, near, w.Delay + 1f, dt));
        Assert.True(w.Rested);
        var past = rest + new Vector2(w.Start + 0.02f, 0f);
        Assert.Equal(Vector2.Zero, Hold(w, past, w.Delay - 0.1f, dt));
        Assert.NotEqual(Vector2.Zero, Hold(w, past, 0.2f, dt));
        Assert.False(w.Rested);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ABodyThatSpringsBackWhole_GetsTwoPushes_ThenIsExhausted(float hz)
    {
        float dt = 1f / hz;
        // Each push walks the body, which springs all the way back: two tries, then the walk sets the rest and the body
        // stands upright instead of shuffling for peers.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * dt, dt);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.False(w.RestedThisUpdate);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, dt);
        Assert.Equal(2, w.Pushes);
        Assert.True(w.Blocked);
        Assert.Equal(StanceBlock.Exhausted, w.Reason);
        Assert.True(w.RestedThisUpdate);
        Assert.False(w.Closed);
        Assert.Equal(Vector2.Zero, Hold(w, debt, 5f, dt));
        Assert.False(w.RestedThisUpdate);
        Assert.Equal(2, w.Pushes);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void AWalkThatClosesWithinHoldBand_RestsAfterOnePush(float hz)
    {
        float dt = 1f / hz;
        // The body coasts on past the push's end (PushAndSettle stops it dead, so back -0.2 stands in for the coast):
        // within HoldBand the walk is done after one push.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * dt, dt);
        PushAndSettle(w, ref debt, back: -0.2f, viewMoves: 0f, dt);
        Assert.True(debt.Length() <= w.HoldBand, $"{hz} Hz: left {debt.Length():0.000} m");
        Assert.True(w.Rested);
        Assert.True(w.RestedThisUpdate);
        Assert.True(w.Closed);
        Assert.Equal(1, w.Pushes);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ALeftoverPastHoldBand_IsPushedAgain_ThenRests(float hz)
    {
        float dt = 1f / hz;
        // I3: a walk closes to HoldBand. A still leftover past it, though inside Start, gets the same walk's next
        // push in the same update, with no new delay (rests of 0.10-0.13 m were the I3 reds).
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * dt, dt);
        PushAndSettle(w, ref debt, back: 0f, viewMoves: 0f, dt);
        float left = debt.Length();
        Assert.True(left > w.HoldBand && left < w.Start, $"{hz} Hz: left {left:0.000} m");
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.Equal(2, w.Pushes);
        Assert.False(w.Rested);
        Assert.False(w.RestedThisUpdate);
        PushAndSettle(w, ref debt, back: 0f, viewMoves: 0f, dt);
        Assert.True(
            debt.Length() <= w.HoldBand,
            $"{hz} Hz: left {debt.Length():0.000} m after the second push"
        );
        Assert.True(w.Rested);
        Assert.True(w.Closed);
        Assert.Equal(2, w.Pushes);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void TwoPushesThatLeaveMoreThanHoldBand_RestOnTheLeftover_AsAClosedWalkWould(float hz)
    {
        float dt = 1f / hz;
        // The second push springs all the way back: MaxPushes are spent, and the leftover, past HoldBand but inside
        // Start, is the rest, so the body stands upright on it instead of shuffling for peers. It is a rest, not a
        // block: the step warning ticks before the next step and a lean past AtOnce walks at once, as after any rest.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * dt, dt);
        PushAndSettle(w, ref debt, back: 0f, viewMoves: 0f, dt);
        float left = debt.Length();
        Assert.True(left > w.HoldBand && left < w.Start, $"{hz} Hz: left {left:0.000} m");
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, dt);
        Assert.True(w.Rested);
        Assert.False(w.Blocked);
        Assert.Equal(StanceBlock.None, w.Reason);
        Assert.True(w.RestedThisUpdate);
        // Rested, not closed: the body stands on a leftover past HoldBand, so I3 holds it to the band, not 0.06 m.
        Assert.True(debt.Length() > w.HoldBand, $"{hz} Hz: left {debt.Length():0.000} m");
        Assert.False(w.Closed);
        Assert.Equal(2, w.Pushes);
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay + 1f, dt));
        Assert.Equal(2, w.Pushes);
        // Leaning on past AtOnce (a 0.2 m lean limit), less than Start from the leftover: walked at once.
        w.AtOnce = w.AtOnceFor(0.2f);
        var lean = debt + Vector2.Normalize(debt) * 0.14f;
        Assert.True(lean.Length() > w.AtOnce, $"{hz} Hz: lean {lean.Length():0.000} m");
        Assert.NotEqual(Vector2.Zero, w.Update(lean, Vector2.Zero, 0f, canWalk: true, dt));
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ABodyThatMakesNoHeadway_Stalls(float hz)
    {
        float dt = 1f / hz;
        // A wall or a friend: the push makes no progress for StallSeconds and the walk gives up without setting a rest,
        // so the lean bends toward the head.
        var w = new StanceWalk();
        var stuck = new Vector2(0.5f, 0f);
        bool rested = false;
        for (float t = 0f; t < w.StallSeconds + 0.1f; t += dt)
        {
            w.Update(stuck, Vector2.Zero, 0f, canWalk: true, dt);
            rested |= w.RestedThisUpdate;
        }
        Assert.True(w.Blocked);
        Assert.Equal(StanceBlock.Stalled, w.Reason);
        Assert.False(rested);
        Assert.Equal(1, w.Pushes);
    }

    [Fact]
    public void PastTheBand_TheWalkIsNeverAskedAboutTheGround()
    {
        // #167: past the band the body follows the head, at an edge too. The pivot's ledge guard answers "no ground"
        // here, and the walk has no ground input to refuse with: a delayed and an at-once walk both push.
        var missing = LedgeGuard.CanStand(
            Vector3.Zero,
            Vector3.UnitY,
            new Vector2(0.3f, 0f),
            default,
            50f,
            out _
        );
        Assert.False(missing);
        var delayed = new StanceWalk();
        Assert.NotEqual(
            Vector2.Zero,
            Hold(delayed, new Vector2(0.25f, 0f), delayed.Delay + 3f * Dt)
        );
        var atOnce = new StanceWalk();
        Assert.NotEqual(
            Vector2.Zero,
            atOnce.Update(new Vector2(atOnce.AtOnce + 0.1f, 0f), Vector2.Zero, 0f, true, Dt)
        );
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void TrackingLost_StartsNoPush_ForDelayAfterItReturns(float hz)
    {
        // A head that jumps 0.3 m when tracking comes back is not a step: no push while it is lost or for Delay after,
        // then one push if the debt still holds.
        float dt = 1f / hz;
        var w = new StanceWalk();
        var small = new Vector2(0.05f, 0f);
        for (float t = 0f; t < 1f; t += dt)
            w.Update(small, Vector2.Zero, 0f, true, dt);
        for (float t = 0f; t < 2f; t += dt)
        {
            Assert.Equal(Vector2.Zero, w.Update(small, Vector2.Zero, 0f, true, dt, tracked: false));
            Assert.Equal(StanceBlock.Suppressed, w.Reason);
        }
        var jumped = new Vector2(0.35f, 0f);
        float back = 0f;
        for (; back < w.Delay - dt; back += dt)
        {
            Assert.Equal(Vector2.Zero, w.Update(jumped, Vector2.Zero, 0f, true, dt));
            Assert.Equal(StanceBlock.Suppressed, w.Reason);
        }
        // The debt held through the wait: it walks as the wait ends, not a second Delay later.
        int pushes = 0;
        float firstAt = float.NaN;
        var was = w.State;
        for (; back < 2f * w.Delay + 0.3f; back += dt)
        {
            w.Update(jumped, Vector2.Zero, 0f, true, dt);
            if (w.State == StanceWalkPhase.Push && was != StanceWalkPhase.Push)
            {
                pushes++;
                if (float.IsNaN(firstAt))
                    firstAt = back;
            }
            was = w.State;
        }
        Assert.Equal(1, pushes);
        Assert.InRange(firstAt, w.Delay - 2f * dt, w.Delay + 2f * dt);
    }

    [Fact]
    public void TrackingLost_MidPush_CoastsOut()
    {
        var w = new StanceWalk();
        w.Update(new Vector2(w.AtOnce + 0.2f, 0f), Vector2.Zero, 0f, true, Dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.Equal(
            Vector2.Zero,
            w.Update(new Vector2(w.AtOnce, 0f), new Vector2(1f, 0f), 0f, true, Dt, tracked: false)
        );
        Assert.False(w.Walking);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(33f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void PredictedRest_IsWhereThePushCoastsTo(float hz)
    {
        // A placement mid-walk lands on PredictedRest: the game-like body of WalkBody, its request cut once it runs at
        // speed, comes to rest within 0.03 m of what the walk predicted at the cut.
        float dt = 1f / hz;
        const float Slew = 20f;
        var w = new StanceWalk { InputSlew = Slew };
        var debt = new Vector2(0f, 2f);
        var v = Vector2.Zero;
        var late = Vector2.Zero;
        var eased = Vector2.Zero;
        var predicted = new Vector2(float.NaN, float.NaN);
        for (float t = 0f; t < 4f; t += dt)
        {
            var request = Vector2.Zero;
            if (float.IsNaN(predicted.X))
            {
                request = w.Update(debt, v, eased.Length(), canWalk: true, dt);
                // Cut once the push runs at speed, its eased input caught up with the request: this update's request
                // ends now, as PredictedRest assumes.
                if (w.State == StanceWalkPhase.Push && eased.Length() > 0.99f && v.Length() > 1.9f)
                {
                    predicted = w.PredictedRest;
                    request = Vector2.Zero;
                }
            }
            for (int i = 0; i < 10; i++)
            {
                float h = dt / 10f;
                var step = late - eased;
                float most = Slew * h;
                eased += step.Length() > most ? step / step.Length() * most : step;
                v += (eased * 2f - v) * (1f - MathF.Exp(-h / 0.12f));
                debt -= v * h;
            }
            late = request;
        }
        Assert.False(float.IsNaN(predicted.X), "never ran at speed");
        Assert.True(
            Vector2.Distance(predicted, debt) <= 0.03f,
            $"predicted {predicted}, rested {debt}"
        );
    }

    public static TheoryData<float, bool> PlacedAtRates
    {
        get
        {
            var data = new TheoryData<float, bool>();
            foreach (float hz in Hz)
            {
                data.Add(hz, true);
                data.Add(hz, false);
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(PlacedAtRates))]
    public void APlacementMidPush_CoastsOutAsTheWalks_ThenRestsInsideStart(float hz, bool inside)
    {
        float dt = 1f / hz;
        // The view is placed on PredictedRest: the push ends and the coast stays the walk's own travel (Walking) until
        // the body is still. What the coast left is judged as any walk's: inside Start it rests, so the body stands
        // upright on it (#384, 0.125 m left a 19 degree bend); past it, the walk starts over with a new debt.
        var w = new StanceWalk();
        var debt = new Vector2(w.AtOnce + 0.2f, 0f);
        w.Update(debt, Vector2.Zero, 0f, true, dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        w.Placed();
        var coast = new Vector2(inside ? 0.275f : 0.35f, 0f);
        for (float t = 0f; t < 0.3f; t += dt)
        {
            Assert.Equal(Vector2.Zero, w.Update(coast, new Vector2(0.5f, 0f), 0f, true, dt));
            Assert.True(w.Walking);
            coast.X -= 0.5f * dt;
        }
        int rests = 0;
        for (float t = 0f; t < w.StillSeconds + 0.2f; t += dt)
        {
            Assert.Equal(Vector2.Zero, w.Update(coast, Vector2.Zero, 0f, true, dt));
            rests += w.RestedThisUpdate ? 1 : 0;
        }
        Assert.False(w.Walking);
        Assert.Equal(inside, coast.X <= w.Start);
        Assert.Equal(inside, w.Rested);
        Assert.Equal(inside ? 1 : 0, rests);
        Assert.False(w.Closed);
        Assert.False(w.Blocked);
        Assert.Equal(1, w.Pushes);
        // Idle, a placement starts over at once.
        var idle = new StanceWalk();
        Hold(idle, new Vector2(0.3f, 0f), w.StallSeconds + 2f, dt);
        idle.Placed();
        Assert.False(idle.Blocked);
    }

    /// <summary>What cuts a step short before it is judged.</summary>
    public enum Cut
    {
        /// <summary>A friend's shove, an item's knock, a slide.</summary>
        Outside,

        /// <summary>The feet left the ground (a drop off an edge), or a menu is open.</summary>
        Stays,

        /// <summary>The head's tracking was lost.</summary>
        Tracking,

        /// <summary>The stick took over.</summary>
        Stick,
    }

    [Theory]
    [InlineData(Cut.Outside, true)]
    [InlineData(Cut.Stays, true)]
    [InlineData(Cut.Tracking, true)]
    [InlineData(Cut.Stick, false)]
    public void AStepCutShort_IsJudgedOnceTheBodyStandsAgain(Cut cut, bool rests)
    {
        foreach (float hz in Hz)
        {
            float dt = 1f / hz;
            var w = new StanceWalk();
            w.Update(new Vector2(w.AtOnce + 0.1f, 0f), Vector2.Zero, 0f, true, dt);
            Assert.True(w.Walking);
            // The step stops 0.12 m off the view, where nothing walks it any more: left to the lean, the body stayed
            // bent until the next stick walk (#384).
            var left = new Vector2(0.12f, 0f);
            void Frame(bool held) =>
                Assert.Equal(
                    Vector2.Zero,
                    w.Update(
                        left,
                        Vector2.Zero,
                        0f,
                        canWalk: !held || cut is Cut.Outside or Cut.Tracking,
                        dt,
                        suppressed: held && cut == Cut.Outside,
                        tracked: !held || cut != Cut.Tracking,
                        stays: held && cut == Cut.Stays
                    )
                );
            for (float t = 0f; t < 0.5f; t += dt)
            {
                Frame(held: true);
                Assert.False(w.Walking);
                Assert.False(w.Rested);
            }
            int rested = 0;
            for (float t = 0f; t < w.Delay + w.SettleMax; t += dt)
            {
                Frame(held: false);
                rested += w.RestedThisUpdate ? 1 : 0;
            }
            Assert.Equal(rests, w.Rested);
            Assert.Equal(rests ? 1 : 0, rested);
            Assert.False(w.Walking);
            Assert.Equal(1, w.Pushes);
        }
    }

    [Fact]
    public void AStepCutShortPastStart_WaitsItsDelayAsANewDebt()
    {
        var w = new StanceWalk();
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, true, Dt);
        var left = new Vector2(0.3f, 0f);
        for (float t = 0f; t < 0.5f; t += Dt)
            w.Update(left, Vector2.Zero, 0f, true, Dt, suppressed: true);
        Assert.Equal(Vector2.Zero, Hold(w, left, w.Delay - 0.1f));
        Assert.False(w.Rested);
        Assert.False(w.Blocked);
        Assert.NotEqual(Vector2.Zero, Hold(w, left, w.StillSeconds + 0.2f));
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void OneCutFrameMidPush_JudgesWhereTheCoastEnds(float hz)
    {
        float dt = 1f / hz;
        // One frame on steep ground ends a push at 1 m/s with 0.2 m owed. The body coasts on to 0.09 m: read as a new
        // debt at 0.2 m, the cut was forgotten and the 0.09 m stayed with the lean.
        var w = new StanceWalk();
        var debt = new Vector2(w.AtOnce + 0.05f, 0f);
        w.Update(debt, Vector2.Zero, 0f, true, dt);
        debt.X = 0.2f;
        w.Update(debt, new Vector2(1f, 0f), 0f, true, dt, suppressed: true);
        Assert.False(w.Walking);
        for (float v = 1f; v > 0.01f; v *= MathF.Exp(-dt / 0.11f))
        {
            Assert.Equal(Vector2.Zero, w.Update(debt, new Vector2(v, 0f), 0f, true, dt));
            debt.X = MathF.Max(0.09f, debt.X - v * dt);
        }
        Hold(w, debt, w.StillSeconds + 0.2f, dt);
        Assert.True(w.Rested);
        Assert.Equal(1, w.Pushes);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void APlacementUnderAMovingHead_IsJudgedOnceTheHeadHolds(float hz)
    {
        float dt = 1f / hz;
        // The view jumps to the body mid-step and the player is still standing up, at 0.25 m/s for 0.5 s: the rest is
        // where the head stops, not where the body did.
        var w = new StanceWalk();
        w.Update(new Vector2(w.AtOnce + 0.1f, 0f), Vector2.Zero, 0f, true, dt);
        w.Placed();
        var debt = Vector2.Zero;
        var at = Vector2.Zero;
        for (float t = 0f; t < 2f; t += dt)
        {
            Assert.Equal(Vector2.Zero, w.Update(debt, Vector2.Zero, 0f, true, dt));
            if (w.RestedThisUpdate)
                at = debt;
            if (t < 0.5f)
                debt.X += 0.25f * dt;
        }
        Assert.True(w.Rested);
        Assert.InRange(debt.X - at.X, 0f, w.HoldBand);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void APlacementsCoast_PastALowLeanLimit_IsNoNewStep(float hz)
    {
        float dt = 1f / hz;
        // The lean limit at its lowest steps at once from 0.2 m, and a placement's coast is longer than that.
        var w = new StanceWalk();
        w.AtOnce = w.AtOnceFor(0.15f);
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, true, dt);
        w.Placed();
        var debt = new Vector2(0.28f, 0f);
        for (float v = 2f; v > 0.01f; v *= MathF.Exp(-dt / 0.11f))
        {
            Assert.Equal(Vector2.Zero, w.Update(debt, new Vector2(v, 0f), 0f, true, dt));
            debt.X -= v * dt;
        }
        Hold(w, debt, w.StillSeconds + 0.2f, dt);
        Assert.Equal(1, w.Pushes);
        Assert.False(w.Walking);
    }

    /// <summary>No frame of a held debt asks for a step.</summary>
    static void NoStep(StanceWalk w, Vector2 debt, float seconds)
    {
        for (float t = 0f; t < seconds; t += Dt)
        {
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt);
            Assert.False(w.Walking, $"a step after {t:0.00} s at {debt.X:0.00} m");
        }
    }

    /// <summary>A walk at rest <paramref name="left"/> m short of a head that leaned forward.</summary>
    static StanceWalk RestedShort(float left, float dt)
    {
        var w = new StanceWalk { MaxPushes = 1 };
        var debt = new Vector2(0.3f, 0f);
        w.AtOnce = 0.25f;
        w.Update(debt, Vector2.Zero, 0f, true, dt);
        debt.X = left;
        w.Update(debt, new Vector2(2f, 0f), 0f, true, dt);
        Hold(w, debt, w.SettleMax + 0.2f, dt);
        Assert.True(w.Rested);
        w.MaxPushes = 2;
        w.AtOnce = 0.35f;
        return w;
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void StandingUpFromAShortStep_StepsBack_InsideTheBand(float hz)
    {
        float dt = 1f / hz;
        // The lean's step fell 0.14 m short, so standing up ends 0.14 m off the other way, 0.28 m from where the body
        // rested: inside the band nothing stepped, and the body stayed bent back 15 degrees (#384, vr.45d).
        var w = RestedShort(0.14f, dt);
        var debt = new Vector2(0.14f, 0f);
        for (; debt.X > -0.14f; debt.X -= 0.5f * dt)
            Assert.Equal(Vector2.Zero, w.Update(debt, Vector2.Zero, 0f, true, dt));
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay - 0.1f, dt));
        Assert.True(w.Owes(debt));
        Assert.True(w.ToStep <= 0f);
        Assert.NotEqual(Vector2.Zero, Hold(w, debt, 0.2f + 2f * dt, dt));
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.True(w.Heading.X < 0f);
    }

    [Theory]
    [InlineData(0.1f, 0.03f)] // over the body: nothing is left to step under
    [InlineData(0.1f, -0.04f)]
    [InlineData(0.03f, -0.11f)] // 0.14 m off the rest: held in the band
    [InlineData(0.03f, 0.14f)]
    public void AHeadInsideTheBandOfItsRest_OwesNoStep(float left, float to)
    {
        var w = RestedShort(left, Dt);
        var debt = new Vector2(to, 0f);
        NoStep(w, debt, 10f);
        Assert.False(w.Owes(debt));
    }

    [Fact]
    public void TheStick_ForgetsWhereTheStepLeftTheBody()
    {
        // The stick brings the body under the head: a lean of 0.12 m after it is measured from there.
        foreach (bool leftFirst in new[] { true, false })
        {
            var w = RestedShort(0.12f, Dt);
            if (leftFirst)
                Hold(w, new Vector2(-0.12f, 0f), 0.2f);
            w.Update(Vector2.Zero, Vector2.Zero, 1f, canWalk: false, Dt);
            Hold(w, Vector2.Zero, 0.2f);
            NoStep(w, new Vector2(-0.12f, 0f), 10f);
        }
    }

    [Fact]
    public void AMenuOpenedWhileStandingUp_KeepsTheStepOwed()
    {
        var w = RestedShort(0.14f, Dt);
        var debt = new Vector2(-0.14f, 0f);
        Hold(w, debt, 0.5f);
        for (float t = 0f; t < 1f; t += Dt)
            w.Update(debt, Vector2.Zero, 0f, canWalk: false, Dt, stays: true);
        Assert.NotEqual(Vector2.Zero, Hold(w, debt, w.Delay + 0.1f));
    }

    [Fact]
    public void AHeadThatStoodOverTheBody_IsMeasuredFromThere()
    {
        // Rested 0.14 m short, then stood over the body: that is straight, and a 0.1 m lean from it is held in the band.
        var w = RestedShort(0.14f, Dt);
        Hold(w, new Vector2(-0.02f, 0f), w.Delay + 0.2f);
        NoStep(w, new Vector2(-0.1f, 0f), 10f);
    }

    [Fact]
    public void ARefusedChord_IsNotWalkedInsideTheBand()
    {
        // The ledge guard refused 0.25 m; the head moves 0.16 m back. Walking the 0.09 m left would go toward the edge.
        var w = new StanceWalk();
        Hold(w, Vector2.Zero, 0.2f);
        w.Refused(new Vector2(0.25f, 0f));
        Hold(w, new Vector2(0.25f, 0f), 0.5f);
        Assert.True(w.Rested);
        NoStep(w, new Vector2(0.09f, 0f), 10f);
    }

    [Theory]
    [MemberData(nameof(PlacedAtRates))]
    public void StandingUpFromAStepThatGaveUpInsideTheLean_PlacesNoView(float hz, bool near)
    {
        float dt = 1f / hz;
        // #384's round: the step under the lean gave up 0.228 m short, and standing up moved the head 0.3 m away over
        // 0.6 s. Between the 0.361 m lean limit and the 0.378 m where the walk re-arms the debt read as stuck: the
        // screen went black and the view was placed on the body while it stepped.
        const float limit = 0.361f;
        var w = new StanceWalk();
        w.AtOnce = w.AtOnceFor(limit);
        // Given up just inside the limit, the head passes it while its hold still counts.
        var debt = new Vector2(near ? 0.35f : 0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * dt, dt);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, dt);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, dt);
        Assert.Equal(StanceBlock.Exhausted, w.Reason);
        var gaveUp = debt.X;
        Assert.InRange(gaveUp, w.Start, limit);
        Hold(w, debt, w.Delay + 0.5f, dt);
        Assert.False(w.StuckPast(limit, gaveUp));
        while (!w.Walking)
        {
            debt.X += 0.5f * dt;
            w.Update(debt, Vector2.Zero, 0f, true, dt);
            Assert.False(w.StuckPast(limit, debt.X), $"stuck at {debt.X:0.000} m");
            Assert.True(debt.X < 1f, "never walked");
        }
    }

    [Fact]
    public void AHeadThatHoldsPastTheLean_FromAStepThatGaveUp_IsStuck()
    {
        // 0.12 m on from the 0.3 m where the pushes ran out: no step re-arms there, so the view comes to the body.
        const float limit = 0.35f;
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, Dt);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, Dt);
        Assert.Equal(StanceBlock.Exhausted, w.Reason);
        Assert.InRange(debt.X, w.Start, limit);
        debt.X += 0.12f;
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay - 0.1f));
        Assert.True(w.Blocked);
        Assert.False(w.StuckPast(limit, debt.X));
        Hold(w, debt, 0.3f);
        Assert.True(w.StuckPast(limit, debt.X));
    }

    [Theory]
    [InlineData(0.3f)]
    [InlineData(0.62f)]
    public void AWallThatStopsTheStep_IsStuck_PastTheLean(float stopped)
    {
        // The body is held where it is: past the lean limit the view has to come to it, wherever the step stopped.
        const float limit = 0.35f;
        var w = new StanceWalk();
        var debt = new Vector2(stopped, 0f);
        Hold(w, debt, w.Delay + w.StallSeconds + 0.2f);
        Assert.Equal(StanceBlock.Stalled, w.Reason);
        Assert.Equal(stopped > limit, w.StuckPast(limit, stopped));
        debt.X = MathF.Max(stopped, limit) + 0.02f;
        w.Update(debt, Vector2.Zero, 0f, true, Dt);
        Assert.True(w.StuckPast(limit, debt.X));
    }

    [Fact]
    public void AStepThatGaveUpPastTheLean_IsStuck()
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.5f, 0f);
        w.Update(debt, Vector2.Zero, 0f, true, Dt);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, Dt);
        PushAndSettle(w, ref debt, back: 1f, viewMoves: 0f, Dt);
        Assert.Equal(StanceBlock.Exhausted, w.Reason);
        Assert.True(debt.X > 0.35f);
        Assert.True(w.StuckPast(0.35f, debt.X));
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ToStep_IsTheDistanceToStart_FromTheRestPointAfterARest(float hz)
    {
        float dt = 1f / hz;
        var w = new StanceWalk();
        w.Update(new Vector2(0.1f, 0f), Vector2.Zero, 0f, true, dt);
        TestUtil.Near(w.Start - 0.1f, w.ToStep, 1e-5f);
        var rest = new Vector2(0.04f, 0f);
        var r = Settling(rest);
        Hold(r, rest, r.SettleMax + dt, dt);
        Assert.True(r.Rested);
        r.Update(rest + new Vector2(0f, 0.04f), Vector2.Zero, 0f, true, dt);
        TestUtil.Near(r.Start - 0.04f, r.ToStep, 1e-5f);
    }

    // ---------------------------------------------------------------- the step warning's distance (WarnToStep)

    /// <summary>A walk rested on a 0.13 m leftover, as vr.301's 0.6 m step began (0.132 m):
    /// one push of one, which settles short and rests inside Start.</summary>
    static StanceWalk RestedAt(Vector2 rest)
    {
        var w = new StanceWalk { MaxPushes = 1 };
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        w.Update(rest, new Vector2(2f, 0f), 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Hold(w, rest, w.SettleMax + Dt);
        Assert.True(w.Rested);
        Assert.False(w.Walking);
        return w;
    }

    /// <summary>Moves the debt from <paramref name="debt"/> at <paramref name="velocity"/> (m/s) for
    /// <paramref name="seconds"/>, calling <paramref name="each"/> after every update.</summary>
    static Vector2 Move(
        StanceWalk w,
        Vector2 debt,
        Vector2 velocity,
        float seconds,
        float dt,
        Action<StanceWalk, Vector2> each = null
    )
    {
        for (float t = 0f; t < seconds; t += dt)
        {
            debt += velocity * dt;
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, dt);
            each?.Invoke(w, debt);
        }
        return debt;
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void AHeadMovingOn_WarnsOnlyForTheAtOnceStep(float hz)
    {
        // vr.301: the head moved sideways at 0.6 m/s off a 0.132 m rest, and the warning ticked 5 times for the delayed
        // step, which a moving head never meets (the user's rule: no false-positive ticks). Only the at-once step can
        // come, so the warning reads its distance until the debt is within Stretch of it.
        float dt = 1f / hz;
        var w = RestedAt(new Vector2(0.13f, 0f));
        bool toStepInStretch = false;
        Move(
            w,
            new Vector2(0.13f, 0f),
            new Vector2(0f, 0.6f),
            0.6f,
            dt,
            (s, d) =>
            {
                if (s.Walking || d.Length() >= s.AtOnce - StepWarn.Stretch)
                    return;
                toStepInStretch |= s.ToStep <= StepWarn.Stretch;
                Assert.True(
                    s.WarnToStep > StepWarn.Stretch,
                    $"{hz} Hz: warn {s.WarnToStep:0.000} at {d.Length():0.000} m"
                );
            }
        );
        Assert.True(toStepInStretch, $"{hz} Hz: the delayed step's distance never reached Stretch");
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void AHeadThatHolds_WarnsForTheDelayedStep(float hz)
    {
        float dt = 1f / hz;
        var w = RestedAt(new Vector2(0.13f, 0f));
        var debt = Move(w, new Vector2(0.13f, 0f), new Vector2(0f, 0.6f), 0.18f, dt);
        Hold(w, debt, 0.3f, dt);
        Assert.Equal(w.ToStep, w.WarnToStep);
        Assert.True(w.WarnToStep <= StepWarn.Stretch, $"{hz} Hz: warn {w.WarnToStep:0.000}");
    }

    [Fact]
    public void ARefusalRest_WithTheHeadMoving_WarnsForNoStep()
    {
        // A refusal's rest is never walked at once, and a moving head waits out no delay: no step can come.
        var w = RefusedIdle(new Vector2(-0.2f, 0.05f), out _);
        var debt = new Vector2(-0.2f, 0.124f);
        Move(w, debt, new Vector2(0.6f, 0f), 0.12f, Dt);
        Assert.True(w.Rested);
        Assert.True(float.IsPositiveInfinity(w.WarnToStep), $"warn {w.WarnToStep}");
    }

    [Fact]
    public void ASnapDuringASlowLean_IsNoHeadSpeed()
    {
        // The debt's kept part turns with a snap (TurnRest): a jump of 2 Start sin(15) in one frame, which read as head
        // speed would quiet the warning.
        var w = new StanceWalk();
        var debt = Move(w, Vector2.Zero, new Vector2(0.07f, 0f), 1.7f, Dt);
        w.Turn(30f);
        var turned = BodyStance.TurnRest(new Vector3(debt.X, 0f, debt.Y), 30f, w.Start);
        Move(
            w,
            new Vector2(turned.X, turned.Z),
            new Vector2(0.07f, 0f),
            0.3f,
            Dt,
            (s, _) => Assert.Equal(s.ToStep, s.WarnToStep)
        );
    }

    [Fact]
    public void Reset_ForgetsTheHeadSpeed()
    {
        var w = new StanceWalk();
        var debt = Move(w, Vector2.Zero, new Vector2(0.6f, 0f), 0.15f, Dt);
        Assert.NotEqual(w.ToStep, w.WarnToStep);
        w.Reset();
        w.Update(debt + new Vector2(0f, 0.05f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(w.ToStep, w.WarnToStep);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ASlowLean_WarnsForTheDelayedStep(float hz)
    {
        float dt = 1f / hz;
        var w = new StanceWalk();
        Move(
            w,
            Vector2.Zero,
            new Vector2(0.07f, 0f),
            3f,
            dt,
            (s, _) => Assert.Equal(s.ToStep, s.WarnToStep)
        );
    }

    // ---------------------------------------------------------------- refused chords (Refused)

    /// <summary>An idle walk at (0, 0.074) given a refused <paramref name="chord"/>, then held on the debt it leaves for
    /// <see cref="StanceWalk.Delay"/> + 1 s; the last request.</summary>
    static StanceWalk RefusedIdle(Vector2 chord, out Vector2 last)
    {
        var w = new StanceWalk();
        Hold(w, new Vector2(0f, 0.074f), 1f);
        w.Refused(chord);
        last = Hold(w, chord + new Vector2(0f, 0.074f), w.Delay + 1f);
        return w;
    }

    [Fact]
    public void ARefusedChord_RestsAnIdleWalk()
    {
        // vr.307: a refused 0.196 m chord walked toward the edge after Delay.
        var w = RefusedIdle(new Vector2(-0.2f, 0.05f), out var last);
        Assert.Equal(Vector2.Zero, last);
        Assert.True(w.Rested);
        Assert.False(w.Walking);
        TestUtil.Near(w.Start - 0.074f, w.ToStep, 1e-3f);
    }

    [Fact]
    public void ARefusedChordPastAtOnce_WalksNothing()
    {
        var chord = new Vector2(-0.45f, 0f);
        var w = RefusedIdle(chord, out var last);
        Assert.True((chord + new Vector2(0f, 0.074f)).Length() > w.AtOnceFor(0.36f));
        Assert.Equal(Vector2.Zero, last);
        Assert.True(w.Rested);
        Assert.False(w.Walking);
    }

    [Fact]
    public void AfterARefusedChord_ALeanStartOffIt_WalksAfterDelay()
    {
        var chord = new Vector2(-0.2f, 0.05f);
        var w = RefusedIdle(chord, out _);
        var lean = chord + new Vector2(0f, 0.2f);
        Assert.Equal(Vector2.Zero, Hold(w, lean, w.Delay - 0.1f));
        Assert.NotEqual(Vector2.Zero, Hold(w, lean, 0.2f));
    }

    [Fact]
    public void AfterARefusedChord_TheHeadComingBack_WalksNothing()
    {
        var w = RefusedIdle(new Vector2(-0.2f, 0.05f), out _);
        Assert.Equal(Vector2.Zero, Hold(w, Vector2.Zero, 3f));
        Assert.False(w.Walking);
        TestUtil.Near(w.Start, w.ToStep, 1e-5f);
    }

    [Fact]
    public void ARefusedChord_OnARestedLeftover_MovesItsRestPoint()
    {
        var p = new Vector2(0.04f, 0f);
        var w = Settling(p);
        Hold(w, p, w.SettleMax + Dt);
        Assert.True(w.Closed);
        var r = new Vector2(0f, 0.1f);
        w.Refused(r);
        var debt = p + r + new Vector2(0.03f, 0f);
        Assert.Equal(Vector2.Zero, w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt));
        Assert.True(w.Rested);
        Assert.False(w.Closed);
        TestUtil.Near(w.Start - Vector2.Distance(debt, p + r), w.ToStep, 1e-5f);
    }

    [Fact]
    public void ARefusedChord_ZeroOrNaN_IsIgnored()
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.2f, 0f);
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay - 0.1f));
        w.Refused(Vector2.Zero);
        w.Refused(new Vector2(float.NaN, 0f));
        Assert.False(w.Rested);
        Assert.NotEqual(Vector2.Zero, Hold(w, debt, 0.2f));
    }

    /// <summary>A refusal booked on a push: the walk ends as a rest on the whole debt on that update, and stays.</summary>
    static void AssertRefusalEndsThePush(StanceWalk w, Vector2 debt, Vector2 chord)
    {
        Assert.Equal(StanceWalkPhase.Push, w.State);
        w.Refused(chord);
        debt += chord;
        Assert.Equal(Vector2.Zero, w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt));
        Assert.True(w.RestedThisUpdate);
        Assert.True(w.Rested);
        Assert.False(w.Walking);
        TestUtil.Near(w.Start, w.ToStep, 1e-4f);
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay + 1f));
        Assert.True(w.Rested);
    }

    [Fact]
    public void ARefusedChord_InAPush_RestsTheWalk()
    {
        // A push holds its pieces (PivotQueue.Step), so a refusal it sees landed the frame before it began: one booked
        // a frame late, which the push would walk toward the ledge.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        AssertRefusalEndsThePush(w, debt, new Vector2(0f, -0.37f));
    }

    [Fact]
    public void ARefusedChord_OnAFollowUpPushsFirstFrame_RestsTheWalk()
    {
        // Pieces land in a settle; the refusal reaches the walk an update later, when the settle may have begun the
        // next push.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            w.Update(debt, new Vector2(0.5f, 0f), 0f, canWalk: true, Dt);
            debt.X -= 0.5f * Dt;
        }
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        Assert.True(debt.Length() > w.HoldBand, $"{debt.Length():0.000}");
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Settle; i++)
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(2, w.Pushes);
        AssertRefusalEndsThePush(w, debt, new Vector2(0f, -0.37f));
    }

    [Fact]
    public void ARefusedChord_InTheSettle_RestsTheWalk()
    {
        // Pieces queued during a push land in its settle, and a walk that went on would walk the refused chord, at once
        // past AtOnce.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            w.Update(debt, new Vector2(0.5f, 0f), 0f, canWalk: true, Dt);
            debt.X -= 0.5f * Dt;
        }
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        w.Refused(new Vector2(0f, -0.37f));
        debt += new Vector2(0f, -0.37f);
        Assert.True(debt.Length() > w.AtOnce);
        Assert.Equal(Vector2.Zero, w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt));
        Assert.True(w.RestedThisUpdate);
        Assert.True(w.Rested);
        Assert.False(w.Walking);
        TestUtil.Near(w.Start, w.ToStep, 1e-4f);
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay + 1f));
        Assert.True(w.Rested);
    }

    [Fact]
    public void HeldDrift_IsWhatTheHoldTests()
    {
        // The hold-restart trace (vr.54) reads the drift the hold compares.
        var w = new StanceWalk();
        var debt = new Vector2(0.2f, 0f);
        Hold(w, debt, 0.3f);
        TestUtil.Near(0f, w.HeldDrift.Length(), 1e-5f);
        var v = new Vector2(0.02f, 0f);
        int n = (int)(0.5f / Dt);
        for (int i = 0; i < n; i++)
            w.Update(debt, v, 0f, canWalk: true, Dt);
        // The last update's step counts from the next one on.
        TestUtil.Near(v.X * (n - 1) * Dt, w.HeldTravel.X, 1e-4f);
        TestUtil.Near(w.HeldTravel.X, w.HeldDrift.X, 1e-5f);
        Assert.True(w.HeldSeconds > 0f);
        w.Update(debt + new Vector2(0f, 0.06f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(0f, w.HeldSeconds);
        Assert.True(w.HeldDrift.Length() > w.HoldBand, $"{w.HeldDrift.Length():0.000}");
    }

    /// <summary>A walk at rest on a refused (-0.37, 0) chord: held at (0, 0), refused, then held on the chord.</summary>
    static StanceWalk RefusedAtTheChord()
    {
        var w = new StanceWalk();
        Hold(w, Vector2.Zero, 0.5f);
        w.Refused(new Vector2(-0.37f, 0f));
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(-0.37f, 0f), 0.5f));
        Assert.True(w.Rested);
        return w;
    }

    [Fact]
    public void AReArmedRefusal_ALeanOffItsPoint_WaitsTheDelay()
    {
        var w = RefusedAtTheChord();
        var lean = new Vector2(-0.37f, 0.16f);
        Assert.True(lean.Length() > w.AtOnce);
        Assert.Equal(Vector2.Zero, w.Update(lean, Vector2.Zero, 0f, canWalk: true, Dt));
        Assert.False(w.Rested);
        Assert.Equal(Vector2.Zero, Hold(w, lean, w.Delay - 0.1f));
        Assert.NotEqual(Vector2.Zero, Hold(w, lean, 0.2f));
    }

    [Fact]
    public void AReArmedRefusal_PastAtOnceFromItsPoint_WalksAtOnce()
    {
        var w = RefusedAtTheChord();
        Assert.NotEqual(
            Vector2.Zero,
            w.Update(new Vector2(-0.37f, 0.40f), Vector2.Zero, 0f, canWalk: true, Dt)
        );
    }

    [Fact]
    public void AReArmedRefusal_IsForgottenAfterTheStick()
    {
        var w = RefusedAtTheChord();
        var lean = new Vector2(-0.37f, 0.16f);
        Assert.Equal(Vector2.Zero, w.Update(lean, Vector2.Zero, 0f, canWalk: true, Dt));
        w.Update(lean, Vector2.Zero, 0f, canWalk: false, Dt);
        Assert.NotEqual(Vector2.Zero, w.Update(lean, Vector2.Zero, 0f, canWalk: true, Dt));
    }

    [Fact]
    public void AReArmedRefusal_ASecondRefusal_KeepsTheFirstPoint()
    {
        var w = RefusedAtTheChord();
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(-0.37f, 0.16f), 0.5f));
        Assert.False(w.Rested);
        w.Refused(new Vector2(0f, -0.1f));
        // 0.16 m from the new point (-0.37, -0.1), though the whole debt is past AtOnce.
        var debt = new Vector2(-0.37f, 0.06f);
        Assert.True(debt.Length() > w.AtOnce);
        Assert.Equal(Vector2.Zero, w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt));
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay - 0.1f));
    }

    [Fact]
    public void AReArmedRefusalRest_BackOnItsPoint_RestsOnTheRefusal()
    {
        var w = RefusedAtTheChord();
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(-0.37f, 0.16f), 0.5f));
        Assert.False(w.Rested);
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(-0.37f, 0.01f), w.Delay + 1f));
        Assert.True(w.Rested);
    }

    [Fact]
    public void ARefusalRest_TheStickBeforeItsReArm_IsNotRestedAgain()
    {
        // vr.309-wall: the stick brings the body back under the head, so the refused point no longer marks where it
        // stood.
        var w = new StanceWalk();
        Hold(w, Vector2.Zero, 0.5f);
        w.Refused(new Vector2(0.3f, 0f));
        w.Update(new Vector2(0.3f, 0f), Vector2.Zero, 0f, canWalk: false, Dt);
        Assert.Equal(Vector2.Zero, Hold(w, new Vector2(0.1f, 0f), 0.5f));
        Assert.False(w.Rested);
        var back = new Vector2(0.3f, 0.01f);
        Assert.Equal(Vector2.Zero, w.Update(back, Vector2.Zero, 0f, canWalk: true, Dt));
        Assert.False(w.Rested);
        Assert.Equal(Vector2.Zero, Hold(w, back, w.Delay - 0.1f));
        Assert.NotEqual(Vector2.Zero, Hold(w, back, 0.2f));
    }

    // ---------------------------------------------------------------- a rest the head comes back to

    /// <summary>A short rest as <see cref="ASnapAfterARest_KeepsTheRest"/> builds it, at <paramref name="p"/>, then a lean
    /// <paramref name="lean"/> Start off it, held 1 s so the rest re-arms.</summary>
    static StanceWalk ReArmedRest(out Vector2 p, out Vector2 lean)
    {
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        Hold(w, debt, w.Delay + 3f * Dt);
        for (int i = 0; i < 20 && w.Walking; i++)
            PushAndSettle(w, ref debt, back: 0f, viewMoves: 0.045f);
        Assert.True(w.Rested && !w.Closed, $"rested {w.Rested}, closed {w.Closed}");
        Assert.InRange(debt.Length(), 0.08f, w.Start);
        p = debt;
        lean = p + new Vector2(0f, 0.2f);
        Assert.True(lean.Length() < w.AtOnce);
        Assert.True(Vector2.Distance(lean, p) > w.Start);
        Assert.Equal(Vector2.Zero, Hold(w, lean, 1f));
        Assert.False(w.Rested);
        return w;
    }

    [Fact]
    public void AReArmedRest_TheHeadBackWithinHoldBand_RestsAgain()
    {
        // vr.45 -> vr.45b: a re-armed 0.102 m leftover the head came back to ticked the step warning. The user's
        // decision: it rests again.
        var w = ReArmedRest(out var p, out _);
        Assert.True(w.Start - w.HoldBand > StepWarn.Stretch + StepWarn.OffMargin);
        var back = p + new Vector2(0.01f, 0.01f);
        for (float t = 0f; t < 3f; t += Dt)
        {
            Assert.Equal(Vector2.Zero, w.Update(back, Vector2.Zero, 0f, canWalk: true, Dt));
            Assert.True(w.ToStep >= w.Start - w.HoldBand, $"{w.ToStep:0.000} at {t:0.00}");
        }
        Assert.True(w.Rested);
        Assert.False(w.Closed);
    }

    [Fact]
    public void AReArmedRest_BackOutsideHoldBand_StaysArmed()
    {
        var w = ReArmedRest(out var p, out _);
        var back = p + new Vector2(0f, 0.08f);
        Assert.Equal(Vector2.Zero, Hold(w, back, 1f));
        Assert.False(w.Rested);
        TestUtil.Near(w.Start - back.Length(), w.ToStep, 1e-4f);
    }

    [Fact]
    public void AReArmedRest_AfterAReset_IsForgotten()
    {
        var w = ReArmedRest(out var p, out _);
        w.Reset();
        Hold(w, p, 1f);
        Assert.False(w.Rested);
    }

    [Fact]
    public void AReArmedRest_TurnsWithARigTurn()
    {
        var w = ReArmedRest(out var p, out _);
        w.Turn(90f);
        Hold(w, TurnDebt(w, p, 90f), 1f);
        Assert.True(w.Rested);
    }

    // ---------------------------------------------------------------- a rest whose debt is past the band (#425)

    /// <summary>A walk on a body point, rested <paramref name="left"/> m short of a head ahead along +x after its one
    /// push; the body stands at <paramref name="body"/>.</summary>
    static StanceWalk RestedShortOnABody(float left, out Vector2 body)
    {
        var w = new StanceWalk { MaxPushes = 1 };
        body = Vector2.Zero;
        Body(w, new Vector2(0.5f, 0f), body);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        body = new Vector2(0.5f - left, 0f);
        Body(w, new Vector2(left, 0f), body, new Vector2(2f, 0f));
        Assert.Equal(StanceWalkPhase.Settle, w.State);
        for (float t = 0f; t < w.SettleMax + Dt; t += Dt)
            Body(w, new Vector2(left, 0f), body);
        Assert.True(w.Rested && !w.Closed);
        w.MaxPushes = 2;
        return w;
    }

    [Fact]
    public void AHeadThatMovesOnFromAShortRest_InsideStartOfIt_IsStillWalked()
    {
        // #425, vr.301b: a walk rested 0.114 m short, the head moved on to 0.24 m and stood still, 0.13 m off the rest
        // point and under AtOnce: no push in 8 s, and the body stayed behind until something else moved it.
        var w = RestedShortOnABody(0.13f, out var body);
        var debt = new Vector2(0.13f, 0f);
        for (; debt.X < 0.26f; debt.X += 0.3f * Dt)
            Assert.Equal(Vector2.Zero, Body(w, debt, body));
        Assert.True(debt.Length() < w.AtOnce);
        Assert.True(Vector2.Distance(debt, new Vector2(0.13f, 0f)) < w.Start);
        float first = float.NaN;
        for (float t = 0f; t < 8f && float.IsNaN(first); t += Dt)
        {
            if (Body(w, debt, body) != Vector2.Zero)
                first = t;
        }
        // vr.301b's limit: the delay and a second.
        Assert.True(
            first <= w.Delay + 1f,
            $"first push {first:0.00} s after the head stopped; rested {w.Rested}, held {w.HeldSeconds:0.00} s, to-step {w.ToStep:0.000}"
        );
        Assert.False(w.Rested);
        Assert.Equal(1, w.Pushes);
        Assert.True(w.Heading.X > 0f);
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ARestsDebtPastTheBand_IsWalkedAfterTheDelay_AsANewWalk(float hz)
    {
        float dt = 1f / hz;
        // 0.03 m on from a 0.13 m rest: past the band, so the body is owed as for any debt.
        var w = RestedAt(new Vector2(0.13f, 0f));
        w.MaxPushes = 2;
        var debt = new Vector2(0.16f, 0f);
        Assert.Equal(Vector2.Zero, Hold(w, debt, w.Delay - 0.1f, dt));
        Assert.True(w.Rested);
        Assert.False(w.Holds(debt));
        Assert.True(w.ToStep <= 0f, $"to-step {w.ToStep:0.000}");
        Assert.NotEqual(Vector2.Zero, Hold(w, debt, 0.2f + 2f * dt, dt));
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.False(w.Rested);
        Assert.Equal(1, w.Pushes);
    }

    /// <summary>The step warning on a walk as LocomotionInput drives it (<see cref="StanceWalk.WarnToStep"/>, quiet
    /// while the walk is blocked, suppressed or walking), noting the first tick.</summary>
    sealed class WarnLog
    {
        readonly StepWarn _warn = new();

        internal int Ticks => _warn.Ticks;

        /// <summary>When the first tick went out, and how long the debt had then held (s); NaN before it.</summary>
        internal float FirstAt { get; private set; } = float.NaN;
        internal float FirstHeld { get; private set; } = float.NaN;

        internal void Read(StanceWalk w, float now)
        {
            bool quiet = w.Blocked || w.Reason == StanceBlock.Suppressed;
            if (!_warn.Update(now, w.WarnToStep, quiet, w.Walking) || Ticks > 1)
                return;
            FirstAt = now;
            FirstHeld = w.HeldSeconds;
        }
    }

    [Theory]
    [MemberData(nameof(Rates))]
    public void ARestsDebtHeldPastTheBand_IsWarnedForTheLeadOnly_ThenStepped(float hz)
    {
        float dt = 1f / hz;
        // The user's rule: a tick means a step is coming. A head 0.05 m on from a 0.13 m rest, as far as a sway takes
        // it, is stepped after the delay like any debt once it stands still, and warned only for the last RestWarnLead
        // of it (a fresh debt ticks through its whole delay: 13 ticks over 1.29 s at 90 Hz).
        var w = RestedShortOnABody(0.13f, out var body);
        var log = new WarnLog();
        var debt = new Vector2(0.13f, 0f);
        float now = 0f;
        float pushAt = float.NaN;
        for (int i = 0; i < 20f * hz && float.IsNaN(pushAt); i++)
        {
            now += dt;
            debt.X = MathF.Min(0.18f, debt.X + 0.3f * dt);
            if (w.Update(debt, Vector2.Zero, 0f, canWalk: true, dt, body: body) != Vector2.Zero)
                pushAt = now;
            log.Read(w, now);
        }
        Assert.False(float.IsNaN(pushAt), $"{hz} Hz: no push");
        float quiet = w.Delay - StanceWalk.RestWarnLead;
        Assert.InRange(log.Ticks, 2, 4);
        Assert.InRange(
            log.FirstHeld,
            quiet + StepWarn.Dwell - 1e-3f,
            quiet + StepWarn.Dwell + 3f * dt
        );
        // Every tick is followed by its step within the lead.
        Assert.InRange(
            pushAt - log.FirstAt,
            dt,
            StanceWalk.RestWarnLead - StepWarn.Dwell + 2f * dt
        );
        Assert.Equal(1, w.Pushes);
    }

    [Fact]
    public void AHeadThatMovedOnFromItsRest_PastTheBand_IsWarnedThroughItsDelay_LikeAnyStep()
    {
        // #425's own case: 0.13 m on from the rest the debt reads in the warning's stretch from the rest point, as it
        // did before, and now the step it warns of comes (it ticked for 8 s and no step came).
        var w = RestedShortOnABody(0.13f, out var body);
        var log = new WarnLog();
        var debt = new Vector2(0.13f, 0f);
        float now = 0f;
        float pushAt = float.NaN;
        for (int i = 0; i < 20f / Dt && float.IsNaN(pushAt); i++)
        {
            now += Dt;
            debt.X = MathF.Min(0.26f, debt.X + 0.3f * Dt);
            if (Body(w, debt, body) != Vector2.Zero)
                pushAt = now;
            log.Read(w, now);
        }
        Assert.False(float.IsNaN(pushAt));
        Assert.InRange(log.FirstHeld, 0f, StepWarn.Dwell + 0.1f);
        Assert.InRange(pushAt - log.FirstAt, 1f, w.Delay);
        Assert.True(log.Ticks >= 6, $"{log.Ticks} ticks");
    }

    [Theory]
    [InlineData(0.04f, 3f)]
    [InlineData(0.03f, 3f)]
    [InlineData(0.04f, 2f)]
    [InlineData(0.06f, 3f)]
    public void AHeadSwayingPastTheBandOnAShortRest_IsNeitherWarnedNorStepped(
        float sway,
        float period
    )
    {
        // A head swaying about a 0.13 m rest stands past the band 0.7 to 1.2 s of every cycle (0.04 m every 3 s: 1 s),
        // never for the delay: no step comes, so no tick may (read as owed from the first frame past the band, the
        // 0.04 m sway ticked 7 times a cycle). The warning covers a stand past the band up to the delay less
        // RestWarnLead, and its own dwell after that.
        foreach (float hz in Hz)
        {
            float dt = 1f / hz;
            var w = RestedShortOnABody(0.13f, out var body);
            var log = new WarnLog();
            float past = 0f;
            float pastMost = 0f;
            for (float t = 0f; t < 30f; t += dt)
            {
                var debt = new Vector2(0.13f + sway * MathF.Sin(MathF.PI * 2f * t / period), 0f);
                var request = w.Update(debt, Vector2.Zero, 0f, canWalk: true, dt, body: body);
                Assert.Equal(Vector2.Zero, request);
                log.Read(w, t);
                past = debt.X > w.Start ? past + dt : 0f;
                pastMost = MathF.Max(pastMost, past);
            }
            Assert.True(w.Rested, $"{hz} Hz");
            Assert.InRange(pastMost, 0.6f, w.Delay - StanceWalk.RestWarnLead + StepWarn.Dwell);
            Assert.True(
                log.Ticks == 0,
                $"{hz} Hz: {log.Ticks} ticks, past the band {pastMost:0.00} s at most"
            );
        }
    }

    [Fact]
    public void ABodyCreepingPastTheBandFromItsRest_UnderAStillHead_IsWarnedThenWalked()
    {
        // A body that creeps on after its rest, as the neon session's did (0.135 m rested, 0.165-0.19 m 1.5 s later):
        // the view is still through the creep, so the hold runs from the frame the debt passes the band.
        var w = RestedShortOnABody(0.13f, out var body);
        var debt = new Vector2(0.13f, 0f);
        var log = new WarnLog();
        float past = float.NaN;
        float first = float.NaN;
        for (float t = 0f; t < 8f && float.IsNaN(first); t += Dt)
        {
            bool creeping = debt.X < 0.19f;
            if (creeping)
            {
                debt.X += 0.03f * Dt;
                body.X -= 0.03f * Dt;
            }
            if (float.IsNaN(past) && debt.X > w.Start)
                past = t;
            if (Body(w, debt, body, new Vector2(creeping ? -0.03f : 0f, 0f)) != Vector2.Zero)
                first = t;
            log.Read(w, t);
        }
        Assert.InRange(first - past, w.Delay - 0.05f, w.Delay + 0.05f);
        Assert.InRange(log.Ticks, 2, 4);
        Assert.InRange(first - log.FirstAt, Dt, StanceWalk.RestWarnLead - StepWarn.Dwell + 2f * Dt);
    }

    [Theory]
    [InlineData(0.1f, 0.04f)]
    [InlineData(0.13f, 0.015f)]
    public void AHeadSwayingOnAShortRest_InsideTheBand_IsNeitherSteppedNorWarned(
        float left,
        float sway
    )
    {
        // The user's rule (vr.45b): a head standing where its walk rested gets no tick and no step, though the
        // leftover lies in the warning's stretch.
        var rest = new Vector2(left, 0f);
        var w = RestedAt(rest);
        w.MaxPushes = 2;
        var log = new WarnLog();
        for (float t = 0f; t < 30f; t += Dt)
        {
            var debt = rest + new Vector2(sway * MathF.Sin(MathF.PI * 2f * t / 3f), 0f);
            Assert.Equal(Vector2.Zero, w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt));
            log.Read(w, t);
        }
        Assert.True(w.Rested);
        Assert.Equal(0, log.Ticks);
    }

    [Fact]
    public void Holds_IsARestsDebtInTheBand_AndARefusalsAnywhere()
    {
        var w = RestedAt(new Vector2(0.13f, 0f));
        Assert.True(w.Holds(new Vector2(0.14f, 0f)));
        Assert.False(w.Holds(new Vector2(0.16f, 0f)));
        Assert.False(new StanceWalk().Holds(new Vector2(0.1f, 0f)));
        // A refused chord's rest stands over an edge (vr.307): past the band it is no step toward it, however long.
        var chord = new Vector2(-0.2f, 0.05f);
        var r = RefusedIdle(chord, out _);
        var debt = chord + new Vector2(0f, 0.074f);
        Assert.True(debt.Length() > r.Start && debt.Length() < r.AtOnce);
        Assert.True(r.Holds(debt));
        NoStep(r, debt, 10f);
        Assert.True(r.Rested);
        TestUtil.Near(r.Start - 0.074f, r.ToStep, 1e-3f);
        Assert.Equal(r.ToStep, r.WarnToStep);
    }

    [Theory]
    [MemberData(nameof(SettleRates))]
    public void ABodyThatCreepsBackEveryTime_IsWalkedAgainOnlyEveryFewSeconds(float hz)
    {
        // The worst case for a rest that ends past the band: feet that pull the body all the way back, slowly, after
        // every walk. Each new walk waits for the creep to pass the band and then its delay, so peers see a walk about
        // every 5 s, never a shuffle; the old rule left this body 0.25 m behind for good after one walk (pull 0.5).
        foreach (float pull in new[] { 0.3f, 0.5f })
        {
            var r = new RoomWalker(hz) { PullBack = pull };
            r.Move(StepSpeed, 0.25f / 0.6f);
            r.Hold(30f);
            Assert.True(
                r.Walks <= 7 && r.Pushes <= 14,
                $"{hz} Hz, pull {pull}: {r.Walks} walks, {r.Pushes} pushes in 30 s"
            );
            Assert.False(r.EverBlocked);
            if (pull == 0.5f)
                Assert.True(r.Walks >= 2, $"{hz} Hz: {r.Walks} walks");
            // No more ticks a walk than a fresh debt's stretch and delay give (13.4 at most here); at 36 and 90 Hz the
            // old rule ticked 85 to 99 times for one to three walks.
            Assert.True(
                r.Ticks <= 15 * r.Walks,
                $"{hz} Hz, pull {pull}: {r.Ticks} ticks for {r.Walks} walks"
            );
        }
    }

    // ---------------------------------------------------------------- the hold's body point (body mode)

    /// <summary>One body-mode update: the hold reads <paramref name="body"/>, never the velocity.</summary>
    static Vector2 Body(StanceWalk w, Vector2 debt, Vector2 body, Vector2 velocity = default) =>
        w.Update(debt, velocity, 0f, canWalk: true, Dt, body: body);

    /// <summary>A standing ragdoll's velocity: a 0.1 m/s square wave every 0.1 s on a 0.05 m/s bias, 0.075 m over the
    /// delay, past HoldBand.</summary>
    static Vector2 RagdollNoise(int i) => new((i / 9 % 2 == 0 ? 0.1f : -0.1f) + 0.05f, 0f);

    /// <summary>Updates from the hold's anchor to its push at <see cref="Dt"/>.</summary>
    static int DelayUpdates(StanceWalk w) => (int)MathF.Round(w.Delay / Dt);

    [Fact]
    public void AStandingRagdoll_VelocityNoise_KeepsTheHold()
    {
        // vr.54: "path drift 0.050" with the drawn root under 4 mm and the debt under 2 mm. The velocity integral
        // drifts on a standing ragdoll; its drawn root does not.
        var debt = new Vector2(0.2f, 0f);
        var body = new Vector2(0.3f, -0.1f);
        var w = new StanceWalk();
        int delay = DelayUpdates(w);
        int push = -1;
        for (int i = 0; i < 400 && push < 0; i++)
        {
            if (Body(w, debt, body, RagdollNoise(i)) != Vector2.Zero)
                push = i;
        }
        Assert.InRange(push, delay, delay + 1);

        // The same input on the velocity path restarts and walks late (or never).
        var v = new StanceWalk();
        bool restarted = false;
        float last = 0f;
        push = -1;
        for (int i = 0; i < 400 && push < 0; i++)
        {
            if (v.Update(debt, RagdollNoise(i), 0f, canWalk: true, Dt) != Vector2.Zero)
                push = i;
            restarted |= v.HeldSeconds < last;
            last = v.HeldSeconds;
        }
        Assert.True(restarted);
        Assert.True(push < 0 || push > delay + 1, $"push at {push}");
    }

    [Fact]
    public void AMovingHead_StartsTheDelayAtRest()
    {
        // vr.54: 0.022 m of the head's last travel latched, so the delay ran from before the head came to rest.
        var w = new StanceWalk();
        var body = new Vector2(0.3f, -0.1f);
        var debt = new Vector2(0.1f, 0f);
        bool moving = false,
            fast = false;
        for (int i = 0; i < (int)MathF.Round(0.5f / Dt); i++)
        {
            debt.X += 0.3f * Dt;
            Body(w, debt, body);
            Assert.Equal(0f, w.HeldSeconds);
            moving |= w.HeldMoving && debt.Length() > w.Start;
            fast |= w.DebtSpeed > StanceWalk.WarnMoveSpeed;
        }
        Assert.True(moving);
        Assert.True(fast);
        int delay = DelayUpdates(w);
        int push = -1;
        for (int i = 1; i < 400 && push < 0; i++)
        {
            if (Body(w, debt, body) != Vector2.Zero)
                push = i;
            if (i * Dt >= 0.3f)
                Assert.False(w.HeldMoving, $"moving at {i}");
        }
        // The debt speed's 0.1 s smoothing lets the hold start a few updates after rest.
        Assert.InRange(push, delay, delay + (int)MathF.Round(0.2f / Dt));
    }

    [Fact]
    public void ACreepingBody_UnderAStillHead_KeepsTheHold()
    {
        // 0.08 m of creep: the debt alone moves past HoldBand, the view does not.
        var w = new StanceWalk();
        var debt = new Vector2(0.3f, 0f);
        var body = Vector2.Zero;
        int push = -1;
        for (int i = 0; i < 400 && push < 0; i++)
        {
            if (i is > 0 and <= 90)
            {
                debt.X -= 0.08f / 90f;
                body.X += 0.08f / 90f;
            }
            if (Body(w, debt, body) != Vector2.Zero)
                push = i;
        }
        Assert.InRange(push, DelayUpdates(w), DelayUpdates(w) + 1);
    }

    [Fact]
    public void AHeadThatDrifts_RestartsTheHold_AndTracesTheTravelItTested()
    {
        // The restart trace printed the travel after the restart zeroed it (always 0.000).
        var w = new StanceWalk();
        var debt = new Vector2(0.2f, 0f);
        var body = Vector2.Zero;
        Body(w, debt, body);
        for (int i = 0; i < 18; i++)
        {
            body.Y += 0.01f / 18f;
            Body(w, debt, body);
        }
        bool restarted = false;
        for (int i = 0; i < 90 && !restarted; i++)
        {
            debt.Y += 0.06f / 90f;
            float before = w.HeldSeconds;
            Body(w, debt, body);
            if (w.HeldSeconds < before)
            {
                restarted = true;
                TestUtil.Near(0.01f, w.HeldTravel.Length(), 1e-3f);
                Assert.True(w.HeldDrift.Length() > w.HoldBand, $"{w.HeldDrift.Length():0.000}");
                Assert.False(w.HeldMoving);
            }
        }
        Assert.True(restarted);
    }

    [Fact]
    public void ASnapWhileHeld_InBodyMode_KeepsTheDelay()
    {
        // The body crept 0.03 m before the snap: the held spot turns about the body point the update passes.
        var w = new StanceWalk();
        var debt = new Vector2(0.25f, 0f);
        var body = new Vector2(0.3f, -0.1f);
        float last = 0f;
        int push = -1;
        for (int i = 0; i < 400 && push < 0; i++)
        {
            if (i is > 0 and <= 27)
            {
                debt.X -= 0.03f / 27f;
                body.X += 0.03f / 27f;
            }
            if (i == 60)
            {
                w.Turn(30f, body);
                debt = TurnDebt(w, debt, 30f);
            }
            if (Body(w, debt, body) != Vector2.Zero)
                push = i;
            Assert.True(w.HeldSeconds >= last, $"restart at {i}");
            Assert.False(w.HeldMoving, $"moving at {i}");
            last = w.HeldSeconds;
        }
        Assert.InRange(push, DelayUpdates(w), DelayUpdates(w) + 1);
    }

    [Fact]
    public void APush_WithAFastDebt_DoesNotReAnchorTheHold()
    {
        // The speed rule is the idle head's: a walk's own travel moves the debt fast too.
        var w = new StanceWalk();
        var debt = new Vector2(0.2f, 0f);
        var body = Vector2.Zero;
        for (int i = 0; i < 400 && w.State != StanceWalkPhase.Push; i++)
            Body(w, debt, body);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        bool fast = false;
        for (int i = 0; i < 500 && w.State == StanceWalkPhase.Push; i++)
        {
            debt.X -= Dt;
            body.X += Dt;
            Body(w, debt, body, new Vector2(1f, 0f));
            Assert.False(w.HeldMoving, $"moving at {i}");
            fast |= w.DebtSpeed > StanceWalk.WarnMoveSpeed;
        }
        Assert.True(fast);
    }

    /// <summary>One snap 90 driven as LocomotionInput drives it: <see cref="StanceHoldBody.Next"/>, then Turn on the
    /// turn update, then Update with the same body. 10 warm-up updates, the turn, 3 landing updates whose fresh root
    /// takes 0.1 m of pieces a frame before PivotDrawn shows them, and 2 tail updates. <paramref name="paired"/> false
    /// reads the body as the fresh root less that drawn instead.</summary>
    static (bool Restarted, bool Moving, float BodyOff) SnapPairing(bool paired)
    {
        var w = new StanceWalk();
        var hold = new StanceHoldBody();
        var debt = new Vector2(0.2f, 0f);
        var root = Vector2.Zero;
        var drawn = Vector2.Zero;
        Vector2? first = null;
        bool restarted = false,
            moving = false;
        float off = 0f,
            last = 0f;
        for (int i = 0; i < 16; i++)
        {
            if (i is >= 11 and <= 13)
            {
                drawn = root;
                root.X += 0.1f;
            }
            else if (i > 13)
                drawn = root;
            var next = hold.Next(root, drawn, Vector2.Zero, Dt);
            var body = paired ? next : root - drawn;
            first ??= body;
            off = MathF.Max(off, Vector2.Distance(body, first.Value));
            if (i == 10)
            {
                w.Turn(90f, body);
                debt = TurnDebt(w, debt, 90f);
            }
            w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt, body: body);
            restarted |= w.HeldSeconds < last;
            last = w.HeldSeconds;
            moving |= w.HeldMoving;
        }
        return (restarted, moving, off);
    }

    [Fact]
    public void ASnapsPieces_PairedWithTheirDrawn_KeepTheHold()
    {
        var (restarted, moving, off) = SnapPairing(paired: true);
        TestUtil.Near(0f, off, 1e-5f);
        Assert.False(restarted);
        Assert.False(moving);
        // Read a frame ahead of its drawn, the body jumps 0.1 m on the first landing update: why the pairing exists.
        Assert.True(SnapPairing(paired: false).Restarted);
    }

    [Fact]
    public void HoldBody_FollowsASteadyForce_FromTheFirstCall()
    {
        // A steady force moves body and view together: no view move, so no hold travel.
        var hold = new StanceHoldBody();
        var force = new Vector2(1f, 0f);
        var root = new Vector2(0.01f, -0.02f);
        var first = hold.Next(root, Vector2.Zero, force, Dt);
        TestUtil.Near(0f, Vector2.Distance(root, first), 1e-6f);
        for (int i = 1; i < 90; i++)
        {
            root += force * Dt;
            TestUtil.Near(
                0f,
                Vector2.Distance(first, hold.Next(root, Vector2.Zero, force, Dt)),
                1e-5f
            );
        }
    }

    [Fact]
    public void APushAtOnceFromARest_ClearsRested_SoAStallIsOnlyBlocked()
    {
        // #191: a push leaves its rest, so a stall is only blocked.
        var w = new StanceWalk();
        w.AtOnce = w.AtOnceFor(0.15f);
        var rest = new Vector2(0.1f, 0f);
        w.Update(new Vector2(0.5f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        // Each push ends on the rest and settles still there; out of pushes inside Start, the leftover rests.
        for (int push = 0; push < w.MaxPushes; push++)
        {
            w.Update(rest, new Vector2(1.3f, 0f), 0f, canWalk: true, Dt);
            for (float t = 0f; t < w.SettleMax + 2f * Dt; t += Dt)
                w.Update(rest, Vector2.Zero, 0f, canWalk: true, Dt);
        }
        Assert.True(w.Rested);
        Assert.False(w.Blocked);
        Assert.Equal(w.MaxPushes, w.Pushes);
        // 0.11 m off the rest does not re-arm it, but 0.21 m is past AtOnce: it pushes at once and leaves the rest.
        var debt = new Vector2(0.21f, 0f);
        w.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.False(w.Rested);
        // The push makes no headway and stalls: blocked, not rested.
        Hold(w, debt, w.StallSeconds + 4f * Dt);
        Assert.True(w.Blocked);
        Assert.False(w.Rested);
        Assert.Equal(StanceBlock.Stalled, w.Reason);
        // 0.16 m off the stalled point re-arms, and inside Start it does not push.
        w.Update(new Vector2(0.05f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.False(w.Blocked);
        Assert.False(w.Rested);
        // Back within HoldBand of the stalled point, past Start: the re-arm kept no point, so it waits, not rests.
        w.Update(new Vector2(0.17f, 0f), Vector2.Zero, 0f, canWalk: true, Dt);
        Assert.Equal(StanceWalkPhase.Idle, w.State);
        Assert.False(w.Rested);
    }

    /// <summary>Replays a follow-up push on a <paramref name="leftover"/> debt at <paramref name="hz"/>, through a stiff
    /// body (2 m/s top, 0.04 s drag, input slew 20/s, the request a frame late). The in-game logs it stands for:
    /// follow-ups on 0.06-0.09 m, push-len 0.11-0.12 s, ending at v-along 0.75-0.91 m/s (#197). Returns the furthest the
    /// body went past the view (m), the follow-up's push length (NaN unless it settled), the pushes made, the least
    /// request the follow-up asked for and the update it began on (counted after the hold). Update
    /// <paramref name="shortAt"/> of those lasts <paramref name="shortDt"/> instead and the one before makes up the
    /// difference (a hitch, then a quick frame), so the push still begins on it.</summary>
    static (
        float Past,
        float FollowUpSeconds,
        int Pushes,
        float LeastRequest,
        int StartUpdate
    ) FollowUpPast(float hz, float leftover, int shortAt = -1, float shortDt = 0f)
    {
        var w = new StanceWalk();
        float dt = 1f / hz;
        int u = 0;
        float NextDt()
        {
            int i = u++;
            return i == shortAt ? shortDt
                : i == shortAt - 1 ? 2f * dt - shortDt
                : dt;
        }
        var debt = new Vector2(0.3f, 0f);
        var req = Vector2.Zero;
        Hold(w, debt, w.Delay + 3f * dt, dt);
        // A scripted first push at 0.5 m/s until it settles.
        while (w.State == StanceWalkPhase.Push)
        {
            w.Update(debt, new Vector2(0.5f, 0f), 0f, canWalk: true, NextDt());
            debt.X -= 0.5f * dt;
        }
        // The spring-back pins the leftover over about 0.3 s; the follow-up can start on its last update.
        int n = Math.Max(1, (int)MathF.Round(0.3f / dt));
        float need = leftover - debt.X;
        for (int i = 0; i < n && w.State == StanceWalkPhase.Settle; i++)
        {
            req = w.Update(debt, new Vector2(-need / (n * dt), 0f), 0f, canWalk: true, NextDt());
            debt.X += need / n;
        }
        while (w.State == StanceWalkPhase.Settle)
            req = w.Update(debt, Vector2.Zero, 0f, canWalk: true, NextDt());
        Assert.Equal(StanceWalkPhase.Push, w.State);
        Assert.Equal(2, w.Pushes);
        int start = u - 1;
        float least = req.Length();
        var late = req;
        var eased = Vector2.Zero;
        var v = Vector2.Zero;
        float past = 0f;
        float followUp = float.NaN;
        float h = dt / 10f;
        for (float t = 0f; t < 4f; t += dt)
        {
            var debtBefore = debt;
            for (int s = 0; s < 10; s++)
            {
                var toward = late - eased;
                float len = toward.Length();
                eased = len <= 20f * h ? late : eased + toward * (20f * h / len);
                v += (eased * 2f - v) * (1f - MathF.Exp(-h / 0.04f));
                debt -= v * h;
            }
            // The frame's mean velocity keeps the walk's travel bookkeeping exact at low rates.
            var vAvg = (debtBefore - debt) / dt;
            past = MathF.Max(past, -debt.X);
            bool wasPush = w.State == StanceWalkPhase.Push;
            late = w.Update(debt, vAvg, eased.Length(), canWalk: true, dt);
            if (w.State == StanceWalkPhase.Push && w.Pushes == 2 && late != Vector2.Zero)
                least = MathF.Min(least, late.Length());
            // Only the Push->Settle edge sets PushSeconds; a stall (Push->Idle) leaves NaN.
            if (
                wasPush
                && w.State == StanceWalkPhase.Settle
                && w.Pushes == 2
                && float.IsNaN(followUp)
            )
                followUp = w.PushSeconds;
        }
        return (past, followUp, w.Pushes, least, start);
    }

    [Theory]
    [InlineData(16.7f, 0.065f)]
    [InlineData(16.7f, 0.075f)]
    [InlineData(16.7f, 0.085f)]
    [InlineData(18f, 0.065f)]
    [InlineData(18f, 0.075f)]
    [InlineData(18f, 0.085f)]
    [InlineData(20f, 0.065f)]
    [InlineData(20f, 0.075f)]
    [InlineData(20f, 0.085f)]
    [InlineData(22f, 0.065f)]
    [InlineData(22f, 0.075f)]
    [InlineData(22f, 0.085f)]
    [InlineData(24f, 0.065f)]
    [InlineData(24f, 0.075f)]
    [InlineData(24f, 0.085f)]
    [InlineData(30f, 0.065f)]
    [InlineData(30f, 0.075f)]
    [InlineData(30f, 0.085f)]
    [InlineData(35f, 0.065f)]
    [InlineData(35f, 0.075f)]
    [InlineData(35f, 0.085f)]
    [InlineData(39f, 0.065f)]
    [InlineData(39f, 0.075f)]
    [InlineData(39f, 0.085f)]
    public void AShortFollowUpPush_UnderFortyFps_EndsUnderTheView_AfterAFullMinPush(
        float hz,
        float leftover
    )
    {
        // #197: under 40 fps a follow-up asks only what carries its debt over the whole frames MinPush holds for, so it no longer runs past the head; it still holds MinPush (ending early halved the gait floor) and asks at least FollowUpMinInput.
        var w = new StanceWalk();
        var r = FollowUpPast(hz, leftover);
        Assert.True(r.Past <= 0.01f, $"past {r.Past}");
        Assert.True(r.FollowUpSeconds >= w.MinPush - 1e-4f, $"follow-up {r.FollowUpSeconds}");
        Assert.True(r.LeastRequest >= w.FollowUpMinInput - 1e-4f, $"asked {r.LeastRequest}");
    }

    [Fact]
    public void AShortFollowUpPush_AtHeadsetRate_EndsUnderTheView()
    {
        var r = FollowUpPast(90f, 0.065f);
        Assert.True(r.Past <= 0.01f, $"past {r.Past}");
    }

    [Theory]
    [InlineData(90f, 0.065f)]
    [InlineData(90f, 0.075f)]
    [InlineData(90f, 0.085f)]
    [InlineData(90f, 0.12f)]
    [InlineData(41f, 0.065f)]
    [InlineData(41f, 0.085f)]
    public void AFollowUpPush_FromFortyFps_AsksMinInput(float hz, float leftover)
    {
        // #197: from 40 fps MinPush spans enough frames that a follow-up keeps the headset-tuned MinInput.
        var w = new StanceWalk();
        var r = FollowUpPast(hz, leftover);
        Assert.True(MathF.Abs(r.LeastRequest - w.MinInput) < 1e-4f, $"asked {r.LeastRequest}");
    }

    [Theory]
    [InlineData(30f, 0.065f)]
    [InlineData(30f, 0.085f)]
    [InlineData(39f, 0.065f)]
    public void AFollowUpPush_UnderFortyFps_StartingOnOneShortFrame_EndsUnderTheView(
        float hz,
        float leftover
    )
    {
        // #197 review: the floor reads the frame rate, not the push's first frame, so one frame under 25 ms keeps the fix.
        int start = FollowUpPast(hz, leftover).StartUpdate;
        var r = FollowUpPast(hz, leftover, start, 0.02f);
        Assert.Equal(start, r.StartUpdate);
        Assert.True(r.Past <= 0.01f, $"past {r.Past}");
    }
}

public class OwnMotionTests
{
    const float Dt = 1f / 90f;

    /// <summary>A look of <paramref name="degrees"/> over a third of a second, then the pose window.</summary>
    static OwnMotion AfterALook(float degrees)
    {
        var own = new OwnMotion();
        float yaw = 0f;
        own.Update(false, 0f, Vector2.Zero, false, Dt);
        for (float t = 0f; t < 1f / 3f; t += Dt)
        {
            yaw += degrees * 3f * Dt;
            own.Update(false, 0.05f, new Vector2(yaw, 0f), false, Dt);
        }
        for (float t = 0f; t < own.PoseSeconds + Dt; t += Dt)
            own.Update(false, 0.05f, new Vector2(yaw, 0f), false, Dt);
        return own;
    }

    [Fact]
    public void ABodyTurningUnderAStillLook_IsAsMuchALookAsTheLook()
    {
        // BodyTurn brings the body round a second after the head stopped, and its creep comes after that.
        const float dt = 1f / 72f;
        var own = new OwnMotion();
        own.Update(false, 0f, new Vector2(90f, 0f), false, dt, heading: 0f);
        for (float t = 0f; t < 2f; t += dt)
            own.Update(false, 0f, new Vector2(90f, 0f), false, dt, heading: 0f);
        Assert.False(own.Update(false, 0f, new Vector2(90f, 0f), false, dt, heading: 0f));
        for (float h = 120f * dt; h < 90f; h += 120f * dt)
            Assert.True(own.Update(false, 0.02f, new Vector2(90f, 0f), false, dt, heading: h));
        Assert.True(own.Update(false, 0.02f, new Vector2(90f, 0f), false, dt, heading: 90f));
        Assert.True(own.SettlingTurn);
    }

    [Fact]
    public void ALargeLook_ReportsSettling_UntilTheBodyIsStill()
    {
        var own = AfterALook(90f);
        var look = new Vector2(90f, 0f);
        Assert.True(own.SettlingTurn);
        for (float t = 0f; t < 1f; t += Dt)
        {
            own.Update(false, 0.05f, look, false, Dt);
            Assert.True(own.SettlingTurn, $"creeping t {t:0.00}");
        }
        for (float t = 0f; t < own.StillSeconds + Dt; t += Dt)
            own.Update(false, 0.005f, look, false, Dt);
        Assert.False(own.SettlingTurn);
    }

    [Fact]
    public void SettlingEnds_AfterSettleMaxSeconds_AndOnAnOutsideForce()
    {
        var own = AfterALook(90f);
        var look = new Vector2(90f, 0f);
        Assert.True(own.SettlingTurn);
        for (float t = 0f; t < own.SettleMaxSeconds + Dt; t += Dt)
            own.Update(false, 0.05f, look, false, Dt);
        Assert.False(own.SettlingTurn);

        own = AfterALook(90f);
        Assert.True(own.SettlingTurn);
        own.Update(false, 0.05f, look, outside: true, Dt);
        Assert.False(own.SettlingTurn);
    }

    [Fact]
    public void AHeldBody_KeepsSettling_PastTheMaxAndStillSpeed()
    {
        // BodyHold keeps the body still while it wants to creep: the slide comes at let-go, which T8 read 0.135 m. Neither
        // the clock nor the stillness may run out behind the hold, or that slide lands in the view.
        var own = AfterALook(90f);
        var look = new Vector2(90f, 0f);
        for (float t = 0f; t < own.SettleMaxSeconds + 1f; t += Dt)
        {
            own.Update(false, 0.005f, look, false, Dt, held: true);
            Assert.True(own.SettlingTurn, $"held t {t:0.00}");
        }
        for (float t = 0f; t < own.SettleMaxSeconds - 0.1f; t += Dt)
        {
            Assert.True(own.Update(false, 0.05f, look, false, Dt), $"sliding t {t:0.00}");
            Assert.True(own.SettlingTurn, $"sliding t {t:0.00}");
        }
    }

    [Fact]
    public void AHeldBody_StopsSettling_OnAnOutsideForceOrTooFast()
    {
        var look = new Vector2(90f, 0f);
        var own = AfterALook(90f);
        own.Update(false, 0.005f, look, false, Dt, held: true);
        Assert.True(own.SettlingTurn);
        own.Update(false, 0.005f, look, outside: true, Dt, held: true);
        Assert.False(own.SettlingTurn);
        own = AfterALook(90f);
        own.Update(false, own.SettleMaxSpeed + 0.1f, look, false, Dt, held: true);
        Assert.False(own.SettlingTurn);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void ALeanInMotion_IsOwn_ThroughItsPoseAndCreep_UntilStill(float hz)
    {
        // I1 vr.45 "other by view hold: lean": the body's slip under PeakXR's bend is PeakXR's travel.
        float dt = 1f / hz;
        var look = new Vector2(30f, -10f);
        var own = new OwnMotion();
        var plain = new OwnMotion();
        own.Update(false, 0f, look, false, dt);
        plain.Update(false, 0f, look, false, dt);
        for (int i = 0; i < (int)hz; i++)
        {
            Assert.True(own.Update(false, 0.03f, look, false, dt, leaning: true), $"lean {i}");
            Assert.False(plain.Update(false, 0.03f, look, false, dt), $"no lean {i}");
        }
        for (int i = 0; i < (int)((own.PoseSeconds + 1f) * hz); i++)
            Assert.True(own.Update(false, 0.03f, look, false, dt), $"creep {i}");
        Assert.True(own.SettlingTurn);
        int still = (int)MathF.Round(own.StillSeconds * hz);
        for (int i = 0; i < still - 1; i++)
            Assert.True(own.Update(false, 0.005f, look, false, dt), $"still {i}");
        own.Update(false, 0.005f, look, false, dt);
        Assert.False(own.Update(false, 0.005f, look, false, dt));
        Assert.False(own.SettlingTurn);
    }

    [Fact]
    public void ALeanUnderAnOutsideForce_IsNeverOwn()
    {
        var look = new Vector2(30f, -10f);
        var own = new OwnMotion();
        own.Update(false, 0f, look, false, Dt);
        for (int i = 0; i < 90; i++)
            Assert.False(own.Update(false, 0.03f, look, outside: true, Dt, leaning: true));
        for (int i = 0; i < 180; i++)
            Assert.False(own.Update(false, 0.03f, look, outside: true, Dt));
    }

    [Fact]
    public void IdleSway_AddsUpToNoTurn()
    {
        // A still player's head sways: each frame past LookRate at 90 Hz is 0.12 degrees, and summed they reach
        // SettleTurnDegrees in 2 s with the look going nowhere.
        var own = new OwnMotion();
        own.Update(false, 0f, Vector2.Zero, false, Dt);
        for (int i = 0; i < 450; i++)
        {
            own.Update(false, 0.05f, new Vector2(i % 2 == 0 ? 0.12f : 0f, 0f), false, Dt);
            Assert.False(own.SettlingTurn, $"frame {i}");
        }
    }

    [Fact]
    public void AGlanceOutAndBack_IsAsLargeAsItsFarthestLook()
    {
        // Ending where it began is still a large look: the body creeps on after it (vr.302).
        var own = new OwnMotion();
        own.Update(false, 0f, Vector2.Zero, false, Dt);
        float yaw = 0f;
        for (int i = 0; i < 30; i++)
            own.Update(false, 0.05f, new Vector2(yaw += 1f, 0f), false, Dt);
        for (int i = 0; i < 30; i++)
            own.Update(false, 0.05f, new Vector2(yaw -= 1f, 0f), false, Dt);
        for (float t = 0f; t < own.PoseSeconds + Dt; t += Dt)
            own.Update(false, 0.05f, new Vector2(yaw, 0f), false, Dt);
        Assert.True(own.SettlingTurn);
    }

    [Fact]
    public void ASmallLook_NeverReportsSettling()
    {
        var own = new OwnMotion();
        own.Update(false, 0f, Vector2.Zero, false, Dt);
        float yaw = 0f;
        for (float t = 0f; t < 2f; t += Dt)
        {
            yaw = MathF.Min(10f, yaw + 30f * Dt);
            own.Update(false, 0.05f, new Vector2(yaw, 0f), false, Dt);
            Assert.False(own.SettlingTurn, $"t {t:0.00}");
        }
    }

    [Fact]
    public void DriftWithNoWalk_IsNotAddedToTheDebtTheWalkerPays()
    {
        // A standing body pushed 0.3 m by wind over 2 s, no walk running and the head still: the view goes with it
        // (the room anchor keeps none of it), so the debt (view less body) never grows and nothing walks it back.
        // Flagged or not: unflagged drift must not pass for a walk, a coast or a look change either.
        foreach (bool outside in new[] { false, true })
        {
            var own = new OwnMotion();
            var anchor = new RoomAnchorMath();
            var walk = new StanceWalk();
            var head = Vector2.Zero;
            for (float t = 0f; t < 2f; t += Dt)
            {
                var step = new Vector2(0.15f * Dt, 0f);
                var debt = head - anchor.Anchor; // view = body + (head - anchor); body eyes = body
                Assert.Equal(Vector2.Zero, walk.Update(debt, Vector2.Zero, 0f, canWalk: true, Dt));
                if (own.Update(walk.Walking, 0.15f, new Vector2(30f, 0f), outside, Dt))
                    anchor.Absorb(step, Dt);
            }
            Assert.Equal(Vector2.Zero, head - anchor.Anchor);
        }
    }

    [Fact]
    public void AWalkAndItsCoast_AreKept_UntilTheBodyIsStill()
    {
        var own = new OwnMotion();
        var look = new Vector2(10f, 0f);
        for (float t = 0f; t < 0.5f; t += Dt)
            Assert.True(own.Update(true, 0.4f, look, false, Dt));
        // The coast: the walk is over, the body still sliding to a stop.
        Assert.True(own.Update(false, 0.3f, look, false, Dt));
        Assert.True(own.Update(false, 0.08f, look, false, Dt));
        for (float t = 0f; t < own.StillSeconds - Dt; t += Dt)
            Assert.True(own.Update(false, 0.02f, look, false, Dt));
        Assert.False(own.Update(false, 0.02f, look, false, Dt));
        // A later drift is not the walk's.
        Assert.False(own.Update(false, 0.2f, look, false, Dt));
    }

    [Fact]
    public void ACoastThroughAStandstill_IsStillTheWalks()
    {
        // Run 10 vr.45 t837.25-837.85, t841.59-841.86: the walked body sprang back toward its planted feet, its speed
        // passing through zero at the turn and creeping under 0.05 m/s at the end; one slow update dropped the coast,
        // and the view followed the rest of the body's travel with no walk running.
        var own = new OwnMotion();
        var look = Vector2.Zero;
        Assert.True(own.Update(true, 0.4f, look, false, Dt));
        Assert.True(own.Update(false, 0.02f, look, false, Dt));
        Assert.True(own.Update(false, 0.15f, look, false, Dt));
        Assert.True(own.Update(false, 0.04f, look, false, Dt));
    }

    [Fact]
    public void ACoast_EndsWithAnOutsideForce()
    {
        // A walk's coast that met a push: once the push's OutsideSeconds are over, its tail is the push's, not the
        // walk's, so it moves the view (the room anchor would otherwise take it and the walk walk it back).
        var own = new OwnMotion();
        var look = Vector2.Zero;
        for (float t = 0f; t < 0.3f; t += Dt)
            own.Update(true, 0.3f, look, false, Dt);
        Assert.False(own.Update(false, 0.3f, look, outside: true, Dt));
        Assert.False(own.Update(false, 0.3f, look, outside: false, Dt));
    }

    [Fact]
    public void ACoast_EndsASecondAfterTheWalk()
    {
        // A body that keeps moving long after its walk is being moved by something else.
        var own = new OwnMotion();
        var look = Vector2.Zero;
        own.Update(true, 0.3f, look, false, Dt);
        for (float t = 0f; t < own.MaxCoastSeconds - 2f * Dt; t += Dt)
            Assert.True(own.Update(false, 0.3f, look, false, Dt));
        for (float t = 0f; t < 3f * Dt; t += Dt)
            own.Update(false, 0.3f, look, false, Dt);
        Assert.False(own.Update(false, 0.3f, look, false, Dt));
    }

    [Fact]
    public void AnOutsideForce_IsNeverKept_EvenInAWalk()
    {
        var own = new OwnMotion();
        Assert.False(own.Update(true, 0.4f, Vector2.Zero, outside: true, Dt));
        Assert.True(own.Update(true, 0.4f, Vector2.Zero, outside: false, Dt));
    }

    [Fact]
    public void TheBodysShiftUnderATurningHead_IsKept_ThenNot()
    {
        // A small look change: under SettleTurnDegrees the pose window is all it gets.
        var own = new OwnMotion();
        var look = Vector2.Zero;
        own.Update(false, 0f, look, false, Dt);
        for (float t = 0f; t < 0.3f; t += Dt)
        {
            look.X = (look.X + 40f * Dt + 360f) % 360f;
            Assert.True(own.Update(false, 0.1f, look, false, Dt));
        }
        for (float t = 0f; t < own.PoseSeconds - 0.05f; t += Dt)
            Assert.True(own.Update(false, 0.1f, look, false, Dt));
        for (float t = 0f; t < 0.1f; t += Dt)
            own.Update(false, 0.1f, look, false, Dt);
        Assert.False(own.Update(false, 0.1f, look, false, Dt));
    }

    /// <summary>An OwnMotion that has just seen the look turn 90 degrees, past its pose window.</summary>
    static OwnMotion AfterATurn(float speed)
    {
        var own = new OwnMotion();
        var look = Vector2.Zero;
        own.Update(false, 0f, look, false, Dt);
        for (float t = 0f; t < 1f; t += Dt)
        {
            look.X += 90f * Dt;
            Assert.True(own.Update(false, speed, look, false, Dt));
        }
        for (float t = 0f; t < own.PoseSeconds + 0.1f; t += Dt)
            Assert.True(own.Update(false, speed, look, false, Dt));
        return own;
    }

    [Fact]
    public void ACreepAfterATurn_IsKept_UntilTheBodyIsStill()
    {
        // Run 20, vr.45b t203.4-205.1: 0.13 m at 0.06-0.14 m/s after the pose window, and vr.273 t225-227: 0.03 m/s.
        var own = AfterATurn(0.1f);
        var look = new Vector2(90f, 0f);
        for (float t = 0f; t < 1.5f; t += Dt)
            Assert.True(own.Update(false, 0.03f, look, false, Dt));
        // A standing body reads 0.002-0.008 m/s.
        for (float t = 0f; t < own.StillSeconds - 2f * Dt; t += Dt)
            Assert.True(own.Update(false, 0.005f, look, false, Dt));
        for (float t = 0f; t < 3f * Dt; t += Dt)
            own.Update(false, 0.005f, look, false, Dt);
        Assert.False(own.Update(false, 0.005f, look, false, Dt));
        // Done: what moves the body next is not the turn's.
        Assert.False(own.Update(false, 0.1f, look, false, Dt));
    }

    [Fact]
    public void ACreepAfterATurn_EndsAtItsLongest()
    {
        var own = AfterATurn(0.05f);
        var look = new Vector2(90f, 0f);
        for (float t = 0f; t < own.SettleMaxSeconds; t += Dt)
            own.Update(false, 0.05f, look, false, Dt);
        Assert.False(own.Update(false, 0.05f, look, false, Dt));
    }

    [Fact]
    public void AFastBodyAfterATurn_IsNotTheTurns()
    {
        // A body moving faster than a pose settles is something else's: it goes in the view.
        var own = AfterATurn(0.1f);
        Assert.False(own.Update(false, own.SettleMaxSpeed + 0.1f, new Vector2(90f, 0f), false, Dt));
        Assert.False(own.Update(false, 0.1f, new Vector2(90f, 0f), false, Dt));
    }

    [Fact]
    public void AnOutsideForceAfterATurn_EndsTheCreep()
    {
        // vr.304: an outside force's creep carries the view, even right after a turn.
        var own = AfterATurn(0.1f);
        var look = new Vector2(90f, 0f);
        Assert.False(own.Update(false, 0.1f, look, outside: true, Dt));
        Assert.False(own.Update(false, 0.1f, look, outside: false, Dt));
    }

    /// <summary>A stick released at 0, the body coasting from 1 m/s to still by 0.6 s, a snap 90 at 0.2 s, the hold
    /// holding the creep until 3 s, then letting go. <paramref name="resetThroughCoast"/> resets OwnMotion on every
    /// frame of the coast (to 0.9 s) instead. Returns whether the creep after the let-go is kept as own.</summary>
    static bool CreepAfterASnapInTheCoast(bool resetThroughCoast)
    {
        var own = new OwnMotion();
        var look = Vector2.Zero;
        for (float t = 0f; t < 3f; t += Dt)
        {
            if (t >= 0.2f)
                look.X = 90f;
            if (resetThroughCoast && t < 0.9f)
            {
                own.Reset();
                continue;
            }
            own.Update(false, MathF.Max(0f, 1f - t / 0.6f), look, false, Dt, held: t >= 0.8f);
        }
        return own.Update(false, 0.03f, look, false, Dt);
    }

    [Fact]
    public void ASnapDuringAStickCoast_StillKeepsItsCreep()
    {
        // Walk, release the stick, snap: OwnMotion must see the snap through the coast, or the creep the hold lets go
        // later slides the view with the body (I1).
        Assert.True(CreepAfterASnapInTheCoast(resetThroughCoast: false));
        Assert.False(CreepAfterASnapInTheCoast(resetThroughCoast: true));
    }

    [Fact]
    public void SmallLookWobbles_DoNotAddUpToACreep()
    {
        // Separate small looks are each under SettleTurnDegrees: a creep that small stays inside the view hold.
        var own = new OwnMotion();
        var look = Vector2.Zero;
        own.Update(false, 0f, look, false, Dt);
        for (int i = 0; i < 5; i++)
        {
            for (float t = 0f; t < 0.1f; t += Dt)
            {
                look.X += 60f * Dt;
                own.Update(false, 0.05f, look, false, Dt);
            }
            for (float t = 0f; t < own.PoseSeconds + 0.1f; t += Dt)
                own.Update(false, 0.05f, look, false, Dt);
            Assert.False(own.Update(false, 0.05f, look, false, Dt));
        }
    }
}

/// <summary>Outside forces against the walk and the absorb: what <c>LocomotionInput.RoomScale</c>
/// feeds them, with a model body that walks after the request like <see cref="StanceWalkTests"/>'s.</summary>
public class OutsideForceTests
{
    /// <summary>The physics step: wind marks once each (WindChillZone.cs:250).</summary>
    const float Step = 0.02f;

    sealed class WindRun
    {
        public int Pushes;
        public Vector2 Absorbed;
        public Vector2 WalkTravel;
        public Vector2 Debt;
        public float LeastAlong = float.MaxValue;
        public float MostAcross;
    }

    /// <summary>
    /// vr.305's full-wind room step at <paramref name="hz"/>: <paramref name="wind"/> blows from 0 s for 10 s, the head
    /// steps 0.3 m forward 3 s in (eased over 0.6 s), and <paramref name="gust"/> adds to the wind while the walk pushes.
    /// Each frame does what RoomScale does: the impulse rule stops the walk, a steady force with its baseline lets it run
    /// on its velocity less w, w freezes while PeakXR moves the body, and the absorb takes <see cref="OwnMotion.OwnShare"/>.
    /// </summary>
    static WindRun WindStep(float hz, Vector2 wind, Vector2 gust)
    {
        float dt = 1f / hz;
        var share = new OutsideShare();
        var walk = new StanceWalk();
        var own = new OwnMotion();
        var run = new WindRun();
        var walked = Vector2.Zero;
        float nextMark = 0f;
        bool pushing = false;
        for (float t = 0f; t < 10f; t += dt)
        {
            for (; nextMark <= t; nextMark += Step)
                share.Mark(nextMark);
            bool impulse = share.ImpulseRule(t);
            bool steady = !impulse && share.Steady(t);
            var w = steady ? share.W : Vector2.Zero;
            float head = 0.3f * Smooth((t - 3f) / 0.6f);
            run.Debt = new Vector2(0f, head) - run.Absorbed;
            var blow = wind + (walk.State == StanceWalkPhase.Push ? gust : Vector2.Zero);
            var request = walk.Update(run.Debt, walked + blow - w, 0f, canWalk: !impulse, dt);
            if (walk.State == StanceWalkPhase.Push && !pushing)
                run.Pushes++;
            pushing = walk.State == StanceWalkPhase.Push;
            walked += (request * 1.1f - walked) * (1f - MathF.Exp(-dt / 0.12f));
            var velocity = walked + blow;
            share.Sample(dt, velocity * dt, walk.Walking || own.Coasting, stickIdle: true);
            run.WalkTravel += walked * dt;
            if (!own.Update(walk.Walking, (velocity - w).Length(), Vector2.Zero, impulse, dt))
                continue;
            var heading = walk.Walking || own.Coasting ? walk.Heading : Vector2.Zero;
            var taken = OwnMotion.OwnShare(velocity * dt, dt, share, steady, heading);
            run.Absorbed += taken;
            if (heading != Vector2.Zero)
            {
                var along = Vector2.Normalize(heading);
                run.LeastAlong = MathF.Min(run.LeastAlong, Vector2.Dot(taken, along));
                run.MostAcross = MathF.Max(
                    run.MostAcross,
                    MathF.Abs((taken.X * along.Y) - (taken.Y * along.X))
                );
            }
        }
        return run;
    }

    static float Smooth(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x * x * (3f - (2f * x));
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void ASteadyWind_RoomStepsStillWalk_AndWindTravelIsNeverAbsorbed(float hz)
    {
        // A storm at 0.5 m/s sideways for 10 s: once steady the 0.3 m room step walks in one push, the absorb takes the
        // push's own travel and the wind's 5 m all stay in the view (I10).
        var run = WindStep(hz, new Vector2(0.5f, 0f), Vector2.Zero);
        Assert.Equal(1, run.Pushes);
        Assert.True(
            MathF.Abs(run.Absorbed.Y - run.WalkTravel.Y) <= 0.01f,
            $"absorbed {run.Absorbed.Y:0.000} m of the walk's {run.WalkTravel.Y:0.000} m"
        );
        Assert.True(
            MathF.Abs(run.Absorbed.X) < 1e-5f,
            $"absorbed {run.Absorbed.X:0.0000} m of wind"
        );
        Assert.True(run.Debt.Length() < 0.06f, $"left {run.Debt.Length():0.000} m");
    }

    [Theory]
    [InlineData(0f, 0.3f, 25f)]
    [InlineData(0f, 0.3f, 144f)]
    [InlineData(0.3f, 0f, 25f)]
    [InlineData(0.3f, 0f, 144f)]
    [InlineData(0f, -0.5f, 25f)]
    [InlineData(0f, -0.5f, 144f)]
    public void ASteadyWind_NeverAbsorbsAgainstOrAcrossThePush(float gustX, float gustY, float hz)
    {
        // A gust along, across or against the push while it runs: the absorb only ever takes travel along the push,
        // never a negative share and never any across it.
        var run = WindStep(hz, new Vector2(0.5f, 0f), new Vector2(gustX, gustY));
        Assert.True(run.LeastAlong >= 0f, $"absorbed {run.LeastAlong:0.0000} m against the push");
        Assert.True(run.MostAcross < 1e-6f, $"absorbed {run.MostAcross:0.0000} m across the push");
        Assert.True(
            MathF.Abs(run.Absorbed.X) < 1e-5f,
            $"absorbed {run.Absorbed.X:0.0000} m of wind"
        );
    }

    [Fact]
    public void WithNoForce_TheAbsorbTakesTheWholeOwnTravel()
    {
        var share = new OutsideShare();
        var travel = new Vector2(0.01f, 0.02f);
        Assert.Equal(travel, OwnMotion.OwnShare(travel, 0.02f, share, steady: false, Vector2.Zero));
    }

    [Fact]
    public void ABodyTheHoldGaveUpOn_IsNotOwn()
    {
        // BodyHold let go past MaxOffset: something real moved the body, so its travel is not PeakXR's, not even
        // inside a look's pose window.
        const float Dt = 1f / 90f;
        var hold = new BodyHold();
        var start = new Vector2(3f, -2f);
        hold.Update(start, Vector2.Zero, true, true, Step);
        Assert.False(hold.GaveUp);
        hold.Update(
            start + new Vector2(hold.MaxOffset + 0.05f, 0f),
            Vector2.Zero,
            true,
            true,
            Step
        );
        Assert.True(hold.GaveUp);

        var own = new OwnMotion();
        float yaw = 0f;
        own.Update(false, 0f, Vector2.Zero, false, Dt);
        for (float t = 0f; t < 0.2f; t += Dt)
        {
            yaw += 90f * Dt;
            Assert.True(own.Update(false, 0.05f, new Vector2(yaw, 0f), false, Dt));
        }
        Assert.False(
            own.Update(false, 0.05f, new Vector2(yaw, 0f), false, Dt, gaveUp: hold.GaveUp)
        );

        // The lean ends and with it the give-up: the next lean's body is the hold's again.
        for (float t = 0f; t < hold.ReleaseSeconds + Step; t += Step)
            hold.Update(start, Vector2.Zero, false, true, Step);
        Assert.False(hold.GaveUp);
    }

    [Theory]
    [InlineData(25f)]
    [InlineData(72f)]
    [InlineData(90f)]
    [InlineData(144f)]
    public void AnImpulse_SuppressesTheWalk_AndTheNoticeComesAfterDelayOnce(float hz)
    {
        // A debt past the band behind an impulse's 3 s: no walk, and one NotNow notice once it has waited Delay (no
        // silent failure), never a second in the same suppression. A new suppression notices again.
        float dt = 1f / hz;
        var share = new OutsideShare();
        var walk = new StanceWalk();
        var notice = new StanceNotice();
        var debt = new Vector2(0f, 0.3f);
        var shown = new System.Collections.Generic.List<float>();
        share.Mark(0f);
        float t = 0f;
        for (; t < share.ImpulseSeconds - dt; t += dt)
        {
            bool suppressed = share.ImpulseRule(t);
            Assert.True(suppressed);
            Assert.Equal(Vector2.Zero, walk.Update(debt, Vector2.Zero, 0f, !suppressed, dt));
            if (notice.Update(t, debt.Length(), suppressed, walk.Start, walk.Delay))
                shown.Add(t);
        }
        Assert.Single(shown);
        Assert.InRange(shown[0], walk.Delay - dt, walk.Delay + dt);

        // The impulse is over: the walk walks after its own delay, and no notice shows.
        float free = share.ImpulseSeconds + dt;
        for (t = free; t < free + walk.Delay + 0.1f; t += dt)
        {
            bool suppressed = share.ImpulseRule(t);
            Assert.False(suppressed);
            walk.Update(debt, Vector2.Zero, 0f, !suppressed, dt);
            Assert.False(notice.Update(t, debt.Length(), suppressed, walk.Start, walk.Delay));
        }
        Assert.True(walk.Walking);

        // A second impulse is a new suppression: one more notice after Delay.
        share.Mark(t);
        float again = t;
        for (; t < again + share.ImpulseSeconds - dt; t += dt)
        {
            bool suppressed = share.ImpulseRule(t);
            walk.Update(debt, Vector2.Zero, 0f, !suppressed, dt);
            if (notice.Update(t, debt.Length(), suppressed, walk.Start, walk.Delay))
                shown.Add(t - again);
        }
        Assert.Equal(2, shown.Count);
        Assert.InRange(shown[1], walk.Delay - dt, walk.Delay + dt);

        // A debt inside the band waits behind the impulse without a notice.
        var small = new StanceNotice();
        for (t = 0f; t < 3f; t += dt)
            Assert.False(small.Update(t, 0.05f, true, walk.Start, walk.Delay));
    }
}
