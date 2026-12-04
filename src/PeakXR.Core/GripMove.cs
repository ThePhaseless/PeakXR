using System;
using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>Where the free hand takes an item that <see cref="GripMove"/> names.</summary>
public enum SecondGripKind
{
    /// <summary>The game's <c>Hand_L</c>.</summary>
    Game,

    /// <summary><c>Hand_R</c> mirrored across x = 0 (<see cref="GripMove.MirroredHandR"/>): the Lantern_Faerie's body,
    /// once its main grip moves to the bail.</summary>
    MirroredHandR,

    /// <summary><c>Hand_R</c> mirrored across the disc centre (<see cref="GripMove.OppositeRim"/>): a level two-hand
    /// carry of a spool.</summary>
    OppositeRim,
}

/// <summary>One <see cref="GripMove"/> table entry, in the item frame at game size, right-primary frame.</summary>
public readonly struct GripMoveEntry
{
    public GripMoveEntry(
        bool moves,
        Vector3 fist,
        Vector3 tube,
        bool eitherSign,
        Vector3 forearm,
        SecondGripKind second,
        GripSide? side = null
    )
    {
        Side = side ?? GripHands.Main;
        Moves = moves;
        Fist = fist;
        Tube = tube;
        EitherSign = eitherSign;
        Forearm = forearm;
        Second = second;
    }

    /// <summary>Whether the main fist moves; false keeps the game's main grip (the spools).</summary>
    public bool Moves { get; }

    /// <summary>The fist target.</summary>
    public Vector3 Fist { get; }

    /// <summary>The item axis the fist tube (<see cref="GripFrame.ThumbSide"/>) turns onto.</summary>
    public Vector3 Tube { get; }

    /// <summary>Whether <see cref="Tube"/>'s negative may be taken, whichever is nearer the game's tube.</summary>
    public bool EitherSign { get; }

    /// <summary>Where the forearm (<see cref="GripFrame.Forearm"/>) points; zero leaves the twist to the smallest turn.</summary>
    public Vector3 Forearm { get; }

    /// <summary>Where the free hand takes the item.</summary>
    public SecondGripKind Second { get; }

    /// <summary>The main fist's hand option (<see cref="GripHands.Resolve"/>): <see cref="GripHands.Main"/> unless
    /// tagged; the knot and the bail, on the mirror plane, are Both + Mirrors.</summary>
    public GripSide Side { get; }

    /// <summary>The moved fist's rotation from the game grip's <paramref name="gameRot"/> (<see cref="GripMove.Orient"/>).</summary>
    public Quaternion Rotation(Quaternion gameRot)
    {
        var tube =
            EitherSign && Vector3.Dot(UnityQuat.Rotate(gameRot, GripFrame.ThumbSide), Tube) < 0f
                ? -Tube
                : Tube;
        return GripMove.Orient(gameRot, tube, Forearm);
    }
}

/// <summary>
/// Main grips moved off the game's <c>Hand_R</c> onto the part a person takes (docs/research/extra-grips.md): the
/// balloon bunch by its knot, the Lantern_Faerie by its bail and the Passport by its edge. Every Both-sided target lies
/// on the mirror plane x = 0, so it is the same grip in either hand; the Passport edge mirrors onto its left edge
/// through its Origin left plane. Also the second grips the free hand takes instead of <c>Hand_L</c>, and the mirror
/// math both need. Items a future game version adds keep the game's grips.
/// </summary>
public static class GripMove
{
    private static readonly Vector3 Up = Vector3.UnitY;

    // A fist on x = 0 is its own reflection: the same grip in either hand. A fist off it (the Passport's edge) stays
    // Main: the left hand takes its reflection.
    private static readonly GripSide Either = new(GripHand.Both, true, false);

