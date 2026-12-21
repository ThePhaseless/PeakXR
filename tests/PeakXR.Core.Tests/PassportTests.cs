namespace PeakXR.Core.Tests;

public class BookPoseTests
{
    static readonly Vector3 Head = Vector3.Zero;
    static readonly Vector3 HeadForward = new(0f, 0f, 1f);

    [Fact]
    public void LeftHand_BookSitsAboveAndToTheRight()
    {
        BookPose.Compute(
            new Vector3(0f, -0.4f, 0.4f),
            Head,
            HeadForward,
            leftHand: true,
            lift: 0.15f,
            side: 0.1f,
            out var pos,
            out _
        );
        TestUtil.Near(new Vector3(0.1f, -0.25f, 0.4f), pos);
    }

    [Fact]
    public void RightHand_BookSitsAboveAndToTheLeft()
    {
        BookPose.Compute(
            new Vector3(0f, -0.4f, 0.4f),
            Head,
            HeadForward,
            leftHand: false,
            lift: 0.15f,
            side: 0.1f,
            out var pos,
            out _
        );
        TestUtil.Near(new Vector3(-0.1f, -0.25f, 0.4f), pos);
    }

    [Fact]
    public void Side_FollowsDirectionFromHeadToHand()
    {
        // Hand off to the head's right (+X): the reader's right is then -Z.
        BookPose.Compute(
            new Vector3(0.4f, -0.4f, 0f),
            Head,
            HeadForward,
            leftHand: true,
            lift: 0f,
            side: 0.1f,
            out var pos,
            out _
        );
        TestUtil.Near(new Vector3(0.4f, -0.4f, -0.1f), pos);
    }

    [Fact]
    public void Rotation_FacesAwayFromHeadWithoutRoll()
    {
        BookPose.Compute(
            new Vector3(0.2f, -0.3f, 0.35f),
            Head,
            HeadForward,
            leftHand: true,
            lift: 0.15f,
            side: 0.1f,
            out var pos,
            out var rot
        );
        var forward = UnityQuat.Rotate(rot, new Vector3(0f, 0f, 1f));
        TestUtil.Near(Vector3.Normalize(pos - Head), forward);
        var right = UnityQuat.Rotate(rot, new Vector3(1f, 0f, 0f));
        TestUtil.Near(0f, right.Y);
    }

    [Fact]
    public void HandStraightBelowHead_UsesHeadForwardForSide()
    {
        BookPose.Compute(
            new Vector3(0f, -0.5f, 0f),
            Head,
            HeadForward,
            leftHand: true,
            lift: 0.1f,
            side: 0.1f,
            out var pos,
            out var rot
        );
        TestUtil.Near(new Vector3(0.1f, -0.4f, 0f), pos);
        Assert.False(float.IsNaN(rot.X) || float.IsNaN(rot.W));
    }

    [Fact]
    public void BookAtTheEyes_FallsBackToHeadForward()
    {
        BookPose.Compute(
            Vector3.Zero,
            Head,
            HeadForward,
            leftHand: true,
            lift: 0f,
            side: 0f,
            out _,
            out var rot
        );
        TestUtil.SameRotation(Quaternion.Identity, rot);
    }
}

public class BookPoseReadingTests
{
    static readonly Vector3 Head = Vector3.Zero;
    static readonly Vector3 HeadForward = new(0f, 0f, 1f);

    static Vector3 Pose(Vector3 hand, float halfHeight, float lift = 0.15f)
    {
        BookPose.Compute(
            hand,
            Head,
            HeadForward,
            leftHand: true,
            lift,
            side: 0.08f,
            out var pos,
            out _,
            halfHeight
        );
        return pos;
    }

    [Fact]
    public void LowerEdgeClearsTheHoldingHand()
    {
        // Tester: the hand covered the guidebook (half height 0.17 m, centre lifted only 0.15 m).
        var hand = new Vector3(0f, -0.35f, 0.4f);
        var pos = Pose(hand, 0.17f);
        Assert.True(pos.Y - 0.17f >= hand.Y + BookPose.HandClearance - 1e-4f);
    }

    [Fact]
    public void AHigherLiftSettingStillWins()
    {
        var hand = new Vector3(0f, -0.35f, 0.4f);
        Assert.Equal(-0.35f + 0.33f, Pose(hand, 0.1f, lift: 0.33f).Y, 4);
    }

    [Fact]
    public void HandAtTheWaist_BookRisesIntoAComfortableGaze()
    {
        var pos = Pose(new Vector3(0f, -0.9f, 0.35f), 0.13f);
        var flat = MathF.Sqrt(pos.X * pos.X + pos.Z * pos.Z);
        var below = MathF.Atan2(-pos.Y, flat) * 180f / MathF.PI;
        Assert.InRange(below, 0f, BookPose.MaxBelowDegrees + 0.01f);
    }

    [Fact]
    public void HandUnderTheChin_BookStaysAtReadingDistance()
    {
        var pos = Pose(new Vector3(0f, -0.35f, 0.05f), 0.13f);
        var flat = MathF.Sqrt(pos.X * pos.X + pos.Z * pos.Z);
        Assert.True(flat >= BookPose.MinReach - 1e-4f);
        Assert.True(pos.Z > 0f);
    }

    [Fact]
    public void HandUnderTheChin_UnderWorldScale_KeepsTheRealReadingDistance()
    {
        // #288: MinReach is a reading distance from the eyes, real metres, so world units of 0.911 per real metre
        // hold the book 0.911 times as far in the world.
        const float worldPerReal = 0.911f;
        BookPose.Compute(
            new Vector3(0f, -0.35f, 0.05f) * worldPerReal,
            Head,
            HeadForward,
            leftHand: true,
            0.15f,
            side: 0f,
            out var pos,
            out _,
            0.13f,
            worldPerReal
        );
        var flat = MathF.Sqrt(pos.X * pos.X + pos.Z * pos.Z);
        Assert.Equal(BookPose.MinReach * worldPerReal, flat, 3);
    }

