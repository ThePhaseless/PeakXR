using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// A held item with both hands on it sits between them: the middle of its two grips on the middle of the two hands,
/// its grip-to-grip axis along the hand-to-hand axis, and its roll about that axis read from both hands. When the
/// real hands are farther apart or closer than the grips, each hand is off its grip by half the difference, so neither
/// hand is exact while the other carries all the error; a book is the exception, its main hand exact
/// (<see cref="Solve"/>'s <c>holdFirst</c>). The roll is each hand's own "up" captured at the join
/// (<see cref="Capture"/>) and summed, so turning both wrists rolls the item with them and turning one rolls it half
/// as far. The main hand still drives use and handoff (<see cref="HoldHands"/>); only the pose changes.
/// </summary>
public static class TwoHandPose
{
    /// <summary>Hands closer than this (metres) give no usable axis: the last one holds.</summary>
    public const float MinSpacing = 0.03f;

    /// <summary>How far from the item's second grip (metres) a closing hand snaps onto it, the same reach the grip
    /// takes it at (PhysicalInteraction.SecondGripReach).</summary>
    public const float SecondGripReach = 0.25f;

    /// <summary>
    /// The item's pose with its grips <paramref name="grip1"/> and <paramref name="grip2"/> (item frame) held by hands
    /// at <paramref name="hand1"/> and <paramref name="hand2"/>. <paramref name="up1"/> and <paramref name="up2"/> are
    /// each hand's captured up in the world now; <paramref name="upLocal"/> is the item direction across its grip axis
    /// that follows them. <paramref name="axis"/> and <paramref name="up"/> carry the last good hand-to-hand axis and
    /// up: they are kept when the hands meet or their ups run along the axis, and updated otherwise. With
    /// <paramref name="holdFirst"/> the first grip sits on the first hand and the second grip takes the whole spacing
    /// mismatch (the turn is the same): a book's spread grows between still hands as it opens, and the hand holding it
    /// stays on its point while the free hand takes the slide (#221).
    /// </summary>
    public static void Solve(
        Vector3 hand1,
        Vector3 hand2,
        Vector3 up1,
        Vector3 up2,
        Vector3 grip1,
        Vector3 grip2,
        Vector3 upLocal,
        ref Vector3 axis,
        ref Vector3 up,
        out Vector3 pos,
        out Quaternion rot,
        bool holdFirst = false
    )
    {
        var span = hand2 - hand1;
        if (span.Length() >= MinSpacing)
            axis = Vector3.Normalize(span);
        var across = Across(up1 + up2, axis);
        if (across.LengthSquared() > 1e-4f)
            up = Vector3.Normalize(across);
        else
        {
            // No roll to read: the last up, kept square to the axis.
            var kept = Across(up, axis);
            up = kept.LengthSquared() > 1e-8f ? Vector3.Normalize(kept) : AnyAcross(axis);
        }
        var a = grip2 - grip1;
        a = a.LengthSquared() > 1e-8f ? Vector3.Normalize(a) : new Vector3(1f, 0f, 0f);
        rot = Quaternion.Normalize(
            UnityQuat.Mul(Basis(axis, up), Quaternion.Inverse(Basis(a, UpLocal(a, upLocal))))
        );
        pos = holdFirst
            ? hand1 - UnityQuat.Rotate(rot, grip1)
            : (hand1 + hand2) * 0.5f - UnityQuat.Rotate(rot, (grip1 + grip2) * 0.5f);
    }

    /// <summary>
    /// At the join: the world up across <paramref name="axis"/> (the hands' axis) that keeps
    /// <paramref name="upLocal"/> of the item, held at <paramref name="itemRot"/> by one hand, where that hold showed
    /// it (an item's front stays toward the eyes), and that up in each hand's own frame
    /// (<paramref name="v1"/>, <paramref name="v2"/>), which <see cref="Solve"/> turns with the hands.
    /// </summary>
    public static void Capture(
        Quaternion itemRot,
        Vector3 upLocal,
        Vector3 axis,
        Quaternion hand1,
        Quaternion hand2,
        out Vector3 v1,
        out Vector3 v2,
        out Vector3 up
    )
    {
        var across = Across(UnityQuat.Rotate(itemRot, upLocal), axis);
        up = across.LengthSquared() > 1e-8f ? Vector3.Normalize(across) : AnyAcross(axis);
        v1 = UnityQuat.Rotate(Quaternion.Inverse(hand1), up);
        v2 = UnityQuat.Rotate(Quaternion.Inverse(hand2), up);
    }

