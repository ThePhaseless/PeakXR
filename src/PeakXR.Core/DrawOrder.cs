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

    /// <summary>UI on or near a hand (labels, rings, wrist display, the backpack wheels in the world, belt slots)
    /// and world labels: after smoke and other transparent effects, under the keyboard and every comfort overlay.</summary>
    public const short HandUi = 29000;

    /// <summary>A hint plate: over the belt slots and the rest at the hands, whose frames would run through its
    /// words.</summary>
    public const short Hint = HandUi + 1;

    /// <summary>A wheel open at the hand: its rings reach over the wrist display and the belt slots, and cover them while
    /// it is open (#439).</summary>
    public const short Wheel = HandUi + 2;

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

    /// <summary>The boot splash's particles (the black hole, its sparks, the starburst). Flat draws them over the
    /// splash canvas (orders 55 and 0 against the canvas's 0 at 100 m); converted to world UI the canvas would cover
    /// them, so they sit just over every converted canvas and keep their own order (#421).</summary>
    public static short SplashParticles(int original) =>
        (short)(WorldUi + 1501 + System.Math.Clamp(original, 0, 400));

    /// <summary>A page while a hand holds it up (the boarding card, the passport, the guidebook): over all hand UI, so
    /// nothing at the hands or the belt draws on its face, whatever lies behind it and however near (#371, #374, #375).
    /// It keeps its depth test: a glove in front still covers it, and the UI on that glove shows with it.</summary>
    /// <param name="original">The game's own order, which still ranks the page's parts.</param>
    public static short HeldPage(int original) =>
        (short)(Wheel + 1 + System.Math.Clamp(original, 0, 800));

    /// <summary>Why a hand was refused, and where: over a held page too, or a refusal at the page would be silent.</summary>
    public const short Refusal = HandUi + 900;

    /// <summary>The loading space's floor (it has no walls): world-space UI sorts by order before distance, and the
    /// floor's centre is nearer the eye than the progress bar and skip ring on it.</summary>
    public const short LoadingRoom = -100;
}
