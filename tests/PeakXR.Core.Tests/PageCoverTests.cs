using System.Collections.Generic;
using System.Linq;

namespace PeakXR.Core.Tests;

/// <summary>
/// The page-view's cover model (Core <see cref="PageCover"/>, measured by self-test <c>SelfTestRunner.PageView</c>,
/// #221): which page samples a drawn arm, palm, fist or held item hides from the eye, and the rim rule: only the
/// holding arm may cover the page, and only inside <see cref="PageCover.RimStrip"/> along the holding edge.
/// </summary>
public class PageCoverTests
{
    /// <summary><c>Avatar.WristBack</c>'s default, metres.</summary>
    const float WristBack = 0.07f;

    /// <summary>A stand-in for the drawn elbow: the forearm runs this far back along the grip's forearm axis, toward
    /// the eyes in every pose here, the worst case for a page beside the hand.</summary>
    const float ForearmLength = 0.25f;

    static readonly Vector3 Eye = Vector3.Zero;
    static readonly Vector3 Up = Vector3.UnitY;

    /// <summary>A page 0.5 m ahead, square to the eye, 0.4 x 0.3 m, corners as the reader sees them.</summary>
    static readonly Vector3[] Flat =
    [
        new(-0.2f, -0.15f, 0.5f),
        new(-0.2f, 0.15f, 0.5f),
        new(0.2f, 0.15f, 0.5f),
        new(0.2f, -0.15f, 0.5f),
    ];

    static PageCoverResult Measure(
        Vector3[] page,
        bool leftHolds,
        PageCapsule[] capsules,
        params PageBox[] boxes
    ) =>
        PageCover.Measure(
            Eye,
            page[0],
            page[1],
            page[2],
            page[3],
            leftHolds,
            capsules,
            capsules.Length,
            boxes,
            boxes.Length
        );

    static Vector3[] Corners(Vector3 centre, Quaternion rot, Vector2 half) =>
        [
            centre + UnityQuat.Rotate(rot, new Vector3(-half.X, -half.Y, 0f)),
            centre + UnityQuat.Rotate(rot, new Vector3(-half.X, half.Y, 0f)),
            centre + UnityQuat.Rotate(rot, new Vector3(half.X, half.Y, 0f)),
            centre + UnityQuat.Rotate(rot, new Vector3(half.X, -half.Y, 0f)),
        ];

    /// <summary>The arm for a controller at <paramref name="grip"/>, turned <paramref name="rot"/>: a forearm from
    /// the wrist bone back <see cref="ForearmLength"/>, then the palm and fist as PageView builds them
    /// (<see cref="PageCover.AddHand"/>); <paramref name="rim"/> for the holding arm.</summary>
    static PageCapsule[] Hand(Vector3 grip, Quaternion rot, bool left, bool rim)
    {
        var wrist = grip + UnityQuat.Rotate(rot, GripFrame.Forearm * WristBack);
        var arm = new PageCapsule[3];
        arm[0] = new PageCapsule(
            wrist,
            wrist + UnityQuat.Rotate(rot, GripFrame.Forearm * ForearmLength),
            PageCover.ForearmRadius,
            rim
        );
        Assert.Equal(3, PageCover.AddHand(wrist, rot, left, 1f, WristBack, rim, arm, 1));
        return arm;
    }

    /// <summary>A vertical capsule 0.45 m ahead (0.05 m before the flat page), its axis at <paramref name="x"/>.</summary>
    static PageCapsule[] Post(float x, float radius, bool rim) =>
        [new(new Vector3(x, -0.3f, 0.45f), new Vector3(x, 0.3f, 0.45f), radius, rim)];

    [Fact]
    public void SideSamples_IncludeBothEnds_NoFurtherApartThanTheSpacing()
    {
        Assert.Equal(2, PageCover.SideSamples(0f));
        Assert.Equal(41, PageCover.SideSamples(0.4f));
        Assert.True(0.45f / (PageCover.SideSamples(0.45f) - 1) <= PageCover.Spacing);
        Assert.Equal(PageCover.MaxSide, PageCover.SideSamples(5f));
        Assert.True(PageCover.Spacing < PageCover.RimStrip);
    }

