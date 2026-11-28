using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// A plane in the item's frame (<c>Normal · q = Offset</c>) the left-primary hold mirrors the right hold across
/// (<see cref="LeftHold"/>). The three axis planes (<see cref="LeftPlane"/>) are its special cases; a tilted one fits an
/// item whose own symmetry plane leans off the item's axes (the ritual dagger's blade, 30 degrees, #254).
/// </summary>
public readonly struct MirrorPlane
{
    /// <summary>Unit normal, item frame.</summary>
    public readonly Vector3 Normal;

    /// <summary>The plane's distance from the item's origin along <see cref="Normal"/>, metres.</summary>
    public readonly float Offset;

    public MirrorPlane(Vector3 normal, float offset)
    {
        Normal = Vector3.Normalize(normal);
        Offset = offset;
    }

    /// <summary>The plane with <paramref name="normal"/> through <paramref name="point"/>.</summary>
    public static MirrorPlane Through(Vector3 normal, Vector3 point)
    {
        var n = Vector3.Normalize(normal);
        return new MirrorPlane(n, Vector3.Dot(n, point));
    }

    /// <summary>One of the three axis planes, the drawn middle <paramref name="centre"/> on the centred ones.</summary>
    public static MirrorPlane Of(LeftPlane plane, Vector3 centre) =>
        plane switch
        {
            LeftPlane.CentreX => Through(Vector3.UnitX, centre),
            LeftPlane.CentreZ => Through(Vector3.UnitZ, centre),
            _ => new MirrorPlane(Vector3.UnitX, 0f),
        };

    /// <summary><paramref name="p"/> reflected across the plane.</summary>
    public Vector3 Reflect(Vector3 p) => p - 2f * (Vector3.Dot(Normal, p) - Offset) * Normal;

    /// <summary>The rotation part of the plain mirror's correction: the item's x mirror after this plane's reflection,
    /// two reflections and so a rotation.</summary>
    public Quaternion Turn
    {
        get
        {
            // R = M (I - 2 n n^T), M = diag(-1, 1, 1); System.Numerics takes the transpose (row vectors).
            var n = Normal;
            float xx = 1f - 2f * n.X * n.X,
                xy = -2f * n.X * n.Y,
                xz = -2f * n.X * n.Z,
                yy = 1f - 2f * n.Y * n.Y,
                yz = -2f * n.Y * n.Z,
                zz = 1f - 2f * n.Z * n.Z;
            var m = new Matrix4x4(
                -xx,
                xy,
                xz,
                0f,
                -xy,
                yy,
                yz,
                0f,
                -xz,
                yz,
                zz,
                0f,
                0f,
                0f,
                0f,
                1f
            );
            return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
        }
    }

    /// <summary>The left hold shows the item's +Z (its front, a barrel) facing the same way as the right hold does,
    /// within a right angle: no half turn and no turn past side-on.</summary>
    public bool KeepsFront => UnityQuat.Rotate(Turn, Vector3.UnitZ).Z > 0f;
}
