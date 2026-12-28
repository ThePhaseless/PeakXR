namespace PeakXR.Core.Tests;

public class UiLookTests
{
    public static readonly TheoryData<string, Vector3, Vector3> TextPairs = new()
    {
        { "cream on window", UiLook.Cream, UiLook.Window },
        { "soft on window", UiLook.Soft, UiLook.Window },
        { "warn on window", UiLook.Warn, UiLook.Window },
        { "yellow on window", UiLook.Yellow, UiLook.Window },
        { "soft on side", UiLook.Soft, UiLook.Side },
        { "muted on side", UiLook.Muted, UiLook.Side },
        { "cream on key", UiLook.Cream, UiLook.Key },
        { "cream on dim key", UiLook.Cream, UiLook.KeyDim },
        { "cream on pad key", UiLook.Cream, UiLook.PadKey },
        { "cream on go", UiLook.Cream, UiLook.Go },
        { "soft on dim key", UiLook.Soft, UiLook.KeyDim },
        { "soft on pad key", UiLook.Soft, UiLook.PadKey },
        { "warn on dim key", UiLook.Warn, UiLook.KeyDim },
        { "navy on yellow", UiLook.Window, UiLook.Yellow },
        { "navy on cream", UiLook.Window, UiLook.Cream },
        { "white on ribbon", Vector3.One, UiLook.Ribbon },
        { "navy on a chosen button that is off", UiLook.Window, UiLook.Disabled(UiLook.Cream) },
    };

    public static readonly TheoryData<string, Vector3> Boxes = new()
    {
        { "key", UiLook.Key },
        { "dim key", UiLook.KeyDim },
        { "pad key", UiLook.PadKey },
        { "go", UiLook.Go },
        { "ribbon", UiLook.Ribbon },
        { "cream", UiLook.Cream },
        { "yellow", UiLook.Yellow },
    };

    [Theory]
    [MemberData(nameof(TextPairs))]
    public void EveryTextPair_Reads(string pair, Vector3 text, Vector3 box) =>
        Assert.True(Contrast.Ratio(text, box) >= Contrast.MinText, pair);

    [Theory]
    [MemberData(nameof(Boxes))]
    public void NavyCaption_ReadsUnderTheLaserAndPressed(string name, Vector3 box)
    {
        Assert.True(Contrast.Ratio(UiLook.Window, UiLook.Over(box)) >= Contrast.MinText, name);
        Assert.True(Contrast.Ratio(UiLook.Window, UiLook.Down(box)) >= Contrast.MinText, name);
        Assert.NotEqual(box, UiLook.Over(box));
        Assert.NotEqual(UiLook.Over(box), UiLook.Down(box));
    }

    [Fact]
    public void DarkBoxTurnsYellow_LightOneDarkens()
    {
        Assert.Equal(UiLook.Yellow, UiLook.Over(UiLook.Key));
        Assert.Equal(UiLook.Cream * 0.85f, UiLook.Over(UiLook.Cream));
    }

    [Fact]
    public void Off_LooksOffAndItsCaptionStillReads()
    {
        foreach (var box in new[] { UiLook.Key, UiLook.KeyDim })
        {
            var off = UiLook.Disabled(box);
            var caption = Vector3.Lerp(off, UiLook.Cream, UiLook.CaptionOff);
            Assert.True(Contrast.Ratio(caption, off) >= Contrast.MinText);
            var sign = Vector3.Lerp(off, UiLook.Cream, UiLook.GlyphOff);
            Assert.True(Contrast.Ratio(sign, off) < Contrast.Ratio(UiLook.Cream, box) / 2f);
        }
        foreach (var box in new[] { UiLook.Key, UiLook.KeyDim, UiLook.Cream, UiLook.Go })
            Assert.NotEqual(box, UiLook.Disabled(box));
    }

    [Fact]
    public void Colours_AreTheApprovedOnes()
    {
        Assert.Equal(new Vector3(0x1a, 0x2a, 0x4d) / 255f, UiLook.Window);
        Assert.Equal(new Vector3(0xef, 0xbb, 0x39) / 255f, UiLook.Yellow);
    }
}
