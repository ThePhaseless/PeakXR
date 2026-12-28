using System.Collections.Generic;
using System.Linq;
using static PeakXR.Core.Tests.ControllerProfileTests;

namespace PeakXR.Core.Tests;

/// <summary>What the live controller model shows for a raw sample (#466), and that its colours stay apart as the
/// renderer draws them.</summary>
public class ControllerGhostLiveTests
{
    static GhostInput Of(GhostControl c, string[] usages, ControllerSample s) =>
        GhostInput.Of(c, ControllerLayout.From(usages), s);

    [Fact]
    public void Of_APullIsNoTouch()
    {
        // ControllerMap guesses a touch from the pull; the model shows only what a sensor reports.
        var s = new ControllerSample { Trigger = 0.3f };
        foreach (var usages in new[] { ViveWand, ReverbG2, WindowsMotion })
        {
            var i = Of(GhostControl.Trigger, usages, s);
            Assert.Equal(0.3f, i.Press);
            Assert.False(i.Touch);
        }
        Assert.True(
            Of(GhostControl.Trigger, Touch, new ControllerSample { TriggerTouch = true }).Touch
        );
    }

    [Fact]
    public void Of_ButtonsStickAndMenuPassThrough()
    {
        var s = new ControllerSample
        {
            Primary = true,
            SecondaryTouch = true,
            StickClick = true,
            StickTouch = true,
            Stick = new Vector2(0.3f, -0.7f),
            MenuTouch = true,
            Grip = 0.6f,
        };
        // Its lean is reported for every controller; only a D-pad arm has a tilt to use it.
        Assert.Equal(
            new GhostInput { Press = 1f, Axes = new Vector2(0f, -1f) },
            Of(GhostControl.Primary, Touch, s)
        );
        Assert.Equal(new GhostInput { Touch = true }, Of(GhostControl.Secondary, Touch, s));
        Assert.Equal(new GhostInput { Touch = true }, Of(GhostControl.Menu, Touch, s));
        Assert.Equal(new GhostInput { Press = 0.6f }, Of(GhostControl.Grip, Touch, s));
        Assert.Equal(
            new GhostInput
            {
                Press = 1f,
                Touch = true,
                Axes = s.Stick,
            },
            Of(GhostControl.Stick, Touch, s)
        );
        Assert.Equal(
            new GhostInput { Press = 1f },
            Of(GhostControl.Menu, Touch, new ControllerSample { Menu = true })
        );
        Assert.Equal(default, Of(GhostControl.Body, Touch, s));
        Assert.Equal(default, Of(GhostControl.Pad, Touch, s));
    }

    static readonly GhostControl[] Upper =
    {
        GhostControl.East,
        GhostControl.West,
        GhostControl.North,
    };

    /// <summary>What the profile reports with <paramref name="c"/> pressed, or touched: its own flag, and Secondary for
    /// the three behind it.</summary>
    static ControllerSample Face(GhostControl c, bool press)
    {
        bool secondary = c != GhostControl.Primary;
        return press
            ? new()
            {
                Primary = !secondary,
                Secondary = secondary,
                East = c == GhostControl.East,
                West = c == GhostControl.West,
                North = c == GhostControl.North,
            }
            : new()
            {
                PrimaryTouch = !secondary,
                SecondaryTouch = secondary,
                EastTouch = c == GhostControl.East,
                WestTouch = c == GhostControl.West,
                NorthTouch = c == GhostControl.North,
            };
    }

    [Theory]
    [InlineData(GhostControl.Primary, 0f, -1f)]
    [InlineData(GhostControl.East, 1f, 0f)]
    [InlineData(GhostControl.West, -1f, 0f)]
    [InlineData(GhostControl.North, 0f, 1f)]
    public void Of_EachFaceButtonShowsItselfAndTheWholePadLeans(GhostControl on, float x, float y)
    {
        foreach (var c in Upper.Append(GhostControl.Primary))
        {
            var pressed = Of(c, Touch, Face(on, true));
            Assert.Equal(c == on ? 1f : 0f, pressed.Press);
            Assert.False(pressed.Touch);
            Assert.Equal(new Vector2(x, y), pressed.Axes);
            Assert.Equal(new GhostInput { Touch = c == on }, Of(c, Touch, Face(on, false)));
        }
    }

