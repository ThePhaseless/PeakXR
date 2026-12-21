namespace PeakXR.Core.Tests;

/// <summary>The cue vocabulary every refusal shares: reasons, glyphs and their shapes, sounds, haptic feels.</summary>
public class AffordanceVocabularyTests
{
    const int Rate = 44100;

    [Theory]
    [InlineData(DenyReason.TooSoon, CueGlyph.Wait)]
    [InlineData(DenyReason.NotNow, CueGlyph.Wait)]
    [InlineData(DenyReason.AimHigher, CueGlyph.ArrowUp)]
    [InlineData(DenyReason.AimLower, CueGlyph.ArrowDown)]
    [InlineData(DenyReason.NotHere, CueGlyph.Padlock)]
    [InlineData(DenyReason.Locked, CueGlyph.Padlock)]
    [InlineData(DenyReason.NotLit, CueGlyph.Flame)]
    [InlineData(DenyReason.DangerSoon, CueGlyph.Danger)]
    [InlineData(DenyReason.WouldPetrify, CueGlyph.Danger)]
    [InlineData(DenyReason.OutOfReach, CueGlyph.Slash)]
    [InlineData(DenyReason.WrongAngle, CueGlyph.Slash)]
    [InlineData(DenyReason.HandsFull, CueGlyph.Slash)]
    [InlineData(DenyReason.CantHolster, CueGlyph.Slash)]
    [InlineData(DenyReason.PackFull, CueGlyph.Slash)]
    [InlineData(DenyReason.PocketFull, CueGlyph.Slash)]
    [InlineData(DenyReason.OutOfSight, CueGlyph.Slash)]
    [InlineData(DenyReason.CantSwitch, CueGlyph.Slash)]
    [InlineData(DenyReason.Blocked, CueGlyph.Slash)]
    [InlineData(DenyReason.InTheWay, CueGlyph.Slash)]
    [InlineData(DenyReason.CantUse, CueGlyph.Slash)]
    [InlineData(DenyReason.NoWall, CueGlyph.Slash)]
    [InlineData(DenyReason.MovedAway, CueGlyph.Slash)]
    [InlineData(DenyReason.CantThrow, CueGlyph.Slash)]
    [InlineData(DenyReason.StuckToHand, CueGlyph.Slash)]
    [InlineData(DenyReason.NothingHeld, CueGlyph.Slash)]
    [InlineData(DenyReason.CantDrop, CueGlyph.Slash)]
    [InlineData(DenyReason.MicAlwaysOn, CueGlyph.Slash)]
    [InlineData(DenyReason.Overhang, CueGlyph.Slash)]
    [InlineData(DenyReason.TooFlat, CueGlyph.Slash)]
    [InlineData(DenyReason.Coach, CueGlyph.None)]
    [InlineData(DenyReason.HappenedHere, CueGlyph.None)]
    [InlineData(DenyReason.KeepHolding, CueGlyph.None)]
    [InlineData(DenyReason.NoStamina, CueGlyph.None)]
    [InlineData(DenyReason.NeedsTwoHands, CueGlyph.None)]
    [InlineData(DenyReason.UsedUp, CueGlyph.None)]
    [InlineData(DenyReason.NotWhileClimbing, CueGlyph.None)]
    [InlineData(DenyReason.NeedsGround, CueGlyph.None)]
    [InlineData(DenyReason.FriendsFar, CueGlyph.None)]
    [InlineData(DenyReason.PocketsFull, CueGlyph.None)]
    [InlineData(DenyReason.Occupied, CueGlyph.None)]
    [InlineData(DenyReason.Unanchored, CueGlyph.None)]
    [InlineData(DenyReason.Carried, CueGlyph.None)]
    [InlineData(DenyReason.NotInTrouble, CueGlyph.None)]
    [InlineData(DenyReason.TooSteep, CueGlyph.None)]
    [InlineData(DenyReason.Spoiled, CueGlyph.None)]
    [InlineData(DenyReason.NoPath, CueGlyph.None)]
    [InlineData(DenyReason.CantClone, CueGlyph.None)]
    [InlineData(DenyReason.Petrified, CueGlyph.None)]
    [InlineData(DenyReason.Stuck, CueGlyph.None)]
    [InlineData(DenyReason.NoRevive, CueGlyph.None)]
    [InlineData(DenyReason.NeedsFriend, CueGlyph.None)]
    [InlineData(DenyReason.ItemWouldDrop, CueGlyph.None)]
    [InlineData(DenyReason.Stowed, CueGlyph.None)]
    [InlineData(DenyReason.Dropped, CueGlyph.None)]
    [InlineData(DenyReason.PackWouldDrop, CueGlyph.None)]
    [InlineData(DenyReason.TooHeavy, CueGlyph.None)]
    [InlineData(DenyReason.CantCook, CueGlyph.None)]
    [InlineData(DenyReason.FuseLit, CueGlyph.None)]
    [InlineData(DenyReason.UseOtherHand, CueGlyph.None)]
    [InlineData(DenyReason.Revived, CueGlyph.None)]
    public void Glyph_FollowsTheCueTable(DenyReason reason, CueGlyph glyph) =>
        Assert.Equal(glyph, DenyGlyph.For(reason));

