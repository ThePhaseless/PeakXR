using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

public class TrainingIslandTests
{
    static readonly LessonId[] Ids = Enum.GetValues<LessonId>();

    static Vector2 At(IslandSpot s) => new(s.X, s.Z);

    static float Height(Vector2 p) => TrainingIsland.Height(p.X, p.Y);

    static Vector2 Dir(float degrees) =>
        new(MathF.Sin(degrees * MathF.PI / 180f), MathF.Cos(degrees * MathF.PI / 180f));

    /// <summary>A point of the cliff: metres outward from its face, and metres clockwise from its middle.</summary>
    static Vector2 OnCliff(float outward, float clockwise) =>
        Dir(TrainingIsland.CliffAngle) * (TrainingIsland.CliffFace + outward)
        + Dir(TrainingIsland.CliffAngle + 90f) * clockwise;

    static float RampFoot => TrainingIsland.CliffWidth / 2f + TrainingIsland.RampLength;

    static void AssertFlatAndDry(Vector2 centre, float radius)
    {
        float min = float.MaxValue;
        float max = float.MinValue;
        for (float x = -radius; x <= radius; x += 0.1f)
        for (float z = -radius; z <= radius; z += 0.1f)
        {
            if (x * x + z * z > radius * radius)
                continue;
            float h = Height(centre + new Vector2(x, z));
            min = MathF.Min(min, h);
            max = MathF.Max(max, h);
        }
        Assert.True(min > 0f, $"ground at {min} m");
        Assert.True(max - min < 0.02f, $"ground varies by {max - min} m");
    }

    [Fact]
    public void Island_LiesClearOfTheFogAtTheWorldsSides()
    {
        float side = MathF.Abs(TrainingIsland.Centre.X) + TrainingIsland.EdgeRadius;
        Assert.True(side < TrainingIsland.ClearSide, $"the ground reaches x {side}");
    }

    [Theory]
    [InlineData(0f, 1.2f)]
    [InlineData(17f, 1.2f)]
    [InlineData(20.5f, 0.6f)]
    [InlineData(24f, 0f)]
    [InlineData(34f, -2.5f)]
    [InlineData(50f, -2.5f)]
    public void Ground_IsFlat_ThenFallsIntoTheSea(float radius, float height)
    {
        // Away from the cliff.
        TestUtil.Near(height, Height(Dir(-90f) * radius), 1e-3f);
    }

    [Fact]
    public void Ground_UnderEverySpotPostAndBoard_IsFlatAndDry()
    {
        foreach (var id in Ids)
        {
            AssertFlatAndDry(At(TrainingIsland.Stand(id)), 2.5f);
            AssertFlatAndDry(At(TrainingIsland.Post(id)), 0.5f);
            AssertFlatAndDry(At(TrainingIsland.Board(id)), 0.8f);
        }
    }

    [Fact]
    public void Cliff_RisesSheerAtItsFace_ToAFlatTop()
    {
        for (float side = -3.4f; side <= 3.4f; side += 0.2f)
        {
            TestUtil.Near(1.2f, Height(OnCliff(-0.05f, side)), 1e-3f);
            TestUtil.Near(6.7f, Height(OnCliff(0.05f, side)), 1e-3f);
        }
        TestUtil.Near(6.7f, Height(OnCliff(4f, 0f)), 1e-3f);
        // The back and the counter-clockwise side reach the beach 3 m further.
        TestUtil.Near(Height(Dir(-90f) * 20.6f), Height(OnCliff(8.1f, 0f)), 1e-3f);
        TestUtil.Near(1.2f, Height(OnCliff(1f, -6.6f)), 1e-3f);
    }

    [Fact]
    public void Ramp_OnlyFalls_UnderThirtyDegrees_ToADryFoot()
    {
        const float Step = 0.1f;
        float limit = MathF.Tan(30f * MathF.PI / 180f);
        for (float across = 0.2f; across <= 4.7f; across += 0.5f)
        {
            for (float along = TrainingIsland.CliffWidth / 2f; along < RampFoot; along += Step)
            {
                float here = Height(OnCliff(across, along));
                float fall = (here - Height(OnCliff(across, along + Step))) / Step;
                float side = (here - Height(OnCliff(across + Step, along))) / Step;
                Assert.True(fall > 0f, $"rises {along} m along");
                float slope = MathF.Sqrt(fall * fall + side * side);
                Assert.True(slope < limit, $"slope {slope} at {across}, {along}");
            }
            Assert.True(Height(OnCliff(across, RampFoot)) > 0f, $"foot under water at {across}");
        }
    }

    [Fact]
    public void Water_StartsUnderSeaLevel_AndNeverAtASpot()
    {
        Assert.True(TrainingIsland.InWater(-0.31f));
        Assert.False(TrainingIsland.InWater(-0.29f));
        foreach (var id in Ids)
            Assert.False(TrainingIsland.InWater(Height(At(TrainingIsland.Stand(id)))));
    }

    [Theory]
    [InlineData(LessonId.FirstSteps, -60f, 13f)]
    [InlineData(LessonId.Hands, 0f, 13f)]
    [InlineData(LessonId.Climbing, 52f, 9.5f)]
    [InlineData(LessonId.Tools, 125f, 13f)]
    [InlineData(LessonId.Team, 180f, 13f)]
    [InlineData(LessonId.Camp, -120f, 13f)]
    public void Stand_IsAtItsAngleAndDistance(LessonId id, float angle, float distance) =>
        Assert.True(Vector2.Distance(Dir(angle) * distance, At(TrainingIsland.Stand(id))) < 1e-3f);

