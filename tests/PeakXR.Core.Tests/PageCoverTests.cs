namespace PeakXR.Core.Tests;

/// <summary>
/// The page-view's cover model (self-test <c>SelfTestRunner.PageView</c>, #221), mirrored here in System.Numerics with
/// its constants: which page samples a drawn arm, palm or fist hides from the eye. The self-test copy stays Unity-only
/// so the same file measures master's page; these tests pin its geometry against the poses the rig ran.
/// </summary>
public class PageCoverTests
{
    // SelfTestRunner.PageView's capsules and thresholds, metres, at Avatar.HandScale 1.
    const float ForearmRadius = 0.045f;
    const float PalmRadius = 0.055f;
    const float FistRadius = 0.065f;
    const float FistHalfLength = 0.035f;
    const float FistBack = 0.025f;
    const float RayStop = 0.005f;
    const float CoverSlack = 0.02f;
    const float WristBack = 0.07f;

    /// <summary>A stand-in for the drawn elbow: the forearm runs this far back along the grip's forearm axis, toward
    /// the eyes in every pose here, the worst case for a page beside the hand.</summary>
    const float ForearmLength = 0.25f;

    static readonly Vector3 Eye = Vector3.Zero;
    static readonly Vector3 Up = Vector3.UnitY;

    /// <summary>How far the capsule a-b of radius r stays off the line from the eye to page point p, stopped
    /// <see cref="RayStop"/> short of the page (PageView.PageMiss); negative when it reaches into that line.</summary>
    static float Miss(Vector3 p, Vector3 a, Vector3 b, float r)
    {
        var to = p - Eye;
        float length = to.Length();
        var end = Eye + to * ((length - RayStop) / length);
        return SegmentDistance(Eye, end, a, b) - r;
    }

    static float SegmentDistance(Vector3 p0, Vector3 p1, Vector3 q0, Vector3 q1)
    {
        var d1 = p1 - p0;
        var d2 = q1 - q0;
        var r = p0 - q0;
        float a = Vector3.Dot(d1, d1);
        float e = Vector3.Dot(d2, d2);
        float f = Vector3.Dot(d2, r);
        float c = Vector3.Dot(d1, r);
        float b = Vector3.Dot(d1, d2);
        float denom = a * e - b * b;
        float s = denom > 1e-10f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
        float t = e > 1e-10f ? (b * s + f) / e : 0f;
        if (t < 0f)
        {
            t = 0f;
            s = Math.Clamp(-c / a, 0f, 1f);
        }
        else if (t > 1f)
        {
            t = 1f;
            s = Math.Clamp((b - c) / a, 0f, 1f);
        }
        return Vector3.Distance(p0 + d1 * s, q0 + d2 * t);
    }

    /// <summary>The hand's capsules for a controller at <paramref name="grip"/>, turned <paramref name="rot"/>
    /// (PageView.PageArm): the forearm from the wrist bone, the palm from the wrist to the fist, the fist along the
    /// handle a little toward the back of the hand.</summary>
    static (Vector3 A, Vector3 B, float R)[] Hand(Vector3 grip, Quaternion rot, bool left)
    {
        var wrist = grip + UnityQuat.Rotate(rot, GripFrame.Forearm * WristBack);
        var fist = grip + UnityQuat.Rotate(rot, GripFrame.BackOfHand(left) * FistBack);
        var along = UnityQuat.Rotate(rot, GripFrame.ThumbSide * FistHalfLength);
        return
        [
            (
                wrist,
                wrist + UnityQuat.Rotate(rot, GripFrame.Forearm * ForearmLength),
                ForearmRadius
            ),
            (wrist, fist, PalmRadius),
            (fist - along, fist + along, FistRadius),
        ];
    }