    [Fact]
    public void Of_ARuntimeThatMergesTheUpperButtonsShowsAllThree()
    {
        var pressed = new ControllerSample { Secondary = true };
        var touched = new ControllerSample { SecondaryTouch = true };
        foreach (var c in Upper)
        {
            // A D-pad leans up, the direction its label names.
            Assert.Equal(
                new GhostInput { Press = 1f, Axes = new Vector2(0f, 1f) },
                Of(c, Touch, pressed)
            );
            Assert.Equal(new GhostInput { Touch = true }, Of(c, Touch, touched));
        }
    }

    [Fact]
    public void Of_TheBumperIsItsOwn()
    {
        var s = new ControllerSample { Bumper = true, BumperTouch = true };
        Assert.Equal(
            new GhostInput { Press = 1f, Touch = true },
            Of(GhostControl.Bumper, Touch, s)
        );
        foreach (var c in Enum.GetValues<GhostControl>())
            if (c is not (GhostControl.Bumper or GhostControl.Trigger))
                Assert.Equal(default, Of(c, Touch, s));
        s = new ControllerSample { Secondary = true, SecondaryTouch = true };
        Assert.Equal(default, Of(GhostControl.Bumper, Touch, s));
    }

    [Fact]
    public void Of_ViveWand_ThePadIsTheStickAndNeedsNoClick()
    {
        var s = new ControllerSample { Stick = new Vector2(0.7f, -0.5f), StickTouch = true };
        Assert.Equal(
            new GhostInput { Touch = true, Axes = s.Stick },
            Of(GhostControl.Pad, ViveWand, s)
        );
        s.StickClick = true;
        Assert.Equal(1f, Of(GhostControl.Pad, ViveWand, s).Press);
        s = new ControllerSample { GripButton = true, Grip = 1f };
        Assert.Equal(1f, Of(GhostControl.Grip, ViveWand, s).Press);
    }

    [Fact]
    public void Of_Index_PadAndGripForce()
    {
        var s = new ControllerSample
        {
            Grip = 1f,
            GripForce = 0.4f,
            PadForce = 0.7f,
            PadTouch = true,
            Pad = new Vector2(0.2f, 0.9f),
        };
        Assert.Equal(
            new GhostInput { Press = 1f, Force = 0.4f },
            Of(GhostControl.Grip, ControllerProfileTests.Index, s)
        );
        Assert.Equal(
            new GhostInput
            {
                Press = 0.7f,
                Force = 0.7f,
                Touch = true,
                Axes = s.Pad,
            },
            Of(GhostControl.Pad, ControllerProfileTests.Index, s)
        );
        // SteamVR's click without a force reading is a full press.
        Assert.Equal(
            1f,
            Of(
                GhostControl.Pad,
                ControllerProfileTests.Index,
                new ControllerSample { PadClick = true }
            ).Press
        );
    }

    [Fact]
    public void Of_KhronosSelectIsTheGrip()
    {
        var s = new ControllerSample { Primary = true };
        Assert.Equal(1f, Of(GhostControl.Grip, Simple, s).Press);
        Assert.Equal(0f, Of(GhostControl.Primary, Simple, s).Press);
        Assert.Equal(0f, Of(GhostControl.Trigger, Simple, s).Press);
    }

