namespace PeakXR.Core.Tests;

public class AffordanceCueTests
{
    const int Rate = 44100;

    [Theory]
    [InlineData(1f, 1f, 0.3f)]
    [InlineData(1f, 0f, 0f)]
    [InlineData(0.5f, 2f, 0.3f)]
    [InlineData(1f, 2f, 0.6f)]
    [InlineData(3f, 2f, 1f)]
    [InlineData(1f, -1f, 0f)]
    public void Volume_ScalesByCueVolumeAndClampsToOne(
        float volume,
        float cueVolume,
        float expected
    ) => Assert.Equal(expected, CueTones.Volume(volume, cueVolume), 4);

    [Theory]
    [InlineData(CueSound.Refused)]
    [InlineData(CueSound.WouldWork)]
    [InlineData(CueSound.Notice)]
    public void Tones_AreShortQuietAndClickFree(CueSound sound)
    {
        var s = CueTones.Make(sound, Rate);
        Assert.InRange(s.Length, Rate / 20, Rate * 3 / 10);
        float peak = 0f;
        foreach (var v in s)
            peak = Math.Max(peak, Math.Abs(v));
        Assert.True(peak <= CueTones.Peak + 1e-4f);
        Assert.True(peak > 0.05f);
        Assert.True(Math.Abs(s[0]) < 0.01f && Math.Abs(s[^1]) < 0.01f, "edges must be silent");
    }

    [Fact]
    public void Refused_Falls_WouldWork_Rises()
    {
        Assert.True(
            Pitch(CueTones.Make(CueSound.Refused, Rate), 0)
                > Pitch(CueTones.Make(CueSound.Refused, Rate), 1)
        );
        Assert.True(
            Pitch(CueTones.Make(CueSound.WouldWork, Rate), 0)
                < Pitch(CueTones.Make(CueSound.WouldWork, Rate), 1)
        );
    }

    [Fact]
    public void Glyphs_DistinguishCategories()
    {
        Assert.Equal(CueGlyph.Slash, DenyGlyph.For(DenyReason.OutOfReach));
        Assert.Equal(CueGlyph.None, DenyGlyph.For(DenyReason.PocketsFull));
        Assert.Equal(CueGlyph.None, DenyGlyph.For(DenyReason.KeepHolding));
        Assert.Equal(CueGlyph.None, DenyGlyph.For(DenyReason.Dropped));
        Assert.Equal(CueGlyph.Flame, DenyGlyph.For(DenyReason.NotLit));
    }

    [Fact]
    public void Flame_IsOneClosedTeardrop_InsideTheRing()
    {
        var a = GlyphShape.Stroke(CueGlyph.Flame, 0);
        Assert.InRange(a.Length, 4, GlyphShape.MaxPoints);
        Assert.Equal(a[0], a[^1]);
        Assert.Empty(GlyphShape.Stroke(CueGlyph.Flame, 1));
        foreach (var p in a)
            Assert.True(p.Length() <= 0.85f, $"flame leaves the ring at {p}");
        // Pointed at the top, round at the bottom: the highest point is the tip on the centre line.
        var top = a[0];
        foreach (var p in a)
            if (p.Y > top.Y)
                top = p;
        Assert.Equal(0f, top.X, 3);
    }

    [Fact]
    public void Motion_IsSlowAndSmall()
    {
        Assert.Equal(0f, CueMotion.Travel(0f), 4);
        Assert.Equal(0.5f, CueMotion.Travel(CueMotion.TravelSeconds * 1.5f), 4);
        for (float t = 0f; t < 3f; t += 0.01f)
            Assert.InRange(CueMotion.Breathe(t), 0.919f, 1.081f);
        Assert.InRange(CueMotion.Sweep(0.75f), 179f, 181f);
    }

    /// <summary>Zero crossings per sample in one half of the clip: a proxy for its pitch.</summary>
    static float Pitch(float[] s, int half)
    {
        int from = half * s.Length / 2;
        int to = from + s.Length / 2;
        int crossings = 0;
        for (int i = from + 1; i < to; i++)
        {
            if ((s[i - 1] < 0f) != (s[i] < 0f) && Math.Abs(s[i]) > 1e-4f)
                crossings++;
        }
        return crossings;
    }

    /// <summary>A block of the listener's mix: surf-like noise with a low rumble, and the notice's note in it.</summary>
    static float[] Mix(float volume, int seed)
    {
        var rng = new Random(seed);
        var note = CueTones.Make(CueSound.Notice, Rate);
        var mix = new float[4096];
        for (int i = 0; i < mix.Length; i++)
            mix[i] =
                0.02f * ((float)rng.NextDouble() * 2f - 1f)
                + 0.1f * MathF.Sin(2f * MathF.PI * 90f * i / Rate)
                + volume * note[i];
        return mix;
    }

    /// <summary>The most the note's pitch reads over five blocks, about what vr.234 listens for each time.</summary>
    static float Heard(float volume, int seed)
    {
        float most = 0f;
        for (int i = 0; i < 5; i++)
            most = MathF.Max(
                most,
                CueTones.Level(Mix(i == 2 ? volume : 0f, seed + i), CueTones.NoticeHz, Rate)
            );
        return most;
    }

    [Fact]
    public void TheNotice_StandsOutOfTheMix_AndTheSurfAloneDoesNot()
    {
        for (int seed = 0; seed < 1000; seed += 10)
        {
            float around = Heard(0f, seed);
            Assert.True(Heard(0.6f, seed + 2000) > 3f * around);
            Assert.False(Heard(0f, seed + 4000) > 3f * around);
        }
    }

    [Fact]
    public void TheLevel_IsTheTonesAmplitude()
    {
        var tone = new float[4096];
        for (int i = 0; i < tone.Length; i++)
            tone[i] = 0.25f * MathF.Sin(2f * MathF.PI * 880f * i / Rate);
        Assert.Equal(0.25f, CueTones.Level(tone, 880f, Rate), 2);
        Assert.True(CueTones.Level(tone, 440f, Rate) < 0.005f);
        Assert.Equal(0f, CueTones.Level(new float[4096], 880f, Rate));
    }
}