    [Fact]
    public void NewReasons_KeepTheOldValues()
    {
        // Appended only: the self-test reports and saved logs name reasons by value.
        Assert.Equal(30, (int)DenyReason.Blocked);
        Assert.True(DenyReason.TooSteep > DenyReason.Blocked);
        Assert.Equal(DenyReason.DangerSoon + 1, DenyReason.MicAlwaysOn);
        Assert.Equal(DenyReason.HappenedHere + 1, DenyReason.NothingHeld);
        Assert.Equal(DenyReason.NothingHeld + 1, DenyReason.CantDrop);
        Assert.Equal(DenyReason.CantDrop + 1, DenyReason.WouldPetrify);
        Assert.Equal(DenyReason.WouldPetrify + 1, DenyReason.InTheWay);
        Assert.Equal(DenyReason.InTheWay + 1, DenyReason.Coach);
        Assert.Equal(DenyReason.Coach + 1, DenyReason.PocketFull);
        Assert.Equal(DenyReason.PocketFull + 1, DenyReason.OutOfSight);
        Assert.Equal(DenyReason.OutOfSight + 1, DenyReason.BackTaken);
        Assert.Equal(DenyReason.BackTaken + 1, DenyReason.ReachToward);
        Assert.Equal(DenyReason.ReachToward + 1, DenyReason.Count);
    }

    [Fact]
    public void ReachToward_SaysHowToReach()
    {
        Assert.Equal("Reach toward them", DenyText.Label(DenyReason.ReachToward));
        Assert.Equal("Open hand at the ring", DenyText.Hint(DenyReason.ReachToward));
    }

    [Fact]
    public void PocketFull_PointsAtAnEmptyPocket()
    {
        Assert.Equal("Pocket taken", DenyText.Label(DenyReason.PocketFull));
        // Not to be read as the belt's "Pockets full".
        Assert.NotEqual(
            DenyText.Label(DenyReason.PocketsFull),
            DenyText.Label(DenyReason.PocketFull)
        );
        Assert.Equal("Pick an empty pocket", DenyText.Hint(DenyReason.PocketFull));
    }

    [Fact]
    public void OutOfSight_AsksToStepWhereTheEyesSeeIt()
    {
        Assert.Equal("Can't see it", DenyText.Label(DenyReason.OutOfSight));
        Assert.Equal("Step where you see it", DenyText.Hint(DenyReason.OutOfSight));
    }

    [Fact]
    public void WouldPetrify_SaysItPetrifies()
    {
        Assert.Equal("Would petrify you", DenyText.Label(DenyReason.WouldPetrify));
        Assert.Equal("", DenyText.Hint(DenyReason.WouldPetrify));
    }

