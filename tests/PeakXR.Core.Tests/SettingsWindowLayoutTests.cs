namespace PeakXR.Core.Tests;

public class SettingsWindowLayoutTests
{
    const float CanvasWidth = 1920f,
        CanvasHeight = 1080f;

    /// <summary>The window's page in units, its text scale and the degrees one unit has at the far corner.</summary>
    static (float Width, float Height, float Degrees) Page(string menu)
    {
        bool title = menu == "title";
        float menuWidth = menu switch
        {
            "pause 1.6" => 1.6f,
            "pause 2.4" => 2.4f,
            _ => 2.2f,
        };
        var (width, height) = SettingsWindowLayout.Window(CanvasWidth, CanvasHeight, !title);
        float distance = title ? 1f : 1.8f;
        float mpp = title
            ? 1.1f / CanvasWidth
            : PanelMath.MenuMetersPerPixel(width, height, menuWidth, distance);
        float far = VRTabColumn.FarDistance(distance, width * mpp, height * mpp);
        float scale = SettingsWindowLayout.Scale(width, mpp, far);
        return (width / scale, height / scale, ReadableText.Degrees(scale * mpp, far));
    }

    [Theory]
    [InlineData(true, 1387f, 1040f)]
    [InlineData(false, 1880f, 1040f)]
    public void Window_LeavesAnEdgeOfTheCanvas(bool sizedByWidth, float width, float height)
    {
        var window = SettingsWindowLayout.Window(CanvasWidth, CanvasHeight, sizedByWidth);
        Assert.Equal(width, window.Width, 0.5f);
        Assert.Equal(height, window.Height, 0.5f);
    }

    [Fact]
    public void Window_NeverLeavesANarrowCanvas() =>
        Assert.Equal(960f, SettingsWindowLayout.Window(1000f, 1080f, true).Width);

    [Theory]
    [InlineData("pause 2.2", 1027f, 770f)]
    [InlineData("title", 970f, 537f)]
    [InlineData("pause 1.6", 880f, 660f)]
    public void Page_HasTheApprovedSize(string menu, float width, float height)
    {
        var page = Page(menu);
        Assert.Equal(width, page.Width, 1f);
        Assert.Equal(height, page.Height, 1f);
    }

    [Theory]
    [InlineData("title")]
    [InlineData("pause 2.2")]
    [InlineData("pause 2.4")]
    public void TextAndSmallSteps_AreBigEnoughAtTheFarCorner(string menu)
    {
        float unit = Page(menu).Degrees;
        Assert.True(unit * SettingsWindowLayout.Small >= 1.29f, $"text {unit * 24f}");
        Assert.True(unit * SettingsWindowLayout.SmallStep >= 1.8f, $"step {unit * 36f}");
        Assert.True(unit * SettingsWindowLayout.SideEntryMin >= 1.8f, $"entry {unit * 36f}");
    }

    [Theory]
    [InlineData(537f, 34.75f, 12, 36f, 0.8f, false)]
    [InlineData(537f, 34.75f, 13, 38.4f, 0f, true)]
    [InlineData(537f, 34.75f, 15, 38.4f, 0f, true)]
    [InlineData(537f, 40f, 12, 41.5f, 0f, true)]
    [InlineData(537f, 40f, 13, 41.5f, 0f, true)]
    [InlineData(537f, 40f, 15, 41.5f, 0f, true)]
    [InlineData(770f, 34.75f, 12, 48f, 4f, false)]
    [InlineData(770f, 34.75f, 13, 47.9f, 4f, false)]
    [InlineData(770f, 34.75f, 15, 40.9f, 4f, false)]
    [InlineData(770f, 40f, 12, 48f, 4f, false)]
    [InlineData(770f, 40f, 13, 47.5f, 4f, false)]
    [InlineData(770f, 40f, 15, 41f, 3.6f, false)]
    [InlineData(660f, 34.75f, 12, 43f, 4f, false)]
    [InlineData(660f, 34.75f, 13, 39.4f, 4f, false)]
    [InlineData(660f, 34.75f, 15, 36f, 1.6f, false)]
    public void Sections_ShareTheRoomOrScroll(
        float page,
        float line,
        int count,
        float entry,
        float gap,
        bool scrolls
    )
    {
        var sizes = SettingsWindowLayout.Sections(count, page, line, true);
        Assert.Equal(entry, sizes.Entry, 0.06f);
        Assert.Equal(gap, sizes.Gap, 0.06f);
        Assert.Equal(scrolls, sizes.Scrolls);
        Assert.Equal(line + 1f, sizes.Heading);
        Assert.True(sizes.Entry >= line + 1f);
        float left = page - 2f * SettingsWindowLayout.Edge - sizes.Heading;
        if (scrolls)
            Assert.Equal(0.5f, left / sizes.Entry % 1f, 0.001f);
        else
            Assert.True(count * (sizes.Entry + sizes.Gap) <= left + 0.01f);
    }

