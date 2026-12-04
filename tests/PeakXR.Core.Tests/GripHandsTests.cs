namespace PeakXR.Core.Tests;

public class GripHandsTests
{
    static readonly GripHand[] Hands = [GripHand.Right, GripHand.Left, GripHand.Both];
    static readonly bool[] Bools = [false, true];

    static readonly GripSide Either = new(GripHand.Both, true, false);

    // Today's rule (ItemHoldInfo.HoldLocal): a point is reflected iff the hold is left-primary, never withheld.
    static void AssertToday(GripSide side, bool takerLeft, bool primaryLeft, string what)
    {
        var take = GripHands.Resolve(side, takerLeft);
        Assert.True(
            take == (primaryLeft ? GripTake.Mirrored : GripTake.AsAuthored),
            $"{what}, primaryLeft {primaryLeft}: {take}"
        );
    }

    static void AssertSide(GripSide want, GripSide got, string what)
    {
        Assert.True(
            want.Hand == got.Hand && want.Mirrors == got.Mirrors && want.Exclusive == got.Exclusive,
            $"{what}: {got.Hand} mirrors {got.Mirrors} exclusive {got.Exclusive}"
        );
    }

    [Theory]
    [InlineData(GripHand.Right, false, true)]
    [InlineData(GripHand.Right, true, false)]
    [InlineData(GripHand.Left, false, false)]
    [InlineData(GripHand.Left, true, true)]
    [InlineData(GripHand.Both, false, true)]
    [InlineData(GripHand.Both, true, true)]
    public void Allows_NamesTheHandsAPointServes(GripHand hand, bool leftHand, bool allowed) =>
        Assert.Equal(allowed, GripHands.Allows(hand, leftHand));

    [Theory]
    // Mirrors: authored for Hand (Both counts as Right), reflected for the other.
    [InlineData(GripHand.Right, true, false, GripTake.AsAuthored)]
    [InlineData(GripHand.Right, true, true, GripTake.Mirrored)]
    [InlineData(GripHand.Left, true, false, GripTake.Mirrored)]
    [InlineData(GripHand.Left, true, true, GripTake.AsAuthored)]
    [InlineData(GripHand.Both, true, false, GripTake.AsAuthored)]
    [InlineData(GripHand.Both, true, true, GripTake.Mirrored)]
    // No mirror: as authored for each allowed hand, None for the other.
    [InlineData(GripHand.Right, false, false, GripTake.AsAuthored)]
    [InlineData(GripHand.Right, false, true, GripTake.None)]
    [InlineData(GripHand.Left, false, false, GripTake.None)]
    [InlineData(GripHand.Left, false, true, GripTake.AsAuthored)]
    [InlineData(GripHand.Both, false, false, GripTake.AsAuthored)]
    [InlineData(GripHand.Both, false, true, GripTake.AsAuthored)]
    public void Resolve_EveryHandMirrorAndTaker(
        GripHand hand,
        bool mirrors,
        bool takerLeft,
        GripTake want
    )
    {
        Assert.Equal(want, GripHands.Resolve(new GripSide(hand, mirrors, false), takerLeft));
        Assert.Equal(want, GripHands.Resolve(new GripSide(hand, mirrors, true), takerLeft));
    }

    [Fact]
    public void Resolve_NoneOnlyFromNoMirrorPoints_AndExclusiveNeverChangesIt()
    {
        foreach (var hand in Hands)
        foreach (var mirrors in Bools)
        foreach (var takerLeft in Bools)
        {
            var take = GripHands.Resolve(new GripSide(hand, mirrors, false), takerLeft);
            Assert.Equal(take, GripHands.Resolve(new GripSide(hand, mirrors, true), takerLeft));
            if (mirrors)
                Assert.NotEqual(GripTake.None, take);
            Assert.Equal(take == GripTake.None, !GripHands.Allows(hand, takerLeft) && !mirrors);
        }
    }

    [Fact]
    public void NamedSides_AreTheDefaultTags()
    {
        AssertSide(new GripSide(GripHand.Right, true, false), GripHands.Main, "Main");
        AssertSide(new GripSide(GripHand.Left, true, false), GripHands.Second, "Second");
        AssertSide(new GripSide(GripHand.Both, false, false), GripHands.Strap, "Strap");
        foreach (var kind in Enum.GetValues<SecondGripKind>())
            AssertSide(GripHands.Second, GripHands.SecondSide(kind), kind.ToString());
    }

