namespace PeakXR.Core.Tests;

public class ShareHoldTests
{
    [Fact]
    public void FirstShare_ShowsAtOnce()
    {
        var hold = default(ShareHold);
        Assert.False(hold.Has);
        Assert.True(hold.Remeasure(moving: true, changed: false));
        hold.Set(0.7f, 10f);
        Assert.True(hold.Has);
        Assert.Equal(0.7f, hold.At(10f), 6);
        Assert.Equal(0.7f, hold.At(10.01f), 6);
    }

    [Fact]
    public void WhileTheCoversMove_TheShareIsKeptEvenWithChangedInputs()
    {
        var hold = default(ShareHold);
        hold.Set(0.8f, 0f);
        Assert.False(hold.Remeasure(moving: true, changed: true));
        Assert.False(hold.Remeasure(moving: true, changed: false));
        Assert.False(hold.Remeasure(moving: false, changed: false));
        Assert.True(hold.Remeasure(moving: false, changed: true));
    }

    [Fact]
    public void AnOpen_HoldsTheShareMeasuredBeforeIt_ThenEasesToTheNewOne()
    {
        var hold = default(ShareHold);
        hold.Set(0.9f, 0f);
        const float dt = 1f / 90f;
        float t = 0f;
        // Two seconds of covers moving: the pivot moves every frame, nothing is measured.
        for (; t < 2f; t += dt)
        {
            if (hold.Remeasure(moving: true, changed: true))
                hold.Set(0.1f, t);
            Assert.Equal(0.9f, hold.At(t), 6);
        }
        // Settled: one new measure, eased in.
        Assert.True(hold.Remeasure(moving: false, changed: true));
        hold.Set(0.3f, t);
        Assert.Equal(0.9f, hold.At(t), 5);
        Assert.Equal(0.6f, hold.At(t + ShareHold.EaseSeconds * 0.5f), 5);
        Assert.Equal(0.3f, hold.At(t + ShareHold.EaseSeconds), 5);
        Assert.Equal(0.3f, hold.At(t + 5f), 6);
        Assert.Equal(0.3f, hold.Target, 6);
    }

    [Theory]
    [InlineData(1f / 144f)]
    [InlineData(1f / 90f)]
    [InlineData(1f / 30f)]
    [InlineData(0.25f)]
    public void NoFrameStep_IsLargerThanTheEaseAllows(float dt)
    {
        var hold = default(ShareHold);
        hold.Set(1f, 0f);
        hold.Set(0.2f, 1f);
        float delta = 0.8f;
        float last = hold.At(1f);
        for (float t = 1f + dt; t < 2f; t += dt)
        {
            float now = hold.At(t);
            Assert.True(
                MathF.Abs(now - last) <= delta * dt / ShareHold.EaseSeconds + 1e-5f,
                $"step {MathF.Abs(now - last)} at {t}"
            );
            last = now;
        }
        Assert.Equal(0.2f, last, 5);
    }

    [Fact]
    public void ANewShareMidEase_StartsFromTheShownShare()
    {
        var hold = default(ShareHold);
        hold.Set(1f, 0f);
        hold.Set(0f, 1f);
        float shown = hold.At(1.1f);
        hold.Set(1f, 1.1f);
        Assert.Equal(shown, hold.At(1.1f), 6);
        Assert.Equal(1f, hold.At(1.1f + ShareHold.EaseSeconds), 5);
    }

    [Fact]
    public void Reset_ForgetsTheShare()
    {
        var hold = default(ShareHold);
        hold.Set(0.4f, 0f);
        hold.Reset();
        Assert.False(hold.Has);
        Assert.Equal(1f, hold.At(0f), 6);
        hold.Set(0.6f, 3f);
        Assert.Equal(0.6f, hold.At(3f), 6);
    }

    [Fact]
    public void FirstShareEased_StartsFromTheWholeTurnShownBeforeIt()
    {
        // A book shows the whole turn until its guard first measures; a weld made then would jump by the chord if the
        // first share showed at once (#221, round 5).
        var hold = default(ShareHold);
        hold.EaseIn(0.55f, 4f);
        Assert.True(hold.Has);
        Assert.Equal(1f, hold.At(4f), 6);
        Assert.Equal(0.775f, hold.At(4f + ShareHold.EaseSeconds * 0.5f), 5);
        Assert.Equal(0.55f, hold.At(4f + ShareHold.EaseSeconds), 5);
        Assert.Equal(0.55f, hold.Target, 6);
    }

    [Fact]
    public void LaterShareEased_IsTheSameEaseAsSet()
    {
        var a = default(ShareHold);
        var b = default(ShareHold);
        a.Set(0.9f, 0f);
        b.Set(0.9f, 0f);
        a.Set(0.3f, 1f);
        b.EaseIn(0.3f, 1f);
        for (float t = 1f; t < 1.5f; t += 0.05f)
            Assert.Equal(a.At(t), b.At(t), 6);
    }
}
