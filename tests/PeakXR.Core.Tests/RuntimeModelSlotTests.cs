namespace PeakXR.Core.Tests;

public class RuntimeModelSlotTests
{
    static readonly Guid AssetA = new("11111111-1111-1111-1111-111111111111");
    static readonly Guid AssetB = new("22222222-2222-2222-2222-222222222222");
    static readonly RuntimeModelKey KeyA = new(1, 3, AssetA);
    static readonly RuntimeModelKey KeyB = new(1, 4, AssetB);

    static RuntimeModelCandidate On(RuntimeModelKey key, float? distance) =>
        new(key, true, distance is { } d ? new Vector3(0f, d, 0f) : null);

    static RuntimeModelCandidate Off(RuntimeModelKey key, float? distance) =>
        On(key, distance) with
        {
            OnHand = false,
        };

    /// <summary>A slot that asked at 10 s under change 1 in session 1.</summary>
    static RuntimeModelSlot AskedSlot()
    {
        var slot = new RuntimeModelSlot();
        Assert.True(slot.Wants(1, 1, 10f));
        slot.Asked(1, 10f);
        return slot;
    }

    static RuntimeModelSlot ShowingA()
    {
        var slot = AskedSlot();
        Assert.True(slot.Arrived(KeyA, 1));
        return slot;
    }

    [Fact]
    public void Pick_EmptyList_IsNone() => Assert.Equal(-1, RuntimeModelSlot.Pick([], KeyA));

    [Fact]
    public void Pick_FirstHasNoPlace_TakesTheSecond() =>
        Assert.Equal(1, RuntimeModelSlot.Pick([On(KeyA, null), On(KeyB, 0.5f)], KeyA));

    [Fact]
    public void Pick_BothHavePlaces_TakesTheNearerInAnyOrder()
    {
        Assert.Equal(1, RuntimeModelSlot.Pick([On(KeyA, 0.5f), On(KeyB, 0.1f)], KeyA));
        Assert.Equal(0, RuntimeModelSlot.Pick([On(KeyB, 0.1f), On(KeyA, 0.5f)], KeyA));
    }

    [Fact]
    public void Pick_ModelNotOnThisHand_IsNeverTaken()
    {
        // The other hand's and a switched-off device's, both nearer, and even when it is the shown one.
        Assert.Equal(1, RuntimeModelSlot.Pick([Off(KeyA, 0f), On(KeyB, 0.5f)], KeyA));
        Assert.Equal(-1, RuntimeModelSlot.Pick([Off(KeyA, 0f)], KeyA));
    }

    [Fact]
    public void Pick_NothingHasAPlace_KeepsTheShownOneWhileOnHand()
    {
        Assert.Equal(1, RuntimeModelSlot.Pick([On(KeyB, null), On(KeyA, null)], KeyA));
        Assert.Equal(-1, RuntimeModelSlot.Pick([On(KeyB, null), Off(KeyA, null)], KeyA));
        Assert.Equal(-1, RuntimeModelSlot.Pick([On(KeyB, null)], KeyA));
        Assert.Equal(-1, RuntimeModelSlot.Pick([On(KeyB, null)], default));
    }

    [Fact]
    public void Pick_SameIdWithAnotherAssetOrSession_IsNotTheShownOne()
    {
        Assert.Equal(-1, RuntimeModelSlot.Pick([On(KeyA with { Asset = AssetB }, null)], KeyA));
        Assert.Equal(-1, RuntimeModelSlot.Pick([On(KeyA with { Session = 2 }, null)], KeyA));
    }

    [Fact]
    public void Wants_NoSession_IsFalse() => Assert.False(new RuntimeModelSlot().Wants(0, 1, 10f));

    [Fact]
    public void Wants_NothingShown_AsksAtOnceThenEachSecond()
    {
        var slot = AskedSlot();
        Assert.False(slot.Wants(1, 1, 10.9f));
        Assert.True(slot.Wants(1, 1, 11f));
        slot.Asked(1, 11f);
        Assert.False(slot.Wants(1, 1, 11.9f));
        Assert.True(slot.Wants(1, 1, 12f));
    }

    [Fact]
    public void Wants_ModelShown_AsksOnlyAfterAChange()
    {
        var slot = ShowingA();
        Assert.False(slot.Wants(1, 1, 100f));
        Assert.True(slot.Wants(1, 2, 100f));
        slot.Asked(2, 100f);
        Assert.False(slot.Wants(1, 2, 200f));
    }

    [Fact]
    public void Wants_ChangeDuringALoad_AsksAgainAfterIt()
    {
        var slot = AskedSlot();
        // The list moves to change 2 while the model asked for under change 1 is on its way.
        Assert.True(slot.Arrived(KeyA, 1));
        Assert.True(slot.Wants(1, 2, 10.1f));
    }