    [Fact]
    public void Spots_KeepTheirDistances()
    {
        foreach (var a in Ids)
        {
            var stand = At(TrainingIsland.Stand(a));
            Assert.InRange(
                Vector2.Distance(At(TrainingIsland.Post(a)), At(TrainingIsland.Board(a))),
                3.5f,
                4f
            );
            foreach (var b in Ids)
            {
                var post = At(TrainingIsland.Post(b));
                Assert.True(Vector2.Distance(stand, post) > 2f, $"{a} spot at {b} post");
                float along = Math.Clamp(Vector2.Dot(post, stand) / stand.LengthSquared(), 0f, 1f);
                Assert.True(
                    Vector2.Distance(post, stand * along) >= 1.5f,
                    $"the way to {a} passes the {b} post"
                );
                if (a == b)
                    continue;
                Assert.True(Vector2.Distance(stand, At(TrainingIsland.Stand(b))) >= 10f);
                Assert.True(Vector2.Distance(At(TrainingIsland.Post(a)), post) >= 8f);
            }
        }
    }

    [Fact]
    public void Facings_BoardAndSpotFaceEachOther_AndThePostFacesTheFire()
    {
        foreach (var id in Ids)
        {
            var stand = TrainingIsland.Stand(id);
            var board = TrainingIsland.Board(id);
            var toBoard = At(board) - At(stand);
            TestUtil.Near(1.6f, toBoard.Length(), 1e-3f);
            TestUtil.Near(1f, Vector2.Dot(Dir(stand.Yaw), toBoard / 1.6f), 1e-3f);
            TestUtil.Near(-1f, Vector2.Dot(Dir(board.Yaw), toBoard / 1.6f), 1e-3f);

            // The board stands 35 degrees to the right of straight out, clear of the station's things.
            var outward = Vector2.Normalize(At(stand));
            TestUtil.Near(
                MathF.Cos(35f * MathF.PI / 180f),
                Vector2.Dot(outward, toBoard / 1.6f),
                1e-3f
            );
            var clockwise = new Vector2(outward.Y, -outward.X);
            Assert.True(Vector2.Dot(clockwise, toBoard) > 0f);

            var post = TrainingIsland.Post(id);
            Assert.True(Vector2.Dot(clockwise, At(post) - At(stand)) < -1.5f);
            TestUtil.Near(-1f, Vector2.Dot(Dir(post.Yaw), outward), 1e-3f);
        }
    }

    [Fact]
    public void Arrows_AreStable_AndNoTwoAreAlike()
    {
        var seen = new List<Vector2[]>();
        foreach (var id in Ids)
        {
            var arrow = TrainingIsland.Arrow(id);
            Assert.Equal(5, arrow.Length);
            Assert.Equal(arrow, TrainingIsland.Arrow(id));
            foreach (var other in seen)
                Assert.Contains(
                    arrow.Zip(other),
                    pair => Vector2.Distance(pair.First, pair.Second) > 0.002f
                );
            seen.Add(arrow);
            // About 1.02 x 0.31 m, with the tip on the right.
            Assert.InRange(arrow[2].X - arrow[0].X, 0.98f, 1.06f);
            Assert.InRange(arrow[0].Y - arrow[4].Y, 0.24f, 0.29f);
            Assert.All(arrow, p => Assert.True(p.X <= arrow[2].X));
        }
    }

    [Fact]
    public void ArrowField_KeepsOneMarginToEveryEdgeItFaces()
    {
        const float Margin = 4f * 0.006f;
        foreach (var id in Ids)
        {
            var arrow = TrainingIsland.Arrow(id);
            var field = TrainingIsland.ArrowField(id);
            Assert.InRange(field.Size.X, 0.8f, 1f);
            Assert.InRange(field.Size.Y, 0.2f, 0.27f);

            float turn = field.Tilt * MathF.PI / 180f;
            var right = new Vector2(MathF.Cos(turn), MathF.Sin(turn)) * (field.Size.X / 2f);
            var up = new Vector2(-MathF.Sin(turn), MathF.Cos(turn)) * (field.Size.Y / 2f);
            var corners = new[]
            {
                field.Centre - right + up,
                field.Centre + right + up,
                field.Centre + right - up,
                field.Centre - right - up,
            };
            // The outline runs clockwise with y up, so its inside is on the right of each edge.
            var gaps = new float[5];
            for (int i = 0; i < 5; i++)
            {
                var from = arrow[i];
                var edge = Vector2.Normalize(arrow[(i + 1) % 5] - from);
                gaps[i] = float.MaxValue;
                foreach (var c in corners)
                    gaps[i] = MathF.Min(
                        gaps[i],
                        Vector2.Dot(c - from, new Vector2(edge.Y, -edge.X))
                    );
            }
            TestUtil.Near(Margin, gaps[0], 1e-4f); // top
            TestUtil.Near(Margin, gaps[3], 1e-4f); // bottom
            TestUtil.Near(Margin, gaps[4], 1e-4f); // tail
            // The field's end faces the two slants of the tip: the nearer one sets the margin.
            TestUtil.Near(Margin, MathF.Min(gaps[1], gaps[2]), 1e-4f);
        }
    }
}
