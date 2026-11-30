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
        float maxScale = 1f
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
            maxScale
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

    /// <summary>The solid angle of a rectangle with half sides <paramref name="a"/>, <paramref name="b"/> seen
    /// face-on from <paramref name="d"/>, steradians.</summary>
    static float FaceOnSolidAngle(float a, float b, float d) =>
        4f * MathF.Asin(MathF.Sin(MathF.Atan(a / d)) * MathF.Sin(MathF.Atan(b / d)));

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
        var pos = Held(hand, leftHand, BookHold.Edge, out var rot, out float scale);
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
        TestUtil.Near(Vector3.Normalize(pos - Head), UnityQuat.Rotate(rot, Vector3.UnitZ), 1e-4f);
        Assert.True(Vector3.Distance(pos, Head) >= BookPose.OpenNearest - 1e-4f, $"{pos}");
        Assert.InRange(scale, BookPose.MinOpenScale, 1f);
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
        Held(new Vector3(0.3f, -0.1f, 0.7f), false, BookHold.Edge, out _, out float capped, 0.5f);
        Assert.Equal(0.5f, capped, 5);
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

    [Fact]
    public void Edge_AtTheNaturalHold_IsAtLeastAsLargeAsTheOldPageAboveTheHand()
    {
        // vr.599's natural hold, the self-tests' page comparison pose: the old pose (BookPose.Compute, the page 0.27 m
        // above the hand at full size) against the edge hold, both seen from the eye.
        var hand = new Vector3(0.092f, -0.152f, 0.414f);
        BookPose.Compute(hand, Head, HeadForward, false, 0.15f, 0.08f, out var old, out _, 0.17f);
        float before = FaceOnSolidAngle(Half.X, Half.Y, Vector3.Distance(old, Head));
        var pos = Held(hand, false, BookHold.Edge, out _, out float scale);
        float after = FaceOnSolidAngle(Half.X * scale, Half.Y * scale, Vector3.Distance(pos, Head));
        Assert.True(after >= before, $"edge {after} sr at scale {scale} against {before} sr");
    }

    [Fact]
    public void Edge_TheCentreNeverComesNearerThanOpenNearest_AtAnyReach()
    {
        // A hand pulled in past where even the smallest page fits leaves the edge; the page never comes to the face.
        for (float z = 0.02f; z <= 0.9f; z += 0.005f)
        {
            var hand = new Vector3(0.05f, -0.1f, z);
            var pos = Held(hand, false, BookHold.Edge, out var rot, out float scale);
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