    [Fact]
    public void Aim_NamesTheShooterAndTheWayToTurnIt()
    {
        // The vine shooter's window (VineShooter.cs:82-87): AimHigher means it points too far down.
        Assert.Equal("Aimed too low", DenyText.Label(DenyReason.AimHigher));
        Assert.Equal("Point the shooter higher", DenyText.Hint(DenyReason.AimHigher));
        Assert.Equal("Aimed too high", DenyText.Label(DenyReason.AimLower));
        Assert.Equal("Point the shooter lower", DenyText.Hint(DenyReason.AimLower));
    }

    [Fact]
    public void HandsFull_PointsAtTheOtherHand()
    {
        Assert.Equal("This hand is busy", DenyText.Label(DenyReason.HandsFull));
        Assert.Equal("Use your other hand", DenyText.Hint(DenyReason.HandsFull));
    }

    [Fact]
    public void LabelsAndHints_FitTheirBoxes()
    {
        for (var r = DenyReason.None + 1; r < DenyReason.Count; r++)
        {
            Assert.True(DenyText.Label(r).Length <= 20, $"{r}: label '{DenyText.Label(r)}'");
            Assert.True(DenyText.Hint(r).Length <= 24, $"{r}: hint '{DenyText.Hint(r)}'");
        }
    }

    [Theory]
    [InlineData(DenyReason.Coach)]
    [InlineData(DenyReason.ItemWouldDrop)]
    [InlineData(DenyReason.Stowed)]
    [InlineData(DenyReason.Dropped)]
    [InlineData(DenyReason.PackWouldDrop)]
    [InlineData(DenyReason.CantCook)]
    [InlineData(DenyReason.FuseLit)]
    [InlineData(DenyReason.UseOtherHand)]
    [InlineData(DenyReason.Revived)]
    public void CoachAndRetired_HaveNoText(DenyReason reason)
    {
        Assert.Equal("", DenyText.Label(reason));
        Assert.Equal("", DenyText.Hint(reason));
        Assert.Equal(CueGlyph.None, DenyGlyph.For(reason));
    }

    [Fact]
    public void TooHeavy_IsBackForTheSnowball()
    {
        // #211: a snowball grown past pickup size refuses the grip with the haptic-only deny; no hint, no glyph.
        Assert.Equal("Too heavy", DenyText.Label(DenyReason.TooHeavy));
        Assert.Equal("", DenyText.Hint(DenyReason.TooHeavy));
        Assert.True(CueBudget.HapticOnly(DenyReason.TooHeavy));
        Assert.Equal(CueGlyph.None, DenyGlyph.For(DenyReason.TooHeavy));
    }

    [Theory]
    // D7: only kept refusals name a next step; these say no more than their label.
    [InlineData(DenyReason.CantHolster)]
    [InlineData(DenyReason.Locked)]
    [InlineData(DenyReason.NotNow)]
    [InlineData(DenyReason.PackFull)]
    [InlineData(DenyReason.KeepHolding)]
    [InlineData(DenyReason.NeedsTwoHands)]
    [InlineData(DenyReason.CantSwitch)]
    [InlineData(DenyReason.NoStamina)]
    [InlineData(DenyReason.PocketsFull)]
    public void TrimmedReasons_HaveNoHint(DenyReason reason) =>
        Assert.Equal("", DenyText.Hint(reason));

    [Fact]
    public void CantDrop_SaysItStays()
    {
        Assert.Equal("Can't drop this", DenyText.Label(DenyReason.CantDrop));
        Assert.Equal("It stays in your hand", DenyText.Hint(DenyReason.CantDrop));
    }

    [Fact]
    public void NothingHeld_SaysWherePingLives()
    {
        Assert.Equal("Nothing to drop", DenyText.Label(DenyReason.NothingHeld));
        Assert.Equal("Ping on the other hand", DenyText.Hint(DenyReason.NothingHeld));
    }

