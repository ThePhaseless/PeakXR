using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The turn from one controller's grip pose to the player's hand (#423). OpenXR's grip only fixes the handle's axis and
/// the palm normal, not where the hand points: on a Steam Frame controller the real hand points about 48 degrees above
/// the right angle <see cref="GripFrame"/> takes, so the drawn hand hung down. OpenXR's palm pose says where the hand
/// points. It is read until it holds still and then kept, so the hand never follows the runtime's finger motion;
/// without a usable one, a Steam Frame gets the same angle from <see cref="SteamFrameLift"/>. Every other controller
/// keeps its grip, and only the angle its palm pose asks for is known (<see cref="PalmLift"/>, #460).
/// </summary>
public sealed class HandTurn
{
    /// <summary>Degrees the hand sits above the grip's fingers on a Steam Frame controller: SteamVR's frame_controller
    /// render models turn openxr_grip by +2.8091 and openxr_handmodel by -39.4 about X.</summary>
    public const float SteamFrameLift = 47.8f;

    /// <summary>The lowest lift believed: no controller's hand hangs below the grip's right angle.</summary>
    public const float MinLift = -1f;

    /// <summary>The highest lift believed: a palm equal to the grip gives 90 degrees, a Vive wand's 86.</summary>
    public const float MaxLift = 60f;

    /// <summary>How far a believed palm pose may move the palm's normal, which the grip already gives (degrees).</summary>
    public const float MaxPalmDrift = 10f;

    /// <summary>How far the reads of a steady palm pose may lie from the first one (degrees).</summary>
    public const float SteadyWithin = 1f;

    /// <summary>Steady reads in a row that settle the palm pose.</summary>
    public const int SteadyReads = 10;

    /// <summary>Reads after which the default stays for good.</summary>
    public const int GiveUpReads = 90;

    private string _device;
    private int _reads;
    private int _steady;
    private Quaternion _first;

    /// <summary>Applied after the grip's rotation (<c>grip * Turn</c>): the hand in <see cref="GripFrame"/>'s
    /// axes.</summary>
    public Quaternion Turn { get; private set; } = Quaternion.Identity;

    /// <summary><see cref="Turn"/> is the runtime's palm pose, not a default.</summary>
    public bool FromRuntime { get; private set; }

    /// <summary><see cref="Turn"/> stays as it is until another controller comes.</summary>
    public bool Settled { get; private set; }

    /// <summary>The controller is a Steam Frame's, the only one turned.</summary>
    public bool SteamFrame { get; private set; }

    /// <summary>The lift the last palm pose read asks for (degrees), used or not; NaN without one.</summary>
    public float PalmLift { get; private set; } = float.NaN;

    /// <summary>The turn that raises the grip's fingers toward the thumb by <paramref name="degrees"/>.</summary>
    public static Quaternion Lift(float degrees) =>
        Quaternion.CreateFromAxisAngle(Vector3.UnitX, -degrees * UnityQuat.Deg2Rad);

    /// <summary>The turn that puts the hand on a palm pose, whose +Z (Unity) runs along the straight index
    /// finger.</summary>
    public static Quaternion FromPalm(Quaternion grip, Quaternion palm) =>
        Quaternion.Normalize(
            Quaternion.Inverse(grip) * palm * Quaternion.Inverse(GripFrame.FromHand)
        );

    /// <summary>Degrees a direction in grip space points above the grip's fingers, toward the thumb.</summary>
    public static float Above(Vector3 inGrip) =>
        MathF.Atan2(inGrip.Z, -inGrip.Y) * UnityQuat.Rad2Deg;

    /// <summary>A turn a hand on a controller can have: the fingers lifted by <see cref="MinLift"/> to
    /// <see cref="MaxLift"/> and the palm's normal kept. False for NaN, which an all-zero pose gives.</summary>
    public static bool Sane(Quaternion turn)
    {
        float lift = LiftOf(turn);
        // The normal's cosine: NaN fails every comparison here.
        return lift >= MinLift
            && lift <= MaxLift
            && UnityQuat.Rotate(turn, Vector3.UnitX).X
                >= MathF.Cos(MaxPalmDrift * UnityQuat.Deg2Rad);
    }

    /// <summary>One read of a tracked controller; true once per controller, on the read that settles it.</summary>
    /// <param name="device">The controller's name; another one starts over, none changes nothing.</param>
    /// <param name="grip">The grip pose's rotation, in the same space as <paramref name="palm"/>.</param>
    /// <param name="palm">The palm pose's rotation, null when the runtime gives none.</param>
    public bool Read(string device, Quaternion grip, Quaternion? palm)
    {
        if (!string.IsNullOrEmpty(device) && device != _device)
            Restart(device);
        if (_device == null || Settled)
            return false;

        _reads++;
        var turn = palm is { } p ? FromPalm(grip, p) : default;
        PalmLift = palm.HasValue ? LiftOf(turn) : float.NaN;
        if (!SteamFrame || !palm.HasValue || !Sane(turn))
        {
            _steady = 0;
        }
        else if (
            _steady > 0
            && PerfLine.TurnDegrees(Quaternion.Inverse(_first) * turn) <= SteadyWithin
        )
        {
            _steady++;
        }
        else
        {
            _first = turn;
            _steady = 1;
        }

        if (_steady >= SteadyReads)
        {
            Turn = _first;
            FromRuntime = true;
            Settled = true;
        }
        else if (_reads >= GiveUpReads)
        {
            Settled = true;
        }
        return Settled;
    }

    private void Restart(string device)
    {
        _device = device;
        _reads = 0;
        _steady = 0;
        SteamFrame = ControllerProfiles.IsSteamFrame(device);
        Turn = SteamFrame ? Lift(SteamFrameLift) : Quaternion.Identity;
        FromRuntime = false;
        Settled = false;
        PalmLift = float.NaN;
    }

    private static float LiftOf(Quaternion turn) =>
        Above(UnityQuat.Rotate(turn, GripFrame.Fingers));
}