    /// <summary>The unit direction across <paramref name="axisLocal"/> nearest <paramref name="preferred"/> (an
    /// item's front, else its up); any direction across it when the two are parallel.</summary>
    public static Vector3 UpLocal(Vector3 axisLocal, Vector3 preferred)
    {
        var across = Across(preferred, axisLocal);
        return across.LengthSquared() > 1e-6f ? Vector3.Normalize(across) : AnyAcross(axisLocal);
    }

    /// <summary>Where the second hand holds the item (item frame): its grip when the hand closed within
    /// <paramref name="reach"/> of it, else where the hand closed, on the item's body.</summary>
    public static Vector3 SecondGrip(Vector3 hand, bool hasGrip, Vector3 grip, float reach) =>
        hasGrip && Vector3.DistanceSquared(hand, grip) <= reach * reach ? grip : hand;

    /// <summary>Spacing (metres) of the walk along a second-grip line (<see cref="LineExtent"/>).</summary>
    public const float LineStep = 0.02f;

    /// <summary>How far (metres) the walk goes each way from <c>Hand_L</c> at most.</summary>
    public const float LineMaxRun = 0.6f;

    /// <summary>How much farther off the item (metres) a fist on the line may sit than the game grip's own fist.</summary>
    public const float LineGapSlack = 0.01f;

    /// <summary>How near (metres) along the line the second fist may come to the main one, unless the game grips are
    /// closer still.</summary>
    public const float LineMainClear = 0.10f;

    /// <summary>A walked line shorter than this (metres) is no line: the single <c>Hand_L</c> grip stays.</summary>
    public const float LineMinLength = 0.06f;

    /// <summary>A game grip whose own fist is farther off the item than this (metres) gets no line: with nothing
    /// under the fist every step reads as near as the grip (the Glider's, 0.270 m off its collider when the walk read
    /// colliders, walked the whole 1.2 m).</summary>
    public const float LineMaxGap = 0.10f;

    /// <summary>
    /// A fist slid along the line still holds the item: no farther off than the game grip's fist
    /// (<paramref name="gap0"/>, itself within <see cref="LineMaxGap"/>) plus <see cref="LineGapSlack"/>, and not
    /// inside it (a gap of 0) unless the game grip already is, since the surface's closest point reads 0 anywhere
    /// inside it (table or collider).
    /// </summary>
    public static bool LineFistOk(float gap, float gap0) =>
        gap0 <= LineMaxGap && gap <= gap0 + LineGapSlack && (gap > 0f || gap0 <= 0.001f);

    /// <summary>
    /// A fist slid along the line stays on its side of the main fist, at least as far along the line as the game grip
    /// sits (<paramref name="along0"/>) or <see cref="LineMainClear"/>, whichever is less. With the game grips level
    /// along the line there is no side to keep: false.
    /// </summary>
    public static bool LineClearOfMain(float along, float along0) =>
        MathF.Abs(along0) >= 0.001f
        && along * MathF.Sign(along0) >= MathF.Min(MathF.Abs(along0), LineMainClear);

    /// <summary>
    /// The run of a second-grip line (<paramref name="lo"/> &lt;= 0 &lt;= <paramref name="hi"/>, metres from
    /// <c>Hand_L</c>): from 0 out each way in <see cref="LineStep"/> steps up to <see cref="LineMaxRun"/>, ending at
    /// the last step before the first one <paramref name="ok"/> refuses. Both 0 when the grip itself is refused.
    /// </summary>
    public static void LineExtent(Func<float, bool> ok, out float lo, out float hi)
    {
        lo = 0f;
        hi = 0f;
        if (!ok(0f))
            return;
        var steps = (int)MathF.Round(LineMaxRun / LineStep);
        for (var i = 1; i <= steps && ok(i * LineStep); i++)
            hi = i * LineStep;
        for (var i = 1; i <= steps && ok(-i * LineStep); i++)
            lo = -i * LineStep;
    }

