namespace PeakXR.Core.Tests;

/// <summary>The book grips (#221, #185): the live outer edge, the tray, the open centre and who may take what.</summary>
public class BookGripTests
{
    static readonly string[] Books = ["BookOfBones", "Guidebook"];

    static BookGripEntry Get(string name)
    {
        Assert.True(BookGrip.TryGet(name, out var e), name);
        return e;
    }

    /// <summary>A cover bone's point in the item frame at the closed pose: the bone frame's x, y, z are the book's
    /// n, u, v (docs/research/book-grips.md, Axes), both bones share one origin on the spine, and the origin is
    /// placed so cover R's free edge lands on the table's closed right point.</summary>
    static Func<Vector3, Vector3> ClosedBone(BookGripEntry e)
    {
        const float s = 0.25736f;
        Vector3 Map(Vector3 b) => s * (b.X * e.N + b.Y * e.U + b.Z * e.V);
        var origin = e.ClosedRight - Map(e.EdgeR);
        return b => origin + Map(b);
    }

    /// <summary>The live cover points with cover L turned <paramref name="degrees"/> about the spine axis v through
    /// its bone origin, cover R still.</summary>
    static void Pose(
        BookGripEntry e,
        float degrees,
        out Vector3 spineL,
        out Vector3 edgeL,
        out Vector3 spineR,
        out Vector3 edgeR
    )
    {
        var bone = ClosedBone(e);
        var hinge = bone(Vector3.Zero);
        var q = Quaternion.CreateFromAxisAngle(Vector3.Normalize(e.V), degrees * MathF.PI / 180f);
        spineL = hinge + Vector3.Transform(bone(e.SpineL) - hinge, q);
        edgeL = hinge + Vector3.Transform(bone(e.EdgeL) - hinge, q);
        spineR = bone(e.SpineR);
        edgeR = bone(e.EdgeR);
    }