    // The Antidote and Cure-All necks, the Balloon's knot, the three pawns' necks and the Cursed Skull's jaw were
    // removed (#221): measured on the drawn meshes (docs/research/extra-grips.md) the guard's forearm still reaches
    // 0.034-0.094 m into each, past its limit, at every tilt that keeps the item the right way up.
    private static readonly Dictionary<string, GripMoveEntry> Moves = new(StringComparer.Ordinal)
    {
        // The knot, the balloons above the thumb. The guard reads the drawn-surface table (#261), where a 10-20
        // degree tilt clears the forearm limit (item-left-holds.md).
        ["BalloonBunch"] = new(
            true,
            new Vector3(0f, -0.30f, 0.04f),
            Up,
            false,
            Vector3.Zero,
            SecondGripKind.Game,
            side: Either
        ),
        // The fist on the bail's top with the bail above the thumb: the body hangs below the fist like the
        // Lantern's in a level, thumb-up hold (a forearm along +y laid it on its side).
        ["Lantern_Faerie"] = new(
            true,
            new Vector3(0f, 0.50f, 0f),
            Up,
            false,
            Vector3.Zero,
            SecondGripKind.MirroredHandR,
            side: Either
        ),
        // The right edge's middle, the cover in the fist's slot (#286): fingers behind, thumb on the cover. The left
        // hand takes the left edge through the Origin left plane.
        ["Passport"] = new(
            true,
            new Vector3(0.141f, 0f, 0f),
            Up,
            false,
            Vector3.Zero,
            SecondGripKind.Game
        ),
        ["RopeSpool"] = Rim(),
        ["Anti-Rope Spool"] = Rim(),
    };

    /// <summary>Prefab names of the items in the table.</summary>
    public static IReadOnlyCollection<string> Items => Moves.Keys;

    /// <summary>The entry for the item named <paramref name="name"/> (an instance or prefab name).</summary>
    public static bool TryGet(string name, out GripMoveEntry move)
    {
        move = default;
        var key = ItemFront.Key(name);
        return key != null && Moves.TryGetValue(key, out move);
    }

