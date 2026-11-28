using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Boxes that fill the space a standing body and the ledge guard's corner rays take over a tilted slab, so the
/// self-test can check it clear (#240). A body and the rays are vertical while the slab leans, so one box tilted with
/// the slab leaves its uphill side open at torso height, and one level box either dips into the slab or leaves a
/// wedge over it. Instead: level columns stepped up the slope, each over the highest surface under it, plus a thin
/// layer tilted with the slab that fills the wedge under each column's step. None reaches below the slab's plane.
/// </summary>
public static class SlopeClearance
{
    /// <summary>One box: its centre and half extents in the stand's frame (x to the side, y up, z uphill and level,
    /// the origin on the surface at the stand), its z axis raised by <see cref="Pitch"/> degrees about x.</summary>
    public readonly struct Box(Vector3 centre, Vector3 half, float pitch)
    {
        public readonly Vector3 Centre = centre;
        public readonly Vector3 Half = half;
        public readonly float Pitch = pitch;
    }

    const int Columns = 4;

    /// <summary>The boxes over a <paramref name="slopeDeg"/> slope out to <paramref name="half"/> level metres from
    /// the stand each way, from <paramref name="lift"/> to <paramref name="height"/> over the surface under them.</summary>
    public static Box[] Boxes(float slopeDeg, float half, float height, float lift)
    {
        float a = slopeDeg * MathF.PI / 180f;
        float tan = MathF.Tan(a),
            sin = MathF.Sin(a),
            cos = MathF.Cos(a);
        float d = 2f * half / Columns;
        var boxes = new Box[Columns + 1];
        for (int i = 0; i < Columns; i++)
        {
            float z0 = -half + i * d;
            float ground = (z0 + d) * tan;
            boxes[i] = new Box(
                new Vector3(0f, ground + (lift + height) * 0.5f, z0 + d * 0.5f),
                new Vector3(half, (height - lift) * 0.5f, d * 0.5f),
                0f
            );
        }
        // Thick enough (along the normal) to reach past a column's step, d * tan over the surface, and long enough
        // that its top face still reaches half uphill.
        float t = d * sin + 0.05f;
        var normal = new Vector3(0f, cos, -sin);
        boxes[Columns] = new Box(
            normal * (lift + t * 0.5f),
            new Vector3(half, t * 0.5f, half / cos + (lift + t) * tan),
            slopeDeg
        );
        return boxes;
    }
}
