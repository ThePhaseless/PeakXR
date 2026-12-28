using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class NumberScaleTests
{
    static NumberScale Scale(string name) =>
        name switch
        {
            "field of view" => NumberScale.Game(60f, 100f, 1f),
            "sensitivity" => NumberScale.Game(0.1f, 5f, 50f),
            "deadzone" => NumberScale.Game(0f, 1f, 100f),
            "frame rate" => NumberScale.Game(30f, 600f, 1f),
            "turn angle" => NumberScale.Plain(15f, 90f, false),
            "smooth turn" => NumberScale.Plain(30f, 360f, false),
            "vignette" => NumberScale.Plain(0f, 1f, false),
            "slot size" => NumberScale.Plain(0.08f, 0.13f, false),
            "belt height" => NumberScale.Plain(-0.15f, 0.15f, false),
            "whole number" => NumberScale.Plain(0f, 4f, true),
            "uneven ends" => NumberScale.Plain(0.123f, 0.987f, false),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    public static TheoryData<string> EveryScale =>
        [
            "field of view",
            "sensitivity",
            "deadzone",
            "frame rate",
            "turn angle",
            "smooth turn",
            "vignette",
            "slot size",
            "belt height",
            "whole number",
            "uneven ends",
        ];

    /// <summary>50 values over the range, both ends included.</summary>
    static IEnumerable<float> Values(NumberScale scale) =>
        Enumerable.Range(0, 50).Select(i => scale.Min + (scale.Max - scale.Min) * i / 49f);

    [Theory]
    [InlineData("field of view", 5)]
    [InlineData("sensitivity", 20)]
    [InlineData("frame rate", 50)]
    [InlineData("turn angle", 10)]
    [InlineData("smooth turn", 50)]
    [InlineData("vignette", 0.1)]
    [InlineData("slot size", 0.02)]
    [InlineData("whole number", 2)]
    public void Big_IsARoundNumberNearATenthOfTheRange(string name, double expected) =>
        Assert.Equal((decimal)expected, Scale(name).Big);

    [Theory]
    [InlineData("field of view", 1)]
    [InlineData("turn angle", 0.1)]
    [InlineData("vignette", 0.01)]
    public void Small_IsTheFinestStepTheTextShows(string name, double expected) =>
        Assert.Equal((decimal)expected, Scale(name).Small);

    [Theory]
    [InlineData("field of view", 75f, "75")]
    [InlineData("sensitivity", 2f, "100%")]
    [InlineData("deadzone", 0.1f, "10%")]
    [InlineData("turn angle", 45f, "45")]
    [InlineData("turn angle", 22.5f, "22.5")]
    [InlineData("smooth turn", 120.4f, "120")]
    [InlineData("belt height", -0.1f, "-0.10")]
    [InlineData("belt height", -0.001f, "0.00")]
    public void Text_ShowsTheUnitsOfTheRow(string name, float value, string expected) =>
        Assert.Equal(expected, Scale(name).Text(value));

    [Fact]
    public void Text_AGameRangeUnderTenShowsTwoDecimals() =>
        Assert.Equal("0.50", NumberScale.Game(0f, 2f, 1f).Text(0.5f));

    [Theory]
    [InlineData(37f, true, 50f)]
    [InlineData(37f, false, 30f)]
    [InlineData(15f, true, 30f)]
    [InlineData(85f, true, 90f)]
    [InlineData(20f, false, 15f)]
    public void ABigStep_LandsOnAMultipleOfItself(float from, bool up, float expected) =>
        Assert.Equal(expected, Scale("turn angle").Step(from, up, true));

    [Theory]
    [MemberData(nameof(EveryScale))]
    public void EveryStep_ChangesTheTextUntilTheEnd(string name)
    {
        var scale = Scale(name);
        foreach (float start in Values(scale))
        foreach (bool up in new[] { true, false })
        foreach (bool big in new[] { true, false })
        {
            float value = start;
            int steps = 0;
            while (!(up ? scale.AtMax(value) : scale.AtMin(value)))
            {
                float next = scale.Step(value, up, big);
                Assert.NotEqual(scale.Text(value), scale.Text(next));
                Assert.True(up ? next > value : next < value, $"{value} to {next}");
                Assert.InRange(next, scale.Min, scale.Max);
                value = next;
                Assert.True(++steps < 1000, "never reaches the end");
            }
            Assert.Equal(value, scale.Step(value, up, big));
        }
    }

    [Theory]
    [MemberData(nameof(EveryScale))]
    public void TryParse_ReadsBackEveryText(string name)
    {
        var scale = Scale(name);
        float half = (float)scale.Small / scale.Factor / 2f;
        foreach (float value in Values(scale))
        {
            Assert.True(scale.TryParse(scale.Text(value), out float read), scale.Text(value));
            Assert.Equal(value, read, half * 1.001f);
            Assert.InRange(read, scale.Min, scale.Max);
        }
    }

    [Theory]
    [InlineData("turn angle", "5")]
    [InlineData("turn angle", "91")]
    [InlineData("turn angle", "")]
    [InlineData("turn angle", "-")]
    [InlineData("turn angle", "abc")]
    [InlineData("turn angle", "99999999999999999999999999999999999")]
    public void TryParse_RefusesWhatTheRowCannotTake(string name, string text) =>
        Assert.False(Scale(name).TryParse(text, out _));

    [Fact]
    public void TryParse_ReadsANegativeNumber()
    {
        Assert.True(Scale("belt height").TryParse("-0.1", out float value));
        Assert.Equal(-0.1f, value);
    }

    [Theory]
    [InlineData("turn angle", 44.97f, 45f)]
    [InlineData("turn angle", 200f, 90f)]
    [InlineData("turn angle", float.NaN, 15f)]
    [InlineData("sensitivity", 1.993f, 2f)]
    public void Snap_GivesAValueTheTextTellsApart(string name, float value, float expected) =>
        Assert.Equal(expected, Scale(name).Snap(value));

    [Fact]
    public void AValueOutsideTheRange_IsAtItsEnd()
    {
        var scale = Scale("turn angle");
        Assert.True(scale.AtMax(200f));
        Assert.True(scale.AtMax(float.PositiveInfinity));
        Assert.True(scale.AtMin(-5f));
        Assert.Equal(90f, scale.Step(200f, false, false));
    }

    [Fact]
    public void ARangeWithoutRoom_StillHasSteps()
    {
        var scale = NumberScale.Game(3f, 3f, 1f);
        Assert.True(scale.AtMin(3f) && scale.AtMax(3f));
        Assert.Equal(3f, scale.Step(3f, true, true));
    }

    [Theory]
    [InlineData("turn angle", "15 to 90")]
    [InlineData("sensitivity", "5 to 250%")]
    [InlineData("belt height", "-0.15 to 0.15")]
    public void Range_NamesBothEnds(string name, string expected) =>
        Assert.Equal(expected, Scale(name).Range);

    static NumberEntry Type(string scale, float shown, string keys)
    {
        var entry = new NumberEntry(Scale(scale), shown);
        foreach (char key in keys)
            Assert.True(Press(entry, key), $"{key} refused after {entry.Text}");
        return entry;
    }

    static bool Press(NumberEntry entry, char key) =>
        key switch
        {
            '.' => entry.Point(),
            '-' => entry.Sign(),
            '<' => entry.Delete(),
            _ => entry.Digit(key - '0'),
        };

    [Theory]
    [InlineData("turn angle", 45f, "", "45")]
    [InlineData("turn angle", 45f, "30", "30")]
    [InlineData("turn angle", 45f, "30.5", "30.5")]
    [InlineData("turn angle", 45f, "05", "5")]
    [InlineData("turn angle", 45f, "30<", "3")]
    [InlineData("turn angle", 45f, "<", "")]
    [InlineData("vignette", 0.5f, ".7", "0.7")]
    [InlineData("belt height", 0.1f, "-.05", "-0.05")]
    [InlineData("belt height", 0.1f, "-05", "-5")]
    [InlineData("belt height", 0.1f, "0.1-", "-0.1")]
    [InlineData("belt height", 0.1f, "0.1--", "0.1")]
    [InlineData("sensitivity", 2f, "", "100")]
    public void NumberEntry_TypesLikeAKeypad(
        string scale,
        float shown,
        string keys,
        string expected
    ) => Assert.Equal(expected, Type(scale, shown, keys).Text);

    [Theory]
    [InlineData("turn angle", "3.", '.')]
    [InlineData("field of view", "7", '.')]
    [InlineData("field of view", "123456", '7')]
    [InlineData("vignette", "0.12", '3')]
    [InlineData("turn angle", "3", '-')]
    [InlineData("turn angle", "<", '<')]
    public void NumberEntry_RefusesAKeyThatCannotCount(string scale, string keys, char refused)
    {
        var entry = Type(scale, 50f, keys);
        string before = entry.Text;
        Assert.False(Press(entry, refused));
        Assert.Equal(before, entry.Text);
    }

    [Fact]
    public void NumberEntry_ARefusedFirstKeyKeepsTheShownNumber()
    {
        var entry = new NumberEntry(Scale("field of view"), 70f);
        Assert.False(entry.Point());
        Assert.False(entry.Sign());
        Assert.Equal("70", entry.Text);
        Assert.True(entry.Digit(8));
        Assert.Equal("8", entry.Text);
    }

    [Theory]
    [InlineData("turn angle", "30.5", true, 30.5f)]
    [InlineData("turn angle", "5", false, 0f)]
    [InlineData("turn angle", "<", false, 0f)]
    [InlineData("sensitivity", "150", true, 3f)]
    [InlineData("belt height", "-", false, 0f)]
    public void NumberEntry_TryValue_OnlyInsideTheRange(
        string scale,
        string keys,
        bool ok,
        float expected
    )
    {
        Assert.Equal(ok, Type(scale, 0.1f, keys).TryValue(out float value));
        Assert.Equal(expected, value);
    }
}
