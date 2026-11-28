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
        SecondGripKind second
    )
    {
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
/// A main grip the player chooses on the Cursed Skull: one palm under the jaw, for a one-hand carry, beside the game's
/// cheek grips that suit its two-hand eye-to-eye use (docs/research/extra-grips.md, candidate 14). Kept as a rule on the
/// item's bounds, not a point, since no grip transform marks the jaw.
/// </summary>
public readonly struct JawGrip
{
    /// <summary>How far above the bounds' bottom the palm sits, metres.</summary>
    public const float Lift = 0.05f;

    /// <summary>The share of the bounds' depth the palm sits ahead of their centre, toward the front.</summary>
    public const float FrontShare = 0.25f;

    /// <summary>The most the jaw grip's palm may turn off the skull's up as it tilts off the forearm
    /// (<see cref="GripMove.ClearForearm"/>), degrees: vr.596 holds the palm within 30.</summary>
    public const float MaxTiltDegrees = 20f;

    public JawGrip(Vector3 front) => Front = front;

    /// <summary>The item-frame front the fingers point along (<see cref="ItemFront"/>).</summary>
    public Vector3 Front { get; }

    /// <summary>The palm-up rotation, right-primary frame.</summary>
    public Quaternion Rotation => GripMove.PalmUp(Front);

    /// <summary>The fist point from the item-frame bounds at game size, on the mirror plane x = 0.</summary>
    public Vector3 Point(Vector3 boundsMin, Vector3 boundsMax)
    {
        var ahead = Front.Z < 0f ? -FrontShare : FrontShare;
        return new Vector3(
            0f,
            boundsMin.Y + Lift,
            (boundsMin.Z + boundsMax.Z) * 0.5f + ahead * (boundsMax.Z - boundsMin.Z)
        );
    }
}

/// <summary>
/// Main grips moved off the game's <c>Hand_R</c> onto the part a person takes (docs/research/extra-grips.md): a bottle
/// by its neck, a balloon by its knot, the Lantern_Faerie by its bail, a round pawn under its head. Every target lies on
/// the mirror plane x = 0, so it is the same grip in either hand. Also the second grips the free hand takes instead of
/// <c>Hand_L</c>, and the mirror math both need. Items a future game version adds keep the game's grips.
/// </summary>
public static class GripMove
{
    private static readonly Vector3 Up = Vector3.UnitY;

    private static readonly Dictionary<string, GripMoveEntry> Moves = new(StringComparer.Ordinal)
    {
        ["Antidote"] = Neck(new Vector3(0f, 0.37f, 0.24f)),
        ["Cure-All"] = Neck(new Vector3(0f, 0.19f, 0.18f)),
        ["Balloon"] = Neck(new Vector3(0f, -0.40f, 0f)),
        ["BalloonBunch"] = Neck(new Vector3(0f, -0.30f, 0.04f)),
        // The fist on the bail's top with the bail above the thumb: the body hangs below the fist like the
        // Lantern's in a level, thumb-up hold (a forearm along +y laid it on its side).
        ["Lantern_Faerie"] = new(
            true,
            new Vector3(0f, 0.50f, 0f),
            Up,
            false,
            Vector3.Zero,
            SecondGripKind.MirroredHandR
        ),
        ["C_Pawn B"] = Neck(new Vector3(0f, -0.155f, 0.015f)),
        ["C_Pawn W"] = Neck(new Vector3(0f, -0.155f, 0.015f)),
        ["C_Pawn_m Variant"] = Neck(new Vector3(0f, -0.155f, 0.015f)),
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
        return key != null && !ParkedNames.Contains(key) && Moves.TryGetValue(key, out move);
    }

    /// <summary>The table entry of the item named <paramref name="name"/>, parked or not (tests, tools).</summary>
    public static bool TryGetEntry(string name, out GripMoveEntry move)
    {
        move = default;
        var key = ItemFront.Key(name);
        return key != null && Moves.TryGetValue(key, out move);
    }

    /// <summary>
    /// Moves kept in the table but not used: against the item's convex collider hull the forearm guard reads every
    /// neck and knot grip as deep in the item, whatever the drawn mesh shows (#221). The items keep the game's grips
    /// until the forearm depth is measured on the drawn meshes.
    /// </summary>
    // shortcut: parked by name; replace with per-item allowances measured on the drawn meshes, or delete the moves.
    public static IReadOnlyCollection<string> Parked => ParkedNames;

    private static readonly HashSet<string> ParkedNames = new(StringComparer.Ordinal)
    {
        "Antidote",
        "Cure-All",
        "Balloon",
        "BalloonBunch",
        "C_Pawn B",
        "C_Pawn W",
        "C_Pawn_m Variant",
    };

    /// <summary>The Cursed Skull's jaw grip is parked with the neck moves: the guard refuses it on the collider hull
    /// (#221).</summary>
    public const bool JawParked = true;

    /// <summary>The second main grip the player may choose on the item named <paramref name="name"/>; none while
    /// <see cref="JawParked"/>.</summary>
    public static bool TryGetAlt(string name, out JawGrip alt) =>
        TryGetJaw(name, out alt) && !JawParked;

    /// <summary>The Cursed Skull's jaw grip, parked or not (tests, tools).</summary>
    public static bool TryGetJaw(string name, out JawGrip alt)
    {
        alt = default;
        if (!string.Equals(ItemFront.Key(name), "Cursed Skull", StringComparison.Ordinal))
            return false;
        alt = new JawGrip(ItemFront.TryGet("Cursed Skull", out var front) ? front : -Vector3.UnitZ);
        return true;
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

    /// <summary>The most <see cref="ClearForearm"/> tilts a grip, degrees: past it a bottle or pawn would lie along the
    /// forearm, and the guard dropping the move (vr.504 fails) is the better answer.</summary>
    public const float TiltMaxDegrees = 40f;

    /// <summary>The most a moved grip's key axis (the opening, the balloon, the pawn's head, the lantern's bail: item
    /// +y on the thumb side) may leave the thumb side, degrees: within it a bottle still opens toward the mouth and a
    /// body still hangs below the fist.</summary>
    public const float MoveKeepDegrees = 30f;

    /// <summary>
    /// <paramref name="grip"/> (a grip-frame rotation in the item frame) tilted by the smallest
    /// <see cref="TiltStepDegrees"/> multiple, up to <see cref="TiltMaxDegrees"/>, about the palm axis (the tube leaning
    /// toward or from the forearm) or the tube (the forearm swinging across the palm) that keeps
    /// <paramref name="depth"/> within <paramref name="limit"/> and keeps the grip-frame <paramref name="keepAxis"/>
    /// within <paramref name="keepDegrees"/> of where <paramref name="grip"/> puts it (the item's key axis: a tilt
    /// that would show a wrong pose is refused); the least deep of a step's tilts wins. A grip already within the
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
            var best = grip;
            float bestDepth = float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < 4; i++)
            {
                var axis = i < 2 ? Vector3.UnitX : GripFrame.ThumbSide;
                float angle = (i % 2 == 0 ? a : -a) * UnityQuat.Deg2Rad;
                var q = Quaternion.Normalize(
                    UnityQuat.Mul(grip, Quaternion.CreateFromAxisAngle(axis, angle))
                );
                if (Vector3.Dot(UnityQuat.Rotate(q, keepAxis), key) < keepCos)
                    continue;
                float d = depth(q);
                // Negated: a NaN depth (nothing to measure) refuses nothing.
                if (d > limit || (found && !(d < bestDepth)))
                    continue;
                (best, bestDepth, found) = (q, float.IsNaN(d) ? float.NegativeInfinity : d, true);
            }
            if (found)
            {
                degrees = a;
                return best;
            }
        }
        met = false;
        return grip;
    }

    /// <summary>A right-hand grip with the palm facing item +y and the fingers along <paramref name="front"/>'s level
    /// part (item −z when it has none): a palm under the item.</summary>
    public static Quaternion PalmUp(Vector3 front)
    {
        var f = front - Vector3.Dot(front, Up) * Up;
        f = f.LengthSquared() < 1e-8f ? -Vector3.UnitZ : Vector3.Normalize(f);
        // Fingers are grip -Y and the palm grip -X, so grip +Z (palm cross fingers) is up cross front.
        return UnityQuat.LookRotation(Vector3.Cross(Up, f), -f);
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

    private static GripMoveEntry Neck(Vector3 fist) =>
        new(true, fist, Up, false, Vector3.Zero, SecondGripKind.Game);

    private static GripMoveEntry Rim() =>
        new(false, Vector3.Zero, Vector3.Zero, false, Vector3.Zero, SecondGripKind.OppositeRim);
}
