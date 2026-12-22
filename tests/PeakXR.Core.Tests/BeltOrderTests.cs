using System.Linq;

namespace PeakXR.Core.Tests;

public class BeltOrderTests
{
    static byte[] Slots(BeltOrder o) => new[] { o[0], o[1], o[2] };

    [Fact]
    public void Starts_InTheGamesOrder()
    {
        var o = new BeltOrder();
        Assert.True(o.IsGames);
        Assert.Equal(new byte[] { 0, 1, 2 }, Slots(o));
    }

    [Fact]
    public void AnySwaps_KeepAPermutation()
    {
        var o = new BeltOrder();
        var random = new Random(444);
        for (int n = 0; n < 200; n++)
        {
            o.Swap(random.Next(3), random.Next(3));
            Assert.Equal(new byte[] { 0, 1, 2 }, Slots(o).OrderBy(s => s));
            Assert.Equal(Slots(o).SequenceEqual(new byte[] { 0, 1, 2 }), o.IsGames);
        }
    }

    [Fact]
    public void Swap_ExchangesTwoPositions_AndTwiceUndoesIt()
    {
        var o = new BeltOrder();
        o.Swap(0, 2);
        Assert.Equal(new byte[] { 2, 1, 0 }, Slots(o));
        Assert.False(o.IsGames);
        o.Swap(0, 2);
        Assert.True(o.IsGames);
    }

    [Fact]
    public void Swap_WithItself_ChangesNothing()
    {
        var o = new BeltOrder();
        o.Swap(0, 1);
        o.Swap(1, 1);
        Assert.Equal(new byte[] { 1, 0, 2 }, Slots(o));
    }

    [Fact]
    public void Reset_IsTheGamesOrder()
    {
        var o = new BeltOrder();
        o.Swap(0, 1);
        o.Swap(1, 2);
        o.Reset();
        Assert.True(o.IsGames);
    }

    /// <summary>The game's own arithmetic (CharacterItems.cs:738-742 and :753-757), three item slots.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(250)]
    public void Step_InTheGamesOrder_IsTheGames(byte last)
    {
        int next = last + 1 > 3 ? 0 : last + 1;
        int previous = last == 250 ? -1 : last - 1;
        if (previous < 0)
            previous = 3;
        var o = new BeltOrder();
        Assert.Equal(next, o.Step(last, 1));
        Assert.Equal(previous, o.Step(last, -1));
    }

    [Fact]
    public void Step_AfterASwap_WalksThePositionsThenThePack()
    {
        var o = new BeltOrder();
        o.Swap(0, 2);
        o.Swap(1, 2);
        // Positions left to right show 2, 0, 1.
        byte[] ring = { 2, 0, 1, 3 };
        for (int i = 0; i < ring.Length; i++)
        {
            Assert.Equal(ring[(i + 1) % 4], o.Step(ring[i], 1));
            Assert.Equal(ring[(i + 3) % 4], o.Step(ring[i], -1));
        }
        Assert.Equal(2, o.Step(250, 1));
        Assert.Equal(3, o.Step(250, -1));
    }
}
