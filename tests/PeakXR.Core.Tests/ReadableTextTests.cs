using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PeakXR.Core.Tests;

public class ReadableTextTests
{
    [Fact]
    public void DegreesIsTheAngleTheHeightSpans()
    {
        // 2 * atan(0.5 / 1) = 53.13 degrees.
        TestUtil.Near(53.130f, ReadableText.Degrees(1f, 1f), 0.01f);
        Assert.Equal(180f, ReadableText.Degrees(1f, 0f));
    }

    [Fact]
    public void SmallTextGrowsToTheMinimumAngle()
    {
        float height = 0.005f;
        float k = ReadableText.Grow(height, 2f, 10f);
        TestUtil.Near(ReadableText.MinDegrees, ReadableText.Degrees(height * k, 2f), 0.001f);
    }

    [Fact]
    public void ReadableTextIsNeverShrunk()
    {
        Assert.Equal(1f, ReadableText.Grow(0.1f, 1f, 3f));
    }

    [Fact]
    public void GrowthIsCapped()
    {
        Assert.Equal(2f, ReadableText.Grow(0.0001f, 5f, 2f));
    }

    [Fact]
    public void EmptyOrDegenerateInputLeavesTheSize()
    {
        Assert.Equal(1f, ReadableText.Grow(0f, 1f, 3f));
        Assert.Equal(1f, ReadableText.Grow(0.01f, 0f, 3f));
    }