    [Theory]
    [InlineData(0.8f, GhostControl.Secondary)]
    [InlineData(-0.8f, GhostControl.Primary)]
    [InlineData(0f, GhostControl.Pad)]
    public void Of_WindowsMotion_TheThumbIsThePadsAndAClickGoesToItsZone(float y, GhostControl zone)
    {
        var controls = new[] { GhostControl.Primary, GhostControl.Secondary, GhostControl.Pad };
        var s = new ControllerSample { Pad = new Vector2(0.1f, y), PadTouch = true };
        foreach (bool click in new[] { false, true })
        {
            s.PadClick = click;
            foreach (var c in controls)
            {
                var i = Of(c, WindowsMotion, s);
                Assert.Equal(click && c == zone ? 1f : 0f, i.Press);
                Assert.Equal(c == GhostControl.Pad, i.Touch);
            }
            Assert.Equal(s.Pad, Of(GhostControl.Pad, WindowsMotion, s).Axes);
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.5f)]
    [InlineData(1f)]
    public void Of_TriggerFingerOnlyWhereTheControllerKnowsIt(float v)
    {
        var s = new ControllerSample { TriggerCurl = v, TriggerSlide = 1f - v };
        foreach (var extra in new[] { TouchPlusExtra, TouchProExtra })
            Assert.Equal(
                new Vector2(v, 1f - v),
                Of(GhostControl.Trigger, Concat(Touch, extra), s).Axes
            );
        Assert.Equal(new Vector2(1f, 0.5f), Of(GhostControl.Trigger, Touch, s).Axes);
    }

    [Fact]
    public void Of_ForcesOfTheTouchPlusAndPro()
    {
        var s = new ControllerSample
        {
            TriggerForce = 0.2f,
            ThumbrestForce = 0.5f,
            ThumbrestTouch = true,
            StylusForce = 0.8f,
        };
        Assert.Equal(0.2f, Of(GhostControl.Trigger, Concat(Touch, TouchPlusExtra), s).Force);
        var pro = Concat(Touch, TouchProExtra);
        Assert.Equal(
            new GhostInput { Force = 0.5f, Touch = true },
            Of(GhostControl.Thumbrest, pro, s)
        );
        Assert.Equal(new GhostInput { Press = 0.8f }, Of(GhostControl.Stylus, pro, s));
    }

    [Fact]
    public void Differs_OnAnyVisibleChange()
    {
        var a = new GhostInput
        {
            Press = 0.5f,
            Force = 0.5f,
            Axes = new Vector2(0.5f, 0.5f),
        };
        Assert.False(a.Differs(a));
        Assert.False(a.Differs(a with { Press = 0.501f }));
        Assert.True(a.Differs(a with { Press = 0.503f }));
        Assert.True(a.Differs(a with { Force = 0.497f }));
        Assert.True(a.Differs(a with { Axes = new Vector2(0.503f, 0.5f) }));
        Assert.True(a.Differs(a with { Axes = new Vector2(0.5f, 0.497f) }));
        Assert.True(a.Differs(a with { Touch = true }));
    }

    [Theory]
    [InlineData(false, GhostLook.Rest, GhostLook.Press)]
    [InlineData(true, GhostLook.Hint, GhostLook.HintPress)]
    public void Look_PressHoldsUntilItIsClearlyReleased(bool hinted, GhostLook up, GhostLook down)
    {
        GhostLook At(float press, GhostLook was) =>
            GhostLooks.Of(new GhostInput { Press = press }, hinted, was);
        Assert.Equal(up, At(0.49f, up));
        Assert.Equal(down, At(0.5f, up));
        Assert.Equal(down, At(0.41f, down));
        Assert.Equal(up, At(0.39f, down));
        // A hint that comes or goes mid-press keeps the press.
        Assert.Equal(down, At(0.45f, hinted ? GhostLook.Press : GhostLook.HintPress));
    }

    [Fact]
    public void Look_ATouchChangesNothingButTheFingerDot()
    {
        foreach (bool hinted in new[] { false, true })
        foreach (float press in new[] { 0f, 0.3f, 1f })
        {
            var i = new GhostInput { Press = press };
            var touched = i with { Touch = true };
            Assert.Equal(
                GhostLooks.Of(i, hinted, GhostLook.Rest),
                GhostLooks.Of(touched, hinted, GhostLook.Rest)
            );
            Assert.Equal(0f, GhostLooks.FingerMeters(i with { Force = 1f }, false));
            Assert.True(GhostLooks.FingerMeters(touched, false) > 0f);
        }
    }

