namespace PeakXR.Core.Tests;

public class SlotCellTests
{
    // The game cell's outline colour, UI_InventoryItem/Outline (0.874, 0.857, 0.762).
    static readonly System.Numerics.Vector3 CreamColor = new(0.874f, 0.857f, 0.762f);
    static readonly float Cream = Contrast.Luminance(CreamColor);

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

    /// <summary>White means the item is out, grey that a hand is about to act (#445): the two must be told apart on every
    /// ground.</summary>
    [Theory]
    [InlineData(0.85f, 3.83f)]
    [InlineData(0.3f, 3.44f)]
    [InlineData(0.03f, 3.25f)]
    public void WhiteCell_StandsOutFromTheGreyOne(float ground, float expected)
    {
        float ratio = SlotCell.FillContrast(CreamColor, ground);
        Assert.True(ratio >= Contrast.MinPart, $"white on grey {ratio:0.00}:1");
        Assert.InRange(ratio, expected - 0.02f, expected + 0.02f);
    }

    [Fact]
    public void Frame_ReadsOnTheGreyCell()
    {
        float ratio = Contrast.Ratio(CreamColor, CreamColor * SlotCell.GreyShade);
        Assert.True(ratio >= Contrast.MinPart, $"frame on grey {ratio:0.00}:1");
    }

    [Fact]
    public void Backing_IsAtLeastTheGamesShadow() => Assert.True(SlotCell.BackingAlpha >= 0.345f);

    // One texel of the generated 512 px cell textures.
    const float T = 1f / 512;

    // The corner's 45-degree point on a rounded square's contour.
    static float Corner(float inset, float radius) => inset + radius * (1f - 1f / MathF.Sqrt(2f));

    // UI_Blur_Outlne px as a share of the 70-unit cell (sliced at ppu multiplier 7.91).
    static float SpritePx(float px) => px / 7.91f / 70f;

    [Fact]
    public void RoundedSquare_IsASignedDistance()
    {
        Assert.Equal(-(0.5f - 0.1f), SlotCell.RoundedSquare(0.5f, 0.5f, 0.1f, 0.2f), 5);
        Assert.Equal(0f, SlotCell.RoundedSquare(0.5f, 0.1f, 0.1f, 0.2f), 5);
        float c = Corner(0.1f, 0.2f);
        Assert.Equal(0f, SlotCell.RoundedSquare(c, c, 0.1f, 0.2f), 5);
        Assert.True(SlotCell.RoundedSquare(0.5f, 0.1f - 0.01f, 0.1f, 0.2f) > 0f);
        Assert.True(SlotCell.RoundedSquare(0f, 0f, 0.1f, 0.2f) > 0f);
    }

    [Fact]
    public void Edge_RampsOverOneTexel()
    {
        Assert.Equal(0.5f, SlotCell.Edge(0f, T), 5);
        Assert.Equal(1f, SlotCell.Edge(-T, T), 5);
        Assert.Equal(0f, SlotCell.Edge(T, T), 5);
    }

    [Fact]
    public void Frame_IsTheGameOutlinesBand()
    {
        float cs = Corner(SlotCell.StrokeInset, SlotCell.StrokeRadius);
        Assert.Equal(1f, SlotCell.FrameTexel(0.5f, SlotCell.StrokeInset, T), 5);
        Assert.Equal(1f, SlotCell.FrameTexel(cs, cs, T), 5);
        Assert.Equal(0f, SlotCell.FrameTexel(0.5f, 0.5f, T), 5);
        Assert.Equal(0f, SlotCell.FrameTexel(0.5f, 0.001f, T), 5);
        // The sprite's measured half-max contours, 11 and 29 px from its edge.
        Assert.InRange(SlotCell.FrameTexel(0.5f, SpritePx(11f), T), 0.4f, 0.6f);
        Assert.InRange(SlotCell.FrameTexel(0.5f, SpritePx(29f), T), 0.4f, 0.6f);
    }

    [Fact]
    public void FrameAndBacking_OuterEdge_RampsOverOneTexel()
    {
        float y0 = SlotCell.StrokeInset - SlotCell.StrokeHalf;
        Assert.True(SlotCell.FrameTexel(0.5f, y0 - T, T) <= 0.01f);
        Assert.True(SlotCell.FrameTexel(0.5f, y0 + T, T) >= 0.99f);
        Assert.True(SlotCell.BackingTexel(0.5f, y0 - T, T) <= 0.01f);
        Assert.True(SlotCell.BackingTexel(0.5f, y0 + T, T) >= 0.99f);
    }

    [Fact]
    public void Fill_IsTheGameFillsRoundedSquare()
    {
        float c = Corner(SlotCell.FillInset, SlotCell.FillRadius);
        float d = SlotCell.RoundedSquare(c, c, SlotCell.FillInset, SlotCell.FillRadius);
        Assert.Equal(0f, d, 5);
        Assert.InRange(SlotCell.Edge(d, T), 0.4f, 0.6f);
    }