    [Fact]
    public void Strap_IsOneFistForEitherHand_AsAuthored()
    {
        Assert.Equal(GripTake.AsAuthored, GripHands.Resolve(GripHands.Strap, takerLeft: false));
        Assert.Equal(GripTake.AsAuthored, GripHands.Resolve(GripHands.Strap, takerLeft: true));
    }

    [Fact]
    public void TableEntries_CarryTheirTags_NoneExclusive()
    {
        foreach (var name in GripMove.Items)
        {
            Assert.True(GripMove.TryGet(name, out var move));
            // The Passport's edge is a side edge, off the mirror plane: right, mirrored onto the left edge (#286).
            AssertSide(move.Moves && name != "Passport" ? Either : GripHands.Main, move.Side, name);
        }
        foreach (var name in GripAlong.Items)
        {
            Assert.True(GripAlong.TryGet(name, out var line));
            AssertSide(GripHands.Main, line.Side, name);
        }
        foreach (var name in ForeGrip.Items)
        {
            Assert.True(ForeGrip.TryGet(name, out var fore));
            AssertSide(GripHands.Second, fore.Side, name);
        }
    }

    [Fact]
    public void DefaultTags_ReproduceReflectIffPrimaryLeft_InBothRoles()
    {
        foreach (var primaryLeft in Bools)
        {
            // Main role: the taker is the holding hand; second role: the free hand.
            AssertToday(GripHands.Main, primaryLeft, primaryLeft, "Main");
            AssertToday(GripHands.Second, !primaryLeft, primaryLeft, "Second");
            foreach (var name in GripMove.Items)
            {
                Assert.True(GripMove.TryGet(name, out var move));
                AssertToday(move.Side, primaryLeft, primaryLeft, name + " main");
                AssertToday(
                    GripHands.SecondSide(move.Second),
                    !primaryLeft,
                    primaryLeft,
                    name + " second"
                );
            }
            foreach (var name in GripAlong.Items)
            {
                Assert.True(GripAlong.TryGet(name, out var line));
                AssertToday(line.Side, primaryLeft, primaryLeft, name);
            }
            foreach (var name in ForeGrip.Items)
            {
                Assert.True(ForeGrip.TryGet(name, out var fore));
                AssertToday(fore.Side, !primaryLeft, primaryLeft, name);
            }
        }
    }

    [Fact]
    public void EveryMainSide_ResolvesForBothHands()
    {
        var mains = new System.Collections.Generic.List<(string, GripSide)>
        {
            ("Main", GripHands.Main),
        };
        foreach (var name in GripMove.Items)
        {
            Assert.True(GripMove.TryGet(name, out var move));
            mains.Add((name, move.Side));
        }
        foreach (var name in GripAlong.Items)
        {
            Assert.True(GripAlong.TryGet(name, out var line));
            mains.Add((name, line.Side));
        }
        foreach (var (name, side) in mains)
        foreach (var left in Bools)
            Assert.True(GripHands.Resolve(side, left) != GripTake.None, $"{name}, left {left}");
    }

    [Fact]
    public void BothMirrorsMoves_LieOnTheOriginPlane()
    {
        int seen = 0;
        foreach (var name in GripMove.Items)
        {
            Assert.True(GripMove.TryGet(name, out var move));
            if (move.Side.Hand != GripHand.Both || !move.Side.Mirrors)
                continue;
            seen++;
            // The Origin plane (normal +x, offset 0) these items take (item-left-meshes.csv): its own reflection.
            Assert.True(move.Fist.X == 0f, $"{name}: fist x {move.Fist.X}");
        }
        Assert.Equal(2, seen);
    }

    [Fact]
    public void RetaggedEntry_RightNoMirror_IsWithheldFromTheLeftHand()
    {
        Assert.True(GripMove.TryGet("BalloonBunch", out var knot));
        var right = new GripMoveEntry(
            knot.Moves,
            knot.Fist,
            knot.Tube,
            knot.EitherSign,
            knot.Forearm,
            knot.Second,
            new GripSide(GripHand.Right, false, false)
        );
        Assert.Equal(GripTake.None, GripHands.Resolve(right.Side, takerLeft: true));
        Assert.Equal(GripTake.AsAuthored, GripHands.Resolve(right.Side, takerLeft: false));
    }
}