    /// <summary>
    /// <paramref name="gripRot"/> turned so the fist tube (<see cref="GripFrame.ThumbSide"/>) lies along
    /// <paramref name="tube"/> by the smallest turn, then, when <paramref name="forearm"/> is not zero or along the tube,
    /// twisted about the tube so the forearm (<see cref="GripFrame.Forearm"/>) points toward it.
    /// </summary>
    public static Quaternion Orient(Quaternion gripRot, Vector3 tube, Vector3 forearm)
    {
        if (tube.LengthSquared() < 1e-12f)
            return gripRot;
        var t = Vector3.Normalize(tube);
        var q = Quaternion.Normalize(
            UnityQuat.Mul(
                GripMath.FromTo(UnityQuat.Rotate(gripRot, GripFrame.ThumbSide), t),
                gripRot
            )
        );
        var hint = forearm - Vector3.Dot(forearm, t) * t;
        if (hint.LengthSquared() < 1e-8f)
            return q;
        var now = UnityQuat.Rotate(q, GripFrame.Forearm);
        var angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(now, hint), t), Vector3.Dot(now, hint));
        return Quaternion.Normalize(UnityQuat.Mul(Quaternion.CreateFromAxisAngle(t, angle), q));
    }

    /// <summary>The tilt step <see cref="ClearForearm"/> tries, degrees.</summary>
    public const float TiltStepDegrees = 10f;

    /// <summary>The most <see cref="ClearForearm"/> tilts a grip, degrees: past it the item would lie along the
    /// forearm, and the guard dropping the move (vr.504 fails) is the better answer.</summary>
    public const float TiltMaxDegrees = 40f;

    /// <summary>The most a moved grip's key axis (the balloons, the lantern's bail: item +y on the thumb side) may
    /// leave the thumb side, degrees: within it the balloons still float above the fist and a body still hangs below
    /// it.</summary>
    public const float MoveKeepDegrees = 30f;

    /// <summary>
    /// <paramref name="grip"/> (a grip-frame rotation in the item frame) tilted by the smallest
    /// <see cref="TiltStepDegrees"/> multiple, up to <see cref="TiltMaxDegrees"/>, about the palm axis (the tube leaning
    /// toward or from the forearm) or the tube (the forearm swinging across the palm) that keeps
    /// <paramref name="depth"/> within <paramref name="limit"/> and keeps the grip-frame <paramref name="keepAxis"/>
    /// within <paramref name="keepDegrees"/> of where <paramref name="grip"/> puts it (the item's key axis: a tilt
    /// that would show a wrong pose is refused); within a step the palm axis is tried before the tube, and the first
    /// that clears wins. A grip already within the
    /// limit, or a NaN depth (nothing to measure), is kept. <paramref name="met"/> is false, and the grip kept, when
    /// no allowed tilt clears: the guard then drops the move (#221).
    /// </summary>
    public static Quaternion ClearForearm(
        Quaternion grip,
        Func<Quaternion, float> depth,
        float limit,
        Vector3 keepAxis,
        float keepDegrees,
        out float degrees,
        out bool met
    )
    {
        degrees = 0f;
        met = true;
        if (!(depth(grip) > limit))
            return grip;
        var key = UnityQuat.Rotate(grip, keepAxis);
        float keepCos = MathF.Cos(keepDegrees * UnityQuat.Deg2Rad) - 1e-5f;
        for (float a = TiltStepDegrees; a <= TiltMaxDegrees + 0.01f; a += TiltStepDegrees)
        {
            for (int i = 0; i < 4; i++)
            {
                var axis = i < 2 ? Vector3.UnitX : GripFrame.ThumbSide;
                float angle = (i % 2 == 0 ? a : -a) * UnityQuat.Deg2Rad;
                var q = Quaternion.Normalize(
                    UnityQuat.Mul(grip, Quaternion.CreateFromAxisAngle(axis, angle))
                );
                if (Vector3.Dot(UnityQuat.Rotate(q, keepAxis), key) < keepCos)
                    continue;
                // Negated: a NaN depth (nothing to measure) refuses nothing. The first that clears wins: each depth
                // reads the item's drawn surface, and the fit runs on the frame the item is first held.
                if (!(depth(q) > limit))
                {
                    degrees = a;
                    return q;
                }
            }
        }
        met = false;
        return grip;
    }

    /// <summary>
    /// Turns a right-hand grip pose into the left-hand pose mirrored across the plane through <paramref name="centre"/>
    /// with normal <paramref name="normal"/>: the position is reflected and the rotation becomes <c>M_n R M_x</c>,
    /// reflected in the item frame and then by the skeleton's fixed bone-local x mirror, as
    /// <see cref="LeftHold.Correction"/> has it. With centre 0 and normal +x it is <see cref="GripMath.MirrorX"/>. A
    /// zero normal changes nothing.
    /// </summary>
    public static void MirrorAcross(
        ref Vector3 pos,
        ref Quaternion rot,
        Vector3 centre,
        Vector3 normal
    )
    {
        if (normal.LengthSquared() < 1e-12f)
            return;
        var n = Vector3.Normalize(normal);
        pos -= 2f * Vector3.Dot(pos - centre, n) * n;
        // M_n R M_x = (M_n M_x)(M_x R M_x): MirrorX's rotation turned by the rotation M_n M_x, whose quaternion is
        // (x cross n, x dot n), the identity for n = x.
        var mx = new Quaternion(rot.X, -rot.Y, -rot.Z, rot.W);
        rot = UnityQuat.Mul(new Quaternion(Vector3.Cross(Vector3.UnitX, n), n.X), mx);
    }

    /// <summary><c>Hand_R</c>'s item-frame pose mirrored into a left-hand pose across x = 0
    /// (<see cref="SecondGripKind.MirroredHandR"/>).</summary>
    public static void MirroredHandR(ref Vector3 pos, ref Quaternion rot) =>
        MirrorAcross(ref pos, ref rot, Vector3.Zero, Vector3.UnitX);

    /// <summary>
    /// The main fist's rim pose mirrored onto the far rim of a disc (<see cref="SecondGripKind.OppositeRim"/>), across
    /// the plane through <paramref name="centre"/> that holds <paramref name="thinAxis"/> and faces the fist's offset
    /// from the centre. False, with the pose unchanged, when the fist sits on the axis.
    /// </summary>
    public static bool OppositeRim(
        Vector3 fistPos,
        Quaternion fistRot,
        Vector3 centre,
        Vector3 thinAxis,
        out Vector3 pos,
        out Quaternion rot
    )
    {
        pos = fistPos;
        rot = fistRot;
        if (thinAxis.LengthSquared() < 1e-12f)
            return false;
        var t = Vector3.Normalize(thinAxis);
        var d = fistPos - centre;
        var across = d - Vector3.Dot(d, t) * t;
        if (across.LengthSquared() < 1e-8f)
            return false;
        MirrorAcross(ref pos, ref rot, centre, across);
        return true;
    }

    private static GripMoveEntry Rim() =>
        new(false, Vector3.Zero, Vector3.Zero, false, Vector3.Zero, SecondGripKind.OppositeRim);
}