    /// <summary>Where <see cref="LineExtentSteps"/> leaves its run: <see cref="Lo"/> &lt;= 0 &lt;= <see cref="Hi"/>,
    /// metres.</summary>
    public sealed class LineRun
    {
        public float Lo;
        public float Hi;
    }

    /// <summary>
    /// <see cref="LineExtent"/> one probe at a time, so a long walk can be spread over frames: each step that
    /// <c>MoveNext</c> reports runs one <paramref name="ok"/> call, in the same order, and once it reports none
    /// <paramref name="run"/> holds the same ends.
    /// </summary>
    public static IEnumerator<int> LineExtentSteps(Func<float, bool> ok, LineRun run)
    {
        run.Lo = 0f;
        run.Hi = 0f;
        bool pass = ok(0f);
        yield return 0;
        if (!pass)
            yield break;
        var steps = (int)MathF.Round(LineMaxRun / LineStep);
        for (var i = 1; i <= steps; i++)
        {
            pass = ok(i * LineStep);
            yield return i;
            if (!pass)
                break;
            run.Hi = i * LineStep;
        }
        for (var i = 1; i <= steps; i++)
        {
            pass = ok(-i * LineStep);
            yield return -i;
            if (!pass)
                break;
            run.Lo = -i * LineStep;
        }
    }

    /// <summary>Where the second hand holds the item (item frame) when its grip is the segment
    /// [<paramref name="a"/>, <paramref name="b"/>]: the nearest point of it when the hand closed within
    /// <paramref name="reach"/> of that point, else where the hand closed. With a == b this is
    /// <see cref="SecondGrip"/>.</summary>
    public static Vector3 SecondGripOnLine(
        Vector3 hand,
        bool hasGrip,
        Vector3 a,
        Vector3 b,
        float reach
    ) => SecondGrip(hand, hasGrip, NearestOnLine(hand, a, b), reach);

    /// <summary>How far off the item's drawn surface (metres) a joined second fist rests (#452):
    /// <see cref="GripFit.CloseInGap"/>, the 0.03 m the grip fit seats fists at and #452 closes on (the game's own
    /// second fists: median 0.029, hold-points.csv), plus 1 mm, because self-tests vr.14e and vr.14f read the seat
    /// again through world-space floats and a seat of exactly 0.03 would read just under it there.</summary>
    public const float FistClear = GripFit.CloseInGap + 0.001f;

    /// <summary>The step (metres) <see cref="FistOut"/> marches the fist by: the surface measure reads 0 with no
    /// direction anywhere inside the item, so the way out is walked, not solved.</summary>
    public const float OutStep = 0.005f;

    /// <summary>How far (metres) <see cref="FistOut"/> marches along one way at most. The wrist itself may sit inside the
    /// collider (AncientIdol, Bugle_Scoutmaster Variant), which leaves only the way back along the hand: at most 0.293 m
    /// to leave the item's box in vr.14f's joins. The way with the fewest steps wins, so the length changes only a hand
    /// that no shorter way clears.</summary>
    public const float OutMaxRun = 0.30f;

    /// <summary>A way shorter than this (metres) has no direction to march: a point inside the item is its own
    /// nearest surface point.</summary>
    public const float WayMin = 0.001f;

    /// <summary>
    /// How far to draw a joined second hand so its fist rests <see cref="FistClear"/> off the item (#452): zero when
    /// <paramref name="gapAt"/> reads the fist already clear or nothing to measure (NaN, infinite), else the fist
    /// marched in <see cref="OutStep"/> steps up to <see cref="OutMaxRun"/> along each of <paramref name="ways"/>
    /// (any length; under <see cref="WayMin"/> skipped), taking the way that clears in the fewest steps, the earlier
    /// on a tie. <paramref name="way"/> is its index, -1 when the hand stays as it closed (also when no way clears).
    /// </summary>
    public static Vector3 FistOut(
        Vector3 fist,
        Vector3[] ways,
        Func<Vector3, float> gapAt,
        out int way
    )
    {
        way = -1;
        // Negated: a NaN or infinite gap (nothing to measure) moves nothing.
        if (!(gapAt(fist) < FistClear))
            return Vector3.Zero;
        var best = (int)MathF.Round(OutMaxRun / OutStep) + 1;
        var dir = Vector3.Zero;
        for (var i = 0; i < ways.Length; i++)
        {
            if (ways[i].Length() < WayMin)
                continue;
            var u = Vector3.Normalize(ways[i]);
            for (var k = 1; k < best; k++)
            {
                if (gapAt(fist + k * OutStep * u) >= FistClear)
                {
                    best = k;
                    way = i;
                    dir = u;
                    break;
                }
            }
        }
        return dir * (way < 0 ? 0f : best * OutStep);
    }

