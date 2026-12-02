namespace PeakXR.Core.Tests;

public class SlotCellTests
{
    // The game cell's outline colour, UI_InventoryItem/Outline (0.874, 0.857, 0.762).
    static readonly float Cream = Contrast.Luminance(new(0.874f, 0.857f, 0.762f));

    static float MasterRing(float ground) => SlotCell.OldRingContrast(ground);

    [Fact]
    public void OldRing_IsMastersRestingRing()
    {
        // Hand-worked from SlotRing at rest: white stroke 0.3 over sand, dark band 0.24.
        Assert.InRange(SlotCell.OldRingContrast(0.85f), 1.3f, 1.4f);
    }

    [Theory]
    [InlineData(0.85f)] // bright beach sand, snow
    [InlineData(0.3f)] // the patterned sleeve's light pattern, mid rock
    [InlineData(0.03f)] // the sleeve's dark brown, shadow
    public void RestingCell_ReadsAtLeastAsWellAsMastersRing(float ground)
    {
        float cell = SlotCell.StrokeContrast(
            Cream,
            SlotCell.RestAlpha,
            SlotCell.BackingAlpha,
            ground
        );
        Assert.True(
            cell >= MasterRing(ground),
            $"cell {cell:0.00}:1, master ring {MasterRing(ground):0.00}:1"
        );
    }

    [Fact]
    public void Hover_StandsOutFromRest()
    {
        float rest = SlotCell.StrokeContrast(
            Cream,
            SlotCell.RestAlpha,
            SlotCell.BackingAlpha,
            0.85f
        );
        float hover = SlotCell.StrokeContrast(Cream, 1f, SlotCell.BackingAlpha, 0.85f);
        Assert.True(hover > rest * 1.05f, $"hover {hover:0.00}, rest {rest:0.00}");
    }

    [Fact]
    public void Backing_IsAtLeastTheGamesShadow() => Assert.True(SlotCell.BackingAlpha >= 0.345f);

    [Fact]
    public void BackingMask_IsTheGamesRoundedSquare()
    {
        Assert.Equal(1f, SlotCell.BackingTexel(0.5f, 0.5f), 2);
        Assert.Equal(1f, SlotCell.BackingTexel(0.5f, 0.02f), 2);
        // The corner is cut round (radius 24.43 of a 60 px side).
        Assert.True(SlotCell.BackingTexel(0.02f, 0.02f) < 0.01f);
        Assert.Equal(0f, SlotCell.BackingTexel(0.5f, -0.01f), 2);
    }
}
