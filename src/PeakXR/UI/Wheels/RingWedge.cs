using PeakXR.Core;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Wheels;

/// <summary>
/// Widens the wedge of a slice in an outer emote ring until the ring closes (#439). Only the wedge's mesh changes: it
/// draws the game's own sprite on a strip bent round the wheel (<see cref="WheelSegment.OnRing"/>), so the sprite's
/// corners, soft edge and sharpness stay the inner ring's, the slice's Animator tints and grows it as before, and as the
/// picture's mask it cuts the picture to the new shape. The picture itself keeps its size.
/// </summary>
internal sealed class RingWedge : BaseMeshEffect
{
    // The strip: past the wedge on every side by its soft edge, 1.5 degrees of the art to a column.
    private const int Columns = 36;
    private const float FromDegrees = -6f;
    private const float ToDegrees = 48f;
    private const float FromFraction = 0.19f;
    private const float ToFraction = 0.49f;

    // Shares of the wedge's rect from its lower left corner, inner and outer edge in turn: in the sprite and as drawn.
    private readonly Vector2[] art = new Vector2[2 * (Columns + 1)];
    private readonly Vector2[] drawn = new Vector2[2 * (Columns + 1)];
    private int ring;

    /// <summary>Widens the wedge of <paramref name="slice"/> for <paramref name="ring"/>, 1 the first outer one.</summary>
    public static void Widen(UIWheelSlice slice, int ring)
    {
        var wedge = slice.GetComponentInChildren<Mask>(true);
        if (wedge == null)
            return;
        var effect = wedge.gameObject.AddComponent<RingWedge>();
        effect.ring = ring;
        for (int i = 0; i < effect.art.Length; i++)
        {
            float fraction = i % 2 == 0 ? FromFraction : ToFraction;
            float degrees = Mathf.Lerp(FromDegrees, ToDegrees, i / 2 / (float)Columns);
            effect.art[i] = Share(fraction, degrees, 0);
            effect.drawn[i] = Share(fraction, degrees, ring);
        }
    }

    /// <summary>Whether a world point in the wheel's plane lies on the drawn wedge of <paramref name="slice"/>.</summary>
    public static bool Contains(UIWheelSlice slice, Vector3 point)
    {
        var rect = (RectTransform)slice.transform;
        var local = rect.InverseTransformPoint(point);
        return WheelSegment.Contains(local.x, local.y, rect.rect.width, RingOf(slice));
    }

    /// <summary>The ring a slice was widened for, 0 for the game's own.</summary>
    public static int RingOf(UIWheelSlice slice)
    {
        var effect = slice.GetComponentInChildren<RingWedge>(true);
        return effect != null ? effect.ring : 0;
    }

    public override void ModifyMesh(VertexHelper vh)
    {
        // Image's own quad, lower left corner first (Image.GenerateSimpleSprite).
        if (!IsActive() || vh.currentVertCount != 4)
            return;
        var low = default(UIVertex);
        var high = default(UIVertex);
        vh.PopulateUIVertex(ref low, 0);
        vh.PopulateUIVertex(ref high, 2);
        vh.Clear();
        var size = high.position - low.position;
        var uv = high.uv0 - low.uv0;
        var v = low;
        for (int i = 0; i < drawn.Length; i++)
        {
            v.position = low.position + new Vector3(size.x * drawn[i].x, size.y * drawn[i].y, 0f);
            v.uv0 = low.uv0 + new Vector4(uv.x * art[i].x, uv.y * art[i].y, 0f, 0f);
            vh.AddVert(v);
            if (i < 3 || i % 2 == 0)
                continue;
            vh.AddTriangle(i - 3, i, i - 2);
            vh.AddTriangle(i - 3, i - 1, i);
        }
    }

    private static Vector2 Share(float fraction, float degrees, int ring)
    {
        var spot = WheelSegment.OnRing(fraction, degrees, ring);
        return new Vector2(spot.X + 0.5f, spot.Y + 0.5f);
    }
}
