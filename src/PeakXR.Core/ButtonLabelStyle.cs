using System.Numerics;

namespace PeakXR.Core;

/// <summary>The colour that marks a hinted button.</summary>
public static class ButtonLabelStyle
{
    /// <summary>sRGB cyan: the lit part of a controller model (<see cref="GhostLooks"/>).</summary>
    public static readonly Vector3 GlyphColor = new(0.45f, 0.85f, 1f);
}