    [Fact]
    public void ACoverOnlyOverTheEdgeRow_IsSeen()
    {
        // A capsule along the top edge reaching only about 0.003 m into the page: a grid of cell centres (the old
        // 9 x 6 one's top row 0.025 m in, even a 0.01 m one's 0.005 m in) sees none of it; the edge row does.
        var top = new PageCapsule[]
        {
            new(new Vector3(-0.1f, 0.195f, 0.45f), new Vector3(0.1f, 0.195f, 0.45f), 0.08f, false),
        };
        var result = Measure(Flat, false, top);
        Assert.True(result.Covered > 0, $"{result}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheHoldingArm_MayCoverTheRimStrip_AlongItsOwnEdgeOnly(bool left)
    {
        // Sight lines cross z = 0.45 at 0.9 of the page's x: a post at 0.23 with radius 0.08 reaches 0.02 into those
        // within about 0.011 m of the edge at 0.2.
        float side = left ? -1f : 1f;
        var rim = Measure(Flat, left, Post(0.23f * side, 0.08f, true));
        Assert.True(rim.Rim > 0 && rim.Covered == 0, $"{rim}");
        Assert.InRange(rim.Reach, 0f, PageCover.RimStrip);
        // The same cover at the other edge is not the rim the hand holds.
        var other = Measure(Flat, !left, Post(0.23f * side, 0.08f, true));
        Assert.True(other.Covered > 0 && other.Rim == 0, $"{other}");
        // Nor may the free arm or a held item cover the strip.
        var free = Measure(Flat, left, Post(0.23f * side, 0.08f, false));
        Assert.True(free.Covered > 0, $"{free}");
    }

    [Fact]
    public void TheHoldingArm_DeeperThanTheStrip_OrOnTheTopEdge_Fails()
    {
        // The post 0.03 m further in reaches about 0.044 m into the page: past the strip.
        var deep = Measure(Flat, false, Post(0.2f, 0.08f, true));
        Assert.True(deep.Covered > 0 && deep.Reach > PageCover.RimStrip, $"{deep}");
        // The holding arm along the top edge, far from the holding edge.
        var top = new PageCapsule[]
        {
            new(new Vector3(-0.1f, 0.185f, 0.45f), new Vector3(0.1f, 0.185f, 0.45f), 0.08f, true),
        };
        Assert.True(Measure(Flat, false, top).Covered > 0);
        Assert.True(Measure(Flat, true, top).Covered > 0);
    }

    [Fact]
    public void AFistWhoseAxisLiesInThePagesPlane_CoversWhatItsSurfaceReaches()
    {
        // The axis 0.03 m past the page's right edge, in its plane: nearest at the page itself, which the old measure
        // (closest approach at or past the page: never covering) could not see. Its surface reaches the last column.
        var page = Corners(
            new Vector3(0f, 0f, 0.4f),
            Quaternion.Identity,
            new Vector2(0.2f, 0.15f)
        );
        var inPlane = new PageCapsule[]
        {
            new(new Vector3(0.23f, 0f, 0.4f), new Vector3(0.35f, 0f, 0.4f), 0.07f, false),
        };
        Assert.True(Measure(page, false, inPlane).Least < 0f);
        // Behind the page by more than its radius, the same capsule hides nothing.
        var behind = new PageCapsule[]
        {
            new(new Vector3(0.1f, 0f, 0.5f), new Vector3(0.3f, 0f, 0.5f), 0.07f, false),
        };
        Assert.True(Measure(page, false, behind).Least > 0f);
    }

    /// <summary>The rig's own controllers as vr.70 began on the run whose shot showed the passport covered (no hand
    /// step before it, so SteamVR-MCP's default pose): 0.20 m to the side, 0.40 m below the eyes, 0.41 m ahead, identity
    /// rotation, times the rig's 1.031 world scale.</summary>
    static void RigStart(bool left, out Vector3 grip, out Quaternion rot)
    {
        grip = new Vector3(left ? -0.2f : 0.2f, -0.4f, 0.41f) * 1.031f;
        rot = Quaternion.Identity;
    }

    /// <summary>d2346377's edge hold (BookPose.ComputeHeld then): the centre level with the hand bone, half a page less
    /// <c>BookGrip.EdgeInset</c> toward the free hand along the level line across the eye-to-hand direction, kept 0.3 m
    /// out and no more than 35 degrees below the eyes, the page's width along that line.</summary>
    static void EdgeHoldThen(
        Vector3 bone,
        bool left,
        Vector2 half,
        out Vector3 centre,
        out Quaternion rot
    )
    {
        var flat = new Vector3(bone.X, 0f, bone.Z);
        var right = Vector3.Normalize(Vector3.Cross(Up, flat));
        float side = half.X - BookGrip.EdgeInset;
        var c = bone + right * (left ? side : -side);
        var level = new Vector3(c.X, 0f, c.Z);
        float reach = MathF.Max(level.Length(), BookPose.MinReach);
        level = Vector3.Normalize(level) * reach;
        float lowest = -MathF.Tan(BookPose.MaxBelowDegrees * MathF.PI / 180f) * reach;
        centre = new Vector3(level.X, MathF.Max(c.Y, lowest), level.Z);
        var facing = centre - Vector3.Dot(centre, right) * right;
        rot = UnityQuat.LookRotation(facing, Up);
    }

    static readonly Vector2 PassportHalf = new(0.225f, 0.225f * 9f / 16f);
    static readonly Vector2 GuidebookHalf = new(0.4069f, 0.2574f);

    [Fact]
    public void D2346377_Vr70_TheFreeArmCoveredThePassport_TheHoldingHandDidNot()
    {
        // 1a98e41f's vr.70 shot (d2346377 poses the passport alike) showed the free hand and the closed passport item
        // in the right fist over the page, 0.66 m out. In this model the free arm reaches into the page's lines; the
        // holding hand's capsules, its bone 0.08 m outside the edge in the page's plane, cover nothing past the rim
        // strip. What lay over the page's corner there is the closed item, which the self-test reads from its
        // renderers (PageView) and the hand now hides while the page is open (HeldPassport.HideWhileOpen): only the
        // rig shows its depth.
        RigStart(false, out var grip, out var rot);
        var bone = grip + UnityQuat.Rotate(rot, GripFrame.Forearm * WristBack);
        EdgeHoldThen(bone, false, PassportHalf, out var centre, out var page);
        Assert.InRange(centre.Length(), 0.6f, 0.7f);
        var corners = Corners(centre, page, PassportHalf);
        RigStart(true, out var freeGrip, out var freeRot);
        var free = Measure(corners, false, Hand(freeGrip, freeRot, true, false));
        var holding = Measure(corners, false, Hand(grip, rot, false, true));
        Assert.True(free.Covered >= 1, $"free arm {free}");
        Assert.True(holding.Covered == 0, $"holding hand {holding}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePassportAtVr70sStartPose_CoversNothingPastTheRimStrip(bool left)
    {
        // vr.70's first read: the book hand where the rig's own controllers stood, the free one parked out of view,
        // the passport posed by today's edge hold.
        RigStart(left, out var grip, out var rot);
        var bone = grip + UnityQuat.Rotate(rot, GripFrame.Forearm * WristBack);
        BookPose.ComputeHeld(
            bone,
            Eye,
            Vector3.UnitZ,
            left,
            BookHold.Edge,
            PassportHalf,
            0.15f,
            out var centre,
            out var page,
            out float scale
        );
        var result = Measure(
            Corners(centre, page, PassportHalf * scale),
            left,
            Hand(grip, rot, left, true)
        );
        Assert.True(result.Covered == 0, $"{result}");
    }

    [Fact]
    public void AHeldItemsBox_InFrontOfThePage_CoversIt_BehindItHidesNothing()
    {
        // A closed passport drawn 0.12 x 0.16 x 0.015 m over a page point, 0.03 m in front of the page: its outline
        // reaches 0.03 m past that point's line (thin as it is, a side shrunk to nothing stays a face). 0.03 m behind
        // the page it never touches a line that stops short of the page.
        var p = new Vector3(0.18f, -0.08f, 0.5f);
        var half = new Vector3(0.06f, 0.08f, 0.0075f);
        Assert.True(
            PageCover.BoxMiss(Eye, p, WorldBox(new(0.2f, -0.06f, 0.47f), half)) < -PageCover.Slack
        );
        Assert.True(PageCover.BoxMiss(Eye, p, WorldBox(new(0.2f, -0.06f, 0.53f), half)) > 0f);
        // Beside the line by 0.05 m, in front: clear by about that much.
        float beside = PageCover.BoxMiss(
            Eye,
            p,
            WorldBox(new(0.18f + 0.06f + 0.05f * 1.06f, -0.08f, 0.47f), half)
        );
        Assert.InRange(beside, 0.04f, 0.06f);
        // A box in a turned, scaled frame reads in world metres: the same box, its frame scaled 2 and turned 90
        // degrees about the eye's line, half sizes halved and swapped.
        var turn = Matrix4x4.CreateRotationZ(MathF.PI / 2f);
        var frame =
            Matrix4x4.CreateScale(2f) * turn * Matrix4x4.CreateTranslation(0.2f, -0.06f, 0.47f);
        Assert.True(Matrix4x4.Invert(frame, out var toLocal));
        var turned = new PageBox(
            toLocal,
            Vector3.Zero,
            new Vector3(half.Y, half.X, half.Z) * 0.5f,
            new Vector3(0.5f)
        );
        Assert.InRange(
            PageCover.BoxMiss(Eye, p, turned),
            PageCover.BoxMiss(Eye, p, WorldBox(new(0.2f, -0.06f, 0.47f), half)) - 0.001f,
            PageCover.BoxMiss(Eye, p, WorldBox(new(0.2f, -0.06f, 0.47f), half)) + 0.001f
        );
        // The box over the flat page's lower right counts as cover anywhere, also inside the rim strip.
        var result = Measure(Flat, false, [], WorldBox(new(0.2f, -0.06f, 0.47f), half));
        Assert.True(result.Covered > 0 && result.Rim == 0, $"{result}");
    }

    [Fact]
    public void ADrawnMesh_HidesThePageSamplesBehindIt_AndNothingInFrontOfThem()
    {
        // A drawn triangle pair 0.1 m square, halfway to the page: it hides a square 0.2 m wide there. The same
        // square behind the page hides nothing.
        static Vector3[] Square(float z) =>
            [
                new(-0.05f, -0.05f, z),
                new(-0.05f, 0.05f, z),
                new(0.05f, 0.05f, z),
                new(-0.05f, -0.05f, z),
                new(0.05f, 0.05f, z),
                new(0.05f, -0.05f, z),
            ];
        static int Hidden(Vector3[] mesh) =>
            PageCover.MeshHides(
                Vector3.Zero,
                new(-0.2f, -0.2f, 0.5f),
                new(-0.2f, 0.2f, 0.5f),
                new(0.2f, 0.2f, 0.5f),
                new(0.2f, -0.2f, 0.5f),
                mesh,
                out int samples
            )
            * 100
            / samples;
        Assert.InRange(Hidden(Square(0.25f)), 20, 30);
        Assert.Equal(0, Hidden(Square(0.6f)));
        Assert.Equal(0, Hidden([]));
    }

    [Fact]
    public void ADrawnMesh_NamesForEachHiddenSampleWhereItIsAndTheTriangleNearestTheEye()
    {
        // A wide quad far from the eye listed first, then a small one nearer: where both lie on a sample's line, the
        // nearer one is named (#360: a sleeve over a glove must name the sleeve, not whichever was baked first).
        static Vector3[] Square(float half, float z) =>
            [
                new(-half, -half, z),
                new(-half, half, z),
                new(half, half, z),
                new(-half, -half, z),
                new(half, half, z),
                new(half, -half, z),
            ];
        Vector3[] mesh = [.. Square(0.15f, 0.4f), .. Square(0.05f, 0.25f)];
        var hits = new List<MeshHit>();
        int hidden = PageCover.MeshHides(
            Vector3.Zero,
            new(-0.2f, -0.2f, 0.5f),
            new(-0.2f, 0.2f, 0.5f),
            new(0.2f, 0.2f, 0.5f),
            new(0.2f, -0.2f, 0.5f),
            mesh,
            out _,
            hits
        );
        Assert.Equal(hidden, hits.Count);
        Assert.All(hits, h => Assert.InRange(h.U, 0f, 1f));
        Assert.All(hits, h => Assert.InRange(h.V, 0f, 1f));
        // The near square hides the middle half of the page each way, the far one the rest of the middle 0.75.
        var near = hits.Where(h => h.Triangle >= 2).ToList();
        Assert.NotEmpty(near);
        Assert.All(near, h => Assert.InRange(h.U, 0.24f, 0.76f));
        Assert.All(
            hits.Where(h => h.U is > 0.3f and < 0.7f && h.V is > 0.3f and < 0.7f),
            h => Assert.True(h.Triangle >= 2)
        );
        Assert.Contains(hits, h => h.Triangle < 2);
    }

    static PageBox WorldBox(Vector3 centre, Vector3 half) =>
        new(Matrix4x4.Identity, centre, half, Vector3.One);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void TheEdgeHoldAtTheNaturalHold_CoversNothingPastTheRimStrip(bool left, bool passport)
    {
        // The holding hand at the natural hold (vr.70, vr.598), the free one parked out of view: on a grid that
        // includes the edges, the hand wrapping the rim may cover the strip along its own edge, and nothing else.
        BookPoseHeldTests.NaturalHold(left, out var grip, out var bone, out var rot);
        var half = passport ? PassportHalf : GuidebookHalf;
        BookPose.ComputeHeld(
            bone,
            Eye,
            Vector3.UnitZ,
            left,
            BookHold.Edge,
            half,
            0.15f,
            out var centre,
            out var page,
            out float scale
        );
        var result = Measure(
            Corners(centre, page, half * scale),
            left,
            Hand(grip, rot, left, true)
        );
        Assert.True(result.Covered == 0 && result.Reach <= PageCover.RimStrip, $"{result}");
    }

    [Fact]
    public void NearestSample_IsTheClosestGridSampleToTheEye()
    {
        // #221 round 8: an open page held near the face is judged by its own samples, not by a bounds box that can
        // contain the eye. A page 0.4 x 0.3 m in the plane z = 0.3, the eye straight in front of its left edge's middle,
        // then beside the page.
        var bl = new Vector3(-0.2f, -0.15f, 0.3f);
        var tl = new Vector3(-0.2f, 0.15f, 0.3f);
        var tr = new Vector3(0.2f, 0.15f, 0.3f);
        var br = new Vector3(0.2f, -0.15f, 0.3f);
        TestUtil.Near(
            0.3f,
            PageCover.NearestSample(new Vector3(-0.2f, 0f, 0f), bl, tl, tr, br),
            1e-4f
        );
        // Beside the page, 0.1 m off its right edge: the nearest sample is on that edge.
        TestUtil.Near(
            MathF.Sqrt(0.1f * 0.1f + 0.3f * 0.3f),
            PageCover.NearestSample(new Vector3(0.3f, 0f, 0f), bl, tl, tr, br),
            1e-4f
        );
        // Over the page's middle, between samples at most Spacing apart: within half a diagonal of the true distance.
        float d = PageCover.NearestSample(new Vector3(0.0033f, 0.0047f, 0.2f), bl, tl, tr, br);
        Assert.InRange(d, 0.1f, 0.1f + PageCover.Spacing);
    }
}
