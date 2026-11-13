namespace PeakXR.Core.Tests;

public class ClimbFeelTests
{
    [Fact]
    public void CleanGrab_IsNoCatch() => Assert.Equal(0f, ClimbFeel.Catch(1f).Amplitude);

    [Fact]
    public void HardCatch_IsStrongerAndLongerThanASoftOne()
    {
        var soft = ClimbFeel.Catch(2f);
        var hard = ClimbFeel.Catch(6f);
        Assert.True(soft.Amplitude > 0f);
        Assert.True(hard.Amplitude > soft.Amplitude);
        Assert.True(hard.Seconds > soft.Seconds);
    }

    [Fact]
    public void Catch_IsARumbleInFeltUnits()
    {
        var soft = ClimbFeel.Catch(ClimbFeel.CleanCatch);
        var hard = ClimbFeel.Catch(100f);
        Assert.InRange(soft.Amplitude, 0.3f, 0.35f);
        Assert.Equal(HapticVocabulary.Ceiling, hard.Amplitude);
        Assert.InRange(soft.Seconds, 0.08f, 0.16f);
        Assert.Equal(HapticVocabulary.MaxBurst, hard.Seconds);
    }

    [Theory]
    [InlineData(ClimbSound.Whoosh)]
    [InlineData(ClimbSound.Whirr)]
    public void Tones_AreQuietAndStartAndEndSilent(ClimbSound sound)
    {
        var s = ClimbTones.Make(sound, 44100);
        Assert.True(s.Length > 44100 / 20);
        float peak = 0f;
        foreach (var v in s)
            peak = MathF.Max(peak, MathF.Abs(v));
        Assert.True(peak <= CueTones.Peak + 1e-4f);
        Assert.True(peak > 0.05f);
        Assert.True(MathF.Abs(s[0]) < 1e-3f);
        Assert.True(MathF.Abs(s[^1]) < 1e-2f);
    }

    [Fact]
    public void Tones_AreDeterministic() =>
        Assert.Equal(
            ClimbTones.Make(ClimbSound.Whoosh, 8000),
            ClimbTones.Make(ClimbSound.Whoosh, 8000)
        );
}