    [Fact]
    public void ReadablePose_StillFacesTheEyes()
    {
        BookPose.Compute(
            new Vector3(0f, -0.9f, 0.35f),
            Head,
            HeadForward,
            true,
            0.15f,
            0.08f,
            out var pos,
            out var rot,
            0.13f
        );
        var forward = UnityQuat.Rotate(rot, new Vector3(0f, 0f, 1f));
        TestUtil.Near(Vector3.Normalize(pos - Head), forward);
    }
}

/// <summary>The open book held by its edge or on its tray (#221): the hand bone just past the outer edge, or below.</summary>
public class BookPoseHeldTests
{
    static readonly Vector3 Head = Vector3.Zero;
    static readonly Vector3 HeadForward = new(0f, 0f, 1f);
    static readonly Vector2 Half = new(0.4069f, 0.2574f);

    static Vector3 Held(
        Vector3 hand,
        bool leftHand,
        BookHold hold,
        out Quaternion rot,
        out float scale,
        float wrist = BookPose.DrawnWrist
    )
    {
        BookPose.ComputeHeld(
            hand,
            Head,
            HeadForward,
            leftHand,
            hold,
            Half,
            0.15f,
            out var pos,
            out rot,
            out scale,
            wrist: wrist
        );
        return pos;
    }

    /// <summary>Where the edge rule puts the hand bone on the posed page: past the outer edge by
    /// <see cref="BookPose.OpenEdgeGap"/>, <see cref="BookPose.OpenEdgeDrop"/> of the half height below the centre.</summary>
    static Vector3 EdgeHand(Vector3 pos, Quaternion rot, float scale, bool leftHand, Vector2 half)
    {
        float w = half.X * scale + BookPose.OpenEdgeGap;
        float v = BookPose.OpenEdgeDrop * half.Y * scale;
        return pos + UnityQuat.Rotate(rot, new Vector3(leftHand ? -w : w, -v, 0f));
    }

    /// <summary>Whether the page stands upright as the edge rule meant it (the solve's pitch within 90 degrees): past
    /// 90 it tips over the head, and its frame turns over, the hand landing above the centre on the far side.</summary>
    static bool Upright(Vector3 hand, Vector3 pos, Quaternion rot, bool leftHand)
    {
        var local = UnityQuat.Rotate(Quaternion.Inverse(rot), hand - pos);
        return (leftHand ? local.X < 0f : local.X > 0f) && local.Y < 0f;
    }

    public static TheoryData<bool, float, float, float> EdgePoses =>
        new()
        {
            { false, 0.092f, -0.152f, 0.414f },
            { true, -0.092f, -0.152f, 0.414f },
            { false, 0.15f, -0.15f, 0.35f },
            { true, -0.2f, -0.25f, 0.45f },
            { false, 0.3f, -0.2f, 0.35f },
            { true, 0f, 0f, 0.7f },
            { false, 0.4f, 0.1f, 0.6f },
            // At the waist and above the eyes: the hand stays on its edge and the page never tips over the head.
            { false, 0.15f, -0.4f, 0.3f },
            { true, -0.1f, -0.4f, 0.35f },
            { false, 0.15f, 0.3f, 0.3f },
            { false, 0.1f, 0.3f, 0.4f },
        };

    [Theory]
    [MemberData(nameof(EdgePoses))]
    public void Edge_TheHandSitsPastTheOuterEdge_BelowTheCentre(
        bool leftHand,
        float x,
        float y,
        float z
    )
    {
        var hand = new Vector3(x, y, z);
        var pos = Held(hand, leftHand, BookHold.Edge, out var rot, out float scale, wrist: 0f);
        TestUtil.Near(hand, EdgeHand(pos, rot, scale, leftHand, Half), 1e-4f);
    }

