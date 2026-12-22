using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The controller grip pose's axes as Unity reports them. OpenXR defines the grip (spec, "Standard pose identifiers"):
/// +X normal to the palm (away from the palm on the left hand, into it on the right), -Z through the tube the curled
/// fingers make, little finger to thumb, +Y by the right-hand rule. Unity flips OpenXR's Z, so in Unity +Z runs along
/// the handle toward the thumb. The spec does not say where the hand points around the palm normal: the fingers (wrist
/// to knuckles) along -Y and the forearm along +Y, a right angle to the handle, are this frame's own convention. A real
/// controller's hand points above that, and <see cref="HandTurn"/> turns its grip pose into this frame (#423).
/// Reading +Z as "where the fingers point" turned every hand 90 degrees: fingers up along the handle, the wrist
/// down below the fist.
/// </summary>
public static class GripFrame
{
    /// <summary>Wrist to knuckles: where the open hand points.</summary>
    public static readonly Vector3 Fingers = new(0f, -1f, 0f);

    /// <summary>From the fist back toward the elbow.</summary>
    public static readonly Vector3 Forearm = new(0f, 1f, 0f);

    /// <summary>Little finger to thumb, through the fist (along the handle).</summary>
    public static readonly Vector3 ThumbSide = Vector3.UnitZ;

    /// <summary>Out of the palm.</summary>
    public static Vector3 Palm(bool left) => new(left ? 1f : -1f, 0f, 0f);

    /// <summary>Out of the back of the hand.</summary>
    public static Vector3 BackOfHand(bool left) => -Palm(left);

    /// <summary>Rotation from a hand frame (+Z along the fingers, +Y toward the thumb side, X the palm axis) into grip
    /// space: 90 degrees about the palm axis.</summary>
    public static readonly Quaternion FromHand = Quaternion.CreateFromAxisAngle(
        Vector3.UnitX,
        MathF.PI / 2f
    );

    /// <summary>A point or direction given in the hand frame (x across the palm axis, y toward the thumb side, z along
    /// the fingers) in grip space: <see cref="FromHand"/> applied, (x, -z, y).</summary>
    public static Vector3 FromHandVector(Vector3 v) => new(v.X, -v.Z, v.Y);

    /// <summary>A pointing ray for a runtime that reports no aim pose: the grip turned halfway from the handle toward
    /// the fingers, about where OpenXR's aim pose points out of the controller's front (Touch and Index aim run 40 to
    /// 60 degrees off their grip's +Z).</summary>
    public static readonly Quaternion AimFromGrip = Quaternion.CreateFromAxisAngle(
        Vector3.UnitX,
        MathF.PI / 4f
    );
}
