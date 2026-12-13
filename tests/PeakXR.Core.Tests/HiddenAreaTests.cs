namespace PeakXR.Core.Tests;

public class HiddenAreaTests
{
    // An off-centre eye: 1.2 tan to the left, 1.0 to the right, 1.1 down, 1.3 up.
    const float L = -1.2f;
    const float R = 1.0f;
    const float B = -1.1f;
    const float T = 1.3f;

    [Theory]
    [InlineData(0f, 0f, L, B)]
    [InlineData(1f, 1f, R, T)]
    [InlineData(0.5f, 0.25f, -0.1f, -0.5f)]
    public void EyePointLandsOnTheTangentAtItsDepth(float u, float v, float tanX, float tanY)
    {
        var p = HiddenArea.EyePoint(u, v, L, R, B, T, 0.2f);
        Assert.Equal(-0.2f, p.Z, 6);
        Assert.Equal(tanX, p.X / -p.Z, 5);
        Assert.Equal(tanY, p.Y / -p.Z, 5);
    }

    // Two corner triangles: bottom-left (0,0)-(0.2,0)-(0,0.2) and top-right (1,1)-(0.8,1)-(1,0.8).
    static readonly float[] U = { 0f, 0.2f, 0f, 1f, 0.8f, 1f };
    static readonly float[] V = { 0f, 0f, 0.2f, 1f, 1f, 0.8f };
    static readonly int[] Tris = { 0, 1, 2, 3, 4, 5 };

    [Fact]
    public void ScanCountsTheHiddenShare() =>
        Assert.Equal(0.04f, HiddenArea.Scan(U, V, Tris, 100).Hidden, 2);

    [Fact]
    public void ScanOfNoMeshHidesNothing()
    {
        var (hidden, u, v) = HiddenArea.Scan(
            Array.Empty<float>(),
            Array.Empty<float>(),
            Array.Empty<int>(),
            10
        );
        Assert.Equal(0f, hidden);
        Assert.Equal(0.5f, u, 3);
        Assert.Equal(0.5f, v, 3);
    }

    [Fact]
    public void ScanIgnoresMaskPastTheViewport()
    {
        // Area 1, of which u/2 + v <= 1 inside the viewport is 3/4.
        float[] u = { 0f, 2f, 0f };
        float[] v = { 0f, 0f, 1f };
        Assert.Equal(0.75f, HiddenArea.Scan(u, v, new[] { 0, 1, 2 }, 100).Hidden, 2);
    }

    [Fact]
    public void ATriangleWithNoAreaCoversNothing()
    {
        float[] u = { 0.5f, 0.5f, 0.5f };
        float[] v = { 0.5f, 0.5f, 0.5f };
        Assert.False(HiddenArea.Covers(u, v, new[] { 0, 1, 2 }, 0.5f, 0.5f));
        Assert.Equal(0f, HiddenArea.Scan(u, v, new[] { 0, 1, 2 }, 10).Hidden);
    }

    [Fact]
    public void CellsFollowTheRowOrder()
    {
        // 10x10 cells of 1 px over a 10x10 target, viewport the whole target.
        var touchedUp = new bool[100];
        var coveredUp = new bool[100];
        HiddenArea.Cells(U, V, Tris, 10, 10, 1, 0, 0, 10, 10, 10, false, touchedUp, coveredUp);
        // Rows from the bottom: the bottom-left corner is cell (0, 0), the top-right (9, 9).
        Assert.True(coveredUp[0]);
        Assert.True(coveredUp[99]);
        Assert.False(touchedUp[9]);
        Assert.False(touchedUp[90]);
        Assert.False(touchedUp[55]);

        var touchedDown = new bool[100];
        var coveredDown = new bool[100];
        HiddenArea.Cells(U, V, Tris, 10, 10, 1, 0, 0, 10, 10, 10, true, touchedDown, coveredDown);
        // Rows from the top: the bottom-left corner is row 9.
        Assert.True(coveredDown[90]);
        Assert.True(coveredDown[9]);
        Assert.False(touchedDown[0]);
        Assert.False(touchedDown[99]);
    }

    [Fact]
    public void CellsOnTheEdgeAreTouchedNotCovered()
    {
        var touched = new bool[100];
        var covered = new bool[100];
        HiddenArea.Cells(U, V, Tris, 10, 10, 1, 0, 0, 10, 10, 10, false, touched, covered);
        // Cell (1, 0) spans u 0.1..0.2 at v 0..0.1: its corner (0.2, 0.1) is past the hypotenuse.
        Assert.True(touched[1]);
        Assert.False(covered[1]);
    }

