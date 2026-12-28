using System;
using PeakXR.Core;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Common;

/// <summary>
/// A bar like the game's stamina bar: an even cream frame, dark inside, a yellow fill with a slightly slanted end. Any
/// width, from 20 units tall. The frame keeps still while the fill moves. Its colour multiplies all three, so a tint
/// dims the bar as one.
/// </summary>
internal sealed class LookBar : MaskableGraphic
{
    private const float Rim = 1.5f;

    // Inside the bar the soft edge has to fit a frame three units thick.
    private const float InnerRim = 0.75f;

    // A smaller move of the fill's end cannot be seen.
    private const float MinMove = 0.25f;

    private static readonly System.Numerics.Vector2[] Outline = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];
    private static readonly System.Numerics.Vector2[] Inner = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];
    private static readonly System.Numerics.Vector2[] Filled = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];

    private int seed;
    private float frame = 3f;
    private float fraction;
    private float drawn;

    /// <summary>Picks the outline; fixed per bar, so it looks the same on every opening.</summary>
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

    /// <summary>Thickness of the cream frame, up to <see cref="CutShape.BarFill"/>, where the fill begins.</summary>
    internal float Frame
    {
        get => frame;
        set
        {
            if (Mathf.Approximately(frame, value))
                return;
            frame = value;
            SetVerticesDirty();
        }
    }

    /// <summary>How full the bar is, 0 to 1. Redraws only when the fill's end visibly moves, so it may be called every
    /// frame.</summary>
    internal void Set(float value)
    {
        // Mathf.Clamp01 would let a value that is no number through.
        fraction = value > 0f ? Mathf.Min(value, 1f) : 0f;
        bool end = fraction is 0f or 1f;
        if (
            Mathf.Abs(fraction - drawn) * rectTransform.rect.width < MinMove
            && !(end && fraction != drawn)
        )
            return;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        drawn = fraction;
        var rect = rectTransform.rect;
        float width = rect.width,
            height = rect.height;
        int count = CutShape.Bar(seed, width, height, Outline);
        if (count == 0)
            return;
        // The frame is a ring and not a plate under the inside, so a bar that fades out shows no second layer.
        int first = vh.currentVertCount;
        Color32 cream = LookKit.Cream * color;
        foreach (var p in Outline.AsSpan(0, count))
            vh.AddVert(rect.min + new Vector2(p.X, p.Y), cream, Vector4.zero);
        CutShape.Inset(Outline, count, frame, Inner);
        CutPlate.Ring(vh, first, Inner, count, rect.min, cream);
        CutShape.Inset(Outline, count, -Rim, Filled);
        var clear = cream;
        clear.a = 0;
        CutPlate.Ring(vh, first, Filled, count, rect.min, clear);
        CutPlate.Fill(
            vh,
            Inner,
            count,
            rect.size / 2f,
            rect.min,
            LookKit.BarInside * color,
            InnerRim
        );

        CutShape.Inset(Outline, count, CutShape.BarFill, Inner);
        int filled = CutShape.CutRight(Inner, count, width, height, fraction, Filled);
        var middle = new Vector2(
            (CutShape.BarInset + CutShape.FillX(width, fraction)) / 2f,
            height / 2f
        );
        CutPlate.Fill(vh, Filled, filled, middle, rect.min, LookKit.Yellow * color, InnerRim);
    }
}