    [Fact]
    public void DotMeters_GripAndStylusGrowWithTheSqueeze()
    {
        static float Grip(float press, float force, bool hinted) =>
            GhostLooks.DotMeters(
                GhostControl.Grip,
                new GhostInput { Press = press, Force = force },
                hinted
            );
        TestUtil.Near(0f, Grip(0f, 0f, false), 1e-6f);
        TestUtil.Near(0.0075f, Grip(0.5f, 0f, false), 1e-6f);
        TestUtil.Near(0.015f, Grip(1f, 0f, false), 1e-6f);
        TestUtil.Near(0.0225f, Grip(1f, 1f, false), 1e-6f);
        TestUtil.Near(0.015f, Grip(0f, 0f, true), 1e-6f);
        TestUtil.Near(0.01875f, Grip(0.5f, 0f, true), 1e-6f);
        TestUtil.Near(0.0225f, Grip(1f, 0f, true), 1e-6f);
        TestUtil.Near(0.03f, Grip(1f, 1f, true), 1e-6f);
        // Sensor noise shows no speck.
        Assert.Equal(0f, Grip(0.03f, 0f, false));
        TestUtil.Near(
            0.012f,
            GhostLooks.DotMeters(GhostControl.Stylus, new GhostInput { Press = 0.8f }, false),
            1e-6f
        );
    }

    [Fact]
    public void DotMeters_ButtonsShowWhenHintedOrPressed()
    {
        foreach (
            var c in new[]
            {
                GhostControl.Primary,
                GhostControl.Secondary,
                GhostControl.Menu,
                GhostControl.Pad,
            }
        )
        {
            Assert.Equal(0f, GhostLooks.DotMeters(c, new GhostInput { Touch = true }, false));
            Assert.Equal(0.015f, GhostLooks.DotMeters(c, default, true));
            Assert.Equal(0.015f, GhostLooks.DotMeters(c, new GhostInput { Press = 1f }, false));
        }
        var rest = new GhostInput { Touch = true, Force = 1f };
        Assert.Equal(0f, GhostLooks.DotMeters(GhostControl.Thumbrest, rest, false));
        Assert.Equal(0f, GhostLooks.DotMeters(GhostControl.Thumbrest, rest, true));
    }

    [Theory]
    [InlineData(false, 0.009f)]
    [InlineData(true, 0.006f)]
    public void FingerMeters_ShrinksOnColourAndGrowsByHalfWithForce(bool onLit, float size)
    {
        TestUtil.Near(size, GhostLooks.FingerMeters(new GhostInput { Touch = true }, onLit), 1e-6f);
        TestUtil.Near(
            size * 1.5f,
            GhostLooks.FingerMeters(new GhostInput { Touch = true, Force = 1f }, onLit),
            1e-6f
        );
    }

    // Named test tones, not sampled from the game: mid, pale and dark hand, snow.
    static readonly Vector3[] Backdrops =
    {
        new(0.75f, 0.55f, 0.42f),
        new(0.9f, 0.75f, 0.62f),
        new(0.25f, 0.17f, 0.12f),
        new(0.95f, 0.97f, 1f),
    };

    static readonly GhostLook[] Looks = Enum.GetValues<GhostLook>();

    static Vector3 Each(Vector3 v, Func<float, float> f) => new(f(v.X), f(v.Y), f(v.Z));

