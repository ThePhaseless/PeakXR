using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// The colours of PeakXR's own UI, sRGB 0..1: the game's navy, cream and yellow, dark enough that every text on them
/// reaches <see cref="Contrast.MinText"/>. Yellow means lit, filled, or what the laser is on.
/// </summary>
public static class UiLook
{
    public static readonly Vector3 Window = Rgb(0x1a2a4d);
    public static readonly Vector3 Side = Rgb(0x142142);
    public static readonly Vector3 Key = Rgb(0x33466f);
    public static readonly Vector3 KeyDim = Rgb(0x263960);
    public static readonly Vector3 PadKey = Rgb(0x3d5180);
    public static readonly Vector3 Cream = Rgb(0xf0eee2);
    public static readonly Vector3 Yellow = Rgb(0xefbb39);

    /// <summary>Back and stop; its caption is white.</summary>
    public static readonly Vector3 Ribbon = Rgb(0xb0303a);

    /// <summary>Forward: Enter, Accept, Start.</summary>
    public static readonly Vector3 Go = Rgb(0x2f7a3b);
    public static readonly Vector3 BarInside = Rgb(0x101b38);
    public static readonly Vector3 Divider = Rgb(0x2c3f69);
    public static readonly Vector3 Soft = Rgb(0xc3cfe8);

    /// <summary>The faintest text; only for <see cref="Side"/>.</summary>
    public static readonly Vector3 Muted = Rgb(0x8fa0c8);
    public static readonly Vector3 Warn = Rgb(0xff8d84);

    /// <summary>Alpha of the caption of a control that is off.</summary>
    public const float CaptionOff = 0.6f;

    /// <summary>Alpha of a sign (minus, plus, check mark) of a control that is off: it is no text to read.</summary>
    public const float GlyphOff = 0.3f;

    /// <summary>TextMeshPro's <c>_FaceDilate</c> for navy letters on a light plate. The soft edge of a letter is blended
    /// in linear light, which thins dark strokes on light as much as it thickens light ones on navy, and at the size of
    /// the smallest text most of a stroke is edge: in the headset "Snap" on its cream button reached 2.3:1 where the two
    /// colours have 12:1. This much brings the strokes back to the weight of the cream ones beside them. The game's font has a
    /// wide distance field, so a little goes far: at 0.25 the letters ran together and the 6 and 0 closed.</summary>
    public const float DarkInkDilate = 0.1f;

    /// <summary>Whether a box is light, so that it darkens under the laser and carries navy text.</summary>
    public static bool IsLight(Vector3 box) => Contrast.Luminance(box) > 0.18f;

    /// <summary>A button's box under the laser. Its caption is <see cref="Window"/> then.</summary>
    public static Vector3 Over(Vector3 box) => IsLight(box) ? box * 0.85f : Yellow;

    /// <summary>A button's box while pressed. Its caption is <see cref="Window"/> then.</summary>
    public static Vector3 Down(Vector3 box) => (IsLight(box) ? box : Yellow) * 0.8f;

    /// <summary>The box of a control that is off: sunk into the window. A light one keeps more of itself, because the
    /// text on it is the value that is set and has to stay readable.</summary>
    public static Vector3 Disabled(Vector3 box) =>
        Vector3.Lerp(Window, box, IsLight(box) ? 0.7f : 0.4f);

    private static Vector3 Rgb(int hex) =>
        new Vector3((hex >> 16) & 0xff, (hex >> 8) & 0xff, hex & 0xff) / 255f;
}