    [Fact]
    public void MedianIgnoresOneOutlier()
    {
        var sizes = new[] { 0.9f, 0.01f, 0.012f, 0.011f };
        TestUtil.Near(0.0115f, ReadableText.Median(sizes, 4), 1e-6f);
        Assert.Equal(0f, ReadableText.Median(sizes, 0));
        TestUtil.Near(0.01f, ReadableText.Median(new[] { 0.01f, 0.5f, 0.7f }, 1));
    }

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(1.5f, 1.5f)]
    [InlineData(2f, 2f)]
    [InlineData(0.5f, 1f)]
    [InlineData(0f, 1f)]
    [InlineData(-3f, 1f)]
    [InlineData(5f, 2f)]
    [InlineData(float.NaN, 1f)]
    public void TextScale_IsOneToTwoAndNeverShrinks(float setting, float expected)
    {
        Assert.Equal(expected, ReadableText.Scale(setting));
    }

    [Fact]
    public void Scaled_NeverDropsBelowTheFloor()
    {
        // A size under the floor is raised to it first; a scale under 1 does not take it back down.
        Assert.Equal(0.045f, ReadableText.Scaled(0.02f, 0.045f, 1f));
        Assert.Equal(0.045f, ReadableText.Scaled(0.02f, 0.045f, 0.5f));
    }

    [Fact]
    public void Scaled_GrowsLinearlyAboveTheFloor()
    {
        TestUtil.Near(0.045f * 1.5f, ReadableText.Scaled(0.02f, 0.045f, 1.5f), 1e-6f);
        TestUtil.Near(0.06f * 1.5f, ReadableText.Scaled(0.06f, 0.045f, 1.5f), 1e-6f);
        TestUtil.Near(0.06f * 2f, ReadableText.Scaled(0.06f, 0.045f, 2f), 1e-6f);
    }

    [Fact]
    public void PromptTextReachesTheTargetNameSize()
    {
        // The game's prompt font is all lowercase, so its em sits at the target name's ~2 degrees, not the floor.
        int px = ReadableText.Pixels(ReadableText.PromptDegrees, 0.045f);
        Assert.Equal(45, px);
        Assert.True(px * 0.045f >= ReadableText.PromptDegrees - 1e-4f);
        Assert.True((px - 1) * 0.045f < ReadableText.PromptDegrees);
    }

    [Fact]
    public void PixelsIsTheSmallestWholeSizeThatMeetsTheAngle()
    {
        Assert.Equal(
            ReadableText.MinPixels(0.045f),
            ReadableText.Pixels(ReadableText.MinDegrees, 0.045f)
        );
        Assert.Equal(20, ReadableText.Pixels(1f, 0.05f));
        Assert.Equal(21, ReadableText.Pixels(1.01f, 0.05f));
    }

    // The settings page, 1693 px wide in 2.2 m at 1.8 m.
    const float PagePixel = 2.2f / 1693f;

    [Fact]
    public void FloorPixels_GrowWithTheDistanceToTheText()
    {
        TestUtil.Near(31.4f, ReadableText.FloorPixels(1.8f, PagePixel), 0.05f);
        // The Back button, 789 px left and 382 px up of the page's centre.
        float d = MathF.Sqrt(1.8f * 1.8f + (789f * 789f + 382f * 382f) * PagePixel * PagePixel);
        float px = ReadableText.FloorPixels(d, PagePixel);
        TestUtil.Near(37.2f, px, 0.05f);
        TestUtil.Near(ReadableText.MinDegrees, ReadableText.Degrees(px * PagePixel, d), 1e-3f);
    }

    [Fact]
    public void FloorPixels_StayWhenAWallPullsTheMenuIn() =>
        TestUtil.Near(
            ReadableText.FloorPixels(1.8f, PagePixel),
            ReadableText.FloorPixels(0.6f, PagePixel / 3f),
            1e-3f
        );

    [Fact]
    public void FloorPixels_DegenerateScaleAsksForNothing() =>
        Assert.Equal(0f, ReadableText.FloorPixels(1.8f, 0f));

    [Theory]
    [InlineData(20f, 30f, 30f, 20.7f)] // REBIND: its 30 px box ends the growth
    [InlineData(18f, 32.2f, 50f, 32.2f)] // "hold": room for all of it
    [InlineData(30f, 24f, 45f, 30f)] // already over the floor
    [InlineData(24f, 36f, 20f, 24f)] // a box too small for its own size never shrinks it
    public void FitLine_StopsAtOneLineOfTheBox(
        float own,
        float target,
        float box,
        float expected
    ) => TestUtil.Near(expected, ReadableText.FitLine(own, target, box, 1.45f), 0.05f);

    [Fact]
    public void MarginCut_SplitsWhatIsMissingAndNeverAddsMargin()
    {
        // Back's caption: a 47 px box, 54 px for a line at 37.2 px.
        TestUtil.Near(3.5f, ReadableText.MarginCut(47f, 54f), 1e-4f);
        Assert.Equal(0f, ReadableText.MarginCut(60f, 54f));
    }

    // Em height of the reason label (30 px) and of a prompt (45 px), at the 0.045 degrees a pixel of AffordanceRuntime.
    const float HintEm = 1.35f;
    const float PromptEm = 2.025f;

    [Fact]
    public void LiftSmall_RaisesTheHintLineToTheFloor()
    {
        var text = DenyText.NothingHeld(true, "D-PAD UP");
        var lifted = ReadableText.LiftSmall(text, HintEm);
        Assert.Contains("<size=97%>", lifted, System.StringComparison.Ordinal);
        Assert.DoesNotContain("72%", lifted, System.StringComparison.Ordinal);
        // A prompt's small line clears the floor already (1.46 degrees).
        Assert.Same(text, ReadableText.LiftSmall(text, PromptEm));
    }

    [Theory]
    [InlineData("a<size=50%>b</size><size=72%>c</size>", "a<size=97%>b</size><size=97%>c</size>")]
    [InlineData("<size=5%>a<size=120%>b<size=9%>c", "<size=97%>a<size=120%>b<size=97%>c")]
    [InlineData("<size=97%>a", "<size=97%>a")]
    [InlineData("no tag, 50%", "no tag, 50%")]
    [InlineData("", "")]
    [InlineData("<size=", "<size=")]
    [InlineData("<size=72", "<size=72")]
    [InlineData("<size=x%>a", "<size=x%>a")]
    [InlineData("<size=72 a <size=50%>b", "<size=72 a <size=97%>b")]
    public void LiftSmall_LiftsEveryPercentTagAndNothingElse(string text, string expected)
    {
        var lifted = ReadableText.LiftSmall(text, HintEm);
        Assert.Equal(expected, lifted);
        if (text == expected)
            Assert.Same(text, lifted);
    }

    [Fact]
    public void LiftSmall_LeavesNoReasonsLineUnderTheFloor()
    {
        foreach (var reason in System.Enum.GetValues<DenyReason>())
        {
            var lifted = ReadableText.LiftSmall(DenyText.Compose(reason, 1f), HintEm);
            foreach (Match tag in Regex.Matches(lifted, "<size=([0-9]+)%>"))
            {
                float percent = int.Parse(
                    tag.Groups[1].Value,
                    System.Globalization.CultureInfo.InvariantCulture
                );
                Assert.True(
                    percent * 0.01f * HintEm >= ReadableText.MinDegrees,
                    $"{reason}: {lifted}"
                );
            }
        }
    }

    [Fact]
    public void SizeTags_AreOnlyInTextThatKeepsTheFloor()
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "PeakXR.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = Path.Combine(dir.FullName, "src");
        string[] expected =
        [
            // Drawn by the affordance label, which lifts them.
            "PeakXR.Core/Affordance.cs",
            "PeakXR/Rig/RigDriver.cs",
            "PeakXR/XRInput/GameInputIsolation.cs",
            // LiftSmall itself.
            "PeakXR.Core/ReadableText.cs",
            // Signs of a fixed size in metres, and an eye chart that is small on purpose.
            "PeakXR/Sandbox/ItemRoom.cs",
        ];
        var found = Directory
            .GetFiles(src, "*.cs", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(src, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Any(part => part is "obj" or "bin"))
            .Where(f =>
                File.ReadAllText(Path.Combine(src, f))
                    .Contains("<size=", System.StringComparison.Ordinal)
            )
            .ToArray();
        var added = found.Except(expected).ToArray();
        var gone = expected.Except(found).ToArray();
        Assert.True(
            added.Length == 0 && gone.Length == 0,
            $"size tags in new files: {string.Join(", ", added)} (draw the text through the affordance label or ReadableText.LiftSmall, then list the file here with its reason); none left in: {string.Join(", ", gone)}"
        );
    }
}
