using System.Linq;

namespace PeakXR.Core.Tests;

public class RowStackTests
{
    const float Row = 78f,
        Head = 60f;

    /// <summary>S is a stop, h a heading without a button, x a locked row, i an info row.</summary>
    static RowStack Stack(string rows)
    {
        var stack = new RowStack(rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            stack.SetHeight(i, rows[i] == 'h' ? Head : Row + i % 3 * 20f);
            stack.SetStop(i, rows[i] == 'S');
        }
        return stack;
    }

    static bool InView(RowStack stack, int row, float scroll, float view) =>
        VRTabColumn.Shows(stack.Offset(row), stack.Offset(row) + stack.Height(row), scroll, view);

    [Fact]
    public void Offsets_FollowHeightsThatChange()
    {
        var stack = Stack("hSS");
        Assert.Equal(0f, stack.Offset(0));
        Assert.Equal(60f, stack.Offset(1));
        Assert.Equal(158f, stack.Offset(2));
        Assert.Equal(276f, stack.Total);
        stack.SetHeight(0, 100f);
        Assert.Equal(198f, stack.Offset(2));
        Assert.Equal(316f, stack.Total);
    }

    [Theory]
    [InlineData(-10f, 0)]
    [InlineData(59f, 0)]
    [InlineData(60f, 1)]
    [InlineData(157f, 1)]
    [InlineData(158f, 2)]
    [InlineData(9999f, 2)]
    public void At_IsTheRowUnderTheOffset(float offset, int expected) =>
        Assert.Equal(expected, Stack("hSS").At(offset));

    [Fact]
    public void AnEmptyStack_ShowsNothing()
    {
        var stack = new RowStack(0);
        Assert.Equal((0, -1), stack.Shown(0f, 477f));
        Assert.Equal(-1, stack.At(0f));
        Assert.Equal(0f, stack.Total);
    }

    [Theory]
    [InlineData(477f)]
    [InlineData(710f)]
    public void AJumpToASection_MakesItTheLitOne(float view)
    {
        const string rows = "hSSSSSSShxxxxxxxhSSSiihSS";
        var stack = Stack(rows);
        int last = rows.LastIndexOf('h');
        float content = stack.Total + stack.Tail(view, last);
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] != 'h')
                continue;
            float scroll = VRTabColumn.ClampScroll(stack.Offset(i), content, view);
            Assert.Equal(i, stack.At(scroll));
        }
    }

    [Fact]
    public void Tail_IsNoneWhenTheLastSectionFillsTheView() =>
        Assert.Equal(0f, Stack("hSSSSSSSSS").Tail(477f, 0));

    [Theory]
    [InlineData(477f, 1)]
    [InlineData(477f, -1)]
    [InlineData(710f, 1)]
    [InlineData(710f, -1)]
    public void AWalkOverTheStops_FindsEveryNextOneInView(float view, int direction)
    {
        const string rows = "hSSiShSSShSiShSSSSSS";
        var stack = Stack(rows);
        int row = direction > 0 ? rows.IndexOf('S') : rows.LastIndexOf('S');
        float scroll = direction > 0 ? 0f : stack.Total - view;
        int walked = 1;
        while (true)
        {
            scroll = stack.Follow(row, scroll, view);
            Assert.True(InView(stack, row, scroll, view), $"row {row}");
            int next = stack.NextStop(row, direction);
            if (next < 0)
                break;
            var (first, last) = stack.Shown(scroll, view);
            Assert.InRange(next, first, last);
            Assert.True(InView(stack, next, scroll, view), $"next stop {next} of {row}");
            row = next;
            walked++;
        }
        Assert.Equal(rows.Count(c => c == 'S'), walked);
    }

    [Theory]
    [InlineData(477f)]
    [InlineData(710f)]
    public void SevenLockedRowsBetweenTwoStops_AreCrossed(float view)
    {
        const string rows = "SSSShxxxxxxxhSSSS";
        var stack = Stack(rows);
        const int from = 3,
            to = 13;
        float scroll = stack.Follow(from, 0f, view);
        var (first, last) = stack.Shown(scroll, view);
        Assert.InRange(to, first, last);
        Assert.Equal(to, stack.NextStop(from, 1));
        Assert.Equal(from, stack.NextStop(to, -1));
        scroll = stack.Follow(to, scroll, view);
        Assert.True(InView(stack, to, scroll, view));
        (first, last) = stack.Shown(scroll, view);
        Assert.InRange(from, first, last);
    }

    [Fact]
    public void ALockThatBeginsOrEnds_MovesTheEndOfShown()
    {
        var stack = Stack("SSSSSSSxSSS");
        const float view = 300f;
        Assert.Equal(4, stack.Shown(0f, view).Last);
        stack.SetStop(4, false);
        Assert.Equal(5, stack.Shown(0f, view).Last);
        stack.SetStop(4, true);
        Assert.Equal(4, stack.Shown(0f, view).Last);
    }

    [Fact]
    public void WithoutAStopBelow_ShownEndsOneRowBeyondTheView()
    {
        var stack = Stack("SSxxxxxxxx");
        Assert.Equal(-1, stack.NextStop(1, 1));
        Assert.Equal(-1, stack.NextStop(0, -1));
        Assert.Equal((0, 4), stack.Shown(0f, 300f));
    }

    [Fact]
    public void Follow_LeavesAScrollThatAlreadyShowsAllThree()
    {
        var stack = Stack("SSSSSSSSSS");
        Assert.Equal(90f, stack.Follow(3, 90f, 600f));
    }

    [Fact]
    public void Follow_ShowsTheTopOfARowTallerThanTheView()
    {
        var stack = Stack("SSS");
        stack.SetHeight(1, 900f);
        Assert.Equal(stack.Offset(1), stack.Follow(1, 0f, 477f));
    }

    [Fact]
    public void Follow_KeepsAScrollInTheTail()
    {
        const string rows = "SSSSSSSSSShSS";
        var stack = Stack(rows);
        const float view = 477f;
        int head = rows.IndexOf('h');
        float tail = stack.Tail(view, head);
        float scroll = stack.Offset(head);
        Assert.True(tail > 0f);
        Assert.Equal(scroll, stack.Follow(rows.Length - 1, scroll, view, tail));
    }

    [Theory]
    [InlineData(13)]
    [InlineData(15)]
    public void AWalkOverTheSections_KeepsEveryEntryInView(int count)
    {
        const float view = 477f;
        const int heading = 5;
        var sizes = SettingsWindowLayout.Sections(count, 537f, 34.75f, true);
        Assert.True(sizes.Scrolls);
        var stack = new RowStack(count + 1);
        for (int i = 0; i <= count; i++)
        {
            stack.SetHeight(i, i == heading ? sizes.Heading : sizes.Entry);
            stack.SetStop(i, i != heading);
        }
        float scroll = 0f;
        for (int i = 0; i >= 0; i = stack.NextStop(i, 1))
        {
            scroll = stack.Follow(i, scroll, view);
            Assert.True(InView(stack, i, scroll, view), $"down {i}");
        }
        for (int i = count; i >= 0; i = stack.NextStop(i, -1))
        {
            scroll = stack.Follow(i, scroll, view);
            Assert.True(InView(stack, i, scroll, view), $"up {i}");
        }
        Assert.Equal(0f, scroll);
    }
}
