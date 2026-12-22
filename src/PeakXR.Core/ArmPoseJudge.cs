using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Pass rules for a drawn arm in one pose (the self-test's arm pose sweep): nobody watches the arms during that run,
/// so "the elbow bends the right way, nothing is wrung or inside the body" has to be read off the joints. Each limit
/// says why it has that value; the numbers the driver already works to (<see cref="ArmTwist.MaxElbow"/>) are
/// reused so the judge and the arm agree.
/// </summary>
public static class ArmPoseJudge
{
    /// <summary>Elbow offset (m) off the shoulder-hand line below which the arm is straight and its bend direction
    /// is noise (vr.08's <c>MinJudgedBend</c>).</summary>
    public const float MinBend = 0.03f;

    /// <summary>Most the bend direction may turn between two rendered frames, degrees, over what the arm's own
    /// turn excuses (<see cref="FlipPerArmTurn"/>). A flipped elbow turns 90 to 180 degrees in one frame; the slow
    /// sweep's largest honest swing (sides to overhead, 180 degrees over 1.5 s) is about 15 degrees a frame at the
    /// virtual headset's 13 fps.</summary>
    public const float MaxFlipDegrees = 45f;

    /// <summary>The longest frame (s) <see cref="MaxFlipDegrees"/> was set for, the virtual headset's 13 fps.</summary>
    public const float LongestFrame = 1f / 13f;

    /// <summary>A turn read between two rendered frames, as a frame no longer than <see cref="LongestFrame"/> would show
    /// it: a hitch holds several physics ticks, and their honest turns add up to a flip (b60: nine ticks of 7-8 degrees
    /// in one 0.15 s frame read 68).</summary>
    public static float PerFrame(float degrees, float frameSeconds) =>
        frameSeconds > LongestFrame ? degrees * (LongestFrame / frameSeconds) : degrees;

    /// <summary>Most a joint's roll may travel over a move past the shortest way between its ends, degrees
    /// (<see cref="RollDetour"/>). Over 23 saved runs of vr.502 the short turns read 82 at most (122 and 152 in
    /// one whose wrists stopped halfway, twisted) and the long ones 302-324; the two poses rest up to 38 apart, so a long one cannot read
    /// under 284 (#351).</summary>
    public const float MaxRollDetour = 180f;

    /// <summary>How much further a roll turned over a move than it had to, degrees: <paramref name="travel"/> (the sum of
    /// its steps from <paramref name="first"/> to <paramref name="last"/>) and what is left from there to where the pose
    /// rests (<paramref name="rest"/>), less the shortest way. A turn the long way round in small steps passes
    /// <see cref="MaxFlipDegrees"/>, and one cut off halfway would look like a short one without the rest (#351).</summary>
    public static float RollDetour(float travel, float first, float last, float rest) =>
        travel
        + MathF.Abs(MathF.IEEERemainder(rest - last, 360f))
        - MathF.Abs(MathF.IEEERemainder(rest - first, 360f));

    /// <summary>Degrees of bend turn excused per degree the shoulder-hand line turned in the same frame: a hand
    /// swinging about the shoulder carries the elbow's pole round with it.</summary>
    public const float FlipPerArmTurn = 2f;

    /// <summary>Most roll one joint (the elbow's skin under the forearm roll, or the wrist) may show, degrees. It
    /// was 105: a quarter turn each (the split before #207) plus 15 of lag. At a half turn of roll the
    /// elbow reads 109-110 with or without the forearm's rate limit, so that is not lag, and the wrist reads 115-116
    /// since the hand stays on its controller (92 while it was held 24 degrees off it): the scripted half turn is
    /// more than 180 about the forearm, and the joints read 8 and 21 with no roll at all. The pictures show the same
    /// fists and cuffs as at a quarter turn, so the limit moved to clear those readings by 4 (#199). A wrist carrying
    /// the 146 of a roll held just before the 225 degree wrap still fails.</summary>
    public const float MaxTwistDegrees = 120f;

    /// <summary>Most roll the elbow may be drawn with, degrees, up to a bend of <see cref="PinchBendDegrees"/>. From the
    /// pictures of #388: round at 10-18, round on the game's own idle arm (31), slightly narrow at 57, a waist from
    /// about 90. Half the roll is what the skin loses, so 50 draws it 0.91 as wide as it is; the arm is drawn at 45
    /// (<see cref="ArmTwist.MaxDrawnElbow"/>), and 5 is the reading's noise.</summary>
    public const float MaxElbowPinchDegrees = 50f;

    /// <summary>Over this bend the roll is no steady reading and the elbow hides its strap in its own crease: the limit
    /// goes to <see cref="MaxTwistDegrees"/> over the next 30 degrees, as <see cref="ArmTwist.UpperRoll"/> lets
    /// go.</summary>
    private const float PinchBendDegrees = 130f;

    /// <summary>Most roll an elbow bent <paramref name="bend"/> degrees may be drawn with, degrees (#388).</summary>
    public static float ElbowTwistLimit(float bend) =>
        MaxElbowPinchDegrees
        + (MaxTwistDegrees - MaxElbowPinchDegrees)
            * Math.Clamp((bend - PinchBendDegrees) / 30f, 0f, 1f);

    /// <summary>Most the hand may bend off the forearm's line, degrees: a wrist flexes about 80 and extends about
    /// 70, plus the lag. <see cref="ArmTwist.Spread"/> limits the roll only; the elbow choice
    /// (<see cref="ArmSwivel"/>) keeps it through the forearm's place. sides, out-side and pitch-down read 93-96 with
    /// natural pictures and behind-head 107 broken (#199): kept, so the wrist term must bring them under. Where the
    /// scout's own proportions put every swivel over it (behind-head, about 96), <see cref="WristLimit"/> judges
    /// the floor plus <see cref="WristFloorSlack"/>.</summary>
    public const float MaxWristSwingDegrees = 95f;

    /// <summary>Degrees over <see cref="LeastWristSwing"/> the drawn wrist may bend where that least is itself over
    /// <see cref="MaxWristSwingDegrees"/>: the elbow choice must come close to the best any swivel gives (the
    /// offline replay's rule).</summary>
    public const float WristFloorSlack = 5f;

    /// <summary><see cref="WristFloorSlack"/> for a hand on a held item. At the hips the elbow stays clear of the body,
    /// 6-13 degrees (median 9) off the best swivel in 40 runs of vr.501's <c>hips-R</c>; the least itself rose from 70
    /// to 88 as the hand came 3 cm nearer the shoulder, and the one red read 95 over 88, as close to the best as any
    /// green. The same for an empty hand behind the back, whose elbow keeps off the trunk: 1-8 degrees (median 5) off
    /// the best in 204 readings of vr.500's <c>own-back</c>, 70 of them over <see cref="WristFloorSlack"/>. Only where the
    /// hand's own place already asks for 89 and up (world scale 1.10) did that read red, 3 of 102 launches (#351).</summary>
    public const float HeldWristFloorSlack = 10f;

    /// <summary><see cref="WristFloorSlack"/> for an arm folded so far in front of the body that its forearm runs back to
    /// the hand (<see cref="FoldedBack"/>): the best swivel holds the elbow over the hand and the shoulder there, and one
    /// that hangs costs the wrist 18-34 degrees more on the arms the game drew at world scale 1.10 and up to 40 at 1.19, plus
    /// the 5 every arm gets. Fists at the ribs (vr.500's tucked) read 87-96 with the elbow 0.13 m over the hand and bend
    /// 102-107 with it about level (#424).</summary>
    public const float FoldedWristFloorSlack = 45f;

    /// <summary>Whether an arm of <paramref name="upper"/> and <paramref name="fore"/> is folded so far at
    /// <paramref name="reach"/> from shoulder to hand that its elbow lies past the hand whatever the swivel, the forearm
    /// running back to it: under 0.33 m on the scout's drawn arm. A person's two arm bones are nearly as long as each
    /// other, so theirs hardly ever does.</summary>
    public static bool FoldedBack(float upper, float fore, float reach) =>
        reach * reach < upper * upper - fore * fore;

    /// <summary>Most a hanging elbow (<see cref="ArmPoseSpec.Hangs"/>) may stand over the higher of its hand and its
    /// shoulder, metres: a person's hangs under both. vr.500's tucked drew it 0.13 m over and vr.501's hips 0.11; about level
    /// with the hand (0.04 over at most) is as low as the scout's folded arm lets it before the wrist breaks (#424).</summary>
    public const float MaxElbowOver = 0.07f;

    /// <summary>Furthest a hanging elbow may swing out from straight under the arm, degrees
    /// (<see cref="SwivelDegrees"/>): hands at the sides drew it at 83, level with the hand, and hang it at 75, 0.04 m under
    /// it. How far out it stands (0.17 m) hardly changes between the two: that is the arm's own length (#424). Not judged on an
    /// arm <see cref="FoldedBack"/>, which <see cref="MaxElbowOver"/> judges.</summary>
    public const float MaxHangDegrees = 80f;

    /// <summary>How far the elbow stands over the higher of its hand and its shoulder along unit <paramref name="up"/>,
    /// metres; negative under it.</summary>
    public static float ElbowOver(Vector3 shoulder, Vector3 elbow, Vector3 hand, Vector3 up) =>
        MathF.Min(Vector3.Dot(elbow - shoulder, up), Vector3.Dot(elbow - hand, up));

    /// <summary>
    /// The least wrist bend, degrees, any elbow swivel could give an arm of <paramref name="upper"/> and
    /// <paramref name="fore"/> from <paramref name="shoulder"/> to <paramref name="hand"/> whose hand's
    /// straight-wrist line (<see cref="ArmSwivel.WristLine"/>, what the wrist bends off) is
    /// <paramref name="wristLine"/>: the angle between the forearm and that line, at its smallest round the swivel
    /// circle in 1-degree steps. Over <see cref="MaxWristSwingDegrees"/> the scout's own proportions bend the wrist,
    /// not the elbow choice. 0 for an arm or line with no length.
    /// </summary>
    public static float LeastWristSwing(
        Vector3 shoulder,
        Vector3 hand,
        float upper,
        float fore,
        Vector3 wristLine
    )
    {
        var axis = hand - shoulder;
        if (axis.LengthSquared() < 1e-12f || wristLine.LengthSquared() < 1e-12f)
            return 0f;
        var u = Vector3.Normalize(axis);
        var e1 = Vector3.Normalize(
            Vector3.Cross(u, MathF.Abs(u.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY)
        );
        var e2 = Vector3.Cross(u, e1);
        float least = float.MaxValue;
        for (int k = 0; k < 360; k++)
        {
            float a = k * (MathF.PI / 180f);
            var elbow = ArmSwivel.ElbowAt(
                shoulder,
                hand,
                upper,
                fore,
                MathF.Cos(a) * e1 + MathF.Sin(a) * e2,
                out _
            );
            least = MathF.Min(least, Angle(hand - elbow, wristLine));
        }
        return least;
    }

    /// <summary>The wrist bend a pose is judged against: <see cref="MaxWristSwingDegrees"/>, or
    /// <paramref name="leastSwing"/> (<see cref="LeastWristSwing"/>) plus <paramref name="slack"/> where that
    /// is higher.</summary>
    public static float WristLimit(float leastSwing, float slack = WristFloorSlack) =>
        MathF.Max(MaxWristSwingDegrees, leastSwing + slack);

    /// <summary>Most a drawn hand may sit off its controller's hand bone inside the drawn reach, metres (vr.08's
    /// <c>MaxDrawnHandGap</c>: the ragdoll hand's own aim and lag after the stretch).</summary>
    public const float MaxHandGap = 0.05f;

    /// <summary>Past the reach a clean clamp keeps the hand this near the shoulder-controller line, degrees (vr.08's
    /// <c>MaxFollowDegrees</c>)...</summary>
    public const float MaxOffLineDegrees = 25f;

    /// <summary>...and at least this share of the reach out: a hand left hanging halfway is not a clamp.</summary>
    public const float ClampShare = 0.9f;

    /// <summary>The reach's own slack (m): a controller this close to it may be judged either way.</summary>
    public const float ReachSlack = 0.03f;

    /// <summary>Deepest an arm bone's centre line may run inside the ragdoll's own torso or head capsule, metres
    /// (<see cref="BodyClearance.CapsuleDepth"/>). The capsules are the body's collision surface, so a centre line
    /// 2 cm inside them is already an arm half sunk into the body; less is ragdoll lag and skin brushing skin. (Before
    /// #199 the shapes were guessed and drawn in by the limb's thickness, with 5 cm.)</summary>
    public const float MaxDepth = 0.02f;

    /// <summary>Most the fist point (where a drawn hand closes on its controller's grip) may sit off a held item,
    /// on the same source as the gap it limits (the drawn surface, or the colliders where a caller reads them), metres, wherever the game's own hold keeps its hand nearer (<see cref="ItemGapLimit"/>): the fist
    /// closes on the handle, and 6 cm is about the scout fist's radius. A front item turns about the fist
    /// (<c>ItemFront.Turn</c>), so the turn itself adds no gap; do not raise it to hide one.</summary>
    public const float MaxItemGap = 0.06f;

    /// <summary>Most the fist point may sit off a held item, metres, on the same source as the gap it limits: as far as
    /// the game's own hold puts its hand (<paramref name="gameHoldGap"/>, <c>Hand_R</c> off the same source; the Compass's is 0.139 m off
    /// its body), never nearer than <see cref="MaxItemGap"/> (the fist's radius) where that hold sits nearer.</summary>
    public static float ItemGapLimit(float gameHoldGap) => MathF.Max(MaxItemGap, gameHoldGap);

    /// <summary>Most a mirrored pose's elbows may differ once mirrored, metres, over the hands' own difference: the
    /// elbow swivels freely about the shoulder-hand line, so a quarter of the 0.3 m upper arm is two elbows visibly
    /// apart.</summary>
    public const float MaxMirror = 0.08f;

    /// <summary>Most the two arms' roll at one joint may differ in size in a mirrored pose, degrees. It was 25 while
    /// the forearm and the wrist each took half of a hand's roll; the forearm takes all of it now (#207), so the elbow
    /// alone shows the arms' whole difference: feet, crouched off its middle, read 59 and 62 against 60 and 61.
    /// Hands that mirror read 0-6.</summary>
    public const float MaxMirrorTwist = 40f;

    /// <summary>The most the two arms' roll at one joint may differ in a mirrored pose, degrees:
    /// <see cref="MaxMirrorTwist"/> plus the angle the hands' own mirror error (<paramref name="hands"/>, metres:
    /// the body's sway or turn, not the arm's) spans at the shoulder of an arm <paramref name="reach"/> out. The
    /// elbow clause excuses that error too (<see cref="MaxMirror"/>); a body crouched off its middle put the hands
    /// 0.44 m off each other's mirror image and the rolls 32 degrees apart (#199).</summary>
    public static float MirrorTwistLimit(float hands, float reach) =>
        MaxMirrorTwist + MathF.Atan2(hands, reach) * (180f / MathF.PI);

    /// <summary>
    /// Which side of the shoulder-hand line the elbow is on against its <paramref name="hint"/> (the expected elbow
    /// direction, such as the driver's swivel): the cosine between the elbow's offset and the hint's, both off that line.
    /// 1 on the hint's side, -1 opposite (bent backwards). <paramref name="bend"/> is the elbow's offset (m) and
    /// <paramref name="poleSin"/> the sine of the angle between the arm and the expected direction; see <see cref="BendSideJudged"/>.
    /// </summary>
    public static float BendSide(
        Vector3 shoulder,
        Vector3 elbow,
        Vector3 hand,
        Vector3 hint,
        out float bend,
        out float poleSin
    )
    {
        var off = ArmMath.BendOffset(shoulder, elbow, hand);
        var mid = (shoulder + hand) * 0.5f;
        var pole = ArmMath.BendOffset(shoulder, shoulder + (hint - mid), hand);
        bend = off.Length();
        float reach = (hint - mid).Length();
        poleSin = reach > 1e-6f ? pole.Length() / reach : 0f;
        return bend > 1e-6f && pole.LengthSquared() > 1e-12f
            ? Vector3.Dot(off, pole) / (bend * pole.Length())
            : 0f;
    }

    /// <summary>Sine of the angle between the arm and the expected elbow direction below which
    /// <see cref="BendSide"/> is not judged (30 degrees): nearer the arm's line the side is ill-defined, and only
    /// <see cref="FlipExcess"/> judges the elbow.</summary>
    public const float MinPoleSin = 0.5f;

    /// <summary>Whether <see cref="BendSide"/> means anything: the arm is bent (<see cref="MinBend"/>) and the
    /// expected direction is well off the arm's line (<see cref="MinPoleSin"/>).</summary>
    public static bool BendSideJudged(float bend, float poleSin) =>
        bend >= MinBend && poleSin >= MinPoleSin;

    /// <summary>
    /// Degrees the elbow's bend direction turned between two samples of one arm, less what the turn of the
    /// shoulder-hand line excuses (<see cref="FlipPerArmTurn"/>); over <see cref="MaxFlipDegrees"/> is a flip. 0 when
    /// the arm is straight in either sample.
    /// </summary>
    public static float FlipExcess(
        Vector3 shoulder0,
        Vector3 elbow0,
        Vector3 hand0,
        Vector3 shoulder1,
        Vector3 elbow1,
        Vector3 hand1
    )
    {
        var b0 = ArmMath.BendOffset(shoulder0, elbow0, hand0);
        var b1 = ArmMath.BendOffset(shoulder1, elbow1, hand1);
        if (b0.Length() < MinBend || b1.Length() < MinBend)
            return 0f;
        return Angle(b0, b1) - FlipPerArmTurn * Angle(hand0 - shoulder0, hand1 - shoulder1);
    }

    /// <summary>Sine of the angle between the arm and the vertical below which an elbow has no side to be under, beside
    /// or over (20 degrees): <see cref="SwivelDegrees"/> has no reference there.</summary>
    public const float MinLevelSin = 0.35f;

    /// <summary>
    /// Where the elbow hangs round the shoulder-hand line, degrees: 0 straight under it, 90 out to the arm's own side,
    /// -90 in across the body, 180 over it. NaN for a straight arm (<see cref="MinBend"/>) or one nearly upright
    /// (<see cref="MinLevelSin"/>). <paramref name="up"/> and <paramref name="right"/> are the body's axes.
    /// </summary>
    public static float SwivelDegrees(
        Vector3 shoulder,
        Vector3 elbow,
        Vector3 hand,
        Vector3 right,
        Vector3 up,
        bool left
    )
    {
        var off = ArmMath.BendOffset(shoulder, elbow, hand);
        var axis = hand - shoulder;
        if (off.Length() < MinBend || axis.LengthSquared() < 1e-8f)
            return float.NaN;
        var u = Vector3.Normalize(axis);
        var under = -up + u * Vector3.Dot(up, u);
        if (under.Length() < MinLevelSin)
            return float.NaN;
        under = Vector3.Normalize(under);
        // Square to the line and to "under"; the side it points to is the arm's own out, whichever way the arm runs.
        var side = Vector3.Cross(u, under);
        var outward = left ? -right : right;
        // An arm along the shoulders has no "out" of its own: forward counts as out, as a raised elbow swings there.
        float sign = Vector3.Dot(side, outward);
        if (MathF.Abs(sign) < 0.1f)
            sign = Vector3.Dot(side, Vector3.Cross(right, up));
        if (sign < 0f)
            side = -side;
        return MathF.Atan2(Vector3.Dot(off, side), Vector3.Dot(off, under)) * (180f / MathF.PI);
    }

    /// <summary>
    /// Degrees the elbow turned round the shoulder-hand line between two samples of one arm, in the body's frame: the
    /// first bend direction is carried along by the shortest turn of the line, so a hand swinging about the shoulder
    /// with its elbow still reads 0. Unlike <see cref="FlipExcess"/> it excuses nothing, so it is the rate
    /// <see cref="ArmSwivel.MaxSwivelRate"/> limits. 0 when the arm is straight in either sample.
    /// </summary>
    public static float SwivelStep(
        Vector3 shoulder0,
        Vector3 elbow0,
        Vector3 hand0,
        Vector3 shoulder1,
        Vector3 elbow1,
        Vector3 hand1
    )
    {
        var b0 = ArmMath.BendOffset(shoulder0, elbow0, hand0);
        var b1 = ArmMath.BendOffset(shoulder1, elbow1, hand1);
        return b0.Length() < MinBend || b1.Length() < MinBend
            ? 0f
            : Angle(
                Vector3.Transform(b0, GripMath.FromTo(hand0 - shoulder0, hand1 - shoulder1)),
                b1
            );
    }

    /// <summary>Degrees of the swing part of <paramref name="relative"/> about unit <paramref name="axis"/>
    /// (<see cref="ArmTwist.Decompose"/>): how far a joint bends its bone off the parent's line, the roll left out.</summary>
    public static float SwingDegrees(Quaternion relative, Vector3 axis)
    {
        ArmTwist.Decompose(relative, axis, out var swing, out _);
        return 2f * MathF.Acos(Math.Clamp(MathF.Abs(swing.W), 0f, 1f)) * (180f / MathF.PI);
    }

    /// <summary>
    /// Degrees a bone spun about its own long axis between two samples: <paramref name="before"/> and
    /// <paramref name="after"/> are its rotation in its parent's frame, <paramref name="axis"/> its unit long axis in
    /// its own frame. This is the roll <see cref="ArmTwist.Spread"/> rate-limits on the forearm. The roll split off
    /// about the parent's axis (<see cref="ArmTwist.Decompose"/>) multiplies any sideways tilt by the tangent of half
    /// the bend, so on an elbow folded 160 degrees a 15 degree tilt read as 76 degrees of roll (#199).
    /// </summary>
    public static float SpinDegrees(Quaternion before, Quaternion after, Vector3 axis) =>
        MathF.Abs(
            ArmTwist.TwistAngle(Quaternion.Multiply(Quaternion.Conjugate(before), after), axis)
        ) * (180f / MathF.PI);

    /// <summary>
    /// Whether the drawn <paramref name="hand"/> is where its <paramref name="target"/> asks: within
    /// <see cref="MaxHandGap"/> of it while the target is inside <paramref name="reach"/> of the
    /// <paramref name="shoulder"/>, else a clean clamp (<paramref name="clamped"/>): on the line to the target
    /// (<paramref name="offLine"/> degrees, <see cref="MaxOffLineDegrees"/>) and <see cref="ClampShare"/> of the
    /// reach out.
    /// </summary>
    public static bool HandReached(
        Vector3 shoulder,
        Vector3 hand,
        Vector3 target,
        float reach,
        out float gap,
        out float offLine,
        out bool clamped
    )
    {
        gap = Vector3.Distance(hand, target);
        offLine = Angle(hand - shoulder, target - shoulder);
        clamped = Vector3.Distance(shoulder, target) >= reach - ReachSlack;
        if (gap <= MaxHandGap)
            return true;
        return clamped
            && offLine <= MaxOffLineDegrees
            && Vector3.Distance(shoulder, hand) >= ClampShare * reach;
    }

    /// <summary>Distance (m) between <paramref name="right"/> and <paramref name="left"/> mirrored across the plane
    /// through <paramref name="origin"/> whose normal is unit <paramref name="rightAxis"/> (the body's middle).</summary>
    public static float MirrorError(Vector3 left, Vector3 right, Vector3 origin, Vector3 rightAxis)
    {
        var l = left - origin;
        var mirrored = l - 2f * Vector3.Dot(l, rightAxis) * rightAxis;
        return Vector3.Distance(mirrored, right - origin);
    }

    static float Angle(Vector3 a, Vector3 b)
    {
        float n = a.Length() * b.Length();
        return n < 1e-12f
            ? 0f
            : MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / n, -1f, 1f)) * (180f / MathF.PI);
    }
}
