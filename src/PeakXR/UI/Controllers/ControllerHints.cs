using PeakXR.Core;
using UnityEngine;

namespace PeakXR.UI.Controllers;

/// <summary>
/// Where hint sources say a hand is hinted, and which control, each frame they show (Core
/// <see cref="ControllerHintMarks"/> on <see cref="Time.frameCount"/>). Safe to call with ui.controllers off: the marks
/// are kept and nobody reads them.
/// </summary>
internal static class ControllerHints
{
    internal static readonly ControllerHintMarks Marks = new();

    /// <summary>A hint shows on this hand without meaning one button.</summary>
    public static void Show(bool left) => Marks.Show(left, Time.frameCount);

    /// <summary>A hint means <paramref name="c"/> on this hand.</summary>
    public static void Mark(bool left, VRControl c) => Marks.Mark(left, c, Time.frameCount);

    /// <summary>A VR Guide demo lights <paramref name="b"/> on this hand.</summary>
    public static void Guide(bool left, GuideButton b)
    {
        if (ControllerGhostModel.ControlFor(b, out var c))
            Mark(left, c);
    }

    public static bool Shown(bool left) => Marks.Shown(left, Time.frameCount);

    public static bool Lit(bool left, VRControl c) => Marks.Lit(left, c, Time.frameCount);
}