    [Fact]
    public void Fill_IsTheFillUnitedWithTheStroke()
    {
        Assert.Equal(1f, SlotCell.FillTexel(0.5f, 0.5f, T), 5);
        Assert.Equal(1f, SlotCell.FillTexel(0.5f, SlotCell.FillInset + 2f * T, T), 5);
        // The corner is round.
        Assert.Equal(0f, SlotCell.FillTexel(0.01f, 0.01f, T), 5);
        for (int i = 0; i <= 32; i++)
        for (int j = 0; j <= 32; j++)
            Assert.True(
                SlotCell.FillTexel(i / 32f, j / 32f, T) >= SlotCell.FrameTexel(i / 32f, j / 32f, T),
                $"fill under frame at ({i}, {j})/32"
            );
        // The selected tile's silhouette is the stroke's outer contour.
        Assert.InRange(
            SlotCell.FillTexel(0.5f, SlotCell.StrokeInset - SlotCell.StrokeHalf, T),
            0.49f,
            0.51f
        );
    }

    [Fact]
    public void Backing_LiesUnderTheWholeStroke()
    {
        float cs = Corner(SlotCell.StrokeInset, SlotCell.StrokeRadius);
        Assert.Equal(1f, SlotCell.BackingTexel(0.5f, SlotCell.StrokeInset, T), 5);
        Assert.Equal(1f, SlotCell.BackingTexel(cs, cs, T), 5);
        Assert.Equal(0f, SlotCell.BackingTexel(0.005f, 0.005f, T), 5);
    }

    [Fact]
    public void Reach_IsWhereTheLastLayerEnds()
    {
        float reach = SlotCell.Reach(T);
        var layers = new System.Func<float, float, float, float>[]
        {
            SlotCell.FrameTexel,
            SlotCell.FillTexel,
            SlotCell.BackingTexel,
        };
        // Every layer is clear past the reach at every angle; the backing still shows just inside it on a diagonal.
        for (int a = 0; a < 360; a += 3)
        {
            float dx = MathF.Cos(a * MathF.PI / 180f),
                dy = MathF.Sin(a * MathF.PI / 180f);
            foreach (var layer in layers)
                Assert.Equal(
                    0f,
                    layer(0.5f + dx * (reach + 1e-4f), 0.5f + dy * (reach + 1e-4f), T),
                    4
                );
        }
        float d = (reach - T) / MathF.Sqrt(2f);
        Assert.True(SlotCell.BackingTexel(0.5f + d, 0.5f + d, T) > 0f);
    }

    [Fact]
    public void FitSide_PutsTheReachOnTheHole()
    {
        float side = SlotCell.FitSide(0.27f, T);
        Assert.Equal(0.27f, SlotCell.Reach(T) * side, 5);
    }

    /// <summary>The belt (SlotGhosts): cells 0.65 of the catch diameter, icons 0.5, a uses ring 0.9 across. The cell's
    /// corners reach past the ring's hole into the band, and a cell shrunk into the hole would be smaller than the icon,
    /// so a ring cell draws a disc instead.</summary>
    [Fact]
    public void BeltCell_DoesNotFitTheUsesHole_AndShrunkWouldUndercutTheIcon()
    {
        float hole = UsesRing.Hole(0.9f);
        float fit = SlotCell.FitSide(hole, T);
        Assert.True(0.65f > fit, $"cell 0.65 fits a {fit:0.000} side");
        Assert.True(fit < 0.5f, $"fitted side {fit:0.000} not under the icon's 0.5");
    }

    [Fact]
    public void Disc_IsRoundAndEndsAtItsReach()
    {
        float reach = SlotCell.DiscReach(T);
        Assert.Equal(1f, SlotCell.DiscTexel(0.5f, 0.5f, T), 5);
        for (int a = 0; a < 360; a += 3)
        {
            float dx = MathF.Cos(a * MathF.PI / 180f),
                dy = MathF.Sin(a * MathF.PI / 180f);
            Assert.Equal(
                0f,
                SlotCell.DiscTexel(0.5f + dx * (reach + 1e-4f), 0.5f + dy * (reach + 1e-4f), T),
                4
            );
            Assert.True(
                SlotCell.DiscTexel(0.5f + dx * (reach - T), 0.5f + dy * (reach - T), T) > 0f
            );
            // Round: the half-max contour sits at the same radius at every angle.
            float r = 0.5f - T;
            Assert.InRange(SlotCell.DiscTexel(0.5f + dx * r, 0.5f + dy * r, T), 0.49f, 0.51f);
        }
    }

