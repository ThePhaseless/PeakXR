using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class GuideTests
{
    public static TheoryData<GuideTopic> Topics()
    {
        var data = new TheoryData<GuideTopic>();
        for (int i = 0; i < (int)GuideTopic.Count; i++)
            data.Add((GuideTopic)i);
        return data;
    }

    [Theory]
    [MemberData(nameof(Topics))]
    public void EveryTopic_HasAShortNamedLoopingDemo(GuideTopic topic)
    {
        var demo = GuideTable.Get(topic);
        Assert.Equal(topic, demo.Topic);
        Assert.False(string.IsNullOrEmpty(demo.Name));
        Assert.InRange(demo.Name.Length, 1, 24);
        Assert.InRange(demo.Caption.Length, 1, 60);
        Assert.InRange(demo.Loop, 1.5f, 5f);
        Assert.True(demo.Left != null || demo.Right != null, "a demo shows at least one hand");
    }

    [Fact]
    public void PingAndEmoteCaptions_NameThePingButtonOfTheControllerInHand()
    {
        foreach (var t in new[] { GuideTopic.Ping, GuideTopic.Emote })
        {
            var raw = GuideTable.Get(t).Caption;
            Assert.Contains(GuideTable.PingButton, raw, System.StringComparison.Ordinal);
            Assert.DoesNotContain("upper button", raw, System.StringComparison.Ordinal);
        }
        Assert.Equal(
            "Point the hand, tap left D-PAD UP to ping.",
            GuideTable.Caption(GuideTopic.Ping, true, "D-PAD UP")
        );
        Assert.Equal(
            "Hold right B/X/Y, reach an emote, let go. More on page 2.",
            GuideTable.Caption(GuideTopic.Emote, false, "B/X/Y")
        );
        // A Vive wand or WMR has no printed ping button: it clicks the pad (#448).
        Assert.Equal(
            "Point the hand, tap the left pad to ping.",
            GuideTable.Caption(GuideTopic.Ping, true, null)
        );
        Assert.Equal(
            "Hold the right pad, reach an emote, let go. More on page 2.",
            GuideTable.Caption(GuideTopic.Emote, false, null)
        );
    }

    [Fact]
    public void EmoteDemo_FlicksTheOpeningHandsStickSideways_WithTheButtonHeld()
    {
        var keys = GuideTable.Get(GuideTopic.Emote).Left.Keys;
        Assert.Contains(keys, k => k.Button == GuideButton.Upper && k.Stick.X >= PageFlick.Flick);
        // Back in the centre before the hand reaches for the slice, as the wheel wants it.
        Assert.Contains(
            keys,
            k =>
                k.Button == GuideButton.Upper
                && k.Time > 1.2f
                && k.Stick.Length() < PageFlick.Centre
        );
    }

    [Theory]
    [MemberData(nameof(Topics))]
    public void EveryCaption_FilledIn_IsShortAndHasNoPlaceholder(GuideTopic topic)
    {
        foreach (
            var caption in new[]
            {
                GuideTable.Caption(topic, false, "D-PAD UP"),
                GuideTable.Caption(topic, false, null),
            }
        )
        {
            Assert.DoesNotContain("{", caption, System.StringComparison.Ordinal);
            Assert.InRange(caption.Length, 1, 60);
        }
    }

    [Fact]
    public void Recenter_ShownOnBothSticks_TheChordEveryControllerHas()
    {
        var demo = GuideTable.Get(GuideTopic.PauseRecenter);
        Assert.Contains(demo.Left.Keys, k => k.Button == GuideButton.StickClick);
        Assert.Contains(demo.Right.Keys, k => k.Button == GuideButton.StickClick);
        Assert.Contains("both sticks", demo.Caption, System.StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Topics))]
    public void EveryTrack_IsSortedAndInsideTheLoop(GuideTopic topic)
    {
        var demo = GuideTable.Get(topic);
        foreach (var track in new[] { demo.Body, demo.Left, demo.Right })
            AssertTrack(track, demo.Loop);
        foreach (var prop in demo.Props)
            AssertTrack(prop.Track, demo.Loop);
        foreach (var sound in demo.Sounds)
            Assert.InRange(sound.Time, 0f, demo.Loop);
    }

    static void AssertTrack(GuideTrack track, float loop)
    {
        if (track == null)
            return;
        Assert.NotEmpty(track.Keys);
        for (int i = 0; i < track.Keys.Length; i++)
        {
            Assert.InRange(track.Keys[i].Time, 0f, loop);
            if (i > 0)
                Assert.True(track.Keys[i].Time >= track.Keys[i - 1].Time, "keys out of order");
        }
    }

    [Fact]
    public void Topics_TheTutorialMustCover_AreThere()
    {
        // The VR mechanics PeakXR adds; the list in docs/controls.md "VR Guide".
        foreach (
            var t in new[]
            {
                GuideTopic.Grab,
                GuideTopic.TwoHand,
                GuideTopic.Throw,
                GuideTopic.Eat,
                GuideTopic.Holster,
                GuideTopic.Backpack,
                GuideTopic.Climb,
                GuideTopic.Rope,
                GuideTopic.Piton,
                GuideTopic.Cook,
                GuideTopic.Light,
                GuideTopic.Lid,
                GuideTopic.Bugle,
                GuideTopic.Bandage,
                GuideTopic.Parasol,
                GuideTopic.Turn,
                GuideTopic.Move,
                GuideTopic.Crouch,
                GuideTopic.Emote,
                GuideTopic.PauseRecenter,
                GuideTopic.Laser,
                GuideTopic.Wrist,
                GuideTopic.Refused,
                GuideTopic.Ping,
                GuideTopic.Mic,
                GuideTopic.Mute,
                GuideTopic.Spectate,
            }
        )
            Assert.Equal(t, GuideTable.Get(t).Topic);
    }

    [Theory]
    [InlineData(GuideTopic.Ping, CueSound.Notice)]
    [InlineData(GuideTopic.Mic, CueSound.Transmit)]
    [InlineData(GuideTopic.Mute, CueSound.Cancel)]
    [InlineData(GuideTopic.Spectate, CueSound.Notice)]
    public void CommsDemos_PlayTheCueTheGameUses(GuideTopic topic, CueSound sound)
    {
        var demo = GuideTable.Get(topic);
        Assert.Contains(demo.Sounds, s => s.Sound == sound);
    }

    [Fact]
    public void MicDemo_ClicksOnOpenAndClose_AtTheHand()
    {
        var demo = GuideTable.Get(GuideTopic.Mic);
        Assert.Equal(2, Array.FindAll(demo.Sounds, s => s.Sound == CueSound.Transmit).Length);
        Assert.All(demo.Sounds, s => Assert.NotEqual(GuideAnchor.Free, s.Anchor));
    }

    [Fact]
    public void GrabCaption_PutsTheDropOnTheMainHand()
    {
        // F11: the drop is the dominant hand's upper button (BindingTable Drop, Interaction.DropButton), not the
        // holding hand's.
        var demo = GuideTable.Get(GuideTopic.Grab);
        Assert.DoesNotContain("that hand", demo.Caption, StringComparison.Ordinal);
        Assert.Contains("main hand", demo.Caption, StringComparison.Ordinal);
    }

    [Fact]
    public void HammerDemo_HoldsTheUseTriggerThroughTheStrikes()
    {
        // F10: the spike cast runs only while use is held (SpikeHammer.BeforeUpdate returns on tick <= 0).
        var demo = GuideTable.Get(GuideTopic.Hammer);
        Assert.Contains("trigger", demo.Caption, StringComparison.Ordinal);
        foreach (var sound in demo.Sounds)
        {
            var spikeHand = demo.Left.Sample(sound.Time);
            Assert.Equal(GuideButton.Trigger, spikeHand.Button);
            Assert.True(spikeHand.Trigger >= 1f, $"trigger {spikeHand.Trigger} at {sound.Time}");
        }
    }

    [Fact]
    public void PingAndSpectateDemos_UseTheirControls()
    {
        static bool Pressed(GuideTrack track, System.Func<GuideKey, bool> test) =>
            track != null && Array.Exists(track.Keys, k => test(k));
        var ping = GuideTable.Get(GuideTopic.Ping);
        // Ping is the off hand's upper button only; no hand squeezes a trigger for it.
        Assert.True(Pressed(ping.Left, k => k.Button == GuideButton.Upper), "upper button tap");
        Assert.False(Pressed(ping.Left, k => k.Trigger > 0.5f), "left trigger squeeze");
        Assert.False(Pressed(ping.Right, k => k.Trigger > 0.5f), "right trigger squeeze");
        var spectate = GuideTable.Get(GuideTopic.Spectate);
        Assert.True(Pressed(spectate.Right, k => k.Stick.Y > 0.5f), "stick flick up");
        Assert.True(Pressed(spectate.Right, k => k.Stick.Y < -0.5f), "stick flick down");
    }

    [Fact]
    public void Sample_EasesBetweenKeys_AndHoldsAtTheEnds()
    {
        var track = new GuideTrack(
            GuideTable.K(1f, new Vector3(0f, 0f, 0f), grip: 0f),
            GuideTable.K(2f, new Vector3(1f, 0f, 0f), grip: 1f, button: GuideButton.Upper)
        );
        TestUtil.Near(Vector3.Zero, track.Sample(0f).Pos);
        TestUtil.Near(new Vector3(0.5f, 0f, 0f), track.Sample(1.5f).Pos);
        // Smoothstep: a quarter of the way in time is less than a quarter of the way in space.
        Assert.True(track.Sample(1.25f).Pos.X < 0.25f);
        TestUtil.Near(1f, track.Sample(3f).Grip);
        // A button belongs to the key that starts the span: held only from its own key on.
        Assert.Equal(GuideButton.None, track.Sample(1.9f).Button);
        Assert.Equal(GuideButton.Upper, track.Sample(2f).Button);
    }

    [Fact]
    public void AnchoredProp_FollowsTheHand_ThenFliesFree()
    {
        var hand = new GuideTrack(
            GuideTable.K(0f, new Vector3(0f, 0f, 0f)),
            GuideTable.K(1f, new Vector3(0f, 0f, 1f))
        );
        var prop = new GuideProp(
            GuideShape.Ball,
            0.1f,
            new GuideTrack(
                GuideTable.K(0f, Vector3.Zero, anchor: GuideAnchor.Right),
                GuideTable.K(1f, Vector3.Zero, anchor: GuideAnchor.Right),
                GuideTable.K(2f, new Vector3(0f, 0f, 3f))
            )
        );
        var demo = new GuideDemo(
            GuideTopic.Throw,
            "Throw",
            "Swing and open",
            2f,
            null,
            null,
            hand,
            new[] { prop },
            Array.Empty<GuideSound>()
        );
        TestUtil.Near(new Vector3(0f, 0f, 0.5f), demo.PropPosition(0, 0.5f));
        TestUtil.Near(new Vector3(0f, 0f, 2f), demo.PropPosition(0, 1.5f));
        TestUtil.Near(new Vector3(0f, 0f, 3f), demo.PropPosition(0, 2f));
    }

    [Fact]
    public void Hands_MoveWithTheBody_AndTurnWithIt()
    {
        var body = new GuideTrack(GuideTable.K(0f, new Vector3(0f, 1f, 0f), yaw: 90f));
        var hand = new GuideTrack(GuideTable.K(0f, new Vector3(0f, 0f, 1f)));
        var demo = new GuideDemo(
            GuideTopic.Turn,
            "Turn",
            "Flick",
            2f,
            body,
            null,
            hand,
            Array.Empty<GuideProp>(),
            Array.Empty<GuideSound>()
        );
        // Yaw turns clockwise seen from above, like Unity's Y rotation: forward becomes right.
        TestUtil.Near(new Vector3(1f, 1f, 0f), demo.HandPosition(false, 0f), 1e-3f);
    }

    [Theory]
    [InlineData(0.4f, 0.6f, 0.5f, true)]
    [InlineData(0.5f, 0.6f, 0.5f, false)]
    [InlineData(0.4f, 0.5f, 0.5f, true)]
    [InlineData(2.9f, 0.1f, 0.05f, true)] // wrapped past the loop end
    [InlineData(2.9f, 0.1f, 2.95f, true)]
    [InlineData(2.9f, 0.1f, 1f, false)]
    [InlineData(0.4f, 0.4f, 0.4f, false)]
    public void Crossed_FiresOncePerLoop(float prev, float now, float at, bool expected) =>
        Assert.Equal(expected, GuideDemo.Crossed(prev, now, at));

    [Fact]
    public void Prop_IsVisibleOnlyInsideItsWindow()
    {
        var always = new GuideProp(
            GuideShape.Ball,
            0.1f,
            new GuideTrack(GuideTable.K(0f, Vector3.Zero))
        );
        Assert.True(always.VisibleAt(0f) && always.VisibleAt(9f));
        var window = new GuideProp(
            GuideShape.Target,
            0.1f,
            new GuideTrack(GuideTable.K(0f, Vector3.Zero)),
            from: 1f,
            to: 2f
        );
        Assert.False(window.VisibleAt(0.5f));
        Assert.True(window.VisibleAt(1f));
        Assert.False(window.VisibleAt(2f));
    }

    /// <summary>Review row 12: the mechanics added since the guide was written, and the co-op verbs and tool gestures.</summary>
    public static TheoryData<GuideTopic, CueSound> NewTopics() =>
        new()
        {
            { GuideTopic.Socket, CueSound.WouldWork },
            { GuideTopic.ReleaseDrop, CueSound.Notice },
            { GuideTopic.EdgeRing, CueSound.Refused },
            { GuideTopic.FirstLabel, CueSound.Refused },
            { GuideTopic.RopePump, CueSound.WouldWork },
            { GuideTopic.Chest, CueSound.WouldWork },
            { GuideTopic.GroundPickup, CueSound.WouldWork },
            { GuideTopic.HelpUp, CueSound.WouldWork },
            { GuideTopic.Carry, CueSound.WouldWork },
            { GuideTopic.Feed, CueSound.WouldWork },
            { GuideTopic.Struggle, CueSound.WouldWork },
            { GuideTopic.Hammer, CueSound.WouldWork },
            { GuideTopic.Glider, CueSound.WouldWork },
            { GuideTopic.GiveUp, CueSound.Notice },
        };

    [Theory]
    [MemberData(nameof(NewTopics))]
    public void NewTopics_AreThere_AndPlayTheirCue(GuideTopic topic, CueSound sound)
    {
        var demo = GuideTable.Get(topic);
        Assert.Equal(topic, demo.Topic);
        Assert.Contains(demo.Sounds, s => s.Sound == sound);
    }

    [Fact]
    public void EatDemo_TheTriggerAloneIsRefused_TheMouthEats()
    {
        var eat = GuideTable.Get(GuideTopic.Eat);
        Assert.Contains(eat.Sounds, s => s.Sound == CueSound.Refused);
        Assert.Contains(eat.Sounds, s => s.Sound == CueSound.WouldWork);
        Assert.Contains(eat.Right.Keys, k => k.Trigger > 0.5f);
    }

    [Fact]
    public void StatueDemo_OneOpenHandRestsOnIt()
    {
        var statue = GuideTable.Get(GuideTopic.Chest);
        Assert.DoesNotContain(statue.Left.Keys, k => k.Grip > 0.5f);
        Assert.DoesNotContain(statue.Right.Keys, k => k.Grip > 0.5f);
        Assert.Single(statue.Left.Keys);
        Assert.DoesNotContain(statue.Sounds, s => s.Sound == CueSound.Refused);
    }

    [Fact]
    public void HelpUpDemo_AnOpenPalmTowardThemIsEnough()
    {
        // Issue #451: the palm held out is the reach; no grip, and no ring that asks for one.
        const float Catch = 1f;
        var demo = GuideTable.Get(GuideTopic.HelpUp);
        Assert.Contains("open palm", demo.Caption, StringComparison.Ordinal);
        Assert.All(demo.Right.Keys, k => Assert.Equal(0f, k.Grip + k.Trigger));
        Assert.DoesNotContain(demo.Props, p => p.Shape == GuideShape.Target);
        Assert.Contains(
            demo.Sounds,
            s => s.Sound == CueSound.WouldWork && Math.Abs(s.Time - Catch) < 0.01f
        );

        int friend = Array.FindIndex(demo.Props, p => p.Shape == GuideShape.Ball);
        var toFriend = demo.PropPosition(friend, Catch) - demo.HandPosition(false, Catch);
        Assert.InRange(toFriend.Length(), 0.15f, 0.25f);

        // The ghost pad turns as Unity's Euler does: roll, then pitch.
        var hand = demo.Right.Sample(Catch);
        var palm = Vector3.Transform(
            GripFrame.Palm(false),
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, hand.Pitch * MathF.PI / 180f)
                * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, hand.Roll * MathF.PI / 180f)
        );
        Assert.True(
            Vector3.Dot(palm, Vector3.Normalize(toFriend)) > 0.7f,
            $"palm {palm} faces away from the friend {toFriend}"
        );

        TestUtil.Near(demo.HandPosition(false, 1.8f), demo.PropPosition(friend, 1.8f));
    }

    [Fact]
    public void FeedDemo_TheHandStopsShortOfTheMouth()
    {
        // Issue #415: food is held out before the face, not in it, and the ring stays up while the hand holds.
        const float Holding = 1.5f;
        var demo = GuideTable.Get(GuideTopic.Feed);
        var ring = Assert.Single(demo.Props, p => p.Shape == GuideShape.Target);
        var mouth = ring.Track.Keys[0].Pos;
        Assert.All(demo.Right.Keys, k => Assert.True(Vector3.Distance(k.Pos, mouth) >= 0.2f));
        Assert.InRange(Vector3.Distance(demo.HandPosition(false, Holding), mouth), 0.2f, 0.4f);
        Assert.True(ring.VisibleAt(Holding), "the ring is up while the hand holds");
    }

    [Fact]
    public void GiveUpDemo_BothGripsAndBothTriggers()
    {
        var giveUp = GuideTable.Get(GuideTopic.GiveUp);
        Assert.Contains(giveUp.Left.Keys, k => k.Grip > 0.5f && k.Trigger > 0.5f);
        Assert.Contains(giveUp.Right.Keys, k => k.Grip > 0.5f && k.Trigger > 0.5f);
    }

    [Fact]
    public void BackpackDemo_CarriesThePackAndTakesAndPutsThroughItsWheel()
    {
        // Issue #257: the off hand takes the pack off the shoulder, the other hand points at a wheel slice: grip takes,
        // open puts; the off hand opens over the shoulder again to wear it.
        var demo = GuideTable.Get(GuideTopic.Backpack);
        Assert.Contains("pack", demo.Caption, StringComparison.Ordinal);

        var pack = Array.Find(
            demo.Props,
            p =>
                p.Shape == GuideShape.Box
                && Array.Exists(p.Track.Keys, k => k.Anchor == GuideAnchor.Left)
        );
        Assert.NotNull(pack);
        var carried = Array.FindAll(pack.Track.Keys, k => k.Anchor == GuideAnchor.Left);
        float carryFrom = carried[0].Time;
        float carryTo = carried[^1].Time;
        Assert.Equal(GuideAnchor.Free, pack.Track.Keys[0].Anchor);
        Assert.Equal(GuideAnchor.Free, pack.Track.Keys[^1].Anchor);

        // The left grip closes before the carry and stays closed through it; it opens only after the pack is back on.
        Assert.All(
            Array.FindAll(demo.Left.Keys, k => k.Time >= carryFrom && k.Time <= carryTo),
            k => Assert.Equal(1f, k.Grip)
        );
        var leftOpen = Array.Find(demo.Left.Keys, k => k.Time > carryTo && k.Grip == 0f);
        Assert.True(
            leftOpen.Time > carryTo && leftOpen.Time <= carryTo + 0.3f,
            "the left hand opens at the shoulder"
        );
        Assert.True(leftOpen.Pos.Z < 0f, "the pack goes back on behind the shoulder");
        Assert.Contains(
            demo.Sounds,
            s => s.Sound == CueSound.WouldWork && Math.Abs(s.Time - leftOpen.Time) < 0.01f
        );

        // The game's backpack wheel and a laser show while the pack is in hand.
        var wheel = Array.Find(demo.Props, p => p.Shape == GuideShape.Wheel);
        var laser = Array.Find(demo.Props, p => p.Shape == GuideShape.Laser);
        Assert.NotNull(wheel);
        Assert.NotNull(laser);
        Assert.Equal(GuideAnchor.Right, laser.Track.Keys[0].Anchor);
        Assert.True(
            wheel.From >= carryFrom && wheel.To <= carryTo,
            "the wheel shows only with the pack in hand"
        );
        Assert.True(
            laser.From >= wheel.From && laser.To <= wheel.To,
            "the laser points only at a shown wheel"
        );

        // The take and put cues sit on the wheel's ring of slices, off its hole.
        var centre = wheel.Track.Keys[0].Pos;
        var cues = Array.FindAll(
            demo.Props,
            p => p.Shape == GuideShape.Notice && p.From >= laser.From && p.To <= laser.To
        );
        Assert.NotEmpty(cues);
        Assert.All(
            cues,
            c =>
            {
                float d = Vector3.Distance(c.Track.Keys[0].Pos, centre);
                Assert.True(
                    d <= wheel.Size / 2f && d >= wheel.Size / 4f,
                    $"the cue sits on a slice, {d} m from the wheel's centre"
                );
            }
        );

        // The take: the right grip closes on a slice and an item shows in that hand until the put, where it opens.
        var item = Array.Find(
            demo.Props,
            p => p.Shape == GuideShape.Ball && p.Track.Keys[0].Anchor == GuideAnchor.Right
        );
        Assert.NotNull(item);
        Assert.True(
            item.From > laser.From && item.To < laser.To,
            "the item moves while the laser points"
        );
        Assert.Contains(demo.Right.Keys, k => Math.Abs(k.Time - item.From) < 0.01f && k.Grip == 1f);
        Assert.Contains(demo.Right.Keys, k => Math.Abs(k.Time - item.To) < 0.01f && k.Grip == 0f);
        Assert.Contains(
            demo.Sounds,
            s => s.Sound == CueSound.WouldWork && Math.Abs(s.Time - item.From) < 0.01f
        );
        Assert.Contains(
            demo.Sounds,
            s => s.Sound == CueSound.WouldWork && Math.Abs(s.Time - item.To) < 0.01f
        );
    }

    [Fact]
    public void ItemProps_DrawTheGameItem_OnlyWhereTheyStandForOne()
    {
        // The hand-held pickups are an apple, the piton demo's rod a piton, the roasting stick a marshmallow; the rest
        // (walls, ropes, friends, cues) stay primitives.
        const string apple = "Apple Berry Red";
        var expected = new[]
        {
            (GuideTopic.Grab, GuideShape.Ball, apple),
            (GuideTopic.Throw, GuideShape.Ball, apple),
            (GuideTopic.Eat, GuideShape.Ball, apple),
            (GuideTopic.Holster, GuideShape.Ball, apple),
            (GuideTopic.Backpack, GuideShape.Ball, apple),
            (GuideTopic.Piton, GuideShape.Rod, "ClimbingSpike"),
            (GuideTopic.Cook, GuideShape.Rod, "Marshmallow"),
            (GuideTopic.ReleaseDrop, GuideShape.Ball, apple),
            (GuideTopic.GroundPickup, GuideShape.Ball, apple),
            (GuideTopic.Feed, GuideShape.Ball, apple),
        };
        var tagged = new List<(GuideTopic, GuideShape, string)>();
        for (int i = 0; i < (int)GuideTopic.Count; i++)
        {
            var demo = GuideTable.Get((GuideTopic)i);
            foreach (var p in demo.Props)
                if (p.Item != null)
                    tagged.Add((demo.Topic, p.Shape, p.Item));
        }
        Assert.Equal(expected, tagged);
    }
}