    /// <summary>The point of the segment [<paramref name="a"/>, <paramref name="b"/>] nearest <paramref name="p"/>:
    /// where a hand closing at <paramref name="p"/> takes a second-grip line.</summary>
    public static Vector3 NearestOnLine(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var len2 = ab.LengthSquared();
        var t = len2 > 1e-12f ? Math.Clamp(Vector3.Dot(p - a, ab) / len2, 0f, 1f) : 0f;
        return a + t * ab;
    }

    /// <summary>How far the item has gone from its one-hand pose to the two-hand one, <paramref name="since"/> seconds
    /// after the join: eased over <see cref="HoldHands.EaseSeconds"/>, 0 before it.</summary>
    public static float Weight(float since) =>
        since <= 0f ? 0f : HoldHands.Ease(since, HoldHands.EaseSeconds);

    /// <summary>The pose <paramref name="w"/> of the way from (<paramref name="aPos"/>, <paramref name="aRot"/>) to
    /// (<paramref name="bPos"/>, <paramref name="bRot"/>).</summary>
    public static void Blend(
        Vector3 aPos,
        Quaternion aRot,
        Vector3 bPos,
        Quaternion bRot,
        float w,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        w = Math.Clamp(w, 0f, 1f);
        pos = Vector3.Lerp(aPos, bPos, w);
        rot = Quaternion.Normalize(Quaternion.Slerp(aRot, bRot, w));
    }

    /// <summary>Where a hand was put (<paramref name="grip"/>, <paramref name="gripRot"/>), in the frame of the bone
    /// it was given: a release eases the hand out from there (<see cref="ReleaseGrip"/>) while the controller moves.</summary>
    public static void GripOff(
        Vector3 bone,
        Quaternion boneRot,
        Vector3 grip,
        Quaternion gripRot,
        out Vector3 off,
        out Quaternion offRot
    )
    {
        var inv = Quaternion.Inverse(boneRot);
        off = UnityQuat.Rotate(inv, grip - bone);
        offRot = Quaternion.Normalize(UnityQuat.Mul(inv, gripRot));
    }

    /// <summary>The main hand eased off its two-hand grip (<see cref="GripOff"/>) onto its bone as the release's
    /// handoff ease runs (<paramref name="handoff"/> 0: on the grip, 1: on the bone). The welded item turns with the
    /// hand, so dropping the grip in one tick turned it in one frame (#288).</summary>
    public static void ReleaseGrip(
        Vector3 bone,
        Quaternion boneRot,
        Vector3 off,
        Quaternion offRot,
        float handoff,
        out Vector3 pos,
        out Quaternion rot
    ) =>
        Blend(
            bone,
            boneRot,
            bone + UnityQuat.Rotate(boneRot, off),
            UnityQuat.Mul(boneRot, offRot),
            1f - handoff,
            out pos,
            out rot
        );

    private static Vector3 Across(Vector3 v, Vector3 axis) => v - Vector3.Dot(v, axis) * axis;

    private static Vector3 AnyAcross(Vector3 axis)
    {
        var c = Vector3.Cross(axis, new Vector3(0f, 1f, 0f));
        if (c.LengthSquared() < 1e-4f)
            c = Vector3.Cross(axis, new Vector3(0f, 0f, 1f));
        return Vector3.Normalize(c);
    }

    /// <summary>The rotation taking +X to <paramref name="x"/> and +Y to <paramref name="y"/> (orthonormal).</summary>
    private static Quaternion Basis(Vector3 x, Vector3 y)
    {
        var z = Vector3.Cross(x, y);
        var m = new Matrix4x4(
            x.X,
            x.Y,
            x.Z,
            0f,
            y.X,
            y.Y,
            y.Z,
            0f,
            z.X,
            z.Y,
            z.Z,
            0f,
            0f,
            0f,
            0f,
            1f
        );
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }
}