    [Fact]
    public void DiscEdge_IsABandInsideTheDiscsRim()
    {
        const float half = 0.02f;
        float rim = 0.5f - T;
        Assert.Equal(0f, SlotCell.DiscEdgeTexel(0.5f, 0.5f, T, half), 5);
        Assert.Equal(1f, SlotCell.DiscEdgeTexel(0.5f + rim - half, 0.5f, T, half), 5);
        Assert.InRange(SlotCell.DiscEdgeTexel(0.5f + rim, 0.5f, T, half), 0.49f, 0.51f);
        Assert.InRange(SlotCell.DiscEdgeTexel(0.5f + rim - 2f * half, 0.5f, T, half), 0.49f, 0.51f);
        float d = (SlotCell.DiscReach(T) + 1e-4f) / MathF.Sqrt(2f);
        Assert.Equal(0f, SlotCell.DiscEdgeTexel(0.5f + d, 0.5f + d, T, half), 4);
    }

    [Fact]
    public void FitDiscSide_PutsTheDiscsReachOnTheRadius() =>
        Assert.Equal(0.27f, SlotCell.DiscReach(T) * SlotCell.FitDiscSide(0.27f, T), 5);

    /// <summary>A ring cell's disc, fitted 0.01 of the catch diameter inside the hole, still spans the icon's width,
    /// so the selected tile shows round the icon as the square tile did.</summary>
    [Fact]
    public void BeltDisc_FitsTheHoleWithAGap_AndSpansTheIcon()
    {
        float side = SlotCell.FitDiscSide(UsesRing.Hole(0.9f) - 0.01f, T);
        Assert.True(SlotCell.DiscReach(T) * side <= UsesRing.Hole(0.9f) - 0.01f + 1e-6f);
        Assert.True(side >= 0.5f, $"disc {side:0.000} narrower than the icon's 0.5");
    }

    /// <summary>SlotGhosts.MakeCell evaluates one quadrant and mirrors it.</summary>
    [Fact]
    public void Layers_AreSymmetricAboutBothCentreLines()
    {
        const int n = 512;
        for (int y = 0; y < n / 2; y += 7)
        for (int x = 0; x < n / 2; x += 7)
        {
            float u = (x + 0.5f) / n,
                v = (y + 0.5f) / n,
                mu = (n - 1 - x + 0.5f) / n,
                mv = (n - 1 - y + 0.5f) / n;
            foreach (
                var texel in new System.Func<float, float, float, float>[]
                {
                    SlotCell.FrameTexel,
                    SlotCell.FillTexel,
                    SlotCell.BackingTexel,
                }
            )
            {
                float a = texel(u, v, T);
                Assert.Equal(a, texel(mu, v, T), 4);
                Assert.Equal(a, texel(u, mv, T), 4);
                Assert.Equal(a, texel(mu, mv, T), 4);
            }
        }
    }

    [Fact]
    public void Grow_AtRest_IsOne() => Assert.Equal(1f, SlotCell.Grow(false, false, false));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Grow_Hovered_IsHoverScale(bool ringed) =>
        Assert.Equal(SlotCell.HoverScale, SlotCell.Grow(true, false, ringed));

    [Fact]
    public void Grow_Selected_IsTheGamesSelectedScale() =>
        Assert.Equal(SlotCell.SelectedScale, SlotCell.Grow(false, true, false));

    /// <summary>A uses ring already frames its slot, and its disc must stay inside the hole.</summary>
    [Fact]
    public void Grow_SelectedRinged_DoesNotGrow() =>
        Assert.Equal(1f, SlotCell.Grow(false, true, true));

    [Fact]
    public void Grow_HoveredAndSelected_TakesTheLargerNotTheProduct()
    {
        Assert.Equal(SlotCell.SelectedScale, SlotCell.Grow(true, true, false));
        Assert.Equal(SlotCell.HoverScale, SlotCell.Grow(true, true, true));
    }

    // How far a slot's drawing reaches from its centre at rest, in catch diameters: a uses ring's outer edge, or the
    // cell's backing corner.
    static float Outer(bool ringed) =>
        ringed ? SlotCell.UsesSize / 2f : SlotCell.Reach(T) * SlotCell.RingSize;

    /// <summary>Neighbour centres sit at least one catch diameter apart (BodySlots spacing at least 2R). With one slot
    /// hovered and one selected at most, any two neighbours' grown drawings still leave a gap.</summary>
    [Fact]
    public void NeighboursKeepAGap()
    {
        float worst = 0f;
        foreach (bool ringA in new[] { false, true })
        foreach (bool ringB in new[] { false, true })
        foreach (int hovered in new[] { -1, 0, 1 })
        foreach (int selected in new[] { -1, 0, 1 })
        {
            float a = Outer(ringA) * SlotCell.Grow(hovered == 0, selected == 0, ringA);
            float b = Outer(ringB) * SlotCell.Grow(hovered == 1, selected == 1, ringB);
            worst = MathF.Max(worst, a + b);
            Assert.True(
                a + b <= 1f,
                $"ringed {ringA}/{ringB}, hovered {hovered}, selected {selected}: {a:0.0000} + {b:0.0000}"
            );
        }
        // The plan's worst case: a selected cell (0.475) beside a hovered ringed slot (0.5175).
        Assert.InRange(worst, 0.99f, 0.995f);
    }
}
