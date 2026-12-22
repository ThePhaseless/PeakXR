namespace PeakXR.Core.Tests;

/// <summary>The settings page on every menu it is shown on: the text floor, seven rows, and a box every text fits in
/// (TextMeshPro draws nothing at all when the first line of an ellipsis or truncate text does not fit).</summary>
public class SettingsPageLayoutTests
{
    // The settings window on the game's 1920x1080 canvas: from the SETTINGS title to the rows' right edge.
    const float WindowWidth = 1690.7f,
        WindowHeight = 1009f;

    // Line boxes in em: the game's font, and the tallest fallback (Korean).
    static readonly float GameFont = SettingsPageLayout.TextHeight(1, 1f);
    const float Korean = 1.59f;

    /// <summary>Metres per canvas pixel and the distance of the title's stage (1.1 times its distance wide).</summary>
    static (float Mpp, float Distance) Title => (1.1f / 1920f, 1f);

    static (float Mpp, float Distance) Pause(float width, float distance) =>
        (PanelMath.MenuMetersPerPixel(WindowWidth, WindowHeight, width, distance), distance);

    static (float Mpp, float Distance) Menu(string name) =>
        name switch
        {
            "title" => Title,
            "pause 2.2" => Pause(2.2f, 1.8f),
            "pause 2.4" => Pause(2.4f, 1.8f),
            "narrowest" => Pause(2.2f, 3f),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

    static float Far((float Mpp, float Distance) m) =>
        VRTabColumn.FarDistance(m.Distance, WindowWidth * m.Mpp, WindowHeight * m.Mpp);

    static float Scale((float Mpp, float Distance) m) =>
        SettingsPageLayout.PageScale(WindowWidth, m.Mpp, Far(m));

    /// <summary>Smallest text's degrees at the window's far corner.</summary>
    static float CornerDegrees((float Mpp, float Distance) m) =>
        ReadableText.Degrees(SettingsPageLayout.Small * Scale(m) * m.Mpp, Far(m));

    /// <summary>The rows' view and the strip's lines, both in the rows' own units at <paramref name="u"/>.</summary>
    static (float View, int Lines) Rows(string menu, float u)
    {
        float scale = Scale(Menu(menu));
        int lines = SettingsPageLayout.StripLines(WindowWidth / scale / u);
        float strip = SettingsPageLayout.StripHeight(lines) * u;
        return (SettingsPageLayout.RowsView(WindowHeight / scale, strip) / u, lines);
    }

    static float Row(string menu, float u) =>
        SettingsPageLayout.RowHeight(
            Rows(menu, u).View,
            SettingsPageLayout.PageRows,
            SettingsPageLayout.RowMin
        );

    public static TheoryData<string, float> EveryMenuAndTextScale()
    {
        var data = new TheoryData<string, float>();
        foreach (string menu in new[] { "title", "pause 2.2", "pause 2.4", "narrowest" })
        foreach (float u in new[] { 1f, 1.25f, 1.5f, 2f })
            data.Add(menu, u);
        return data;
    }

    [Theory]
    [InlineData("title")]
    [InlineData("pause 2.2")]
    [InlineData("pause 2.4")]
    public void SmallText_MeetsTheFloorAtTheFarCorner(string menu)
    {
        float degrees = CornerDegrees(Menu(menu));
        Assert.True(degrees >= 1.29f, $"{menu}: {degrees}");
    }

    [Theory]
    [InlineData("title")]
    [InlineData("pause 2.2")]
    [InlineData("pause 2.4")]
    [InlineData("narrowest")]
    public void SevenRows_FitWithoutScrolling(string menu)
    {
        float row = Row(menu, 1f),
            view = Rows(menu, 1f).View;
        Assert.True(row >= SettingsPageLayout.RowMin);
        Assert.True(
            SettingsPageLayout.PageRows * row <= view + 0.01f,
            $"{menu}: rows of {row} in {view}"
        );
    }

    [Theory]
    [InlineData(2.2f, 3f)]
    [InlineData(0.8f, 1.8f)]
    public void ASmallOrFarMenu_StopsAtTheNarrowestPage(float width, float distance) =>
        Assert.Equal(
            SettingsPageLayout.MinPageWidth,
            WindowWidth / Scale(Pause(width, distance)),
            0.1f
        );

    [Fact]
    public void AFarMenu_LosesTextSizeInsteadOfLayout() =>
        Assert.Equal(1.05f, CornerDegrees(Pause(2.2f, 3f)), 0.02f);

    [Fact]
    public void PageScale_NeverShrinks_EvenAWindowUnderTheNarrowestPage() =>
        Assert.Equal(1f, SettingsPageLayout.PageScale(600f, 0.001f, 2f));

    [Theory]
    [InlineData(1, 24f, 34.8f)]
    [InlineData(2, 24f, 63.0f)]
    [InlineData(3, 24f, 91.3f)]
    [InlineData(4, 24f, 119.5f)]
    [InlineData(1, 34f, 49.2f)]
    public void TextHeight_IsTheFirstLinePlusOnePitchPerFurtherLine(
        int lines,
        float size,
        float expected
    ) => Assert.Equal(expected, SettingsPageLayout.TextHeight(lines, size), 0.1f);

    [Theory]
    [MemberData(nameof(EveryMenuAndTextScale))]
    public void EveryText_FitsItsBox(string menu, float u)
    {
        float row = Row(menu, u);
        foreach (float em in new[] { GameFont, Korean })
        {
            float size = SettingsPageLayout.LabelSize(1f, em * 34f, 1000f, row);
            Assert.InRange(size, SettingsPageLayout.Small, SettingsPageLayout.LabelMax);
            Assert.True(em * size <= row, $"label {em * size} in {row}");
            // A dropdown's box is the row less 8.
            Assert.True(em * 26f <= row - 8f, $"caption {em * 26f} in {row - 8f}");
        }
        // An action button's caption box is the row less 14.
        Assert.True(SettingsPageLayout.TextHeight(1, SettingsPageLayout.Small) <= row - 14f);
        int lines = Rows(menu, u).Lines;
        Assert.True(
            SettingsPageLayout.StripHeight(lines)
                >= SettingsPageLayout.TextHeight(lines, SettingsPageLayout.Small)
        );
    }

    [Fact]
    public void LabelSize_ATallerFontGetsTheSizeItsLineFitsAt()
    {
        float size = SettingsPageLayout.LabelSize(
            100f,
            Korean * 34f,
            1000f,
            SettingsPageLayout.RowMin
        );
        Assert.InRange(size, 24f, 33.9f);
        Assert.True(Korean * size < SettingsPageLayout.RowMin);
    }

    [Fact]
    public void LabelSize_IsLimitedByWidthAndHeight_NeverUnderSmall()
    {
        Assert.Equal(34f, SettingsPageLayout.LabelSize(200f, 49.2f, 330f, 60f));
        float wide = SettingsPageLayout.LabelSize(400f, 49.2f, 330f, 60f);
        Assert.InRange(wide, 24f, 33.9f);
        Assert.True(400f * wide / 34f < 330f);
        Assert.InRange(SettingsPageLayout.LabelSize(200f, 60f, 330f, 51f), 24f, 33.9f);
        Assert.Equal(24f, SettingsPageLayout.LabelSize(2000f, 49.2f, 330f, 60f));
        Assert.Equal(34f, SettingsPageLayout.LabelSize(0f, 0f, 330f, 60f));
    }

    [Fact]
    public void MarginShare_KeepsTheTextInsideTheRow()
    {
        // The row prefab's label margins: 3.93 at the top, 10.85 at the bottom.
        const float margins = 14.78f;
        Assert.Equal(1f, SettingsPageLayout.MarginShare(90f, 49.2f, margins));
        Assert.Equal(0f, SettingsPageLayout.MarginShare(49.7f, 49.2f, margins), 0.001f);
        Assert.Equal(0f, SettingsPageLayout.MarginShare(40f, 49.2f, margins));
        Assert.Equal(0f, SettingsPageLayout.MarginShare(90f, 49.2f, 0f));
        for (float row = 51f; row <= 90f; row += 1f)
        {
            float text = SettingsPageLayout.TextHeight(1, 34f);
            float used = text + margins * SettingsPageLayout.MarginShare(row, text, margins);
            Assert.True(used <= row - 0.4f, $"{used} in {row}");
        }
    }

    [Fact]
    public void RowHeight_SharesTheView_BetweenItsLimits()
    {
        Assert.Equal(60f, SettingsPageLayout.RowHeight(420f, 7, 51f));
        Assert.Equal(SettingsPageLayout.RowMax, SettingsPageLayout.RowHeight(700f, 3, 51f));
        Assert.Equal(SettingsPageLayout.RowMax, SettingsPageLayout.RowHeight(700f, 0, 51f));
        Assert.Equal(SettingsPageLayout.RowMin, SettingsPageLayout.RowHeight(200f, 7, 0f));
        // A label wrapped onto three lines needs more than RowMax.
        Assert.Equal(92f, SettingsPageLayout.RowHeight(420f, 7, 92f));
    }

    [Theory]
    [InlineData(892f, 2)]
    [InlineData(1053f, 2)]
    // The longest note and description need three lines on these (UI.TextScale 1.2 to 1.5).
    [InlineData(892f / 1.2f, 3)]
    [InlineData(1053f / 1.4f, 3)]
    [InlineData(1053f / 1.5f, 3)]
    [InlineData(1114f / 1.5f, 3)]
    [InlineData(892f / 1.5f, 3)]
    [InlineData(892f / 2f, 4)]
    [InlineData(200f, 4)]
    [InlineData(5000f, 2)]
    public void StripLines_HoldTheLongestNoteAndDescription(float width, int expected) =>
        Assert.Equal(expected, SettingsPageLayout.StripLines(width));

    [Theory]
    [InlineData(500f, 5, 892f, 16f)]
    [InlineData(700f, 5, 824f, 10f)]
    [InlineData(900f, 5, 892f, 4f)]
    public void ChipPadding_StaysBetweenItsLimits(
        float texts,
        int count,
        float room,
        float expected
    ) => Assert.Equal(expected, SettingsPageLayout.ChipPadding(texts, count, room), 0.01f);

    [Theory]
    [InlineData(98f, 6f)]
    [InlineData(136f, 7.8f)]
    public void BackInset_LeavesRoomForTheHoverGrowth(float width, float expected)
    {
        float inset = SettingsPageLayout.BackInset(width);
        Assert.Equal(expected, inset, 0.01f);
        Assert.True(inset >= 0.05f * width);
    }

    [Theory]
    [InlineData("English", 586f, 106f, 785f, 10f, true, 24f)]
    [InlineData("LatAm Spanish", 615f, 98f, 770f, 6f, true, 24f)]
    [InlineData("French", 635f, 149f, 756f, 10f, false, 24f)]
    [InlineData("tight, no title", 690f, 149f, 750f, 6f, false, 24f)]
    [InlineData("Ukrainian", 814f, 171f, 775f, 6f, false, 21.2f)]
    [InlineData("far too long", 3000f, 171f, 775f, 6f, false, 12f)]
    public void FitTop_NeverCutsATabName(
        string language,
        float texts,
        float title,
        float room,
        float padding,
        bool showsTitle,
        float size
    )
    {
        const int tabs = 6;
        var top = SettingsPageLayout.FitTop(texts, tabs, title, room);
        Assert.Equal(padding, top.Padding);
        Assert.Equal(showsTitle, top.Title);
        Assert.Equal(size, top.TabSize, 0.1f);
        float used =
            texts * top.TabSize / 24f
            + tabs * top.Padding
            + (tabs - 1) * SettingsPageLayout.TabGap
            + (top.Title ? title : 0f);
        Assert.True(used <= room + 0.01f || top.TabSize <= 12f, $"{language}: {used} in {room}");
    }
}