    [Fact]
    public void NothingHeld_NamesThePingButtonAndItsSide()
    {
        Assert.Equal(
            "Nothing to drop\n<size=72%><color=#d8f4ee>Ping: left D-PAD UP</color></size>",
            DenyText.NothingHeld(true, "D-PAD UP")
        );
        Assert.Contains(
            "Ping: right B/X/Y",
            DenyText.NothingHeld(false, "B/X/Y"),
            StringComparison.Ordinal
        );
        foreach (string device in ButtonSpotTests.Devices)
        foreach (bool left in new[] { true, false })
        {
            var hint = "Ping: right " + ControllerLabels.Glyph(VRControl.Secondary, left, device);
            Assert.True(hint.Length <= 24, hint);
        }
    }

    [Fact]
    public void PassportClosed_NamesTheOpeningTriggerAndItsSide()
    {
        Assert.Equal(
            "Passport is closed\n<size=72%><color=#d8f4ee>Open: left TRIGGER</color></size>",
            DenyText.PassportClosed(true, "TRIGGER")
        );
        Assert.Contains(
            "Open: right TRIGGER",
            DenyText.PassportClosed(false, "TRIGGER"),
            StringComparison.Ordinal
        );
        foreach (string device in ButtonSpotTests.Devices)
        foreach (bool left in new[] { true, false })
        {
            var hint = "Open: right " + ControllerLabels.Glyph(VRControl.Trigger, left, device);
            Assert.True(hint.Length <= 24, hint);
        }
    }

    [Fact]
    public void PassportCoachTexts_FitTheLabel()
    {
        const string Soft = "\n<size=72%><color=#d8f4ee>";
        foreach (
            string text in new[]
            {
                DenyText.PassportClosed(false, "TRIGGER"),
                DenyText.PointToPress,
                DenyText.AimToPress,
                DenyText.OpenHandToTurn,
            }
        )
        {
            int soft = text.IndexOf(Soft, StringComparison.Ordinal);
            Assert.True(soft is > 0 and <= 20, text);
            Assert.True(text.Length - soft - Soft.Length - "</color></size>".Length <= 24, text);
        }
    }

    [Fact]
    public void PassportCoachTexts_AreExact()
    {
        Assert.Equal(
            "Point to press\n<size=72%><color=#d8f4ee>Grip closed, index out</color></size>",
            DenyText.PointToPress
        );
        Assert.Equal(
            "Aim to press\n<size=72%><color=#d8f4ee>Then pull the trigger</color></size>",
            DenyText.AimToPress
        );
        Assert.Equal(
            "Open hand to turn\n<size=72%><color=#d8f4ee>Swipe across the page</color></size>",
            DenyText.OpenHandToTurn
        );
    }

    [Theory]
    [InlineData(DenyReason.TooSteep)]
    public void SurfacesAndWeight_Slip(DenyReason reason) =>
        Assert.Same(DenyHaptics.Slip, DenyHaptics.For(reason));

    [Fact]
    public void EndStop_IsOneHardThunk()
    {
        Assert.Equal(HapticVocabulary.EndStop, CueHaptics.EndStop);
        Assert.True(CueHaptics.EndStop.Amplitude > CueHaptics.Contact.Amplitude);
        Assert.True(CueHaptics.EndStop.Amplitude > HapticVocabulary.Thunk().Amplitude);
        // Hard, but a refusal (Alert) stays the strongest thing the player feels.
        foreach (var p in DenyHaptics.Deny)
            Assert.True(
                CueHaptics.EndStop.Amplitude < p.Amplitude,
                "a refusal is felt harder than an end stop"
            );
    }