    /// <summary>The least margin of the page's 9 x 6 sample grid against <paramref name="capsules"/> (PageView), and
    /// how many samples they cover past <see cref="CoverSlack"/>.</summary>
    static float Least(
        Vector3 centre,
        Quaternion rot,
        Vector2 half,
        (Vector3 A, Vector3 B, float R)[] capsules,
        out int covered
    )
    {
        float least = float.PositiveInfinity;
        covered = 0;
        for (int i = 0; i < 9; i++)
        for (int j = 0; j < 6; j++)
        {
            var local = new Vector3(
                ((i + 0.5f) / 9f * 2f - 1f) * half.X,
                ((j + 0.5f) / 6f * 2f - 1f) * half.Y,
                0f
            );
            var p = centre + UnityQuat.Rotate(rot, local);
            float m = float.PositiveInfinity;
            foreach (var (a, b, r) in capsules)
                m = MathF.Min(m, Miss(p, a, b, r));
            least = MathF.Min(least, m);
            if (m < -CoverSlack)
                covered++;
        }
        return least;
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
    public void AFistWhoseAxisLiesInThePagesPlane_CoversWhatItsSurfaceReaches()
    {
        // The axis 0.03 m past the page's right edge, in its plane: nearest at the page itself, which the old measure
        // (closest approach at or past the page: never covering) could not see. Its surface reaches the last column.
        var centre = new Vector3(0f, 0f, 0.4f);
        var capsule = new[] { (new Vector3(0.23f, 0f, 0.4f), new Vector3(0.35f, 0f, 0.4f), 0.07f) };
        float least = Least(centre, Quaternion.Identity, new Vector2(0.2f, 0.15f), capsule, out _);
        Assert.True(least < 0f, $"{least}");
        // Behind the page by more than its radius, the same capsule hides nothing.
        var behind = new[] { (new Vector3(0.1f, 0f, 0.5f), new Vector3(0.3f, 0f, 0.5f), 0.07f) };
        Assert.True(
            Least(centre, Quaternion.Identity, new Vector2(0.2f, 0.15f), behind, out _) > 0f
        );
    }

    [Fact]
    public void D2346377_Vr70_TheFreeArmCoveredThePassport_TheHoldingHandDidNot()
    {
        // 1a98e41f's vr.70 shot (d2346377 poses the passport alike) showed the free hand and the closed passport item
        // in the right fist over the page, 0.66 m out. In this model the free arm reaches into the page's lines; the
        // holding hand's capsules, its bone 0.08 m outside the edge in the page's plane, stay clear. What lay over the
        // page's corner there is the closed item, which the self-test reads from its renderers (PageView.PageItem) and
        // the hand now hides while the page is open (HeldPassport.HideWhileOpen): only the rig shows its depth.
        RigStart(false, out var grip, out var rot);
        var bone = grip + UnityQuat.Rotate(rot, GripFrame.Forearm * WristBack);
        EdgeHoldThen(bone, false, PassportHalf, out var centre, out var page);
        Assert.InRange(centre.Length(), 0.6f, 0.7f);
        RigStart(true, out var freeGrip, out var freeRot);
        float free = Least(
            centre,
            page,
            PassportHalf,
            Hand(freeGrip, freeRot, true),
            out int hidden
        );
        float holding = Least(centre, page, PassportHalf, Hand(grip, rot, false), out int held);
        Assert.True(free < -CoverSlack && hidden >= 1, $"free arm {free} m, {hidden} samples");
        Assert.True(
            holding > -CoverSlack && held == 0,
            $"holding hand {holding} m, {held} samples"
        );
    }

    /// <summary>How far the box <paramref name="half"/> about <paramref name="centre"/> (world axes) stays off the line
    /// from the eye to <paramref name="p"/> stopped short of the page (PageView.PageBoxMiss): the least growth at which
    /// they touch, by halving between -0.1 and 0.2 m.</summary>
    static float BoxMiss(Vector3 p, Vector3 centre, Vector3 half)
    {
        var to = p - Eye;
        float length = to.Length();
        var end = Eye + to * ((length - RayStop) / length);
        float lo = -0.1f,
            hi = 0.2f;
        if (!Hits(end, half + new Vector3(hi)))
            return float.PositiveInfinity;
        if (Hits(end, half + new Vector3(lo)))
            return lo;
        for (int i = 0; i < 14; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (Hits(end, half + new Vector3(mid)))
                hi = mid;
            else
                lo = mid;
        }
        return hi;

        bool Hits(Vector3 b, Vector3 h)
        {
            h = Vector3.Max(h, Vector3.Zero);
            float t0 = 0f,
                t1 = 1f;
            var d = b - Eye;
            var from = Eye - centre;
            for (int axis = 0; axis < 3; axis++)
            {
                float f = from[axis],
                    along = d[axis],
                    size = h[axis];
                if (MathF.Abs(along) < 1e-9f)
                {
                    if (MathF.Abs(f) > size)
                        return false;
                    continue;
                }
                float near = (-size - f) / along;
                float far = (size - f) / along;
                if (near > far)
                    (near, far) = (far, near);
                t0 = MathF.Max(t0, near);
                t1 = MathF.Min(t1, far);
                if (t0 > t1)
                    return false;
            }
            return true;
        }
    }

    [Fact]
    public void AHeldItemsBox_InFrontOfThePage_CoversIt_BehindItHidesNothing()
    {
        // A closed passport drawn 0.12 x 0.16 x 0.015 m over the page's lower-right corner sample, 0.03 m in front of
        // the page: its outline reaches 0.03 m past that sample's line (thin as it is, a side shrunk to nothing stays a
        // face). 0.03 m behind the page it never touches a line that stops short of the page.
        var p = new Vector3(0.18f, -0.08f, 0.5f);
        var half = new Vector3(0.06f, 0.08f, 0.0075f);
        Assert.True(BoxMiss(p, new Vector3(0.2f, -0.06f, 0.47f), half) < -CoverSlack);
        Assert.True(BoxMiss(p, new Vector3(0.2f, -0.06f, 0.53f), half) > 0f);
        // Beside the line by 0.05 m, in front: clear by about that much.
        float beside = BoxMiss(p, new Vector3(0.18f + 0.06f + 0.05f * 1.06f, -0.08f, 0.47f), half);
        Assert.InRange(beside, 0.04f, 0.06f);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void TheEdgeHoldAtTheNaturalHold_LeavesThePageUncovered(bool left, bool passport)
    {
        // The holding hand at the natural hold (vr.70, vr.598), the free one parked out of view: no sample covered.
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
        float least = Least(centre, page, half * scale, Hand(grip, rot, left), out int covered);
        Assert.True(covered == 0 && least > 0f, $"{least} m, {covered} samples");
    }
}