    [Theory]
    [MemberData(nameof(EdgePoses))]
    public void Edge_ThePageFacesTheEye_NoNearerThanOpenNearest(
        bool leftHand,
        float x,
        float y,
        float z
    )
    {
        var pos = Held(new Vector3(x, y, z), leftHand, BookHold.Edge, out var rot, out float scale);
        var forward = UnityQuat.Rotate(rot, Vector3.UnitZ);
        TestUtil.Near(Vector3.Normalize(pos - Head), forward, 1e-4f);
        Assert.True(Vector3.Distance(pos, Head) >= BookPose.OpenNearest - 1e-4f, $"{pos}");
        Assert.InRange(scale, BookPose.MinOpenScale, 1f);
        // Not tipped over the head (the solve's cos(pitch) > 0): upright, the hand on its own side, below the centre.
        Assert.True(
            Upright(new Vector3(x, y, z), pos, rot, leftHand),
            $"tipped over: {pos}, {forward}"
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Edge_TheCentreLiesTowardTheFreeHand(bool leftHand)
    {
        var hand = new Vector3(leftHand ? -0.1f : 0.1f, -0.15f, 0.45f);
        var pos = Held(hand, leftHand, BookHold.Edge, out var rot, out _);
        float across = Vector3.Dot(pos - hand, UnityQuat.Rotate(rot, Vector3.UnitX));
        Assert.True(leftHand ? across > 0.2f : across < -0.2f, $"{across}");
        // The hand holds the lower part of the edge: the page rises above it.
        Assert.True(pos.Y > hand.Y, $"{pos}");
    }

    [Fact]
    public void Edge_FarHands_GetTheWholeBook_NearOnesASmallerOne()
    {
        Held(new Vector3(0.3f, -0.1f, 0.7f), false, BookHold.Edge, out _, out float far);
        Held(new Vector3(0.1f, -0.15f, 0.4f), false, BookHold.Edge, out _, out float near);
        Assert.Equal(1f, far, 5);
        Assert.True(near < 0.9f && near > BookPose.MinOpenScale, $"{near}");
    }

    [Fact]
    public void Edge_TheScaleGrowsSmoothlyWithReach()
    {
        float last = 0f;
        for (float z = 0.15f; z <= 0.9f; z += 0.001f)
        {
            Held(new Vector3(0.1f, -0.15f, z), false, BookHold.Edge, out _, out float scale);
            Assert.True(scale >= last - 1e-5f, $"{scale} after {last} at {z}");
            if (last > 0f)
                Assert.True(scale - last < 0.01f, $"{scale} after {last} at {z}");
            last = scale;
        }
    }

    /// <summary>The natural hold (<c>HoldNaturally</c>, Core <see cref="ItemFront.NaturalGrip"/>), the self-tests' page
    /// comparison pose, from eyes at the origin looking along +Z: the controller (the fist) 0.45 m out, a little low and
    /// to its own side, and the hand bone HandBook poses the book from (<c>HandRig.BoneFromController</c>: the
    /// default 0.07 m <c>Avatar.WristBack</c> back along the forearm, toward the eyes).</summary>
    internal static void NaturalHold(
        bool left,
        out Vector3 fist,
        out Vector3 bone,
        out Quaternion grip
    )
    {
        float side = left ? -1f : 1f;
        var toEyes = Vector3.Normalize(new Vector3(-0.2f * side, 0.33f, -0.9f));
        fist = -toEyes * ItemFront.ViewDistance;
        grip = ItemFront.NaturalGrip(toEyes, Vector3.UnitY, left);
        bone = fist + UnityQuat.Rotate(grip, GripFrame.Forearm * WristBack);
    }

    /// <summary><c>Avatar.WristBack</c>'s default, metres.</summary>
    const float WristBack = 0.07f;

    /// <summary>The open Guidebook spread's centre in <c>bookTransform</c>'s frame (book-grips.md, "Open centre"): where
    /// master's page sat off the pose it gave <c>bookTransform</c>.</summary>
    static readonly Vector3 SpreadCentre = new(0f, 0.0102f, -0.0278f);

    /// <summary>The solid angle of the page centred on <paramref name="centre"/>, turned <paramref name="rot"/>, half
    /// sides <paramref name="half"/>, seen from the eyes at the origin, steradians.</summary>
    internal static float PageSolidAngle(Vector3 centre, Quaternion rot, Vector2 half)
    {
        var right = UnityQuat.Rotate(rot, new Vector3(half.X, 0f, 0f));
        var up = UnityQuat.Rotate(rot, new Vector3(0f, half.Y, 0f));
        return Triangle(centre - right - up, centre - right + up, centre + right + up)
            + Triangle(centre - right - up, centre + right + up, centre + right - up);

        static float Triangle(Vector3 a, Vector3 b, Vector3 c)
        {
            float la = a.Length(),
                lb = b.Length(),
                lc = c.Length();
            float num = Vector3.Dot(a, Vector3.Cross(b, c));
            float den =
                la * lb * lc
                + Vector3.Dot(a, b) * lc
                + Vector3.Dot(a, c) * lb
                + Vector3.Dot(b, c) * la;
            return MathF.Abs(2f * MathF.Atan2(num, den));
        }
    }

    [Theory]
    [InlineData(false, 0.911f)]
    [InlineData(true, 0.911f)]
    [InlineData(false, 1.1f)]
    public void Edge_UnderWorldScale_ThePageFillsTheViewItDoesAtScaleOne(
        bool left,
        float worldPerReal
    )
    {
        // #288: at Auto 1.10 (rig x0.911) the same real hand sits 0.911 times as far in world units, and OpenNearest
        // held in world metres drew the page at 0.49 of its size against 0.66, a quarter less of the view. Its centre
        // keeps OpenNearest real metres out instead, and the hand OpenEdgeGap real metres past the edge.
        var real = new Vector3(left ? -0.15f : 0.15f, -0.15f, 0.35f);
        BookPose.ComputeHeld(
            real,
            Head,
            HeadForward,
            left,
            BookHold.Edge,
            Half,
            0.15f,
            out var pos,
            out var rot,
            out float scale
        );
        BookPose.ComputeHeld(
            real * worldPerReal,
            Head,
            HeadForward,
            left,
            BookHold.Edge,
            Half,
            0.15f,
            out var scaledPos,
            out var scaledRot,
            out float scaled,
            worldPerReal
        );
        Assert.InRange(scale, BookPose.MinOpenScale + 0.01f, 0.99f);
        Assert.InRange(scaled, BookPose.MinOpenScale + 0.01f, 0.99f);
        float ratio =
            PageSolidAngle(scaledPos, scaledRot, Half * scaled)
            / PageSolidAngle(pos, rot, Half * scale);
        Assert.InRange(ratio, 0.999f, 1.001f);
        Assert.True(
            (scaledPos - Head).Length() >= BookPose.OpenNearest * worldPerReal - 1e-4f,
            $"centre {(scaledPos - Head).Length()} m"
        );
    }

    [Theory]
    [InlineData(false, 0.8f)]
    [InlineData(false, 0.911f)]
    [InlineData(true, 0.911f)]
    [InlineData(true, 1.031f)]
    [InlineData(true, 1.333f)]
    public void Edge_AtTheNaturalHold_ThePageLooksTheSameAtEveryWorldScale(
        bool left,
        float worldPerReal
    )
    {
        // The avatar's wrist lies 0.07 world units behind the controller at any scale: posed from that bone, the page
        // filled 0.297 of the view at rig x0.911 and 0.317 at x1.031 (vr.598, b61).
        NaturalHold(left, out var fist, out var bone, out _);
        var pos = Held(bone, left, BookHold.Edge, out var rot, out float scale);
        var controller = fist * worldPerReal;
        BookPose.ComputeHeld(
            BookPose.HoldPoint(controller, controller + (bone - fist), worldPerReal),
            Head,
            HeadForward,
            left,
            BookHold.Edge,
            Half,
            0.15f,
            out var scaledPos,
            out var scaledRot,
            out float scaled,
            worldPerReal
        );
        Assert.Equal(pos.Length(), scaledPos.Length() / worldPerReal, 4);
        // The glove is drawn in world units, so it is thicker to a reader at a small rig scale and the page turns a few
        // degrees further off it; its size and distance are the same.
        TestUtil.SameRotation(rot, scaledRot, 5f);
        Assert.Equal(scale, scaled / worldPerReal, 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Edge_AtTheNaturalHold_IsAtLeastAsLargeAsMastersPageAboveTheHand(bool left)
    {
        // Master posed bookTransform above the controller (BookPose.Compute, the page 0.27 m over it, 0.08 m toward the
        // free hand, full size) and drew the spread 0.028 m nearer the eyes; the edge hold poses from the hand bone.
        NaturalHold(left, out var fist, out var bone, out _);
        BookPose.Compute(
            fist,
            Head,
            HeadForward,
            left,
            0.15f,
            0.08f,
            out var old,
            out var oldRot,
            0.17f
        );
        float master = PageSolidAngle(old + UnityQuat.Rotate(oldRot, SpreadCentre), oldRot, Half);
        var pos = Held(bone, left, BookHold.Edge, out var rot, out float scale);
        float edge = PageSolidAngle(pos, rot, Half * scale);
        Assert.True(
            edge >= master,
            $"edge {edge} sr at scale {scale} against master's {master} sr"
        );
    }

    /// <summary>The hand poses a page is read at, the controller from the eyes in real metres: the natural hold, close
    /// under the chin (vr.587), and arm's length; each in both hands at the world scales Auto gives.</summary>
    public static TheoryData<bool, float, float, float, float> ReadPoses()
    {
        var data = new TheoryData<bool, float, float, float, float>();
        foreach (bool left in new[] { false, true })
        foreach (float worldScale in new[] { 0.97f, 1.10f })
        {
            float side = left ? -1f : 1f;
            data.Add(left, worldScale, side * 0.092f, -0.152f, 0.414f);
            data.Add(left, worldScale, 0f, -0.2f, 0.3f);
            data.Add(left, worldScale, side * 0.15f, -0.2f, 0.35f);
            data.Add(left, worldScale, side * 0.2f, -0.15f, 0.55f);
        }
        return data;
    }

    /// <summary>The scout's wrist and forearm are drawn as a tube 0.2 across (<see cref="BookPose.DrawnWrist"/>). It hid
    /// the end of the page by the hand, 5 % of the open Guidebook at the natural hold and 18 % under the chin (#377).
    /// Turned clear of it the page shows whole, as large and as far as before, with its edge on the glove.</summary>
    [Theory]
    [MemberData(nameof(ReadPoses))]
    public void Edge_TheDrawnWristHidesNoneOfThePage_WhichKeepsItsSize(
        bool left,
        float worldScale,
        float x,
        float y,
        float z
    )
    {
        float rig = WorldScale.RigScale(worldScale);
        var controller = new Vector3(x, y, z) * rig;
        var bone = controller - Vector3.Normalize(controller) * WristBack;
        // The forearm runs back to an elbow out at the side, below and behind the wrist.
        var elbow = bone + new Vector3(left ? -0.2f : 0.2f, -0.13f, -0.21f);
        foreach (var half in new[] { Half, new Vector2(0.225f, 0.225f * 9f / 16f) })
        {
            var now = Posed(half, BookPose.DrawnWrist, out float size, out float distance);
            var before = Posed(half, 0f, out float sizeThen, out float distanceThen);
            Assert.Equal(0, Hidden(now, 0f, 0f));
            Assert.True(Hidden(before, 0f, 0f) > 10, $"{Hidden(before, 0f, 0f)}");
            // Nor any of the text, inside the 5 % border of each Guidebook page, from either eye.
            foreach (float eye in new[] { -SlotCover.HalfEyeSpan, SlotCover.HalfEyeSpan })
                Assert.Equal(0, Hidden(now, eye * rig, 0.025f));
            Assert.Equal(sizeThen, size, 5);
            Assert.Equal(distanceThen, distance, 5);
            // The hand still holds it: the glove's surface within 2 cm of the page's edge.
            float off = BodyZones.SegmentDistance(
                bone,
                left ? now[0] : now[3],
                left ? now[1] : now[2]
            );
            Assert.InRange(off, BookPose.DrawnWrist - 0.02f, BookPose.DrawnWrist + 0.02f);
        }

        Vector3[] Posed(Vector2 half, float wrist, out float size, out float distance)
        {
            BookPose.ComputeHeld(
                BookPose.HoldPoint(controller, bone, rig),
                Head,
                HeadForward,
                left,
                BookHold.Edge,
                half,
                0f,
                out var pos,
                out var rot,
                out size,
                rig,
                wrist: wrist
            );
            distance = Vector3.Distance(pos, Head);
            float s = size;
            Vector3 Corner(float u, float v) =>
                pos + UnityQuat.Rotate(rot, new Vector3(u * half.X, v * half.Y, 0f) * s);
            return [Corner(-1f, -1f), Corner(-1f, 1f), Corner(1f, 1f), Corner(1f, -1f)];
        }

        int Hidden(Vector3[] page, float eye, float border)
        {
            var across = page[3] - page[0];
            var up = page[1] - page[0];
            Vector3 At(float u, float v) => page[0] + across * u + up * v;
            return PageCover
                .Measure(
                    Head + Vector3.Normalize(across) * eye,
                    At(border, 2f * border),
                    At(border, 1f - 2f * border),
                    At(1f - border, 1f - 2f * border),
                    At(1f - border, 2f * border),
                    left,
                    [new PageCapsule(bone, elbow, BookPose.DrawnWrist, Rim: false)],
                    1,
                    [],
                    0
                )
                .Covered;
        }
    }

    [Fact]
    public void Edge_TheTurnOffTheWrist_StaysSmoothAndOffTheHand_AtAnyHeight()
    {
        // A hand swept from the waist to above the eyes, close in: the turn adds no jump to the page's own way between
        // neighbouring hands, and the glove is never farther off the page's edge than it is thick.
        for (float x = 0.05f; x <= 0.31f; x += 0.05f)
        {
            Vector3? last = null,
                lastPlain = null;
            for (float y = -0.5f; y <= 0.301f; y += 0.005f)
            {
                var hand = new Vector3(x, y, 0.3f);
                var pos = Held(hand, false, BookHold.Edge, out var rot, out float scale);
                var plain = Held(hand, false, BookHold.Edge, out _, out _, wrist: 0f);
                if (last is { } was && lastPlain is { } wasPlain)
                    Assert.True(
                        Vector3.Distance(pos, was) < Vector3.Distance(plain, wasPlain) + 0.01f,
                        $"{was} to {pos} at {hand}"
                    );
                last = pos;
                lastPlain = plain;
                var right = UnityQuat.Rotate(rot, new Vector3(Half.X, 0f, 0f)) * scale;
                var up = UnityQuat.Rotate(rot, new Vector3(0f, Half.Y, 0f)) * scale;
                float off = BodyZones.SegmentDistance(hand, pos + right - up, pos + right + up);
                if (scale > BookPose.MinOpenScale + 1e-4f)
                    Assert.True(off <= BookPose.DrawnWrist + 0.02f, $"{off} at {hand}");
            }
        }
    }

    /// <summary>The page's centre turned aside of the eye-to-hand line, flat, degrees.</summary>
    static float TurnAside(Vector3 hand, Vector3 pos) =>
        MathF.Abs(MathF.Atan2(hand.X, hand.Z) - MathF.Atan2(pos.X, pos.Z)) * 180f / MathF.PI;

    /// <summary>Hand bones pulled in nearer than even the smallest page needs (about 0.28 m out): the controller
    /// 0.12-0.25 m in front of the eyes, under the chin (vr.587) and nearer.</summary>
    public static TheoryData<bool, float, float, float> NearPoses()
    {
        var data = new TheoryData<bool, float, float, float>();
        foreach (bool left in new[] { false, true })
        {
            float side = left ? -1f : 1f;
            data.Add(left, 0f, -0.08f, 0.09f);
            data.Add(left, side * 0.03f, -0.1f, 0.12f);
            data.Add(left, side * 0.05f, -0.12f, 0.15f);
            data.Add(left, side * 0.07f, -0.12f, 0.12f);
            data.Add(left, 0f, -0.17f, 0.12f);
        }
        return data;
    }

    /// <summary>Turned clear of the glove by the glove's angle off the eye (#377), a book pulled in close swung 60-110
    /// degrees aside, where no headset shows it. A hand nearer than the smallest page has left its edge, so the page
    /// turns no further aside than it does read at the natural hold.</summary>
    [Theory]
    [MemberData(nameof(NearPoses))]
    public void Edge_AHandPulledInClose_TurnsThePageNoFurtherAsideThanTheNaturalHold(
        bool left,
        float x,
        float y,
        float z
    )
    {
        NaturalHold(left, out _, out var natural, out _);
        foreach (var half in new[] { Half, new Vector2(0.225f, 0.225f * 9f / 16f) })
        {
            var hand = new Vector3(x, y, z);
            var pos = Posed(hand, out var rot, out float scale);
            var read = Posed(natural, out _, out _);
            Assert.Equal(BookPose.MinOpenScale, scale, 5);
            TestUtil.Near(Vector3.Normalize(pos), UnityQuat.Rotate(rot, Vector3.UnitZ), 1e-4f);
            // Inside the view of a headset looking at the hand, about 55 degrees to each side.
            Assert.InRange(TurnAside(hand, pos), 0f, 55f);
            Assert.True(
                TurnAside(hand, pos) <= TurnAside(natural, read) + 1f,
                $"{TurnAside(hand, pos)} degrees aside at {hand}, {TurnAside(natural, read)} at the natural hold"
            );

            Vector3 Posed(Vector3 bone, out Quaternion rot, out float scale)
            {
                BookPose.ComputeHeld(
                    bone,
                    Head,
                    HeadForward,
                    left,
                    BookHold.Edge,
                    half,
                    0f,
                    out var at,
                    out rot,
                    out scale
                );
                return at;
            }
        }
    }

    [Fact]
    public void Edge_AHandPulledIn_NeverSwingsThePageFurtherAside()
    {
        // Along each line from the eyes, the hand drawn in from where the page first is at its smallest to the chin: the
        // page turns aside no further (the glove counts as on the page's edge, which the hand has left).
        foreach (bool left in new[] { false, true })
        foreach (var dir in new[] { new Vector3(0f, -0.3f, 1f), new Vector3(0.3f, -0.4f, 1f) })
        {
            var ray = Vector3.Normalize(left ? dir with { X = -dir.X } : dir);
            float first = float.NaN;
            for (float reach = 0.5f; reach >= 0.1f; reach -= 0.005f)
            {
                var hand = ray * reach;
                var pos = Held(hand, left, BookHold.Edge, out _, out float scale);
                if (scale > BookPose.MinOpenScale + 1e-4f)
                    continue;
                float turn = TurnAside(hand, pos);
                if (float.IsNaN(first))
                    first = turn;
                Assert.True(
                    turn <= first + 0.1f,
                    $"{turn} against {first} degrees at reach {reach}"
                );
            }
            Assert.False(float.IsNaN(first));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Edge_ThePassportAtTheNaturalHold_IsAtLeastAsLargeAsMasters(bool left)
    {
        // The passport canvas (UI.Passport.PassportWidth 0.45 m, 16:9) master placed above the controller at full size
        // (BookPose.Compute with its half height); the edge hold draws it from the hand bone.
        var half = new Vector2(0.225f, 0.225f * 9f / 16f);
        NaturalHold(left, out var fist, out var bone, out _);
        BookPose.Compute(
            fist,
            Head,
            HeadForward,
            left,
            0.15f,
            0.08f,
            out var old,
            out var oldRot,
            half.Y
        );
        float master = PageSolidAngle(old, oldRot, half);
        BookPose.ComputeHeld(
            bone,
            Head,
            HeadForward,
            left,
            BookHold.Edge,
            half,
            0.15f,
            out var pos,
            out var rot,
            out float scale
        );
        float edge = PageSolidAngle(pos, rot, half * scale);
        Assert.True(
            edge >= master,
            $"edge {edge} sr at scale {scale} against master's {master} sr"
        );
    }

    [Fact]
    public void Edge_AnyHandFromTheWaistToAboveTheEyes_StaysOnItsEdge_AndNeverTipsOver()
    {
        // Hands 0.35-0.75 m from the eyes, from 0.6 m below them to 0.3 m above, ahead and to either side.
        int hands = 0,
            misses = 0,
            flips = 0;
        string worst = "";
        float worstOff = 0f;
        foreach (bool left in new[] { false, true })
        {
            for (float y = -0.6f; y <= 0.301f; y += 0.025f)
            for (float x = -0.5f; x <= 0.501f; x += 0.025f)
            for (float z = 0.1f; z <= 0.601f; z += 0.025f)
            {
                var hand = new Vector3(x, y, z);
                float reach = hand.Length();
                if (reach < 0.35f || reach > 0.75f)
                    continue;
                hands++;
                var pos = Held(hand, left, BookHold.Edge, out var rot, out float scale, wrist: 0f);
                var forward = UnityQuat.Rotate(rot, Vector3.UnitZ);
                if (
                    !Upright(hand, pos, rot, left)
                    || Vector3.Dot(Vector3.Normalize(pos - Head), forward) < 0.9999f
                )
                    flips++;
                float off = Vector3.Distance(hand, EdgeHand(pos, rot, scale, left, Half));
                if (scale > BookPose.MinOpenScale + 1e-4f && off > 1e-3f)
                {
                    misses++;
                    if (off > worstOff)
                    {
                        worstOff = off;
                        worst = $"{hand} {(left ? "left" : "right")}";
                    }
                }
            }
        }
        Assert.True(hands > 1000, $"{hands}");
        Assert.True(
            misses == 0 && flips == 0,
            $"{misses} of {hands} hands off their edge (worst {worstOff} m at {worst}), {flips} tipped over"
        );
    }

    [Fact]
    public void Edge_TheCentreNeverComesNearerThanOpenNearest_AtAnyReach()
    {
        // A hand pulled in past where even the smallest page fits leaves the edge; the page never comes to the face.
        for (float z = 0.02f; z <= 0.9f; z += 0.005f)
        {
            var hand = new Vector3(0.05f, -0.1f, z);
            var pos = Held(hand, false, BookHold.Edge, out var rot, out float scale, wrist: 0f);
            Assert.True(
                Vector3.Distance(pos, Head) >= BookPose.OpenNearest - 1e-4f,
                $"centre {Vector3.Distance(pos, Head)} m out at reach {hand.Length()}"
            );
            TestUtil.Near(
                Vector3.Normalize(pos - Head),
                UnityQuat.Rotate(rot, Vector3.UnitZ),
                1e-4f
            );
            if (scale > BookPose.MinOpenScale + 1e-4f)
                TestUtil.Near(hand, EdgeHand(pos, rot, scale, false, Half), 1e-4f);
        }
    }

    [Fact]
    public void Close_GrowsHomeSmoothly_OverTheGamesCloseTween()
    {
        // From the natural hold's scale: no jump at the close, 1 once the game's 0.25 s tween ends, and no frame's step
        // faster than the curve's steepest (out-quad: twice the average rate, at the start).
        const float from = 0.39f;
        Assert.Equal(from, BookPose.CloseScale(from, 0f), 5);
        Assert.Equal(1f, BookPose.CloseScale(from, BookPose.CloseSeconds), 5);
        Assert.Equal(1f, BookPose.CloseScale(from, 1f), 5);
        const float dt = 1f / 90f;
        float last = from;
        for (float t = dt; t <= BookPose.CloseSeconds + dt; t += dt)
        {
            float now = BookPose.CloseScale(from, t);
            Assert.True(now >= last - 1e-6f, $"{now} after {last} at {t}");
            Assert.True(
                now - last <= 2f * (1f - from) * dt / BookPose.CloseSeconds + 1e-5f,
                $"{now - last} in a frame at {t}"
            );
            last = now;
        }
    }

    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0f, -0.3f, 0f)]
    [InlineData(0.05f, -0.05f, 0.05f)]
    public void Edge_AHandAtTheEyesStaysFinite(float x, float y, float z)
    {
        var pos = Held(new Vector3(x, y, z), false, BookHold.Edge, out var rot, out float scale);
        Assert.True(float.IsFinite(pos.X) && float.IsFinite(pos.Y) && float.IsFinite(pos.Z));
        Assert.True(float.IsFinite(rot.W) && float.IsFinite(scale));
        Assert.Equal(BookPose.MinOpenScale, scale, 5);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tray_IsComputeWithNoSideAndHalfHeight(bool leftHand)
    {
        foreach (
            var hand in new[] { new Vector3(0f, -0.35f, 0.4f), new Vector3(0.1f, -0.9f, 0.3f) }
        )
        {
            BookPose.ComputeHeld(
                hand,
                Head,
                HeadForward,
                leftHand,
                BookHold.Tray,
                Half,
                0.15f,
                out var pos,
                out var rot,
                out float scale
            );
            Assert.Equal(1f, scale);
            BookPose.Compute(
                hand,
                Head,
                HeadForward,
                leftHand,
                0.15f,
                0f,
                out var want,
                out var wantRot,
                Half.Y
            );
            TestUtil.Near(want, pos);
            TestUtil.SameRotation(wantRot, rot);
        }
    }

    [Fact]
    public void Tray_FacesTheEyes()
    {
        BookPose.ComputeHeld(
            new Vector3(0f, -0.3f, 0.4f),
            Head,
            HeadForward,
            false,
            BookHold.Tray,
            Half,
            0.15f,
            out var pos,
            out var rot,
            out _
        );
        TestUtil.Near(
            Vector3.Normalize(pos - Head),
            UnityQuat.Rotate(rot, new Vector3(0f, 0f, 1f))
        );
    }
}

public class PageSwipeTests
{
    const float Dt = 1f / 90f;

    static PageSwipe Make() =>
        new PageSwipe
        {
            HalfWidth = 0.2f,
            HalfHeight = 0.15f,
            MinTravel = 0.12f,
            Window = 0.35f,
            Cooldown = 0.5f,
        };

    /// <summary>Moves the hand from x0 to x1 at a constant speed in front of the page; returns every non-zero result.</summary>
    static int Sweep(
        PageSwipe s,
        float x0,
        float x1,
        float speed,
        float z = -0.08f,
        bool blocked = false
    )
    {
        int frames = (int)MathF.Ceiling(MathF.Abs(x1 - x0) / speed / Dt);
        int result = 0;
        for (int i = 0; i <= frames; i++)
        {
            float x = x0 + (x1 - x0) * i / frames;
            int r = s.Update(new Vector3(x, 0f, z), blocked, Dt);
            if (r != 0)
            {
                Assert.Equal(0, result);
                result = r;
            }
        }
        return result;
    }

    [Fact]
    public void FastRightToLeft_FlipsForward()
    {
        Assert.Equal(1, Sweep(Make(), 0.18f, -0.18f, 1.2f));
    }

    [Fact]
    public void FastLeftToRight_FlipsBack()
    {
        Assert.Equal(-1, Sweep(Make(), -0.18f, 0.18f, 1.2f));
    }

    [Fact]
    public void SlowDrift_DoesNothing()
    {
        Assert.Equal(0, Sweep(Make(), 0.18f, -0.18f, 0.2f));
    }

    [Fact]
    public void FarInFrontOfThePage_DoesNothing()
    {
        Assert.Equal(0, Sweep(Make(), 0.18f, -0.18f, 1.2f, z: -0.5f));
    }

    [Fact]
    public void BehindTheBook_DoesNothing()
    {
        Assert.Equal(0, Sweep(Make(), 0.18f, -0.18f, 1.2f, z: 0.2f));
    }

    [Fact]
    public void Blocked_DoesNothing()
    {
        Assert.Equal(0, Sweep(Make(), 0.18f, -0.18f, 1.2f, blocked: true));
    }

    [Fact]
    public void ShortJiggle_DoesNothing()
    {
        var s = Make();
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(0, Sweep(s, 0.04f, -0.04f, 1.5f));
            Assert.Equal(0, Sweep(s, -0.04f, 0.04f, 1.5f));
        }
    }

    [Fact]
    public void Cooldown_BlocksAnImmediateSecondFlip()
    {
        var s = Make();
        Assert.Equal(1, Sweep(s, 0.18f, -0.18f, 1.2f));
        // Swinging straight back within the cooldown is the return stroke, not a flip.
        Assert.Equal(0, Sweep(s, -0.18f, 0.18f, 3f));
    }

    [Fact]
    public void AfterCooldown_FlipsAgain()
    {
        var s = Make();
        Assert.Equal(1, Sweep(s, 0.18f, -0.18f, 1.2f));
        for (int i = 0; i < 60; i++)
            s.Update(new Vector3(0.18f, 0f, -0.08f), false, Dt);
        Assert.Equal(1, Sweep(s, 0.18f, -0.18f, 1.2f));
    }

    [Fact]
    public void LeavingTheZone_ForgetsTheStroke()
    {
        var s = Make();
        Assert.Equal(0, Sweep(s, 0.18f, 0.08f, 1.2f));
        s.Update(new Vector3(0.08f, 0.6f, -0.08f), false, Dt);
        Assert.Equal(0, Sweep(s, 0.08f, 0.0f, 1.2f));
    }

    [Fact]
    public void AHandThatChangedPoseMidStroke_IsNoStroke()
    {
        // #432: the passport's second detector sees only the pose-blocked frames, so a stroke split between a
        // blocked and a free stretch must count in neither detector.
        var s = Make();
        Assert.Equal(0, Sweep(s, 0.18f, 0.02f, 1.2f, blocked: true));
        Assert.Equal(0, Sweep(s, 0.02f, -0.08f, 1.2f));
    }
}

public class PassportPagingTests
{
    [Fact]
    public void Forward_TurnsThePageWhenOneIsLeft()
    {
        Assert.Equal(
            PassportFlip.NextPage,
            PassportPaging.Decide(1, hasNextPage: true, hasPrevPage: false, 2, 7, out _)
        );
    }

    [Fact]
    public void Forward_OnLastPage_OpensNextTab()
    {
        Assert.Equal(
            PassportFlip.Tab,
            PassportPaging.Decide(1, hasNextPage: false, hasPrevPage: true, 2, 7, out var tab)
        );
        Assert.Equal(3, tab);
    }

    [Fact]
    public void Forward_OnLastTab_DoesNothing()
    {
        Assert.Equal(
            PassportFlip.None,
            PassportPaging.Decide(1, hasNextPage: false, hasPrevPage: false, 6, 7, out _)
        );
    }

    [Fact]
    public void Back_TurnsThePageWhenOneIsBefore()
    {
        Assert.Equal(
            PassportFlip.PrevPage,
            PassportPaging.Decide(-1, hasNextPage: true, hasPrevPage: true, 2, 7, out _)
        );
    }

    [Fact]
    public void Back_OnFirstPage_OpensPreviousTab()
    {
        Assert.Equal(
            PassportFlip.Tab,
            PassportPaging.Decide(-1, hasNextPage: true, hasPrevPage: false, 2, 7, out var tab)
        );
        Assert.Equal(1, tab);
    }

    [Fact]
    public void Back_OnFirstTab_DoesNothing()
    {
        Assert.Equal(
            PassportFlip.None,
            PassportPaging.Decide(-1, hasNextPage: false, hasPrevPage: false, 0, 7, out _)
        );
    }

    [Fact]
    public void UnknownTabOrZeroDirection_DoesNothing()
    {
        Assert.Equal(
            PassportFlip.None,
            PassportPaging.Decide(1, hasNextPage: false, hasPrevPage: false, -1, 7, out _)
        );
        Assert.Equal(
            PassportFlip.None,
            PassportPaging.Decide(0, hasNextPage: true, hasPrevPage: true, 2, 7, out _)
        );
    }
}

public class ClosedPassportHintTests
{
    const float Far = 0.3f;
    const float Touch = 0.01f;

    /// <summary>A hint that has seen the free hand away from a closed passport in the right hand.</summary>
    static ClosedPassportHint Away()
    {
        var h = new ClosedPassportHint();
        Assert.False(h.Update(closed: false, bookLeft: false, Far, joined: false));
        Assert.False(h.Update(closed: true, bookLeft: false, Far, joined: false));
        return h;
    }

    [Fact]
    public void ATouch_IsDueUntilTold()
    {
        var h = Away();
        Assert.True(h.Update(true, false, Touch, false));
        Assert.True(h.Update(true, false, Touch, false));
        h.Told();
        Assert.False(h.Update(true, false, Touch, false));
    }

    [Fact]
    public void TremblingAtTheEdge_IsToldOnce()
    {
        var h = Away();
        Assert.True(h.Update(true, false, Touch, false));
        h.Told();
        foreach (float gap in new[] { 0.03f, 0.05f, 0.03f })
            Assert.False(h.Update(true, false, gap, false));
    }

    [Fact]
    public void LeavingAndComingBack_IsDueAgain()
    {
        var h = Away();
        Assert.True(h.Update(true, false, Touch, false));
        h.Told();
        Assert.False(h.Update(true, false, 0.2f, false));
        Assert.True(h.Update(true, false, Touch, false));
    }

    [Fact]
    public void AJoiningGrip_IsDue() => Assert.True(Away().Update(true, false, 0.2f, joined: true));

    [Fact]
    public void AJustClosedPassport_StartsAsTold()
    {
        var h = Away();
        Assert.False(h.Update(closed: false, false, Touch, false));
        Assert.False(h.Update(closed: true, false, Touch, false));
        Assert.False(h.Update(true, false, Far, false));
        Assert.True(h.Update(true, false, Touch, false));
    }

    [Fact]
    public void AHandChange_StartsAsTold()
    {
        var h = Away();
        Assert.False(h.Update(true, bookLeft: true, Touch, false));
        Assert.False(h.Update(true, bookLeft: true, Touch, false));
        Assert.False(h.Update(true, bookLeft: true, Far, false));
        Assert.True(h.Update(true, bookLeft: true, Touch, false));
    }

    [Fact]
    public void AFirstFrameUnderTheHand_StartsAsTold()
    {
        var h = new ClosedPassportHint();
        Assert.False(h.Update(true, false, Touch, false));
        Assert.False(h.Update(true, false, Far, false));
        Assert.True(h.Update(true, false, Touch, false));
    }

    [Fact]
    public void Reset_StartsAsANewHint()
    {
        var h = Away();
        Assert.True(h.Update(true, false, Touch, false));
        h.Reset();
        Assert.False(h.Update(true, false, Touch, false));
        Assert.False(h.Update(true, false, Far, false));
        Assert.True(h.Update(true, false, Touch, false));
    }
}

public class HeldBookSizeTests
{
    [Fact]
    public void FitScale_OversizedModel_ShrinksToTargetLength()
    {
        // PEAK's passport cover is 0.38 m long.
        TestUtil.Near(0.16f / 0.384f, HeldBookSize.FitScale(0.384f, 0.16f));
    }

    [Fact]
    public void FitScale_SmallOrUnmeasuredModel_KeepsGameSize()
    {
        Assert.Equal(1f, HeldBookSize.FitScale(0.12f, 0.16f));
        Assert.Equal(1f, HeldBookSize.FitScale(0f, 0.16f));
        Assert.Equal(1f, HeldBookSize.FitScale(float.NaN, 0.16f));
    }

    [Fact]
    public void ScaleAbout_KeepsPivotAndShrinksOffsets()
    {
        var pivot = new Vector3(0.2f, -0.18f, -0.09f);
        TestUtil.Near(pivot, HeldBookSize.ScaleAbout(pivot, pivot, 0.4f));
        TestUtil.Near(pivot * 0.6f, HeldBookSize.ScaleAbout(Vector3.Zero, pivot, 0.4f), 1e-6f);
    }
}
