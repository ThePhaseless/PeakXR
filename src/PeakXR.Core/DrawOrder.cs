using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Sorting orders of everything PeakXR draws over the world. URP sorts transparents by sorting order before
/// render queue, so these decide what covers what: the comfort overlays (fade, edge glow, vignette) always win,
/// and UI at the hands draws over the player's own hands and arms (no depth test) but still under them.
/// </summary>
public static class DrawOrder
{
    /// <summary>The head-in-wall cue: over the fade it explains, so the player sees why it is black and where to
    /// move.</summary>
    public const short WallCue = short.MaxValue;

    /// <summary>The head-locked fade sphere: covers everything else.</summary>
    public const short Fade = short.MaxValue - 1;

    /// <summary>The peripheral status rim.</summary>
    public const short Rim = short.MaxValue - 2;

    /// <summary>The comfort vignette.</summary>
    public const short Vignette = short.MaxValue - 3;

    /// <summary>The laser's cursor dot, over its own rim and beam.</summary>
    public const short LaserCursor = short.MaxValue - 4;

    /// <summary>The laser beam and the cursor's dark rim.</summary>
    public const short LaserBeam = short.MaxValue - 5;

    /// <summary>The VR keyboard canvas.</summary>
    public const short Keyboard = 30000;

    /// <summary>UI on or near a hand (labels, rings, wrist display, wheels, belt slots) and world labels: after
    /// smoke and other transparent effects, under the keyboard and every comfort overlay.</summary>
    public const short HandUi = 29000;

    /// <summary>The controller model at a hinted hand, or in place of the scout's at a menu: under its labels and leader
    /// lines.</summary>
    public const short ControllerGhost = HandUi - 1;

    /// <summary>Base of the game's canvases once converted to world space (menus, HUD, name tags). On a monitor their
    /// order only ranked them against other UI; in the world they tie with glass, water and particles at 0, and URP
    /// then draws whichever centre is nearer last, so a window pane or smoke blended over a menu. World walls still
    /// hide them: world-space UI keeps its depth test.</summary>
    public const short WorldUi = 27000;

    /// <summary>A converted canvas's order: <see cref="WorldUi"/> plus the game's own order, clamped so the game's
    /// stacking (modal over pause over title) holds and every menu stays under <see cref="HandUi"/>.</summary>
    public static short WorldCanvas(int original) =>
        (short)(WorldUi + System.Math.Clamp(original, -1000, 1500));

    /// <summary>Hand UI behind a page a hand holds up: under every converted canvas, still after the world's
    /// transparents.</summary>
    public const short BehindPage = WorldUi - 1001;

    /// <summary>The order of hand UI at <paramref name="at"/> while a hand holds up a page (a canvas through
    /// <paramref name="onPage"/>, its <paramref name="pageForward"/> away from the reader). Neither writes depth, so only
    /// the order can put the nearer one on top (#374).</summary>
    // shortcut: the page counts as endless, so UI beside it and past its plane also sorts under menus and name tags;
    // test the page's rect if that ever shows.
    public static short HandUiAt(Vector3 at, Vector3 onPage, Vector3 pageForward) =>
        Vector3.Dot(at - onPage, pageForward) > 0f ? BehindPage : HandUi;

    /// <summary>The loading space's floor (it has no walls): world-space UI sorts by order before distance, and the
    /// floor's centre is nearer the eye than the progress bar and skip ring on it.</summary>
    public const short LoadingRoom = -100;
}
