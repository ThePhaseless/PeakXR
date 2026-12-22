using System.Numerics;

namespace PeakXR.Core;

/// <summary>One scripted arm pose of the arm sweep (vr.500/vr.501 and the offline replay), for the right hand.</summary>
public readonly struct ArmPoseSpec
{
    public readonly string Name;

    /// <summary>The right hand's grip from the eye, metres: out to its own side, up, forward (head's level
    /// frame). vr.500 measures it sideways from the shoulders' middle under the eye, and the left hand mirrors it there.</summary>
    public readonly Vector3 At;
    public readonly Vector3 Fingers;
    public readonly Vector3 Thumb;

    /// <summary>Degrees rolled about the fingers, as vr.08 rolls (mirrored on the left).</summary>
    public readonly float Roll;

    /// <summary>One hand at a time, the other at its side: the pose crosses the body's middle.</summary>
    public readonly bool Alone;

    /// <summary>Also in the held variant.</summary>
    public readonly bool Held;

    /// <summary>Metres the head stoops (the character crouches).</summary>
    public readonly float Stoop;

    /// <summary>Metres the head leans forward, the view level; the hands stay where <see cref="At"/> puts them from
    /// the unleaned eye.</summary>
    public readonly float Lean;

    /// <summary>The hand is so near the body that a person's elbow hangs (<see cref="ArmPoseJudge.MaxElbowOver"/>,
    /// <see cref="ArmPoseJudge.MaxHangDegrees"/>, #424).</summary>
    public readonly bool Hangs;

    public ArmPoseSpec(
        string name,
        Vector3 at,
        Vector3 fingers,
        Vector3 thumb,
        float roll = 0f,
        bool alone = false,
        bool held = false,
        float stoop = 0f,
        float lean = 0f,
        bool hangs = false
    )
    {
        Name = name;
        At = at;
        Fingers = fingers;
        Thumb = thumb;
        Roll = roll;
        Alone = alone;
        Held = held;
        Stoop = stoop;
        Lean = lean;
        Hangs = hangs;
    }
}

/// <summary>
/// The poses players reach, in one table for the self-test's arm sweep and the Core replay of it: across the chest,
/// behind the head and back, at the hips and feet, at a half turn of roll and with the wrist bent. Unity's axes:
/// x right, y up, z forward.
/// </summary>
public static class ArmPoseCatalog
{
    static readonly Vector3 Forward = Vector3.UnitZ;
    static readonly Vector3 Up = Vector3.UnitY;
    static readonly Vector3 Down = -Vector3.UnitY;
    static readonly Vector3 Right = Vector3.UnitX;
    static readonly Vector3 Left = -Vector3.UnitX;
    static readonly Vector3 Back = -Vector3.UnitZ;

    /// <summary>The hand in front of the chest the roll and wrist poses start from.</summary>
    public static readonly Vector3 Front = new(0.2f, -0.3f, 0.4f);

    /// <summary>Hands hanging at the sides: where a hand waits while the other crosses the body.</summary>
    public static readonly ArmPoseSpec Sides = new(
        "sides",
        new Vector3(0.25f, -0.75f, 0f),
        Down,
        Forward,
        held: true,
        hangs: true
    );

