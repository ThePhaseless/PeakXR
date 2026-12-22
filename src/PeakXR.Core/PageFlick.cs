using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// One stick flick turns one page of the emote wheel. Unlike <see cref="SnapTurn"/> it wants the stick back in the
/// centre before the next flick, also across to the other side and after the wheel opens: the stick may still be over
/// from walking then, and a page that turned by itself would hide the emote the hand is reaching for.
/// </summary>
public sealed class PageFlick
{
    /// <summary>Sideways deflection that turns the page.</summary>
    public const float Flick = 0.7f;

    /// <summary>Deflection under which the stick counts as let go.</summary>
    public const float Centre = 0.3f;

    /// <summary>A flick turned the page (or met the last one) and the stick has not been back in the centre since: until
    /// then it must not walk or turn either, also once the wheel has closed.</summary>
    public bool Held { get; private set; }

    private bool ready;

    /// <summary>The wheel opened or went away: the stick has to pass the centre first.</summary>
    public void Reset()
    {
        ready = false;
        Held = false;
    }

    /// <summary>Once per frame. +1: next page (stick right), -1: previous, 0: nothing.</summary>
    public int Update(Vector2 stick)
    {
        if (stick.Length() < Centre)
        {
            ready = true;
            Held = false;
            return 0;
        }
        if (!ready || MathF.Abs(stick.X) < Flick || MathF.Abs(stick.X) <= MathF.Abs(stick.Y))
            return 0;
        ready = false;
        Held = true;
        return stick.X > 0f ? 1 : -1;
    }

    /// <summary>What stands over the wheel: the page and the flicks that lead somewhere from it. Empty with one page.</summary>
    /// <param name="page">Page shown, from 0.</param>
    /// <param name="pages">How many the wheel has.</param>
    /// <param name="left">The control sits on the left controller.</param>
    /// <param name="pad">It is a Vive wand's pad, which takes clicks, not a stick.</param>
    public static string Label(int page, int pages, bool left, bool pad)
    {
        if (pages < 2)
            return "";
        string side =
            page <= 0 ? "right"
            : page >= pages - 1 ? "left"
            : "left or right";
        return $"Page {page + 1}/{pages}\n{(left ? "Left" : "Right")} {(pad ? "pad: click" : "stick: flick")} {side}";
    }
}
