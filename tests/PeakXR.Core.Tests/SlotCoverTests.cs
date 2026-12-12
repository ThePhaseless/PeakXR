namespace PeakXR.Core.Tests;

public class SlotCoverTests
{
    // A belt cell below and ahead of the eye, about 0.58 m away.
    static readonly Vector3 Eye = Vector3.Zero;
    static readonly Vector3 Cell = new(0f, -0.5f, 0.3f);
    const float CellRadius = 0.05f;
    const float DepthMargin = 0.07f;

    static float Visible(params Capsule[] occluders) =>
        SlotCover.Visible(Eye, Cell, CellRadius, DepthMargin, occluders, occluders.Length);

    /// <summary>A 10 cm capsule across the eye-to-cell line (along x, which is perpendicular to it), centred at
    /// <paramref name="along"/> of the way to the cell and moved <paramref name="sideways"/> metres along x.</summary>
    static Capsule Across(float along, float sideways = 0f, float radius = 0.04f)
    {
        var centre = Vector3.Lerp(Eye, Cell, along) + new Vector3(sideways, 0f, 0f);
        return new Capsule(
            centre - new Vector3(0.05f, 0f, 0f),
            centre + new Vector3(0.05f, 0f, 0f),
            radius
        );
    }

    [Fact]
    public void NoOccludersDrawsTheCell() => Assert.Equal(1f, Visible());

    [Fact]
    public void ACapsuleOnTheLineCoversTheCell() => Assert.Equal(0f, Visible(Across(0.45f)));

    [Fact]
    public void ACapsuleWellToTheSideLeavesTheCellDrawn() =>
        Assert.Equal(1f, Visible(Across(0.45f, 0.3f)));

    [Fact]
    public void ACapsuleBeyondTheCellLeavesItDrawn() => Assert.Equal(1f, Visible(Across(1.2f)));

    [Fact]
    public void AHandReachingIntoTheSlotLeavesItDrawn()
    {
        // Centred 3 cm short of the cell along the line: inside the depth margin.
        float back = 0.03f / Cell.Length();
        Assert.Equal(1f, Visible(Across(1f - back)));
    }

    [Fact]
    public void ASphereOnTheLineCoversTheCell()
    {
        var centre = Vector3.Lerp(Eye, Cell, 0.45f);
        Assert.Equal(0f, Visible(new Capsule(centre, centre, 0.04f)));
    }

    [Fact]
    public void SlidingOntoTheLineFadesSmoothly()
    {
        float last = 1f;
        bool between = false;
        for (int mm = 300; mm >= 0; mm--)
        {
            float v = Visible(Across(0.45f, mm * 0.001f));
            Assert.True(v <= last, $"visibility rose from {last} to {v} at {mm} mm off the line");
            between |= v > 0f && v < 1f;
            last = v;
        }
        Assert.True(between, "no offset gave a partial fade");
        Assert.Equal(0f, last);
    }

    [Fact]
    public void ParallaxWidensANearOccluder()
    {
        // A sphere 15 cm from the eye that misses the cell for the centre eye, but by less than half an IPD's
        // parallax at that depth: one eye still sees it over the cell.
        const float radius = 0.04f;
        float dc = Cell.Length();
        var u = Cell / dc;
        const float t = 0.15f;
        float k = dc / t;
        float touch = CellRadius + radius * k;
        float miss = touch + 0.9f * SlotCover.HalfEyeSpan * (k - 1f); // projected to the cell plane
        var centre = Eye + t * u + new Vector3(miss / k, 0f, 0f);
        Assert.True(Visible(new Capsule(centre, centre, radius)) < 1f);
    }

    [Fact]
    public void TheLeastVisibilityOverTheOccludersWins()
    {
        var miss = Across(0.45f, 0.3f);
        var cover = Across(0.45f);
        Assert.Equal(0f, Visible(miss, cover));
        Assert.Equal(0f, Visible(cover, miss));

        // A partial fade wins over a miss.
        var partial = Across(0.45f, PartialOffset());
        float alone = Visible(partial);
        Assert.InRange(alone, 0.01f, 0.99f);
        Assert.Equal(alone, Visible(miss, partial));
    }

    [Fact]
    public void OnlyTheFirstCountOccludersCount()
    {
        var occluders = new[] { Across(0.45f, 0.3f), Across(0.45f) };
        Assert.Equal(1f, SlotCover.Visible(Eye, Cell, CellRadius, DepthMargin, occluders, 1));
    }

    /// <summary>A sideways offset that gives a partial fade, found by scanning like a slider would.</summary>
    static float PartialOffset()
    {
        for (int mm = 300; mm >= 0; mm--)
        {
            float v = Visible(Across(0.45f, mm * 0.001f));
            if (v > 0.01f && v < 0.99f)
                return mm * 0.001f;
        }
        return 0f;
    }

    static int CoveredBy(params Capsule[] occluders)
    {
        SlotCover.Visible(
            Eye,
            Cell,
            CellRadius,
            DepthMargin,
            occluders,
            occluders.Length,
            out int by
        );
        return by;
    }

    [Fact]
    public void CoverNamesTheOccluderThatHidesMost() =>
        Assert.Equal(2, CoveredBy(Across(0.45f, 0.3f), Across(0.45f, 0.125f), Across(0.45f)));

    [Fact]
    public void ADrawnCellIsCoveredByNothing()
    {
        Assert.Equal(-1, CoveredBy());
        Assert.Equal(-1, CoveredBy(Across(0.45f, 0.3f)));
    }
}