    [Fact]
    public void Danger_IsTheAlarmTrain_FasterAndStrongerWithUrgency()
    {
        Assert.True(AlarmTrain.Interval(1f) < AlarmTrain.Interval(0f) / 2f);
        Assert.True(AlarmTrain.Amplitude(1f) > AlarmTrain.Amplitude(0f));
        var d = new AlarmTrain();
        Assert.True(d.TryTick(0f, 0f, out _));
        Assert.True(d.TryTick(AlarmTrain.DubDelay, 0f, out _));
        Assert.False(d.TryTick(AlarmTrain.Interval(0f) * 0.9f, 0f, out _));
        // Rising urgency shortens the wait already running.
        Assert.True(d.TryTick(AlarmTrain.Interval(1f) + 0.001f, 1f, out var hot));
        Assert.Equal(AlarmTrain.Amplitude(1f), hot.Amplitude);
    }

    [Fact]
    public void EveryReason_HasADrawableGlyph()
    {
        for (var r = DenyReason.None + 1; r < DenyReason.Count; r++)
        {
            var g = DenyGlyph.For(r);
            Assert.True(Enum.IsDefined(g), $"{r}: glyph {g} undefined");
            // Wait is drawn by the runtime's sweeping arc and None is the bare ring; every other glyph needs a stroke.
            int points = GlyphShape.Stroke(g, 0).Length;
            Assert.True(
                g is CueGlyph.Wait or CueGlyph.None
                    || (points >= 2 && points <= GlyphShape.MaxPoints),
                $"{r}: glyph {g} has no stroke to draw"
            );
        }
    }

    [Fact]
    public void EveryGlyph_ButWait_HasAStroke_InsideTheRing()
    {
        foreach (var g in Enum.GetValues<CueGlyph>())
        {
            var a = GlyphShape.Stroke(g, 0);
            var b = GlyphShape.Stroke(g, 1);
            Assert.True(GlyphShape.MaxPoints >= a.Length && GlyphShape.MaxPoints >= b.Length);
            if (g is CueGlyph.Wait or CueGlyph.None)
            {
                // Wait's arc is swept by the runtime; None is the bare ring.
                Assert.Empty(a);
                Assert.Empty(b);
                continue;
            }
            Assert.True(a.Length >= 2, g.ToString());
            Assert.True(b.Length == 0 || b.Length >= 2, g.ToString());
            if (g == CueGlyph.Pin)
                continue;
            foreach (var p in a)
                Assert.True(p.Length() <= 0.85f, $"{g} leaves the ring at {p}");
            foreach (var p in b)
                Assert.True(p.Length() <= 0.85f, $"{g} leaves the ring at {p}");
        }
    }

    [Fact]
    public void Glyphs_AreDifferentShapes()
    {
        var all = Enum.GetValues<CueGlyph>();
        for (int i = 0; i < all.Length; i++)
        for (int j = i + 1; j < all.Length; j++)
        {
            if (
                all[i] is CueGlyph.Wait or CueGlyph.None
                || all[j] is CueGlyph.Wait or CueGlyph.None
            )
                continue;
            bool same =
                Same(GlyphShape.Stroke(all[i], 0), GlyphShape.Stroke(all[j], 0))
                && Same(GlyphShape.Stroke(all[i], 1), GlyphShape.Stroke(all[j], 1));
            Assert.False(same, $"{all[i]} and {all[j]} draw the same");
        }
    }

    [Fact]
    public void Arrows_PointTheirWay()
    {
        // The head (stroke 1) sits at the top for up and the bottom for down.
        Assert.True(Mean(GlyphShape.Stroke(CueGlyph.ArrowUp, 1)).Y > 0f);
        Assert.True(Mean(GlyphShape.Stroke(CueGlyph.ArrowDown, 1)).Y < 0f);
    }

    [Theory]
    [InlineData(CueSound.Transmit)]
    [InlineData(CueSound.EndStop)]
    [InlineData(CueSound.Danger)]
    public void NewTones_AreShortQuietAndClickFree(CueSound sound)
    {
        var s = CueTones.Make(sound, Rate);
        Assert.InRange(s.Length, Rate / 25, Rate * 3 / 10);
        float peak = 0f;
        foreach (var v in s)
            peak = Math.Max(peak, Math.Abs(v));
        Assert.True(peak <= CueTones.Peak + 1e-4f);
        Assert.True(peak > 0.05f);
        Assert.True(Math.Abs(s[0]) < 0.01f && Math.Abs(s[^1]) < 0.01f, "edges must be silent");
    }

