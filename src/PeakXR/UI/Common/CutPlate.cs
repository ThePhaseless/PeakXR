using System.Collections.Generic;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Common;

/// <summary>What a <see cref="CutPlate"/> draws.</summary>
internal enum CutKind
{
    Plate,
    Ribbon,
    Line,
}

/// <summary>
/// A hand-cut plate, ribbon or divider that fills its rect (<see cref="CutShape"/>). Make one with
/// <see cref="LookKit.Plate"/>, which leaves it out of the raycast. Text on a plate is a child of it: only an ancestor
/// counts as the backing that spares the text a halo (<see cref="World.BackdropStrip"/>).
/// </summary>
internal sealed class CutPlate : MaskableGraphic
{
    /// <summary>How far a shape fades out past its outline, in units: MSAA is held at 1 while foveation runs, and a
    /// slanted edge would show steps.</summary>
    private const float Rim = 1.5f;

    // Shared: meshes are built one at a time, on the main thread.
    private static readonly System.Numerics.Vector2[] Points = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];
    private static readonly System.Numerics.Vector2[] RimPoints = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];

    private CutKind kind;
    private int seed;
    private Vector2 tip;
    private float footWidth;

    /// <summary>Picks the shape among its kind; fixed per control, so it looks the same on every opening.</summary>
    internal int Seed
    {
        get => seed;
        set
        {
            if (seed == value)
                return;
            seed = value;
            SetVerticesDirty();
        }
    }

    internal CutKind Kind
    {
        get => kind;
        set
        {
            if (kind == value)
                return;
            kind = value;
            SetVerticesDirty();
        }
    }

    /// <summary>How far content stands in from a plate's rect, on every side, to lie inside its outline whatever the
    /// seed. A ribbon's text also clears its notches (<see cref="CutShape.Notch"/>).</summary>
    internal float Margin
    {
        get
        {
            var size = rectTransform.rect.size;
            return CutShape.Margin(size.x, size.y);
        }
    }

    /// <summary>Gives the plate a pointer to <paramref name="spot"/>, in the plate's own space and usually outside its
    /// rect, as part of one outline. <paramref name="width"/> is the pointer's foot. Cheap to call again with the same
    /// values.</summary>
    internal void Point(Vector2 spot, float width)
    {
        if (tip == spot && Mathf.Approximately(footWidth, width))
            return;
        tip = spot;
        footWidth = width;
        SetVerticesDirty();
    }

    internal void NoPoint() => Point(Vector2.zero, 0f);

    /// <summary>How often its mesh was built (self-tests): a plate that holds still builds none.</summary>
    internal int Builds { get; private set; }

    /// <summary>The points it draws, in its own space (self-tests).</summary>
    internal void Outline(List<Vector2> into)
    {
        into.Clear();
        var origin = rectTransform.rect.min;
        int count = Cut();
        for (int i = 0; i < count; i++)
            into.Add(origin + new Vector2(Points[i].X, Points[i].Y));
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Builds++;
        var rect = rectTransform.rect;
        Fill(vh, Points, Cut(), rect.size / 2f, rect.min, color, Rim);
    }

    /// <summary>Writes the outline into <see cref="Points"/>, from the rect's lower left corner.</summary>
    private int Cut()
    {
        var rect = rectTransform.rect;
        int count = kind switch
        {
            CutKind.Ribbon => CutShape.Ribbon(seed, rect.width, rect.height, Points),
            CutKind.Line => CutShape.Line(seed, rect.width, rect.height, Points),
            _ => CutShape.Plate(seed, rect.width, rect.height, Points),
        };
        if (footWidth <= 0f)
            return count;
        var centre = new System.Numerics.Vector2(rect.width, rect.height) / 2f;
        var spot = new System.Numerics.Vector2(tip.x - rect.xMin, tip.y - rect.yMin);
        return CutShape.PointTo(Points, count, centre, spot, footWidth);
    }

    /// <summary>A small plate as part of another graphic's mesh.</summary>
    internal static void Tile(VertexHelper vh, int seed, Rect rect, Color color)
    {
        int count = CutShape.Plate(seed, rect.width, rect.height, Points);
        Fill(vh, Points, count, rect.size / 2f, rect.min, color, Rim);
    }

    /// <summary>Adds the outline as a fan from <paramref name="centre"/>, and around it a rim that fades to nothing
    /// over <paramref name="rim"/> units. Points and centre count from <paramref name="origin"/>.</summary>
    internal static void Fill(
        VertexHelper vh,
        System.Numerics.Vector2[] points,
        int count,
        Vector2 centre,
        Vector2 origin,
        Color32 color,
        float rim
    )
    {
        if (count < 3)
            return;
        int first = vh.currentVertCount;
        vh.AddVert(origin + centre, color, Vector4.zero);
        for (int i = 0; i < count; i++)
        {
            vh.AddVert(origin + new Vector2(points[i].X, points[i].Y), color, Vector4.zero);
            vh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % count);
        }
        CutShape.Inset(points, count, -rim, RimPoints);
        color.a = 0;
        Ring(vh, first + 1, RimPoints, count, origin, color);
    }

    /// <summary>Joins <paramref name="count"/> vertices that are already there, from <paramref name="edge"/> on, to a
    /// second outline with as many points.</summary>
    internal static void Ring(
        VertexHelper vh,
        int edge,
        System.Numerics.Vector2[] points,
        int count,
        Vector2 origin,
        Color32 color
    )
    {
        int other = vh.currentVertCount;
        for (int i = 0; i < count; i++)
        {
            vh.AddVert(origin + new Vector2(points[i].X, points[i].Y), color, Vector4.zero);
            int next = (i + 1) % count;
            vh.AddTriangle(edge + i, other + i, other + next);
            vh.AddTriangle(edge + i, other + next, edge + next);
        }
    }
}
