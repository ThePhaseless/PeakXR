using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class HintLineTests
{
    private static (string Title, HintLine[] Rows) Split(string text)
    {
        var rows = new HintLine[HintLine.MaxRows];
        string title = HintLine.Split(text, rows, out int count);
        return (title, rows[..count]);
    }

    [Fact]
    public void Split_TitleThenRowsWithTheirKeys()
    {
        var (title, rows) = Split("Rope\n[Left trigger] reel in\n\nhold it still\n[Stick]");
        Assert.Equal("Rope", title);
        Assert.Equal(
            [
                new HintLine("Left trigger", "reel in"),
                new HintLine(null, "hold it still"),
                new HintLine("Stick", ""),
            ],
            rows
        );
    }

    [Fact]
    public void Split_OnlyARowsOwnStartIsAKey()
    {
        var (title, rows) = Split("[old] map\nturn [it]\n[ open\n[] none");
        Assert.Equal("[old] map", title);
        Assert.All(rows, r => Assert.Null(r.Key));
        Assert.Equal(["turn [it]", "[ open", "[] none"], rows.Select(r => r.Text));
    }

    [Fact]
    public void Split_KeepsFourRowsAtMost()
    {
        var (_, rows) = Split("t\n1\n2\n3\n4\n5");
        Assert.Equal(["1", "2", "3", "4"], rows.Select(r => r.Text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Split_NoText_NothingToDraw(string text)
    {
        var (title, rows) = Split(text);
        Assert.Equal("", title);
        Assert.Empty(rows);
    }
}

public class HintLayoutTests
{
    // A title alone, a common prompt, and the largest plate: a full title and four full rows.
    public static readonly TheoryData<float, float, float, int> Plates = new()
    {
        { 60f, 0f, 0f, 0 },
        { 220f, 70f, 90f, 1 },
        { 480f, 140f, 300f, 4 },
    };

    public static readonly TheoryData<HintSide> Sides = new()
    {
        HintSide.Bottom,
        HintSide.Top,
        HintSide.Left,
        HintSide.Right,
    };

    private static HintLayout Rows(float title, float key, float text, int count)
    {
        var layout = new HintLayout();
        var keys = Enumerable.Repeat(new Vector2(key, 30f), HintLine.MaxRows).ToArray();
        var texts = Enumerable.Repeat(new Vector2(text, 32f), HintLine.MaxRows).ToArray();
        layout.WithRows(new Vector2(title, 45f), keys, texts, count);
        return layout;
    }

    /// <summary>The box around everything the plate shows, measured from the placed parts.</summary>
    private static (Vector2 Min, Vector2 Max) Content(
        HintLayout layout,
        float title,
        float text,
        int count
    )
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        Add(layout.Title, new Vector2(title, 45f));
        for (int i = 0; i < count; i++)
        {
            Add(layout.Keys[i], layout.KeySizes[i]);
            Add(layout.Texts[i], new Vector2(text, 32f));
        }
        return (min, max);

        void Add(Vector2 centre, Vector2 size)
        {
            min = Vector2.Min(min, centre - size / 2f);
            max = Vector2.Max(max, centre + size / 2f);
        }
    }

    [Theory]
    [MemberData(nameof(Plates))]
    public void Margins_AreEvenAndClearOfTheCrookedEdge(
        float title,
        float key,
        float text,
        int count
    )
    {
        var layout = Rows(title, key, text, count);
        var (min, max) = Content(layout, title, text, count);
        var half = layout.Size / 2f;
        TestUtil.Near(min.X + half.X, half.X - max.X, 1e-3f);
        TestUtil.Near(min.Y + half.Y, half.Y - max.Y, 1e-3f);
        TestUtil.Near(HintLook.PadX + HintLook.Depth, half.X - max.X, 1e-3f);
        TestUtil.Near(HintLook.PadY + HintLook.Depth, half.Y - max.Y, 1e-3f);
    }

    [Fact]
    public void Rows_StandUnderTheTitleWithoutOverlap_KeyBeforeText()
    {
        var layout = Rows(220f, 70f, 90f, 3);
        float under = layout.Title.Y - 22.5f;
        for (int i = 0; i < 3; i++)
        {
            Assert.True(layout.Keys[i].Y + layout.KeySizes[i].Y / 2f < under);
            Assert.Equal(layout.Keys[i].Y, layout.Texts[i].Y);
            Assert.True(
                layout.Keys[i].X + layout.KeySizes[i].X / 2f + 5f < layout.Texts[i].X - 45f
            );
            under = layout.Keys[i].Y - layout.KeySizes[i].Y / 2f;
        }
    }

    [Fact]
    public void TextHeight_RunsFromTheFirstCapitalToTheLastBaseline()
    {
        Assert.Equal(28f, HintLayout.TextHeight(-10f, -10f, 28f, out float one));
        Assert.Equal(4f, one);
        Assert.Equal(82f, HintLayout.TextHeight(20f, -34f, 28f, out float two));
        Assert.Equal(7f, two);
    }

    [Fact]
    public void RowWithoutAKey_AndKeyWithoutAText_StandInTheMiddle()
    {
        var layout = new HintLayout();
        layout.WithRows(
            new Vector2(100f, 45f),
            [Vector2.Zero, new Vector2(70f, 30f)],
            [new Vector2(200f, 30f), Vector2.Zero],
            2
        );
        Assert.Equal(Vector2.Zero, layout.KeySizes[0]);
        TestUtil.Near(0f, layout.Texts[0].X);
        TestUtil.Near(0f, layout.Keys[1].X);
    }

    [Theory]
    [InlineData(200f, 400f)]
    [InlineData(480f, 480f)]
    public void Bar_IsAsWideAsTheTitleOrItsOwnWidth(float title, float bar)
    {
        var layout = new HintLayout();
        layout.WithBar(new Vector2(title, 45f));
        Assert.Equal(new Vector2(bar, 36f), layout.BarSize);
        var half = layout.Size / 2f;
        TestUtil.Near(half.X - bar / 2f, HintLook.PadX + HintLook.Depth, 1e-3f);
        TestUtil.Near(half.Y - (layout.Title.Y + 22.5f), layout.Bar.Y - 18f + half.Y, 1e-3f);
        Assert.True(layout.Bar.Y + 18f < layout.Title.Y - 22.5f);
    }

    [Fact]
    public void RowText_WithItsKey_WrapsAtTheSameWidthAsATitle()
    {
        Assert.Equal(HintLook.MaxWidth, HintLayout.TextWidth(0f));
        var layout = Rows(10f, 140f, HintLayout.TextWidth(140f), 1);
        TestUtil.Near(
            HintLook.MaxWidth + 2f * (HintLook.PadX + HintLook.Depth),
            layout.Size.X,
            1e-3f
        );
    }

    [Theory]
    [MemberData(nameof(Sides))]
    public void Pointer_StandsInTheMiddleOfItsSide_AndThePlateFillsFromItsCentre(HintSide side)
    {
        foreach (var row in Plates)
        {
            var (title, key, text, count) = row.Data;
            var layout = Rows(title, key, text, count);
            var tip = layout.Tip(side);
            var half = layout.Size / 2f;
            bool upright = side is HintSide.Bottom or HintSide.Top;
            Assert.Equal(0f, upright ? tip.X : tip.Y);
            Assert.Equal(
                (upright ? half.Y : half.X) + HintLook.PointerHeight,
                MathF.Abs(upright ? tip.Y : tip.X)
            );
            foreach (var slot in Enum.GetValues<HintSlot>())
            {
                var outline = Outline(HintLook.Seed(slot, HintLook.PlatePart), layout, side);
                int at = Array.FindIndex(outline, p => Vector2.Distance(p, tip) < 1e-2f);
                Assert.True(at >= 0);
                var before = outline[(at + outline.Length - 1) % outline.Length];
                var after = outline[(at + 1) % outline.Length];
                var foot = (before + after) / 2f;
                Assert.Equal(0f, upright ? foot.X : foot.Y, 1.5f);
                Assert.Equal(
                    HintLook.PointerWidth,
                    MathF.Abs(upright ? before.X - after.X : before.Y - after.Y),
                    2f
                );
                // The angle only grows: a line from the centre reaches every point inside the shape.
                for (int i = 0; i < outline.Length; i++)
                {
                    var a = outline[i];
                    var b = outline[(i + 1) % outline.Length];
                    Assert.True(a.X * b.Y - a.Y * b.X > 0f, $"{slot} {side} point {i}");
                }
            }
        }
    }

    // A small plate, a wide one and a tall one.
    [Theory]
    [InlineData(60f, 0f, 0f, 0)]
    [InlineData(480f, 0f, 0f, 0)]
    [InlineData(60f, 40f, 40f, 4)]
    [InlineData(480f, 140f, 300f, 4)]
    public void TheCut_NeverEatsIntoTheMargins(float title, float key, float text, int count)
    {
        var layout = Rows(title, key, text, count);
        var half = layout.Size / 2f;
        var inner =
            half - new Vector2(HintLook.PadX + HintLook.Depth, HintLook.PadY + HintLook.Depth);
        var seeds = Enum.GetValues<HintSlot>()
            .Select(slot => HintLook.Seed(slot, HintLook.PlatePart))
            .Concat(Enumerable.Range(1, 64));
        foreach (int seed in seeds)
        foreach (var side in Enum.GetValues<HintSide>())
        {
            foreach (var p in Outline(seed, layout, side))
            {
                // Beside the content the whole margin is left; at a rounded corner the straight distance counts.
                var gap = Vector2.Max(Vector2.Abs(p) - inner, Vector2.Zero);
                float need =
                    gap.Y <= 0f ? HintLook.PadX
                    : gap.X <= 0f ? HintLook.PadY
                    : MathF.Min(HintLook.PadX, HintLook.PadY);
                Assert.True(gap.Length() >= need - 1e-3f, $"{seed} {side}: {p} leaves {gap}");
            }
        }
    }

    /// <summary>The outline as a plate draws it: cut small and drawn <see cref="HintLook.CutScale"/> times as large.</summary>
    private static Vector2[] Outline(int seed, HintLayout layout, HintSide side)
    {
        var into = new Vector2[CutShape.MaxPoints];
        var size = layout.Size / HintLook.CutScale;
        int count = CutShape.Plate(seed, size.X, size.Y, into);
        if (side != HintSide.None)
            count = CutShape.PointTo(
                into,
                count,
                size / 2f,
                size / 2f + layout.Tip(side) / HintLook.CutScale,
                HintLook.PointerWidth / HintLook.CutScale
            );
        return [.. into.Take(count).Select(p => (p - size / 2f) * HintLook.CutScale)];
    }
}

public class HintOrderTests
{
    private static HintBox Box(int rank, float x, bool wanted = true) =>
        new()
        {
            Wanted = wanted,
            Rank = rank,
            Centre = new Vector2(x, 0f),
            Half = new Vector2(5f, 2f),
        };

    private static int Rank(HintSlot slot, bool bar = false) => HintOrder.Rank(slot, bar);

    private static bool[] Choose(params HintBox[] boxes)
    {
        HintOrder.Choose(boxes, boxes.Length);
        return [.. boxes.Select(b => b.Shown)];
    }

    [Fact]
    public void Rank_RefusalThenBarThenTheRestInOrder()
    {
        int[] ranks =
        [
            Rank(HintSlot.RefusalLeft),
            Rank(HintSlot.Held, bar: true),
            Rank(HintSlot.CoachLeft),
            Rank(HintSlot.Friend),
            Rank(HintSlot.SecondGrip),
            Rank(HintSlot.Target),
            Rank(HintSlot.Held),
        ];
        Assert.Equal(ranks.Order().Distinct(), ranks);
        Assert.Equal(Rank(HintSlot.RefusalLeft), Rank(HintSlot.RefusalRight, bar: true));
        Assert.Equal(Rank(HintSlot.CoachLeft), Rank(HintSlot.CoachRight));
    }

    [Fact]
    public void Overlap_HidesTheLowerOne_UntilItIsTwoDegreesClear()
    {
        HintBox[] boxes = [Box(Rank(HintSlot.Held), 9f), Box(Rank(HintSlot.Target), 0f)];
        Step(9f, false);
        Step(11f, false);
        Step(12.1f, true);
        // Up again, it may come as near as touching.
        Step(10.5f, true);
        Step(9.9f, false);

        void Step(float x, bool shown)
        {
            boxes[0].Centre.X = x;
            HintOrder.Choose(boxes, 2);
            Assert.True(boxes[1].Shown);
            Assert.True(boxes[0].Shown == shown, $"at {x}");
        }
    }

    [Fact]
    public void NewPlateBesideAnother_ShowsAtOnce() =>
        Assert.Equal(
            [true, true],
            Choose(Box(Rank(HintSlot.Target), 0f), Box(Rank(HintSlot.Held), 10.5f))
        );

    [Fact]
    public void AtMostTwoNavyPlates_BesideBothRefusals() =>
        Assert.Equal(
            [true, true, true, false, true],
            Choose(
                Box(Rank(HintSlot.RefusalLeft), 0f),
                Box(Rank(HintSlot.RefusalRight), 3f),
                Box(Rank(HintSlot.CoachLeft), 40f),
                Box(Rank(HintSlot.Held), 60f),
                Box(Rank(HintSlot.Friend), 80f)
            )
        );

    [Fact]
    public void HiddenPlate_HidesNoOther() =>
        // The target gives way to the coach; the held item's plate touches only the target.
        Assert.Equal(
            [true, false, true],
            Choose(
                Box(Rank(HintSlot.CoachLeft), 0f),
                Box(Rank(HintSlot.Target), 8f),
                Box(Rank(HintSlot.Held), 16f)
            )
        );

    [Fact]
    public void UnwantedBar_GivesItsSpotToTheCoachAtOnce()
    {
        HintBox[] boxes =
        [
            Box(Rank(HintSlot.CoachLeft), 0f),
            Box(Rank(HintSlot.Target, bar: true), 0f),
        ];
        HintOrder.Choose(boxes, 2);
        Assert.Equal([false, true], boxes.Select(b => b.Shown));
        boxes[1].Wanted = false;
        HintOrder.Choose(boxes, 2);
        Assert.Equal([true, false], boxes.Select(b => b.Shown));
    }

    [Fact]
    public void Choose_AllocatesNothing()
    {
        HintBox[] boxes = [Box(0, 0f), Box(1, 4f), Box(2, 30f)];
        HintOrder.Choose(boxes, 3);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            HintOrder.Choose(boxes, 3);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

public class HintPlaceTests
{
    [Fact]
    public void ViewDegrees_RightAndUp_BehindIsFarToItsSide()
    {
        Near(0f, 0f, new Vector3(0f, 0f, 2f));
        Near(45f, 0f, new Vector3(1f, 0f, 1f));
        Near(0f, 45f, new Vector3(0f, 1f, 1f));
        Near(135f, 0f, new Vector3(1f, 0f, -1f));

        static void Near(float right, float up, Vector3 local)
        {
            var at = HintPlace.ViewDegrees(local);
            TestUtil.Near(right, at.X, 1e-3f);
            TestUtil.Near(up, at.Y, 1e-3f);
        }
    }

    [Theory]
    [InlineData(100f, -20f, HintSide.Right)]
    [InlineData(-60f, 5f, HintSide.Left)]
    [InlineData(20f, 40f, HintSide.Top)]
    [InlineData(30f, -10f, HintSide.Bottom)]
    public void Toward_IsTheSideThatFacesTheSpot(float x, float y, HintSide side) =>
        Assert.Equal(side, HintPlace.Toward(new Vector2(29f, 2f), new Vector2(x, y)));
}

public class HintLookTests
{
    // SpatialRuntime.MinDegreesPerPixel.
    private const float DegreesPerPixel = 0.045f;

    [Fact]
    public void EveryTextPair_IsReadable()
    {
        AssertText(HintLook.Title, HintLook.Plate);
        AssertText(HintLook.How, HintLook.Plate);
        AssertText(HintLook.Title, HintLook.Refused);
        AssertText(HintLook.RefusedHow, HintLook.Refused);
        AssertText(HintLook.KeyText, HintLook.Key);

        static void AssertText(Vector3 text, Vector3 box) =>
            Assert.True(Contrast.Ratio(text, box) >= Contrast.MinText, $"{text} on {box}");
    }

    [Fact]
    public void Bar_FillAndFrameStandOutFromItsInside()
    {
        Assert.True(Contrast.Ratio(UiLook.Yellow, UiLook.BarInside) >= Contrast.MinPart);
        Assert.True(Contrast.Ratio(UiLook.Cream, UiLook.BarInside) >= Contrast.MinPart);
    }

    [Fact]
    public void Texts_MeetTheirSizesInTheHeadset()
    {
        Assert.True(HintLook.TitlePixels * DegreesPerPixel >= ReadableText.PromptDegrees);
        Assert.True(HintLook.HowPixels * DegreesPerPixel >= ReadableText.MinDegrees);
    }

    [Fact]
    public void NoTwoPartsShareASeed()
    {
        var seeds = new HashSet<int>();
        foreach (var slot in Enum.GetValues<HintSlot>())
            for (int part = 0; part < HintLook.Parts; part++)
                Assert.True(seeds.Add(HintLook.Seed(slot, part)), $"{slot} {part}");
        Assert.Equal(HintLook.KeyPart + HintLine.MaxRows, HintLook.Parts);
    }
}

public class HintTextTests
{
    private static HeldPrompt Item(string main) => new() { Main = main, CanUse = true };

    [Theory]
    [InlineData(UseGesture.Aim, false, "shoot\n[Trigger]")]
    [InlineData(UseGesture.Light, true, "shoot\n[Trigger] hold")]
    [InlineData(UseGesture.Eat, true, "shoot\nhold it at your mouth")]
    [InlineData(UseGesture.Drink, true, "shoot\nhold it at your mouth")]
    [InlineData(UseGesture.Read, true, "shoot\nhold it up to your eyes")]
    [InlineData(UseGesture.Commune, true, "shoot\nhold it eye to eye")]
    public void Held_SaysHowByRoute(UseGesture use, bool hold, string expected)
    {
        var item = Item("shoot");
        item.Use = use;
        item.Route = ItemUse.Trigger(use, triggerEats: false);
        item.Hold = hold;
        Assert.Equal(expected, HintText.Held(item));
    }

    [Theory]
    [InlineData(false, true, "fire\n[Grip] hold it with both hands")]
    [InlineData(true, true, "fire\n[Trigger]")]
    [InlineData(false, false, "fire\n[Trigger]")]
    public void Held_RescueHook_AsksForBothHandsOnlyWhenTheUseWouldBeRefused(
        bool secondHand,
        bool requireTwoHands,
        string expected
    )
    {
        var item = Item("fire");
        item.Use = UseGesture.Aim;
        item.CanUse = ItemHoldTable.CanUse(
            ItemHoldTable.Classify("RescueHook", default).Handedness,
            secondHand,
            requireTwoHands
        );
        Assert.Equal(expected, HintText.Held(item));
    }

    [Fact]
    public void SecondHand_SaysWhatTheSecondHandIsFor()
    {
        Assert.Equal("Hold with both hands\n[Grip] to steady your aim", HintText.SecondHand(true));
        Assert.Equal("Hold with both hands\n[Grip] to use it", HintText.SecondHand(false));
    }

    [Theory]
    [InlineData(false, "light\n[Trigger]\n[Left trigger] refuel")]
    [InlineData(true, "light\n[Trigger]\n[Right trigger] refuel")]
    public void Held_SecondaryIsTheFreeHandsTrigger(bool itemInLeft, string expected)
    {
        var item = Item("light");
        item.ItemInLeft = itemInLeft;
        item.Secondary = "refuel";
        Assert.Equal(expected, HintText.Held(item));
    }

    [Fact]
    public void Held_SkipsTheUnfilledFriendPrompt()
    {
        var item = Item("heal");
        item.Secondary = "heal #";
        Assert.Equal("heal\n[Trigger]", HintText.Held(item));
        item.Main = null;
        Assert.Null(HintText.Held(item));
    }

    [Fact]
    public void Held_WithoutAMainUse_TheFirstOtherActionIsTheTitle()
    {
        var item = new HeldPrompt { Scroll = "reel", CanUse = true };
        Assert.Equal("reel\n[Stick]", HintText.Held(item));
        item.Secondary = "cut";
        Assert.Equal("cut\n[Left trigger]\n[Stick] reel", HintText.Held(item));
    }

    [Fact]
    public void Held_NothingToSay_IsNull()
    {
        Assert.Null(HintText.Held(default));
        Assert.Null(HintText.Held(new HeldPrompt { Main = " ", Drop = "drop" }));
    }

    [Fact]
    public void Held_DropRow_OnlyWhenOpeningTheHandDoesNotDrop()
    {
        var item = Item("eat");
        (item.Drop, item.Throw, item.DropKey) = ("drop", "throw", "B");
        item.ReleaseToDrop = true;
        Assert.Equal("eat\n[Trigger]", HintText.Held(item));
        item.ReleaseToDrop = false;
        Assert.Equal("eat\n[Trigger]\n[B] drop, hold: throw", HintText.Held(item));
        item.Throw = null;
        Assert.Equal("eat\n[Trigger]\n[B] drop", HintText.Held(item));
        // The drop button set to None.
        item.DropKey = null;
        Assert.Equal("eat\n[Trigger]", HintText.Held(item));
    }

    [Fact]
    public void Held_OnlyDropAndThrow()
    {
        var item = new HeldPrompt
        {
            Drop = "drop",
            Throw = "throw",
            DropKey = "B",
        };
        Assert.Equal("drop\n[B]\n[B] hold: throw", HintText.Held(item));
        item.Drop = null;
        Assert.Equal("throw\n[B] hold", HintText.Held(item));
    }

    [Fact]
    public void SiteRefusals_HaveAShortTitleAndANextStep()
    {
        var rows = new HintLine[HintLine.MaxRows];
        Assert.Equal(HintText.Refusals.Length, HintText.Refusals.Distinct().Count());
        foreach (string text in HintText.Refusals)
        {
            string title = HintLine.Split(text, rows, out int count);
            Assert.InRange(title.Length, 1, 26);
            // Nobody left to watch: nothing the player can do.
            Assert.True(count > 0 || text == HintText.WatchNoOneElse, text);
            Assert.All(text.Split('\n').Skip(1), l => Assert.True(l.Length <= 32, l));
        }
    }

    [Fact]
    public void FromGame_ANameWithATag_IsNoKey()
    {
        const string missing = "Everyone must be here\n\n[TAG] Bob 23m\nAnna 40m";
        var rows = new HintLine[HintLine.MaxRows];
        HintLine.Split(HintText.FromGame(missing) + "\n[Trigger] light it", rows, out int count);
        Assert.Equal(
            [
                new HintLine(null, "[TAG] Bob 23m"),
                new HintLine(null, "Anna 40m"),
                new HintLine("Trigger", "light it"),
            ],
            rows[..count]
        );
        Assert.Null(HintText.FromGame(null));
    }

    [Theory]
    [InlineData(null, null, false, "heal Bob\n[Right trigger] hold")]
    [InlineData(
        "carry Bob",
        HintText.CarryBothHands,
        true,
        "carry Bob\n[Grip] with both hands\n[Left trigger] heal Bob"
    )]
    public void OnFriend_NamesTheFreeHandsTrigger(
        string action,
        string how,
        bool left,
        string expected
    ) => Assert.Equal(expected, HintText.OnFriend(action, how, "heal Bob", left));

    [Fact]
    public void AFireNotLit_NeverNamesTheTrigger_AHeldLightDoes()
    {
        Assert.Equal("Fire not lit\nLight the fire first", HintText.FireNotLit);
        Assert.Contains("[Trigger]", HintText.LightFirst, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0f, "Wrong side\nStand in front of them")]
    [InlineData(90f, "Wrong side\nStand in front of them")]
    [InlineData(180f, "Wrong side\nStand behind them")]
    [InlineData(-180f, "Wrong side\nStand behind them")]
    public void WrongSide_SaysWhereToStand(float feedAngle, string expected) =>
        Assert.Equal(expected, HintText.WrongSide(feedAngle));

    [Fact]
    public void NoHowLine_IsLongerThan32Characters()
    {
        var texts = new List<string>
        {
            HintText.SecondHand(true),
            HintText.SecondHand(false),
            HintText.Lift,
            HintText.RaiseHand,
            HintText.ThumbsUp,
        };
        foreach (
            string how in new[]
            {
                HintText.HoldStill,
                HintText.BringHere,
                HintText.HoldFlame,
                HintText.LightFirst,
                HintText.CarryBothHands,
                HintText.TakeHold,
                HintText.GiveHold,
                HintText.GiveTrigger,
                HintText.PushCard,
            }
        )
            texts.Add("title\n" + how);
        foreach (var use in Enum.GetValues<UseGesture>())
        foreach (bool canUse in new[] { true, false })
            texts.Add(
                HintText.Held(
                    new HeldPrompt
                    {
                        Main = "use",
                        Secondary = "reel in",
                        Scroll = "rope length",
                        Drop = "drop",
                        Throw = "throw",
                        DropKey = "D-pad up",
                        Use = use,
                        Route = ItemUse.Trigger(use, triggerEats: false),
                        Hold = true,
                        CanUse = canUse,
                    }
                )
            );
        var rows = new HintLine[HintLine.MaxRows];
        foreach (string text in texts)
        {
            Assert.NotEqual("", HintLine.Split(text, rows, out int count));
            Assert.True(count > 0, text);
            Assert.All(text.Split('\n').Skip(1), l => Assert.True(l.Length <= 32, l));
        }
    }
}