    [Fact]
    public void Sections_WithoutAHeading_HaveItsRoom()
    {
        var sizes = SettingsWindowLayout.Sections(13, 537f, 34.75f, false);
        Assert.Equal(0f, sizes.Heading);
        Assert.False(sizes.Scrolls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public void Sections_OnAPageWithoutRoom_StayPositive(int count) =>
        Assert.True(SettingsWindowLayout.Sections(count, 40f, 34.75f, true).Entry > 0f);

    [Fact]
    public void LabelControlAndScrollbar_NeverOverlap()
    {
        for (float page = 880f; page <= 1100f; page += 20f)
        for (float side = 180f; side <= SettingsWindowLayout.SideMax; side += 20f)
        for (float text = 1f; text <= 2f; text += 0.1f)
        {
            float pane = SettingsWindowLayout.RowsWidth(page, side);
            float used =
                side
                + 2f * SettingsWindowLayout.Edge
                + pane
                + SettingsWindowLayout.ScrollGap
                + SettingsWindowLayout.ScrollBar;
            Assert.True(used <= page + 0.01f, $"page {page}, side {side}: {used}");
            float scale = SettingsWindowLayout.RowsScale(text, pane);
            Assert.InRange(scale, 1f, text + 0.001f);
            float rows = pane / scale;
            float control = SettingsWindowLayout.ControlWidth(rows);
            Assert.True(control >= SettingsWindowLayout.MinRows - 0.01f, $"control {control}");
            float label = SettingsWindowLayout.LabelWidth(rows);
            Assert.True(label >= SettingsWindowLayout.MinLabel, $"label {label}");
            if (SettingsWindowLayout.Stacked(rows))
                Assert.True(control <= rows && label <= rows);
            else
                Assert.True(
                    label + SettingsWindowLayout.LabelGap + control <= rows + 0.01f,
                    $"{label} and {control} in {rows}"
                );
        }
    }

    [Fact]
    public void ANumberControl_FitsTheNarrowestRow() =>
        Assert.True(
            2f * (SettingsWindowLayout.BigStep + SettingsWindowLayout.SmallStep)
                + SettingsWindowLayout.TrackMin
                + SettingsWindowLayout.NumberBox
                + 5f * SettingsWindowLayout.StepGap
                <= SettingsWindowLayout.MinRows
        );

    // The rows' widths the headset showed in English: the pause menu at 2.2 and 2.4 m, the title.
    [Theory]
    [InlineData(699f, 150f, 266f)]
    [InlineData(755f, 150f, 322f)]
    [InlineData(642f, 129f, 230f)]
    public void TheBar_IsTheLongestPartBesideALabel(float rows, float bar, float label)
    {
        Assert.False(SettingsWindowLayout.Stacked(rows));
        float track =
            SettingsWindowLayout.ControlWidth(rows)
            - SettingsWindowLayout.MinRows
            + SettingsWindowLayout.TrackMin;
        Assert.Equal(bar, track, 0.5f);
        Assert.True(track >= 2.9f * SettingsWindowLayout.BigStep);
        Assert.Equal(label, SettingsWindowLayout.LabelWidth(rows), 0.5f);
    }

    [Theory]
    [InlineData(572f, true)]
    [InlineData(574f, false)]
    public void TheControl_GoesUnderALabelWithoutRoom(float rows, bool stacked) =>
        Assert.Equal(stacked, SettingsWindowLayout.Stacked(rows));

    [Theory]
    [InlineData(1200f, 1f)]
    [InlineData(880f, 1f)]
    [InlineData(660f, 0.75f)]
    public void MonitorScale_OnlyShrinks(float width, float expected)
    {
        float scale = SettingsWindowLayout.MonitorScale(width);
        Assert.Equal(expected, scale, 0.0001f);
        Assert.True(width / scale >= SettingsWindowLayout.MinPageWidth - 0.01f);
    }

    [Theory]
    [InlineData(2, 100f, 359f, true)]
    [InlineData(3, 97f, 359f, true)]
    [InlineData(3, 110f, 359f, false)]
    [InlineData(4, 10f, 359f, false)]
    [InlineData(1, 10f, 359f, false)]
    public void AsButtons_OnlyTwoOrThreeThatFit(
        int count,
        float widest,
        float room,
        bool expected
    ) => Assert.Equal(expected, SettingsWindowLayout.AsButtons(count, widest, room));
}
