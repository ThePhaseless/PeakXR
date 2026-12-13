using System.Collections.Generic;

namespace PeakXR.Core.Tests;

public class GridWalkTests
{
    const float Cell = 0.4f;

    /// <summary>Every point along the legs is free: the walker goes straight from corner to corner.</summary>
    static void AssertClear(Vector2 from, IReadOnlyList<Vector2> route, Func<Vector2, bool> free)
    {
        foreach (var to in route)
        {
            for (float t = 0f; t <= 1f; t += 0.01f)
                Assert.True(
                    free(Vector2.Lerp(from, to, t)),
                    $"blocked at {Vector2.Lerp(from, to, t)}"
                );
            from = to;
        }
    }

    [Fact]
    public void OpenGround_IsOneStraightLeg()
    {
        var route = GridWalk.Route(Vector2.Zero, new Vector2(3f, 9f), 0.5f, Cell, 5000, _ => true);
        Assert.NotNull(route);
        Assert.Single(route);
        Assert.True(Vector2.Distance(route[0], new Vector2(3f, 9f)) <= 0.5f);
    }

    [Fact]
    public void TheAirportsChessSet_IsWalkedRound()
    {
        // #96: from the spawn to the kiosk the straight line meets the set's two back ranks, pieces 0.83 m apart and
        // 0.4 m wide. A body 0.7 m wide fits through neither.
        static bool Free(Vector2 p)
        {
            foreach (float z in new[] { 84.7f, 85.5f, 89.7f, 90.5f })
            {
                for (int i = 0; i < 8; i++)
                {
                    if (Vector2.Distance(p, new Vector2(-3.9f + i * 0.83f, z)) < 0.55f)
                        return false;
                }
            }
            return true;
        }
        var from = new Vector2(-9.6f, 50.4f);
        var kiosk = new Vector2(-0.4f, 102.4f);
        var route = GridWalk.Route(from, kiosk, 1.6f, Cell, 20000, Free);
        Assert.NotNull(route);
        Assert.True(route.Count > 1);
        Assert.True(Vector2.Distance(route[^1], kiosk) <= 1.6f);
        AssertClear(from, route, Free);
    }

    [Fact]
    public void AStopFinerThanTheGrid_StillEnds()
    {
        // The goal in the middle of four squares, 0.28 m from each.
        var goal = new Vector2(2.2f, 3.8f);
        var route = GridWalk.Route(Vector2.Zero, goal, 0.05f, Cell, 5000, _ => true);
        Assert.NotNull(route);
        Assert.True(Vector2.Distance(route[^1], goal) < Cell);
    }

    [Fact]
    public void AStartInsideAnObstacle_StillLeavesIt()
    {
        // A stands against a piece: its own cell reads blocked, the next one does not.
        var route = GridWalk.Route(
            Vector2.Zero,
            new Vector2(0f, 4f),
            0.5f,
            Cell,
            5000,
            p => p.Length() > 0.3f
        );
        Assert.NotNull(route);
    }

    [Fact]
    public void AWalledGoal_HasNoRoute()
    {
        var goal = new Vector2(0f, 6f);
        var route = GridWalk.Route(
            Vector2.Zero,
            goal,
            0.5f,
            Cell,
            3000,
            p => Math.Abs(Vector2.Distance(p, goal) - 2f) > 0.6f
        );
        Assert.Null(route);
    }

    [Theory]
    [InlineData(-0.3f, 0f)]
    [InlineData(0f, 0.3f)]
    [InlineData(0.1f, 0.2f)]
    public void AFriendBesideTheStart_IsLeftAndWalkedRound(float right, float ahead)
    {
        // b62's second round (#96): the first corner of the route was the host's own spot, 0.3 m from the start.
        const float Room = 0.9f;
        var from = new Vector2(-10f, 52.3f);
        var host = from + new Vector2(right, ahead);
        bool Free(Vector2 p) => GridWalk.Passes(p, from, host, Room);
        var route = GridWalk.Route(from, new Vector2(-0.4f, 102.4f), 1.6f, 0.3f, 40000, Free);
        Assert.NotNull(route);
        // Within the first square the route is judged at its own samples only.
        AssertClear(from, route, p => Vector2.Distance(p, from) < 0.3f || Free(p));
        // Off them by the second metre, and never back.
        var at = from;
        float walked = 0f;
        foreach (var to in route)
        {
            for (float t = 0f; t <= 1f; t += 0.002f)
            {
                var p = Vector2.Lerp(at, to, t);
                if (walked + Vector2.Distance(at, p) > 2f)
                    Assert.True(Vector2.Distance(p, host) >= Room - 1e-3f, $"{p} on the host");
            }
            walked += Vector2.Distance(at, to);
            at = to;
        }
    }

    [Fact]
    public void AFriendInTheLine_IsPassedAtArmsLength()
    {
        var host = new Vector2(0f, 5f);
        bool Free(Vector2 p) => GridWalk.Passes(p, Vector2.Zero, host, 0.9f);
        var route = GridWalk.Route(Vector2.Zero, new Vector2(0f, 10f), 0.5f, 0.3f, 5000, Free);
        Assert.NotNull(route);
        Assert.True(route.Count > 1);
        AssertClear(Vector2.Zero, route, p => Vector2.Distance(p, host) >= 0.9f - 1e-3f);
    }
}
