namespace PeakXR.Core.Tests;

public class RestTouchTests
{
    // Exact in binary, so the sums hit the 1.5 s edge exactly.
    private const float Dt = 0.25f;

    [Fact]
    public void Touch_ShowsForTheDwell_ThenHidesUntilLifted()
    {
        var gate = new RestTouch();
        for (int i = 0; i < 6; i++)
            Assert.True(gate.Update(true, false, Dt), $"frame {i}");
        for (int i = 0; i < 8; i++)
            Assert.False(gate.Update(true, false, Dt), $"late frame {i}");
        Assert.False(gate.Update(false, false, Dt));
        Assert.True(gate.Update(true, false, Dt));
    }

    [Theory]
    [InlineData("Steam Frame Controller OpenXR")]
    [InlineData("frame_controller")]
    public void SteamFrame_TouchNeverShows(string device)
    {
        bool pressOnly = ControllerProfiles.IsSteamFrame(device);
        Assert.True(pressOnly);
        var gate = new RestTouch();
        for (int i = 0; i < 900; i++)
            Assert.False(gate.Update(true, pressOnly, 1f / 90f), $"frame {i}");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Valve Index Controller")]
    [InlineData("Oculus Touch Controller OpenXR")] // a Frame on SteamVR without the Frame profile
    public void UnknownDevices_GetTheDwell(string device)
    {
        bool pressOnly = ControllerProfiles.IsSteamFrame(device);
        Assert.False(pressOnly);
        var gate = new RestTouch();
        Assert.True(gate.Update(true, pressOnly, Dt));
        for (int i = 1; i < 6; i++)
            gate.Update(true, pressOnly, Dt);
        Assert.False(gate.Update(true, pressOnly, Dt));
    }

    [Fact]
    public void Press_DoesNotReArmTheDwell()
    {
        var gate = new RestTouch();
        for (int i = 0; i < 8; i++)
            gate.Update(true, false, Dt);
        // The caller's press goes down and comes back up; the thumb never leaves the button.
        for (int i = 0; i < 4; i++)
            Assert.False(gate.Update(true, false, Dt), $"pressed frame {i}");
        Assert.False(gate.Update(true, false, Dt));
        Assert.False(gate.Update(false, false, Dt));
        Assert.True(gate.Update(true, false, Dt));
    }

    [Fact]
    public void TouchThroughAHiddenSpell_StaysHiddenAfterTheDwell()
    {
        // The caller passes the raw touch even while a window, a climb or the wheel hides the hint.
        var gate = new RestTouch();
        for (int i = 0; i < 4; i++)
            gate.Update(true, false, Dt);
        bool shows = true;
        for (int i = 0; i < 4; i++)
            shows = gate.Update(true, false, Dt);
        Assert.False(shows);
    }

    [Fact]
    public void ComposedWithPingButtonPreview_DwellRule()
    {
        var gate = new RestTouch();
        var preview = new PingButtonPreview();
        bool Step(bool touch, bool held, float heldFor, bool allowed = true) =>
            preview.Update(gate.Update(touch, false, Dt), held, heldFor, 0.5f, allowed);

        Assert.True(Step(true, false, 0f)); // rest
        Assert.True(Step(true, true, 0.25f)); // press, short so far
        Assert.False(Step(true, true, 0.5f)); // the long press latches
        Assert.False(Step(true, true, 0.75f));
        Assert.False(Step(true, true, 1f, allowed: false)); // the emote wheel blocks input
        Assert.False(Step(true, true, 1.25f, allowed: false));
        for (int i = 0; i < 8; i++)
            Assert.False(Step(true, false, 0f), $"resting after release, frame {i}");
        Assert.False(Step(false, false, 0f)); // lift
        Assert.True(Step(true, false, 0f)); // touch again
    }

    [Fact]
    public void ComposedWithPingButtonPreview_FrameRule()
    {
        var gate = new RestTouch();
        var preview = new PingButtonPreview();
        bool Step(bool touch, bool held, float heldFor, bool allowed = true) =>
            preview.Update(gate.Update(touch, true, Dt), held, heldFor, 0.5f, allowed);

        for (int i = 0; i < 8; i++)
            Assert.False(Step(true, false, 0f), $"rest frame {i}");
        Assert.True(Step(true, true, 0f)); // short press
        Assert.True(Step(true, true, 0.25f));
        Assert.False(Step(true, false, 0f)); // released, thumb resting
        Assert.True(Step(true, true, 0f)); // long press
        Assert.True(Step(true, true, 0.25f));
        Assert.False(Step(true, true, 0.5f));
        Assert.False(Step(true, true, 0.75f, allowed: false));
        for (int i = 0; i < 8; i++)
            Assert.False(Step(true, false, 0f), $"resting after the long press, frame {i}");
        Assert.True(Step(true, true, 0f)); // the next press
    }
}
