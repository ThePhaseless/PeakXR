namespace PeakXR.Core.Tests;

public class LeftPlaneCacheTests
{
    static readonly (int, int, int) Grip = (1, 2, 3);

    [Fact]
    public void ThePlaneIsDecidedAtTheDefaultDrawnSize() =>
        // A fixed size every player knows, peers included: Interaction.HeldItemScale's default, not anyone's setting.
        Assert.Equal(0.75f, LeftPlaneCache.DecideScale);

    [Fact]
    public void TheFirstChoiceStandsForEveryLaterAsk()
    {
        var cache = new LeftPlaneCache();
        Assert.False(cache.TryGet(7, Grip, false, out _, out _));
        cache.Remember(7, Grip, false, LeftPlane.Origin, false);
        // A later choice for the same item and grip pose (another drawn size) does not replace it.
        cache.Remember(7, Grip, false, LeftPlane.CentreZ, true);
        Assert.True(cache.TryGet(7, Grip, false, out var plane, out bool planesOut));
        Assert.Equal(LeftPlane.Origin, plane);
        Assert.False(planesOut);
    }

    [Fact]
    public void ItemGripPoseAndMoveAreToldApart()
    {
        var cache = new LeftPlaneCache();
        cache.Remember(7, Grip, false, LeftPlane.Origin, false);
        Assert.False(cache.TryGet(8, Grip, false, out _, out _));
        Assert.False(cache.TryGet(7, (1, 2, 4), false, out _, out _));
        Assert.False(cache.TryGet(7, Grip, true, out _, out _));
    }

    [Fact]
    public void ForgetDropsOneItemOnly()
    {
        var cache = new LeftPlaneCache();
        cache.Remember(7, Grip, false, LeftPlane.Origin, false);
        cache.Remember(7, (0, 0, 0), true, LeftPlane.CentreX, false);
        cache.Remember(8, Grip, false, LeftPlane.CentreZ, false);
        cache.Forget(7);
        Assert.False(cache.TryGet(7, Grip, false, out _, out _));
        Assert.False(cache.TryGet(7, (0, 0, 0), true, out _, out _));
        Assert.True(cache.TryGet(8, Grip, false, out _, out _));
    }

    [Fact]
    public void PastItsCapacityItStartsOver()
    {
        var cache = new LeftPlaneCache();
        for (int i = 0; i <= LeftPlaneCache.Capacity; i++)
            cache.Remember(i, Grip, false, LeftPlane.Origin, false);
        Assert.True(cache.Count <= LeftPlaneCache.Capacity);
        Assert.True(cache.TryGet(LeftPlaneCache.Capacity, Grip, false, out _, out _));
    }
}
