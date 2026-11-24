namespace PeakXR.Core.Tests;

public class NearCacheTests
{
    static readonly Vector3 Centre = new(1, 2, 3);

    [Fact]
    public void InsidePeriodAndMargin_IsFresh() =>
        Assert.True(NearCache.Fresh(1.1f, 1f, 0.2f, Centre, Centre + new Vector3(0.5f, 0, 0), 2f));

    [Fact]
    public void AtPeriod_IsStale() =>
        Assert.False(NearCache.Fresh(1.5f, 1f, 0.5f, Centre, Centre, 2f));

    [Fact]
    public void BeyondMargin_IsStale() =>
        Assert.False(
            NearCache.Fresh(1.1f, 1f, 0.2f, Centre, Centre + new Vector3(2.01f, 0, 0), 2f)
        );

    [Fact]
    public void OnMargin_IsFresh() =>
        Assert.True(NearCache.Fresh(1.1f, 1f, 0.2f, Vector3.Zero, new Vector3(0, 0, 2f), 2f));
}
