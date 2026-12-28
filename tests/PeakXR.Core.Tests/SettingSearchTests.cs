namespace PeakXR.Core.Tests;

public class SettingSearchTests
{
    [Theory]
    [InlineData("turn", "Snap turn angle Comfort", true)]
    [InlineData("ANGLE snap", "Snap turn angle Comfort", true)]
    [InlineData("snap belt", "Snap turn angle Comfort", false)]
    [InlineData("  ", "Snap turn angle", true)]
    [InlineData("", "Snap turn angle", true)]
    [InlineData(null, "Snap turn angle", true)]
    [InlineData("zolty", "Żółty pasek", true)]
    [InlineData("ŻÓŁTY", "zolty pasek", true)]
    [InlineData("głośność", "GŁOŚNOŚĆ MUZYKI", true)]
    [InlineData("загальні", "ЗАГАЛЬНІ ПАРАМЕТРИ", true)]
    [InlineData("чутливість миші", "ЧУТЛИВІСТЬ МИШІ", true)]
    [InlineData("миша", "ЧУТЛИВІСТЬ МИШІ", false)]
    [InlineData("감도", "마우스 감도", true)]
    [InlineData("가", "마우스 감도", true)]
    [InlineData("음량", "마우스 감도", false)]
    [InlineData("gorus", "GÖRÜŞ ALANI", true)]
    [InlineData("alani", "GÖRÜŞ ALANI", true)]
    [InlineData("alanı", "GÖRÜŞ ALANI", true)]
    [InlineData("grosse", "Größe", true)]
    public void Matches_NeedsEveryTypedWord(string query, string text, bool expected) =>
        Assert.Equal(expected, SettingSearch.Matches(query, SettingSearch.Key(text)));

    [Fact]
    public void Key_OfNothing_IsEmpty() => Assert.Equal("", SettingSearch.Key(null));
}