    [Fact]
    public void Arrived_FromAnOldSession_IsDiscarded()
    {
        var slot = AskedSlot();
        Assert.False(slot.Arrived(KeyA, 2));
        Assert.False(slot.Arrived(KeyA, 0));
        Assert.False(slot.Arrived(default, 0));
        Assert.Equal(default, slot.Shown);
    }

    [Fact]
    public void Ended_NewSession_DropsTheShownOneOnce()
    {
        var slot = ShowingA();
        Assert.False(slot.Ended(1));
        Assert.Equal(KeyA, slot.Shown);

        Assert.True(slot.Ended(2));
        Assert.Equal(default, slot.Shown);
        Assert.False(slot.Ended(2));

        // Same id and asset as before, but listed by the new session.
        Assert.True(slot.Wants(2, 2, 10.1f));
        Assert.True(slot.Arrived(KeyA with { Session = 2 }, 2));
        Assert.False(slot.Ended(2));
        Assert.True(slot.Ended(0));
    }

    [Fact]
    public void Gone_WithoutAChange_AsksWithinASecond()
    {
        var slot = ShowingA();
        slot.Gone();
        Assert.Equal(default, slot.Shown);
        Assert.False(slot.Wants(1, 1, 10.5f));
        Assert.True(slot.Wants(1, 1, 11f));
    }

    [Fact]
    public void HandPassesOn_EventBeforeThePathMoves_IsCaughtByTheHolderCheck()
    {
        var slot = ShowingA();
        Assert.True(slot.CheckHolder(19.5f));

        // The event's ask still reads the old holder, so the runtime answers "unchanged" and nothing is called.
        Assert.True(slot.Wants(1, 2, 20f));
        slot.Asked(2, 20f);
        Assert.Equal(KeyA, slot.Shown);
        Assert.False(slot.Wants(1, 2, 20.4f));

        Assert.True(slot.CheckHolder(20.5f));
        slot.Gone();
        Assert.True(slot.Wants(1, 2, 21f));
        slot.Asked(2, 21f);
        Assert.True(slot.Arrived(KeyB, 1));
        Assert.Equal(KeyB, slot.Shown);
    }

    [Fact]
    public void Refuse_Model_StandsUntilAChangeAndAsksEveryFiveSeconds()
    {
        var slot = ShowingA();
        slot.Refuse(KeyA, 1);
        Assert.Equal(default, slot.Shown);
        Assert.Equal(KeyA, slot.Refused);

        Assert.False(slot.Wants(1, 1, 14.9f));
        Assert.True(slot.Wants(1, 1, 15f));
        Assert.Equal(KeyA, slot.Refused);
        slot.Asked(1, 15f);
        Assert.False(slot.Wants(1, 1, 19.9f));

        Assert.True(slot.Wants(1, 2, 19.9f));
        Assert.Equal(default, slot.Refused);
    }

    [Fact]
    public void Refuse_ListItself_StopsAskingUntilAChange()
    {
        var slot = AskedSlot();
        slot.Refuse(default, 1);
        Assert.False(slot.Wants(1, 1, 1000f));
        Assert.True(slot.Wants(1, 2, 1000f));
    }

    [Fact]
    public void Refuse_NewSession_ClearsIt()
    {
        var slot = AskedSlot();
        slot.Refuse(KeyA, 1);
        Assert.True(slot.Wants(2, 1, 11f));
        Assert.Equal(default, slot.Refused);

        slot.Asked(1, 11f);
        slot.Refuse(default, 1);
        Assert.False(slot.Wants(2, 1, 1000f));
        Assert.True(slot.Wants(3, 1, 1000f));
    }

    [Fact]
    public void Refuse_AnswerFromBeforeAChange_DoesNotOutliveIt()
    {
        var slot = AskedSlot();
        // The list moved to change 2 during the load that failed under change 1.
        slot.Refuse(default, 1);
        Assert.True(slot.Wants(1, 2, 10.1f));
    }

    [Fact]
    public void CheckHolder_OnceASecondWhileShown()
    {
        var slot = AskedSlot();
        Assert.False(slot.CheckHolder(10f));

        Assert.True(slot.Arrived(KeyA, 1));
        Assert.True(slot.CheckHolder(10.1f));
        Assert.False(slot.CheckHolder(11f));
        Assert.True(slot.CheckHolder(11.2f));
        // Back at a menu after a minute of play: checked before it is drawn.
        Assert.True(slot.CheckHolder(71f));

        slot.Gone();
        Assert.False(slot.CheckHolder(100f));
    }
}