    static float OffSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var d = b - a;
        float t = Math.Clamp(Vector3.Dot(p - a, d) / d.LengthSquared(), 0f, 1f);
        return Vector3.Distance(p, a + t * d);
    }

    [Fact]
    public void Table_HasBothBooksAndNoSinglePage()
    {
        Assert.Equal(Books.Length, BookGrip.Items.Count);
        foreach (var name in Books)
        {
            Assert.True(BookGrip.TryGet(name, out _), name);
            Assert.True(BookGrip.TryGet(name + "(Clone)", out _), name + "(Clone)");
        }
        foreach (
            var page in new[]
            {
                "GuidebookPage",
                "GuidebookPage_4_Poison",
                "GuidebookPageScroll Variant",
                "Passport",
            }
        )
            Assert.False(BookGrip.TryGet(page, out _), page);
    }

    [Fact]
    public void Table_BookRestInItemIsIdentity()
    {
        // BookOfBones' book frame is its item root; the Guidebook's bookTransform (Book) rests at identity.
        foreach (var name in Books)
            Assert.True(Get(name).BookRestInItem.IsIdentity, name);
    }

    [Fact]
    public void Table_WidthAxisLiesAlongTheLeftHoldNormal()
    {
        // Assumption 8: the driver's left mirror gives the left hand its rotation only while u is the plane's normal.
        foreach (var name in Books)
            Assert.True(
                Get(name).UToPlaneDegrees <= 3f,
                $"{name}: {Get(name).UToPlaneDegrees} deg"
            );
    }

    [Fact]
    public void Table_ClosedPointsComeFromTheBonePoints()
    {
        foreach (var name in Books)
        {
            var e = Get(name);
            var bone = ClosedBoneMatrix(e);
            BookGrip.Points(e, bone, bone, e.U, out var right, out var left, out var centre);
            TestUtil.Near(e.ClosedRight, right, 0.002f);
            TestUtil.Near(e.ClosedLeft, left, 0.002f);
            TestUtil.Near(e.ClosedCentre, centre, 0.002f);
            TestUtil.Near(e.ClosedTray, BookGrip.TrayPoint(centre, e.V, e.TrayDrop), 0.002f);
        }
    }

    [Fact]
    public void EdgePoint_ClosedIsSpineAndFreeEdge()
    {
        foreach (var name in Books)
        {
            var e = Get(name);
            Pose(e, 0f, out var sl, out var el, out var sr, out var er);
            BookGrip.Points(sl, el, sr, er, e.U, out var right, out var left, out _);
            TestUtil.Near(sl, left);
            TestUtil.Near(er, right);
        }
    }

    [Fact]
    public void EdgePoint_At90TheLeftPointStaysAtTheSpine()
    {
        foreach (var name in Books)
        {
            var e = Get(name);
            Pose(e, 90f, out var sl, out var el, out var sr, out var er);
            BookGrip.Points(sl, el, sr, er, e.U, out var right, out var left, out _);
            TestUtil.Near(sl, left, 1e-3f);
            TestUtil.Near(er, right);
        }
    }

    [Fact]
    public void EdgePoint_At180TheLeftPointIsCoverLsFreeEdge()
    {
        foreach (var name in Books)
        {
            var e = Get(name);
            Pose(e, 180f, out var sl, out var el, out var sr, out var er);
            BookGrip.Points(sl, el, sr, er, e.U, out var right, out var left, out var centre);
            TestUtil.Near(el, left, 1e-3f);
            TestUtil.Near(er, right);
            TestUtil.Near((el + er) * 0.5f, centre, 1e-3f);
        }
    }

    [Fact]
    public void EdgePoint_SweepIsContinuousAndOnTheCovers()
    {
        foreach (var name in Books)
        {
            var e = Get(name);
            Pose(e, 0f, out var sl0, out var el0, out _, out _);
            float width = Vector3.Distance(sl0, el0);
            float bound = width * MathF.PI / 180f * 1.5f;
            Vector3 lastR = default,
                lastL = default,
                lastC = default;
            for (int deg = 0; deg <= 180; deg++)
            {
                Pose(e, deg, out var sl, out var el, out var sr, out var er);
                BookGrip.Points(sl, el, sr, er, e.U, out var right, out var left, out var centre);
                Assert.True(OffSegment(left, sl, el) < 1e-4f, $"{name} {deg}: left off cover L");
                Assert.True(OffSegment(right, sr, er) < 1e-4f, $"{name} {deg}: right off cover R");
                if (deg > 0)
                {
                    Assert.True(
                        Vector3.Distance(lastR, right) <= bound,
                        $"{name} {deg}: right step"
                    );
                    Assert.True(Vector3.Distance(lastL, left) <= bound, $"{name} {deg}: left step");
                    Assert.True(
                        Vector3.Distance(lastC, centre) <= bound,
                        $"{name} {deg}: centre step"
                    );
                }
                lastR = right;
                lastL = left;
                lastC = centre;
            }
        }
    }

    /// <summary>The closed pose's bone-to-item matrix (row vectors), as <see cref="ClosedBone"/> maps a point.</summary>
    static Matrix4x4 ClosedBoneMatrix(BookGripEntry e)
    {
        const float s = 0.25736f;
        var n = s * e.N;
        var u = s * e.U;
        var v = s * e.V;
        var o = ClosedBone(e)(Vector3.Zero);
        return new Matrix4x4(
            n.X,
            n.Y,
            n.Z,
            0f,
            u.X,
            u.Y,
            u.Z,
            0f,
            v.X,
            v.Y,
            v.Z,
            0f,
            o.X,
            o.Y,
            o.Z,
            1f
        );
    }

    /// <summary>
    /// Both cover bones at fraction <paramref name="t"/> of an open in which, as BookOfBones' clip does, cover R turns
    /// 19 degrees back about the spine and the whole book slides 0.21 m along u, while cover L swings 162 degrees.
    /// </summary>
    static void OpenBones(BookGripEntry e, float t, out Matrix4x4 boneL, out Matrix4x4 boneR)
    {
        var closed = ClosedBoneMatrix(e);
        var hinge = Vector3.Transform(Vector3.Zero, closed);
        var axis = Vector3.Normalize(e.V);
        var about = Matrix4x4.CreateTranslation(-hinge);
        float rad = MathF.PI / 180f;
        var book =
            about
            * Matrix4x4.CreateFromAxisAngle(axis, -19f * t * rad)
            * Matrix4x4.CreateTranslation(hinge + 0.21f * t * e.U);
        boneR = closed * book;
        boneL =
            closed
            * about
            * Matrix4x4.CreateFromAxisAngle(axis, 162f * t * rad)
            * Matrix4x4.CreateTranslation(hinge)
            * book;
    }

    /// <summary>The reflection across x = 0, the books' left-hold plane.</summary>
    static Vector3 Mirror(Vector3 p) => new(-p.X, p.Y, p.Z);

    [Theory]
    [InlineData("BookOfBones", 0.75f)]
    [InlineData("BookOfBones", 1f)]
    [InlineData("Guidebook", 1f)]
    public void LeftPose_IsTheMirrorOfTheRight_ClosedAndOpened(string name, float factor)
    {
        // #221 round 8: with the left hand on a point of cover R by the spine (937851a3) the closed Book of Bones sat
        // 0.0385 m off the right hold's mirror, and the open book's middle (the read point and the front turn's spin
        // target) sat 0.20 m toward the reader instead of half a spread inside the hand: a read started at rest and
        // opened the book into the face (rig: eye to nearest 0.007 m against the right's 0.367). The left hand's bone point and the middle the
        // front turn aims are the right hold's mirror across x = 0 within 0.01 m, closed, opened and on the way.
        var e = Get(name);
        for (int i = 0; i <= 60; i++)
        {
            OpenBones(e, i / 60f, out var boneL, out var boneR);
            BookGrip.Points(e, boneL, boneR, e.U, out var right, out var left, out _);
            var handR = right + e.HandOffset(BookHold.Edge, false, factor);
            var handL = left + e.HandOffset(BookHold.Edge, true, factor);
            var middleR = handR + e.OpenOffset(BookHold.Edge, false, factor);
            var middleL = handL + e.OpenOffset(BookHold.Edge, true, factor);
            // Round 9: the left bone stands exactly the spine standoff further out; only the fist moves.
            var standoff = new Vector3(BookGrip.LeftSpineStandoff / factor, 0f, 0f);
            Assert.True(
                Vector3.Distance(Mirror(handR) - standoff, handL) <= 0.01f,
                $"{name} x{factor} at {i}/60: left hand {handL}, the right's mirror {Mirror(handR)} less the standoff"
            );
            Assert.True(
                Vector3.Distance(Mirror(middleR), middleL) <= 0.01f,
                $"{name} x{factor} at {i}/60: left middle {middleL}, the right's mirror {Mirror(middleR)}"
            );
        }
    }

    [Theory]
    [InlineData("BookOfBones")]
    [InlineData("Guidebook")]
    public void TwoHandGripAxis_KeepsItsDirectionThroughTheOpen(string name)
    {
        // #221 round 8, the two-hand release pop: the two-hand pose lays the book's grip axis (the free hand's point
        // less the main hand's) along the line between the two still hands (TwoHandPose.Solve). With both points on
        // cover R (937851a3) that axis turned with cover R's 19 degrees, so the book turned against the main hand and
        // the release eased it back 0.075-0.098 m (vr.598 runs 17 and 18). On the mirror the axis is the width itself
        // in either hand, through the whole open, and the left steps exactly as the right does.
        var e = Get(name);
        OpenBones(e, 0f, out var l0, out var r0);
        BookGrip.Points(e, l0, r0, e.U, out var right0, out var left0, out _);
        var axis0 = Vector3.Normalize(left0 - right0);
        Vector3 lastLeft = left0,
            lastRight = right0;
        float turn = 0f,
            stepGap = 0f;
        for (int i = 1; i <= 60; i++)
        {
            OpenBones(e, i / 60f, out var boneL, out var boneR);
            BookGrip.Points(e, boneL, boneR, e.U, out var right, out var left, out _);
            turn = MathF.Max(
                turn,
                MathF.Acos(Math.Clamp(Vector3.Dot(axis0, Vector3.Normalize(left - right)), -1f, 1f))
                    * 180f
                    / MathF.PI
            );
            stepGap = MathF.Max(
                stepGap,
                MathF.Abs(Vector3.Distance(lastRight, right) - Vector3.Distance(lastLeft, left))
            );
            lastLeft = left;
            lastRight = right;
        }
        Assert.True(turn <= 1f, $"{name}: the grip axis turned {turn} deg through the open");
        Assert.True(stepGap <= 1e-4f, $"{name}: the left and right steps differ by {stepGap} m");
    }

    [Fact]
    public void EdgePoint_ZeroLengthCoverIsItsSpine()
    {
        var p = new Vector3(0.1f, 0.2f, 0.3f);
        TestUtil.Near(p, BookGrip.EdgePoint(p, p, Vector3.UnitX, 1f));
    }

    // The last keyframe of each open clip (books.py's open_samples[-1], item frame, game size): the live points
    // assumption 7 gives at the pose the book really rests on. A flat 180-degree turn of the closed covers is not that
    // pose: BookOfBones opens 162 degrees with cover R turned 19, and the Guidebook 175 with cover R at 5.
    static void OpenEnd(
        string name,
        out Vector3 right,
        out Vector3 left,
        out Vector3 centre,
        out Vector3 tray
    )
    {
        if (name == "BookOfBones")
        {
            right = new(0.378107f, -0.003340f, 0.051437f);
            left = new(-0.365026f, -0.006573f, 0.057585f);
            centre = new(0.006541f, -0.004956f, 0.054511f);
            tray = new(0.006541f, -0.232041f, -0.066587f);
        }
        else
        {
            right = new(0.406874f, 0.010246f, -0.027796f);
            left = new(-0.406874f, 0.010246f, -0.027796f);
            centre = new(0f, 0.010246f, -0.027796f);
            tray = new(0f, -0.247110f, -0.027796f);
        }
    }

    [Theory]
    [InlineData("BookOfBones", 0.75f)]
    [InlineData("BookOfBones", 1f)]
    [InlineData("Guidebook", 1f)]
    public void OpenOffset_FromTheHandReachesTheOpenCentre(string name, float factor)
    {
        var e = Get(name);
        OpenEnd(name, out var right, out _, out var centre, out var tray);
        TestUtil.Near(tray, BookGrip.TrayPoint(centre, e.V, e.TrayDrop), 0.005f);
        var rest = e.BookRestInItem;
        foreach (bool forLeft in new[] { false, true })
        {
            foreach (var hold in new[] { BookHold.Edge, BookHold.Tray })
            {
                // The left hand holds the right edge's mirror, and its middle is the right one's mirror: within
                // 0.013 m of the open centre, which sits 0.0065 m off x = 0 on BookOfBones.
                var anchor =
                    hold == BookHold.Tray ? tray
                    : forLeft ? BookGrip.LeftOf(right)
                    : right;
                var hand = Vector3.Transform(anchor, rest) + e.HandOffset(hold, forLeft, factor);
                TestUtil.Near(
                    Vector3.Transform(centre, rest),
                    hand + e.OpenOffset(hold, forLeft, factor),
                    forLeft && hold == BookHold.Edge ? 0.015f : 0.005f
                );
            }
        }
    }

    [Theory]
    // books.py's OpenOffset (open centre minus the hand bone), item frame; the left hand's is its mirror.
    [InlineData("BookOfBones", 0.75f, -0.4782f, -0.0016f, 0.0031f, 0.2737f, 0.2021f)]
    [InlineData("BookOfBones", 1f, -0.4516f, -0.0016f, 0.0031f, 0.2563f, 0.1928f)]
    [InlineData("Guidebook", 1f, -0.4869f, 0f, 0f, 0.3169f, 0.0495f)]
    public void OpenOffset_MatchesTheMeasurement(
        string name,
        float factor,
        float rx,
        float ry,
        float rz,
        float ty,
        float tz
    )
    {
        var e = Get(name);
        // books.py measured the edge hand at mid-height: the edge drop lowers the hand, so the centre sits that much
        // higher above it.
        var drop = e.EdgeDrop * Vector3.Normalize(e.V);
        TestUtil.Near(
            new Vector3(rx, ry, rz) + drop,
            e.OpenOffset(BookHold.Edge, false, factor),
            0.001f
        );
        // The left bone stands LeftSpineStandoff further out, so its middle is that much further in from it.
        TestUtil.Near(
            new Vector3(-rx + BookGrip.LeftSpineStandoff / factor, ry, rz) + drop,
            e.OpenOffset(BookHold.Edge, true, factor),
            0.001f
        );
        TestUtil.Near(new Vector3(0f, ty, tz), e.OpenOffset(BookHold.Tray, false, factor), 0.001f);
        TestUtil.Near(new Vector3(0f, ty, tz), e.OpenOffset(BookHold.Tray, true, factor), 0.001f);
    }

    [Fact]
    public void HandOffset_EdgeSeatsTheFistOutsideTheEdgeAtDrawnSize()
    {
        // The bone sits -EdgeInset (drawn) beyond the edge: 0.08 / f at game size, mirrored for the left hand (and
        // LeftSpineStandoff further out), and EdgeDrop below the cover's middle.
        foreach (var name in Books)
        {
            var e = Get(name);
            var drop = e.EdgeDrop * Vector3.Normalize(e.V);
            TestUtil.Near(
                new Vector3(-BookGrip.EdgeInset / 0.75f, 0f, 0f) - drop,
                e.HandOffset(BookHold.Edge, false, 0.75f)
            );
            TestUtil.Near(
                new Vector3(BookGrip.EdgeInset - BookGrip.LeftSpineStandoff, 0f, 0f) - drop,
                e.HandOffset(BookHold.Edge, true, 1f)
            );
        }
        TestUtil.Near(0.08f, -BookGrip.EdgeInset);
    }

    [Theory]
    [InlineData("BookOfBones", 0.75f)]
    [InlineData("BookOfBones", 1f)]
    [InlineData("Guidebook", 1f)]
    public void LeftEdge_StandsOffTheSpine_AndOnlyTheFistMoves(string name, float factor)
    {
        // #221 round 9: the left hand holds the right edge's mirror, beside the spine, where the right hand holds the
        // free edge. vr.504 read the Book of Bones' left forearm 0.022 m deep against a limit of 0.020 at x0.75 (0.017
        // at x1; right 0.009): the left fist sat 0.015 m off the collider's -x face, the right 0.021 off its +x face.
        // The left bone stands 0.006 m (drawn) further out along -u; the middle (the read point and the front turn's
        // spin target) stays the right one's mirror, and the tray is untouched.
        var e = Get(name);
        var right = e.HandOffset(BookHold.Edge, false, factor);
        var left = e.HandOffset(BookHold.Edge, true, factor);
        TestUtil.Near(BookGrip.LeftOf(right) - new Vector3(0.006f / factor, 0f, 0f), left);
        TestUtil.Near(
            BookGrip.LeftOf(right + e.OpenOffset(BookHold.Edge, false, factor)),
            left + e.OpenOffset(BookHold.Edge, true, factor)
        );
        TestUtil.Near(
            e.HandOffset(BookHold.Tray, false, factor),
            e.HandOffset(BookHold.Tray, true, factor)
        );
    }

    [Theory]
    [InlineData("BookOfBones", 0.75f, -0.0466f, -0.0810f)]
    [InlineData("BookOfBones", 1f, -0.0292f, -0.0717f)]
    [InlineData("Guidebook", 1f, -0.0595f, -0.0495f)]
    public void HandOffset_TrayMatchesTheMeasurement(string name, float factor, float y, float z)
    {
        var e = Get(name);
        TestUtil.Near(new Vector3(0f, y, z), e.HandOffset(BookHold.Tray, false, factor), 0.001f);
        TestUtil.Near(new Vector3(0f, y, z), e.HandOffset(BookHold.Tray, true, factor), 0.001f);
    }

    [Fact]
    public void Rotation_PutsTheTubeAndForearmOnTheBookAxes()
    {
        var game = Quaternion.CreateFromYawPitchRoll(0.3f, -0.2f, 0.1f);
        foreach (var name in Books)
        {
            var e = Get(name);
            var edge = e.Rotation(BookHold.Edge, game);
            TestUtil.Near(
                Vector3.Normalize(e.V),
                UnityQuat.Rotate(edge, GripFrame.ThumbSide),
                1e-3f
            );
            TestUtil.Near(Vector3.Normalize(e.U), UnityQuat.Rotate(edge, GripFrame.Forearm), 1e-3f);
            var tray = e.Rotation(BookHold.Tray, game);
            Assert.True(
                MathF.Abs(Vector3.Dot(UnityQuat.Rotate(tray, GripFrame.ThumbSide), e.U)) > 0.999f,
                name
            );
            TestUtil.Near(
                Vector3.Normalize(e.TrayForearm),
                UnityQuat.Rotate(tray, GripFrame.Forearm),
                1e-3f
            );
        }
    }

    /// <summary>The bone in the grip as HandRig builds it with no tweak: the hand frame (+Z along the fingers, +Y to
    /// the thumb side) from the bone's axes, turned into the grip by GripFrame.FromHand. The bone's forward (wrist to
    /// the middle knuckle) is its +Y and its thumb side +Z, HandRig's defaults, so its forearm is -Y.</summary>
    static readonly Quaternion BoneInGrip = UnityQuat.Mul(
        GripFrame.FromHand,
        UnityQuat.Inverse(UnityQuat.LookRotation(Vector3.UnitY, Vector3.UnitZ))
    );

    [Fact]
    public void BoneRotation_LaysTheBonesForearmOnUAndItsThumbOnV()
    {
        // Not the identity: a bone rotation read as a grip rotation flips the forearm.
        Assert.True(MathF.Abs(BoneInGrip.W) < 0.999f);
        var bone = Quaternion.CreateFromYawPitchRoll(0.3f, -0.2f, 0.1f);
        foreach (var name in Books)
        {
            var e = Get(name);
            var edge = e.BoneRotation(BookHold.Edge, bone, BoneInGrip);
            TestUtil.Near(Vector3.Normalize(e.U), UnityQuat.Rotate(edge, -Vector3.UnitY), 1e-3f);
            TestUtil.Near(Vector3.Normalize(e.V), UnityQuat.Rotate(edge, Vector3.UnitZ), 1e-3f);
            // The bug this guards: the grip-frame rotation used as the bone's puts the forearm on -u, into the book.
            TestUtil.Near(
                -Vector3.Normalize(e.U),
                UnityQuat.Rotate(e.Rotation(BookHold.Edge, bone), -Vector3.UnitY),
                1e-3f
            );
            var tray = e.BoneRotation(BookHold.Tray, bone, BoneInGrip);
            TestUtil.Near(
                Vector3.Normalize(e.TrayForearm),
                UnityQuat.Rotate(tray, -Vector3.UnitY),
                1e-3f
            );
            Assert.True(
                MathF.Abs(
                    Vector3.Dot(UnityQuat.Rotate(tray, Vector3.UnitZ), Vector3.Normalize(e.U))
                ) > 0.999f,
                name
            );
        }
    }

    [Fact]
    public void BoneRotation_HoldsForATweakedHandToo()
    {
        // A tweaked hand (HandRig.ControllerToBone's pitch, yaw and roll): whatever bone axes the grip's forearm and
        // tube are, those land on u and v.
        var lr = UnityQuat.Mul(BoneInGrip, UnityQuat.Euler(12f, -20f, 8f));
        var forearm = UnityQuat.Rotate(UnityQuat.Inverse(lr), GripFrame.Forearm);
        var thumb = UnityQuat.Rotate(UnityQuat.Inverse(lr), GripFrame.ThumbSide);
        var bone = Quaternion.CreateFromYawPitchRoll(-0.7f, 0.4f, 0.25f);
        foreach (var name in Books)
        {
            var e = Get(name);
            var edge = e.BoneRotation(BookHold.Edge, bone, lr);
            TestUtil.Near(Vector3.Normalize(e.U), UnityQuat.Rotate(edge, forearm), 1e-3f);
            TestUtil.Near(Vector3.Normalize(e.V), UnityQuat.Rotate(edge, thumb), 1e-3f);
            var tray = e.BoneRotation(BookHold.Tray, bone, lr);
            TestUtil.Near(Vector3.Normalize(e.TrayForearm), UnityQuat.Rotate(tray, forearm), 1e-3f);
        }
    }

    [Fact]
    public void Choose_TakesTheTrayOnlyWhenAllowedAndNearer()
    {
        var edge = new Vector3(0.2f, 0f, 0f);
        var tray = new Vector3(0f, -0.25f, 0f);
        var atTray = tray + new Vector3(0f, -0.05f, 0f);
        Assert.Equal(BookHold.Tray, BookGrip.Choose(atTray, true, edge, tray));
        Assert.Equal(BookHold.Edge, BookGrip.Choose(atTray, false, edge, tray));
        Assert.Equal(BookHold.Edge, BookGrip.Choose(edge, true, edge, tray));
        // A pointed pickup more than PickupOff from the tray keeps the edge, even when the tray is nearer.
        var far = tray + new Vector3(0f, -(BookGrip.PickupOff + 0.01f), 0f);
        Assert.True(Vector3.Distance(far, tray) < Vector3.Distance(far, edge));
        Assert.Equal(BookHold.Edge, BookGrip.Choose(far, true, edge, tray, BookGrip.PickupOff));
        // Without the pickup's cutoff (the free hand's join), nearer wins.
        Assert.Equal(BookHold.Tray, BookGrip.Choose(far, true, edge, tray));
    }

    [Fact]
    public void Sides_EachHandTakesItsOwnEdgeAndBothTheTray()
    {
        var rightEdge = BookGrip.Side(BookHold.Edge, rightEdge: true);
        var leftEdge = BookGrip.Side(BookHold.Edge, rightEdge: false);
        var tray = BookGrip.Side(BookHold.Tray, rightEdge: true);
        Assert.Equal(GripTake.AsAuthored, GripHands.Resolve(rightEdge, takerLeft: false));
        Assert.Equal(GripTake.None, GripHands.Resolve(rightEdge, takerLeft: true));
        Assert.Equal(GripTake.AsAuthored, GripHands.Resolve(leftEdge, takerLeft: true));
        Assert.Equal(GripTake.None, GripHands.Resolve(leftEdge, takerLeft: false));
        Assert.Equal(GripTake.AsAuthored, GripHands.Resolve(tray, takerLeft: false));
        Assert.Equal(GripTake.AsAuthored, GripHands.Resolve(tray, takerLeft: true));
        Assert.Equal(BookGrip.Tray.Hand, BookGrip.Side(BookHold.Tray, rightEdge: false).Hand);
    }

    [Fact]
    public void Sides_OnlyTheTrayIsExclusiveAndNoneMirror()
    {
        Assert.False(BookGrip.RightEdge.Exclusive);
        Assert.False(BookGrip.LeftEdge.Exclusive);
        Assert.True(BookGrip.Tray.Exclusive);
        Assert.False(
            BookGrip.RightEdge.Mirrors || BookGrip.LeftEdge.Mirrors || BookGrip.Tray.Mirrors
        );
    }

    const float Reach = TwoHandPose.SecondGripReach;
    const float Clear = TwoHandPose.LineMainClear;

    static readonly Vector3 Far = new(5f, 5f, 5f);

    [Fact]
    public void JoinRefusal_RuleAAloneIsOccupied()
    {
        var main = new Vector3(0.05f, 0f, 0f);
        Assert.Equal(
            DenyReason.Occupied,
            BookGrip.JoinRefusal(Vector3.Zero, main, BookHold.Tray, Far, 0.1f, Reach, Clear)
        );
        // The same hand by a main hand on an edge, which is not exclusive, is let in.
        Assert.Equal(
            DenyReason.None,
            BookGrip.JoinRefusal(Vector3.Zero, main, BookHold.Edge, Far, 0.1f, Reach, Clear)
        );
    }

    [Fact]
    public void JoinRefusal_RuleBAloneIsOccupied() =>
        Assert.Equal(
            DenyReason.Occupied,
            BookGrip.JoinRefusal(
                Vector3.Zero,
                Far,
                BookHold.Edge,
                new Vector3(0f, 0.05f, 0f),
                0.1f,
                Reach,
                Clear
            )
        );

    [Fact]
    public void JoinRefusal_RuleCAloneIsOutOfReach() =>
        Assert.Equal(
            DenyReason.OutOfReach,
            BookGrip.JoinRefusal(Vector3.Zero, Far, BookHold.Edge, Far, 0.3f, Reach, Clear)
        );

    [Fact]
    public void JoinRefusal_RulesAreTestedInOrder()
    {
        // Every rule holds: (a) wins; without (a), (b) wins.
        var near = new Vector3(0.05f, 0f, 0f);
        Assert.Equal(
            DenyReason.Occupied,
            BookGrip.JoinRefusal(Vector3.Zero, near, BookHold.Tray, near, 0.3f, Reach, Clear)
        );
        Assert.Equal(
            DenyReason.Occupied,
            BookGrip.JoinRefusal(Vector3.Zero, near, BookHold.Edge, near, 0.3f, Reach, Clear)
        );
    }

    /// <summary>The live hand points of a pose: the cover points, then the hand offset at <paramref name="factor"/>.</summary>
    static void HandPoints(
        BookGripEntry e,
        float degrees,
        float factor,
        out Vector3 right,
        out Vector3 left,
        out Vector3 trayR,
        out Vector3 trayL
    )
    {
        var closed = ClosedBoneMatrix(e);
        var hinge = Vector3.Transform(Vector3.Zero, closed);
        var boneL =
            closed
            * Matrix4x4.CreateTranslation(-hinge)
            * Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(e.V), degrees * MathF.PI / 180f)
            * Matrix4x4.CreateTranslation(hinge);
        BookGrip.Points(e, boneL, closed, e.U, out var r, out var l, out var c);
        var tray = BookGrip.TrayPoint(c, e.V, e.TrayDrop);
        right = r + e.HandOffset(BookHold.Edge, false, factor);
        left = l + e.HandOffset(BookHold.Edge, true, factor);
        trayR = tray + e.HandOffset(BookHold.Tray, false, factor);
        trayL = tray + e.HandOffset(BookHold.Tray, true, factor);
    }

    [Theory]
    [InlineData("BookOfBones", 0.75f)]
    [InlineData("BookOfBones", 1f)]
    public void TwoHandOpen_EitherMainHand_StaysOnItsLivePoint_AndTheLeftStepsNoFaster(
        string name,
        float factor
    )
    {
        // vr.598 read the left main hand 0.064 m off its live point and the right 0.019 (#221, round 5). Through the
        // driver's own two-hand chain (AvatarPoseDriver.FollowBookGrips, then TwoHandPose.Solve with holdFirst), with
        // still hands mirrored across the body, the main hand stays on its live point exactly for either hand: the
        // shared math has no mirror error. What differed was the book: the left outer edge rides cover L, which
        // swings, and stepped about four times as far per frame as the right edge. The left hand now holds the right
        // edge's mirror (round 8), which cover R carries, so its point steps exactly as the right edge does.
        var e = Get(name);
        float[] largest = new float[2];
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 1;
            float side = left ? -1f : 1f;
            var hand1 = new Vector3(0.25f * side, 1f, 0.4f);
            var hand2 = new Vector3(-0.25f * side, 1f, 0.4f);
            HandPoints(e, 0f, factor, out var r0, out var l0, out _, out _);
            var pivot0 = left ? l0 : r0;
            var main0 = pivot0;
            var axis = Vector3.Normalize(hand2 - hand1);
            var up = Vector3.UnitY;
            var last = pivot0;
            for (float deg = 0f; deg <= 162f; deg += 162f / 60f)
            {
                HandPoints(e, deg, factor, out var r, out var l, out _, out _);
                var pivot = left ? l : r;
                var free = left ? r : l;
                var grip1 = main0 + (pivot - pivot0);
                var grip2 = pivot + (free - pivot) * factor;
                TwoHandPose.Solve(
                    hand1,
                    hand2,
                    Vector3.UnitY,
                    Vector3.UnitY,
                    grip1,
                    grip2,
                    -e.N,
                    ref axis,
                    ref up,
                    out var pos,
                    out var rot,
                    holdFirst: true
                );
                TestUtil.Near(hand1, pos + UnityQuat.Rotate(rot, pivot), 1e-4f);
                largest[h] = MathF.Max(largest[h], Vector3.Distance(pivot, last));
                last = pivot;
            }
        }
        Assert.True(
            largest[1] <= largest[0] + 1e-4f,
            $"left step {largest[1]} against right {largest[0]}"
        );
    }

    /// <summary>What a free hand at <paramref name="hand"/> is refused, with the offered points of assumption 6: its
    /// own edge, plus the tray unless the main hand's point is exclusive.</summary>
    static DenyReason Refusal(
        BookGripEntry e,
        float degrees,
        float factor,
        bool primaryLeft,
        BookHold main,
        Vector3 hand,
        float reach,
        float clear
    )
    {
        HandPoints(e, degrees, factor, out var right, out var left, out var trayR, out var trayL);
        bool freeLeft = !primaryLeft;
        var mainFist =
            main == BookHold.Tray ? (primaryLeft ? trayL : trayR)
            : primaryLeft ? left
            : right;
        var own = freeLeft ? left : right;
        var wrong = freeLeft ? right : left;
        float gap = Vector3.Distance(hand, own);
        if (!BookGrip.Side(main, !primaryLeft).Exclusive)
            gap = MathF.Min(gap, Vector3.Distance(hand, freeLeft ? trayL : trayR));
        return BookGrip.JoinRefusal(hand, mainFist, main, wrong, gap, reach, clear);
    }

    [Fact]
    public void JoinRefusal_OwnPointsAreNeverRefused()
    {
        foreach (var name in Books)
        {
            var e = Get(name);
            foreach (float factor in new[] { 0.75f, 1f })
            {
                float reach = Reach / factor,
                    clear = Clear / factor;
                foreach (float deg in new[] { 0f, 90f, 180f })
                {
                    HandPoints(
                        e,
                        deg,
                        factor,
                        out var right,
                        out var left,
                        out var trayR,
                        out var trayL
                    );
                    foreach (bool primaryLeft in new[] { false, true })
                    {
                        var own = primaryLeft ? right : left;
                        var tray = primaryLeft ? trayR : trayL;
                        foreach (var main in new[] { BookHold.Edge, BookHold.Tray })
                        {
                            string what =
                                $"{name} f{factor} {deg} deg, primaryLeft {primaryLeft}, main {main}";
                            Assert.Equal(
                                DenyReason.None,
                                Refusal(e, deg, factor, primaryLeft, main, own, reach, clear)
                            );
                            // A free tray: the main hand is on its edge.
                            if (main == BookHold.Edge)
                                Assert.True(
                                    Refusal(e, deg, factor, primaryLeft, main, tray, reach, clear)
                                        == DenyReason.None,
                                    what + ", tray"
                                );
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void JoinRefusal_TheLeftHandAtTheRightEdgeIsOccupied()
    {
        foreach (var name in Books)
        {
            var e = Get(name);
            HandPoints(e, 0f, 1f, out var right, out _, out _, out _);
            foreach (var main in new[] { BookHold.Edge, BookHold.Tray })
                Assert.Equal(
                    DenyReason.Occupied,
                    Refusal(e, 0f, 1f, false, main, right, Reach, Clear)
                );
        }
    }

    [Fact]
    public void JoinRefusal_AHandFarFromEveryOfferedPointIsOutOfReach()
    {
        foreach (var name in Books)
        {
            var e = Get(name);
            HandPoints(e, 0f, 1f, out _, out var left, out _, out _);
            // 0.3 m beyond the left edge, away from the right edge, the tray and the main fist.
            var hand = left - 0.3f * Vector3.Normalize(e.U);
            Assert.Equal(
                DenyReason.OutOfReach,
                Refusal(e, 0f, 1f, false, BookHold.Edge, hand, Reach, Clear)
            );
        }
    }

    [Fact]
    public void JoinRefusal_DrawnShrinkWidensReachAndClear()
    {
        // BookOfBones drawn at 0.75: the ring's 0.25 m drawn is 0.333 m at game size.
        var e = Get("BookOfBones");
        const float f = 0.75f;
        float reach = Reach / f,
            clear = Clear / f;
        HandPoints(e, 0f, f, out _, out var left, out _, out _);
        var away = -Vector3.Normalize(e.U);
        Assert.Equal(
            DenyReason.None,
            Refusal(e, 0f, f, false, BookHold.Edge, left + 0.30f * away, reach, clear)
        );
        Assert.Equal(
            DenyReason.OutOfReach,
            Refusal(e, 0f, f, false, BookHold.Edge, left + 0.35f * away, reach, clear)
        );
        // Unscaled, the same 0.30 m is out of reach.
        Assert.Equal(
            DenyReason.OutOfReach,
            Refusal(e, 0f, f, false, BookHold.Edge, left + 0.30f * away, Reach, Clear)
        );
    }
}