    [Fact]
    public void CellsMapThroughTheViewport()
    {
        // The eye draws into the right half of a 20x10 target: its bottom-left corner is cell (10, 0).
        var touched = new bool[200];
        var covered = new bool[200];
        HiddenArea.Cells(U, V, Tris, 20, 10, 1, 10, 0, 10, 10, 10, false, touched, covered);
        Assert.True(covered[10]);
        Assert.False(touched[0]);
        Assert.True(covered[9 * 20 + 19]);
    }

    [Fact]
    public void CellsOutsideTheViewportAreVisible()
    {
        var touched = new bool[200];
        var covered = new bool[200];
        float[] u = { -1f, 2f, -1f };
        float[] v = { -1f, -1f, 2f };
        HiddenArea.Cells(
            u,
            v,
            new[] { 0, 1, 2 },
            20,
            10,
            1,
            10,
            0,
            10,
            10,
            10,
            false,
            touched,
            covered
        );
        Assert.False(touched[0]);
        Assert.True(covered[15]);
    }

    [Fact]
    public void CellsSpanTheirStepAndClipToTheView()
    {
        // 5x5 cells of 4 px over a 20x20 target; a band from past the left edge to u = 0.4.
        float[] u = { -1f, 0.4f, 0.4f, -1f };
        float[] v = { -1f, -1f, 2f, 2f };
        var touched = new bool[25];
        var covered = new bool[25];
        HiddenArea.Cells(
            u,
            v,
            new[] { 0, 1, 2, 0, 2, 3 },
            5,
            5,
            4,
            0,
            0,
            20,
            20,
            20,
            false,
            touched,
            covered
        );
        // Cell columns span u 0.2 each: column 1 ends on the band's edge, column 2 starts on it.
        Assert.True(covered[2 * 5 + 0]);
        Assert.True(covered[2 * 5 + 1]);
        Assert.True(touched[2 * 5 + 2]);
        Assert.False(covered[2 * 5 + 2]);
        Assert.False(touched[2 * 5 + 3]);
    }

    [Fact]
    public void ATinyTriangleCoversOnlyItself()
    {
        float[] u = { 0.4f, 0.40002f, 0.4f };
        float[] v = { 0.4f, 0.4f, 0.40002f };
        Assert.True(HiddenArea.Covers(u, v, new[] { 0, 1, 2 }, 0.400005f, 0.400005f));
        Assert.False(HiddenArea.Covers(u, v, new[] { 0, 1, 2 }, 0.6f, 0.4f));
        Assert.False(HiddenArea.Covers(u, v, new[] { 0, 1, 2 }, 0.401f, 0.4f));
    }

    [Fact]
    public void NeutralizeCopiesOffIntoHiddenCellsOnly()
    {
        float[] off = { 1f, 2f, 3f };
        float[] on = { 9f, 9f, 9f };
        float[] after = { 8f, 8f, 8f };
        HiddenArea.Neutralize(on, after, off, new[] { true, false, true });
        Assert.Equal(new[] { 1f, 9f, 3f }, on);
        Assert.Equal(new[] { 1f, 8f, 3f }, after);
    }

    [Fact]
    public void MeanChangeAveragesOnlyTheChosenCells()
    {
        float[] a = { 0f, 10f, 0f, 4f };
        float[] b = { 2f, 10f, -2f, 0f };
        Assert.Equal(2f, HiddenArea.MeanChange(a, b, new[] { true, false, true, false }), 5);
        Assert.Equal(0f, HiddenArea.MeanChange(a, b, new bool[4]));
    }

    [Fact]
    public void MeanAveragesOnlyTheChosenCells()
    {
        float[] a = { 0f, 10f, 0f, 4f };
        Assert.Equal(7f, HiddenArea.Mean(a, new[] { false, true, false, true }), 5);
        Assert.Equal(0f, HiddenArea.Mean(a, new bool[4]));
    }

    // A band over the bottom fifth: the shown part centres at (0.5, 0.6).
    static readonly float[] BandU = { 0f, 1f, 1f, 0f };
    static readonly float[] BandV = { 0f, 0f, 0.2f, 0.2f };
    static readonly int[] BandTris = { 0, 1, 2, 0, 2, 3 };

    [Fact]
    public void HoleCentreIsTheMeanOfTheShownPoints()
    {
        var (hidden, u, v) = HiddenArea.Scan(BandU, BandV, BandTris, 50);
        Assert.Equal(0.2f, hidden, 2);
        Assert.Equal(0.5f, u, 2);
        Assert.Equal(0.6f, v, 2);
    }

    [Fact]
    public void CoversTellsMaskFromHole()
    {
        Assert.True(HiddenArea.Covers(BandU, BandV, BandTris, 0.5f, 0.1f));
        Assert.False(HiddenArea.Covers(BandU, BandV, BandTris, 0.5f, 0.5f));
    }