    /// <summary>In sweep order, so neighbours cross the zones where the elbow's pole lies along the arm (behind the
    /// back, overhead). Forward full reach first: the reach map learns the player's reach there
    /// (<see cref="ReachLearner"/>). Every grip is within the self-test's <c>MaxHandFromEye</c>.</summary>
    public static readonly ArmPoseSpec[] All =
    [
        new("forward", new Vector3(0.18f, -0.2f, 0.7f), Forward, Up, held: true),
        Sides,
        // Leaning or bowing 0.3 m forward with the view level and the hands at the sides: the hands are 0.3 m behind
        // the head and out of view, yet not behind the back, so BehindBack must not move them (#199).
        new("sides-lean", Sides.At, Down, Forward, lean: 0.3f, hangs: true),
        // Behind the scout's back: its eye sits about 0.37 m ahead of its shoulders (vr.500's arm-geom), so this grip
        // is 0.18 m behind them and 0.32 m under, and BehindBack draws it 0.27 m further back and 0.20 m lower.
        new(
            "behind-back",
            new Vector3(0.2f, -0.77f, -0.55f),
            new Vector3(0f, -0.8f, -0.6f),
            new Vector3(-0.5f, 0f, 0.5f)
        ),
        // Where a player's hands meet behind their own back, 0.25 m behind the eye: on the scout that is in front
        // of the chest and 0.15 m under its shoulders, so the driver draws it behind the scout's back and as far under
        // its shoulders as under the player's (BehindBack, #199).
        new(
            "own-back",
            new Vector3(0.2f, -0.6f, -0.25f),
            new Vector3(0f, -0.8f, -0.6f),
            new Vector3(-0.5f, 0f, 0.5f)
        ),
        new(
            "hips",
            new Vector3(0.22f, -0.6f, 0.1f),
            new Vector3(0f, -0.5f, 0.85f),
            new Vector3(0f, 1f, 0.3f),
            held: true,
            hangs: true
        ),
        new("out-side", new Vector3(0.75f, -0.2f, 0.05f), Right, Forward),
        // A T-pose a little back, at a person's shoulder height (0.25 m under the eye, BehindBack.FullRise): behind the
        // eye and out of view, yet out past the shoulder, so not on the back. One hand took a 0.30 m shift there and the
        // other none (#381). 0.16 m behind, not a person's 0.10: short of BehindBack.FromDepth (0.12) the depth alone
        // gives no shift, so the pose would pass without Aside; at 0.16 it asks 0.74 of it, and only Aside takes that off.
        new(
            "t-pose",
            new Vector3(0.65f, -0.25f, -0.16f),
            new Vector3(0.94f, 0f, 0.342f),
            new Vector3(-0.342f, 0f, 0.94f)
        ),
        new("overhead", new Vector3(0.2f, 0.6f, 0.15f), Up, Left, held: true),
        // At the head's own height: behind the head, not behind the back, so BehindBack leaves it (#199).
        new(
            "behind-head",
            new Vector3(0.18f, 0.1f, -0.25f),
            new Vector3(-0.5f, -0.6f, -0.6f),
            new Vector3(-0.6f, 0.6f, -0.2f)
        ),
        new(
            "face",
            new Vector3(0.08f, -0.05f, 0.2f),
            new Vector3(-0.3f, 0.9f, 0f),
            Back,
            held: true
        ),
        // Both hands close in front of the body, where a player said the elbows fold in (#424): together in front of
        // the sternum, resting on the belly, and fists by the ribs, the last near the unfold's MinReach on the scout.
        new(
            "chest",
            new Vector3(0.1f, -0.32f, 0.12f),
            new Vector3(-0.6f, 0.6f, 0.5f),
            Up,
            held: true,
            hangs: true
        ),
        new(
            "stomach",
            new Vector3(0.12f, -0.58f, 0.16f),
            new Vector3(-0.8f, 0f, 0.6f),
            Up,
            hangs: true
        ),
        new("tucked", new Vector3(0.18f, -0.4f, -0.07f), Forward, Up, hangs: true),
        new(
            "cross-chest",
            new Vector3(-0.2f, -0.22f, 0.15f),
            new Vector3(-1f, 0f, 0.2f),
            Up,
            alone: true,
            held: true
        ),
        new("front", Front, Forward, Up, held: true),
        new("roll+90", Front, Forward, Up, roll: 90f, held: true),
        new("roll+180", Front, Forward, Up, roll: 180f),
        new("roll-90", Front, Forward, Up, roll: -90f, held: true),
        new("roll-180", Front, Forward, Up, roll: -180f),
        // The wrist bent 70 degrees up and down and 40 in and out off a hand pointing ahead.
        new("pitch-up", Front, new Vector3(0f, 0.94f, 0.342f), new Vector3(0f, 0.342f, -0.94f)),
        new("pitch-down", Front, new Vector3(0f, -0.94f, 0.342f), new Vector3(0f, 0.342f, 0.94f)),
        new("yaw-in", Front, new Vector3(-0.643f, 0f, 0.766f), Up),
        new("yaw-out", Front, new Vector3(0.643f, 0f, 0.766f), Up),
        new(
            "feet",
            new Vector3(0.2f, -0.7f, 0.3f),
            new Vector3(0f, -1f, 0.2f),
            new Vector3(0f, 0.2f, 1f),
            stoop: 0.55f
        ),
    ];
}