    static Vector3 Linear(Vector3 srgb) =>
        Each(srgb, c => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f));

    static Vector3 Srgb(Vector3 linear) =>
        Each(linear, c => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f);

    /// <summary>What the renderer leaves on screen (sRGB): the colour in linear light times the vertex shade, blended
    /// over what is behind it.</summary>
    static Vector3 Drawn(Vector3 color, float alpha, float shade, Vector3 behind) =>
        Srgb(Vector3.Lerp(Linear(behind), Linear(color) * shade, alpha));

    static Vector3 Drawn(GhostLook look, bool solid, float shade, Vector3 behind) =>
        Drawn(GhostLooks.Color(look, solid), GhostLooks.Alpha(look, solid), shade, behind);

    /// <summary>Every shade a part has, over the hand and snow, and over the solid body at the same shade.</summary>
    static IEnumerable<(float shade, bool solid, Vector3 behind)> Scenes()
    {
        for (int s = 0; s <= 9; s++)
        {
            float shade = 0.55f + 0.05f * s;
            foreach (var b in Backdrops)
                yield return (shade, false, b);
            yield return (shade, true, Drawn(GhostLook.Rest, true, shade, Vector3.Zero));
        }
    }

    [Fact]
    public void Colours_EveryPairOfLooksIsApart()
    {
        foreach (var (shade, solid, behind) in Scenes())
        foreach (var a in Looks)
        foreach (var b in Looks)
        {
            if (a >= b)
                continue;
            float apart = Vector3.Distance(
                Drawn(a, solid, shade, behind),
                Drawn(b, solid, shade, behind)
            );
            Assert.True(apart >= 0.35f, $"{a} and {b} {apart} at {shade} over {behind}");
        }
    }

    [Fact]
    public void Colours_LooksStandOutOnTheSolidBody()
    {
        foreach (var (shade, solid, behind) in Scenes())
        foreach (var look in Looks)
        {
            if (!solid || look == GhostLook.Rest)
                continue;
            float ratio = Contrast.Ratio(Drawn(look, true, shade, behind), behind);
            Assert.True(ratio >= 2f, $"{look} {ratio} at {shade}");
        }
    }

    [Fact]
    public void Colours_TheFingerDotCarriesItsOwnContrast()
    {
        // The dot's spheres have no baked shade.
        static Vector3 Rim(Vector3 behind) =>
            Drawn(GhostLooks.FingerRim, GhostLooks.LitAlpha, 1f, behind);
        static void CoreOnRim(Vector3 behind)
        {
            var rim = Rim(behind);
            float ratio = Contrast.Ratio(
                Drawn(GhostLooks.Finger, GhostLooks.LitAlpha, 1f, rim),
                rim
            );
            // Lowest 8.3:1, on bare snow.
            Assert.True(ratio >= 8f, $"core on rim {ratio} over {behind}");
        }

        foreach (var (shade, solid, behind) in Scenes())
        {
            // No part under it: a thumb on a pad the model lacks.
            CoreOnRim(behind);
            foreach (var look in Looks)
            {
                var part = Drawn(look, solid, shade, behind);
                CoreOnRim(part);
                if (look == GhostLook.Rest)
                    continue;
                float ratio = Contrast.Ratio(Rim(part), part);
                Assert.True(ratio >= Contrast.MinPart, $"rim on {look} {ratio} at {shade}");
            }
        }
    }

    [Fact]
    public void Colours_KeepTheHintAndTheBodyOfToday()
    {
        Assert.Equal(ButtonLabelStyle.GlyphColor, GhostLooks.Color(GhostLook.Hint, false));
        Assert.Equal(new Vector3(0.85f, 0.92f, 1f), GhostLooks.Color(GhostLook.Rest, false));
        Assert.Equal(new Vector3(0.20f, 0.21f, 0.23f), GhostLooks.Color(GhostLook.Rest, true));
        Assert.Equal(0.32f, GhostLooks.Alpha(GhostLook.Rest, false));
        Assert.Equal(1f, GhostLooks.Alpha(GhostLook.Rest, true));
        Assert.Equal(MenuBackplate.Color, GhostLooks.FingerRim);
    }

    // The lit model is as bright as the scene makes it: half its own colour in shade, three times it in the title's sun.
    [Theory]
    [InlineData(GhostLook.Press)]
    [InlineData(GhostLook.Hint)]
    [InlineData(GhostLook.HintPress)]
    public void Colours_ACueStandsOutOnLitPlastic(GhostLook cue)
    {
        float plastic = Contrast.Luminance(GhostLooks.Color(GhostLook.Rest, true));
        float lit = Contrast.Luminance(GhostLooks.Color(cue, true));
        foreach (float light in new[] { 0.5f, 1f, 2f, 3f })
            Assert.True(Contrast.Ratio(lit, plastic * light) >= 1.5f);
    }
}