    [Fact]
    public void PrincipalPointComesFromTheTangents()
    {
        var (u, v) = HiddenArea.PrincipalPoint(L, R, B, T);
        Assert.Equal(1.2f / 2.2f, u, 5);
        Assert.Equal(1.1f / 2.4f, v, 5);
    }

    // Monado's default mesh: the four corners of a view, cut off by an eighth of its width.
    static (float[] U, float[] V, int[] Triangles) Corners(float halfX, float halfY)
    {
        float[] x = { 1f, 1f, 0.75f, -1f, -1f, -0.75f, -1f, -1f, -0.75f, 0.75f, 1f, 1f };
        float[] y = { 0.75f, 1f, 1f, 1f, 0.75f, 1f, -0.75f, -1f, -1f, -1f, -1f, -0.75f };
        var t = new int[12];
        for (int i = 0; i < 12; i++)
        {
            // Tangents of the mesh's view, centred on the forward axis, in the rig's left eye (-1.43..1.19, +-1.43).
            x[i] = ((x[i] * halfX) + 1.43f) / 2.62f;
            y[i] = ((y[i] * halfY) + 1.43f) / 2.86f;
            t[i] = i;
        }
        return (x, y, t);
    }

    [Fact]
    public void AMeshMadeForANarrowerViewLeavesPictureOutsideIt()
    {
        // b61 on the second rig: Monado cuts its mesh for its nominal 85 degrees while the eyes render 105 by 110,
        // so the "lens corners" were four black triangles in the middle of the picture.
        var (u, v, t) = Corners(0.916f, 0.985f);
        Assert.True(HiddenArea.ShownOutside(u, v, t, 0.546f, 0.5f, 64) > 0.9f);
    }

    [Fact]
    public void AMaskOnTheViewsEdgeLeavesNoneOutsideIt()
    {
        Assert.Equal(0f, HiddenArea.ShownOutside(U, V, Tris, 0.546f, 0.46f, 64));
        Assert.Equal(
            0f,
            HiddenArea.ShownOutside(
                Array.Empty<float>(),
                Array.Empty<float>(),
                Array.Empty<int>(),
                0.5f,
                0.5f,
                64
            )
        );
    }

    [Fact]
    public void AMaskAHairShortOfTheEdgeStillCounts()
    {
        // Half a percent of the view left open between the mask and the edge.
        float[] u = { 0.005f, 0.2f, 0.005f };
        float[] v = { 0.005f, 0.005f, 0.2f };
        Assert.Equal(0f, HiddenArea.ShownOutside(u, v, new[] { 0, 1, 2 }, 0.5f, 0.5f, 64));
    }

    [Fact]
    public void GrowReachesTheCellsBesideTheMask()
    {
        var cells = new bool[5 * 4];
        cells[0] = true;
        var grown = HiddenArea.Grow(cells, 5, 4, 2);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 5; x++)
            Assert.Equal(x <= 2 && y <= 2, grown[(y * 5) + x]);
        Assert.Single(cells, c => c);
    }

    [Fact]
    public void TheMasksSpillIsLeftOutButNotAChangeFartherIn()
    {
        // 16 by 16 cells, the first three columns hidden. The glow the mask takes off the picture, as the b61 read
        // measured it: 5 of 255 in the next cell, 1 and less past the second.
        const int N = 16;
        var hidden = new bool[N * N];
        var off = new float[N * N];
        var on = new float[N * N];
        for (int i = 0; i < on.Length; i++)
        {
            int past = (i % N) - 3;
            hidden[i] = past < 0;
            off[i] = 180f;
            on[i] =
                past < 0
                    ? 5f
                    : 180f
                        - (
                            past switch
                            {
                                0 => 5f,
                                1 => 4f,
                                _ => 0.8f,
                            }
                        );
        }
        Assert.NotNull(Judged(on, off, hidden));
        Assert.Null(Judged(on, off, HiddenArea.Grow(hidden, N, N, HiddenArea.SpillCells)));
        for (int y = 0; y < N; y++)
            on[(y * N) + 9] -= 12f;
        Assert.NotNull(Judged(on, off, HiddenArea.Grow(hidden, N, N, HiddenArea.SpillCells)));

        static string Judged(float[] on, float[] off, bool[] cells)
        {
            var a = (float[])on.Clone();
            var still = (float[])off.Clone();
            HiddenArea.Neutralize(a, still, off, cells);
            // The tile alone: one 16 by 16 tile is the whole field here, so the whole-eye limit does not apply.
            var r = EyeImageMatch.ReadSwap(a, off, still, N, N, 0f, 0f);
            return r.TilesPastNoise > 0 ? "changed" : null;
        }
    }
}