    [Fact]
    public void Cancel_IsOneSoftShortClick()
    {
        var s = CueTones.Make(CueSound.Cancel, Rate);
        Assert.Equal((int)(Rate * 0.015f), s.Length);
        float peak = 0f;
        int crossings = 0;
        for (int i = 0; i < s.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(s[i]));
            if (i > 0 && (s[i - 1] < 0f) != (s[i] < 0f))
                crossings++;
        }
        // Half the gain of the other cues.
        Assert.InRange(peak, CueTones.Peak * 0.4f, CueTones.Peak * 0.5f + 1e-4f);
        // One 1200 Hz note: about 2 x 1200 x 0.015 = 36 sign changes.
        Assert.InRange(crossings, 32, 38);
        Assert.True(Math.Abs(s[0]) < 0.01f && Math.Abs(s[^1]) < 0.01f, "edges must be silent");
    }

    [Fact]
    public void EverySound_HasItsOwnTone()
    {
        var all = Enum.GetValues<CueSound>();
        for (int i = 0; i < all.Length; i++)
        for (int j = i + 1; j < all.Length; j++)
        {
            var a = CueTones.Make(all[i], Rate);
            var b = CueTones.Make(all[j], Rate);
            Assert.False(
                a.Length == b.Length && a.AsSpan().SequenceEqual(b),
                $"{all[i]} sounds like {all[j]}"
            );
        }
    }

    [Fact]
    public void Contact_IsOneTick_AboveTheFloor()
    {
        Assert.Equal(HapticVocabulary.Tick, CueHaptics.Contact);
        Assert.True(CueHaptics.Contact.Amplitude >= HapticVocabulary.Floor);
        Assert.True(CueHaptics.Contact.Seconds >= HapticVocabulary.MinSeconds);
        foreach (var p in DenyHaptics.Deny)
            Assert.True(CueHaptics.Contact.Amplitude < p.Amplitude);
    }

    [Fact]
    public void Progress_IsTheRamp_RisingAtItsOwnPace()
    {
        var p = new RampTrain();
        Assert.True(p.TryTick(0f, 0f, out var first));
        Assert.False(p.TryTick(0.0625f, 0.1f, out _));
        Assert.True(p.TryTick(0.25f, 0.9f, out var late));
        Assert.True(late.Amplitude > first.Amplitude);
        Assert.True(first.Amplitude >= HapticVocabulary.RampFloor);
        Assert.True(late.Amplitude <= HapticVocabulary.Ceiling);
    }

    [Fact]
    public void FlatTint_TurnsADarkBarRed_AndZeroIsTheOriginal()
    {
        var dark = new Vector4(0.1f, 0.1f, 0.1f, 0.6f);
        Assert.Equal(dark, DenyTintMath.Flat(dark, 0f));
        var red = DenyTintMath.Flat(dark, 1f);
        Assert.True(red.X > 0.8f && red.Y < 0.3f && red.Z < 0.3f, red.ToString());
        Assert.True(DenyTintMath.IsFlat(dark, red));
        Assert.False(DenyTintMath.IsFlat(dark, dark));
    }

    [Fact]
    public void StatusAlert_Kick_RaisesTheWristOnce()
    {
        var a = new StatusAlert();
        a.Update(1f, new float[4], 0.05f);
        a.Kick();
        Assert.True(a.Update(1f, new float[4], 0.05f));
        Assert.False(a.Update(1f, new float[4], 0.05f));
        Assert.True(a.Pulse > 0f);
    }

    static bool Same(Vector2[] a, Vector2[] b) => a.AsSpan().SequenceEqual(b);

    static Vector2 Mean(Vector2[] s)
    {
        var sum = Vector2.Zero;
        foreach (var p in s)
            sum += p;
        return sum / s.Length;
    }
}
