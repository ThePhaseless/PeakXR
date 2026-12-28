using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>One patch of land added to the flight globe (<see cref="LoadingLooks.ExtraLand"/>).</summary>
public readonly record struct LandPatch(
    float TurnDeg,
    float Scale,
    float X,
    float Y,
    bool FlipMirror
);

/// <summary>How the VR loading space presents one loading screen, so each kind keeps its own look.</summary>
public enum LoadingLook
{
    /// <summary>The plain LOADING screens: a dark void with a floor.</summary>
    Simple,

    /// <summary>The airport flight screen: a planetarium (grid and stars on a dome, globe in depth).</summary>
    Plane,

    /// <summary>The white warp screens: a capped light void.</summary>
    White,

    /// <summary>The boot splash: its logos and particles around the player.</summary>
    Splash,

    /// <summary>The frame before a synchronous scene load: a void and a "Leaving..." label.</summary>
    Leaving,
}

/// <summary>
/// Pure maths behind the VR loading looks, kept free of Unity so the classification and the
/// brightness caps (a comfort rule) are unit tested.
/// </summary>
public static class LoadingLooks
{
    /// <summary>Brightest channel of a light void (white warp, splash cream): never full white in the headset.</summary>
    public const float VoidCap = 0.8f;

    /// <summary>Brightest channel of the splash particles' start colour, so the white flash stays soft.</summary>
    public const float ParticleCap = 0.6f;

    /// <summary>Tilt of the flight screen's orbit about its horizontal axis, in degrees: the top comes toward the
    /// viewer, because the game flies the plane over the top of the globe only.</summary>
    public const float OrbitTilt = -35f;

    /// <summary>The plane's width as a share of the globe's: the game draws it at about 7%, a speck once the screen
    /// is fitted to a comfortable view.</summary>
    public const float PlaneShare = 0.25f;

    /// <summary>How much further out than in the flat game the LOADING arc runs: just over the question marks, which
    /// are as much larger as the plane.</summary>
    public const float TextArcGrowth = 1.35f;

    /// <summary>Least contrast text needs to read (WCAG AA for body text).</summary>
    public const float MinTextContrast = 4.5f;

    /// <summary>The white void's ink as a share of the void: about 9:1 contrast on the plain void.</summary>
    private const float WhiteInkShare = 0.25f;

    private const string CloneSuffix = "(Clone)";
    private const float WhiteTint = 0.2f;
    private const float OrbitFadeDepth = 0.35f;
    private const float DegToRad = MathF.PI / 180f;

    /// <summary>The look for a loading canvas root name. The splash look needs the splash camera, so a name never picks it.</summary>
    public static LoadingLook ForScreen(string rootName)
    {
        if (string.IsNullOrEmpty(rootName))
            return LoadingLook.Simple;
        var name = rootName.EndsWith(CloneSuffix, StringComparison.Ordinal)
            ? rootName[..^CloneSuffix.Length]
            : rootName;
        if (string.Equals(name, "LoadingScreen", StringComparison.Ordinal))
            return LoadingLook.Plane;
        return name.StartsWith("LoadingScreenSimpleWhite", StringComparison.Ordinal)
            ? LoadingLook.White
            : LoadingLook.Simple;
    }

    /// <summary>Only the simple screens stand on a floor; the others float in their void or sky.</summary>
    public static bool HasFloor(LoadingLook look) => look == LoadingLook.Simple;

    /// <summary>Rec. 709 luma of a gamma-space colour.</summary>
    public static float Luma(Rgba c) => 0.2126f * c.R + 0.7152f * c.G + 0.0722f * c.B;

    /// <summary>Scales RGB down so no channel exceeds <paramref name="cap"/>, keeping hue and alpha.</summary>
    public static Rgba CapBrightness(Rgba c, float cap)
    {
        var max = c.Max;
        return max > cap ? c.Scaled(cap / max) : c;
    }

    /// <summary>One fill drawn over <paramref name="under"/> at <paramref name="alpha"/>; the result is opaque.</summary>
    public static Rgba Over(Rgba under, Rgba fill, float alpha)
    {
        var t = Math.Clamp(alpha, 0f, 1f);
        var c = Rgba.Lerp(under, fill, t);
        return new Rgba(c.R, c.G, c.B, 1f);
    }

    /// <summary>The white warp's void: white tinted toward a colourful destination, then capped.</summary>
    public static Rgba WhiteVoid(Rgba? destination)
    {
        var white = new Rgba(1f, 1f, 1f);
        var c = white;
        if (
            destination is { } d
            && d.A >= LoadingPalette.MinKeyAlpha
            && d.Chroma >= LoadingPalette.MinKeyChroma
        )
        {
            var hue = d.Scaled(1f / d.Max);
            c = Rgba.Lerp(white, new Rgba(hue.R, hue.G, hue.B), WhiteTint);
        }
        c = CapBrightness(c, VoidCap);
        return new Rgba(c.R, c.G, c.B, 1f);
    }

    /// <summary>The ink for art on the white void: the void's own hue, dark enough to read (WCAG 4.5:1 or more).</summary>
    public static Rgba WhiteInk(Rgba whiteVoid)
    {
        var c = whiteVoid.Scaled(WhiteInkShare);
        return new Rgba(c.R, c.G, c.B, 1f);
    }

    /// <summary>WCAG contrast ratio of two gamma-space colours, 1 to 21.</summary>
    public static float Contrast(Rgba a, Rgba b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (MathF.Max(la, lb) + 0.05f) / (MathF.Min(la, lb) + 0.05f);
    }

    private static float Luminance(Rgba c) =>
        0.2126f * Linear(c.R) + 0.7152f * Linear(c.G) + 0.0722f * Linear(c.B);

    private static float Linear(float v) =>
        v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);

    /// <summary>Scale that makes a plane <paramref name="planeWidth"/> wide <see cref="PlaneShare"/> of a globe
    /// <paramref name="globeWidth"/> wide; never shrinks it, 1 for bad input.</summary>
    public static float PlaneScale(float planeWidth, float globeWidth)
    {
        if (!(planeWidth > 0f) || !(globeWidth > 0f) || float.IsInfinity(globeWidth))
            return 1f;
        return MathF.Max(1f, PlaneShare * globeWidth / planeWidth);
    }

    /// <summary>The radius to give the LOADING arc whose letters are scaled by <paramref name="letters"/>: the scale
    /// also carries the arc outward, so without this larger letters leave the route. Unchanged for a bad scale.</summary>
    public static float ArcRadius(float radius, float letters) =>
        letters > 0f ? radius * TextArcGrowth / letters : radius;

    /// <summary>Width that fills a camera's view at <paramref name="distance"/>; 0 for bad input.</summary>
    public static float ScreenWidth(float distance, float verticalFovDeg, float aspect)
    {
        if (!(distance > 0f) || !(verticalFovDeg > 0f && verticalFovDeg < 180f) || !(aspect > 0f))
            return 0f;
        return 2f * distance * MathF.Tan(verticalFovDeg * 0.5f * DegToRad) * aspect;
    }

    /// <summary>Scale that makes art <paramref name="drawnUnits"/> wide span <paramref name="halfAngleDeg"/>
    /// each side at <paramref name="distance"/>; 1 when the size is unknown.</summary>
    public static float SkyScale(
        float drawnUnits,
        float metersPerUnit,
        float distance,
        float halfAngleDeg
    )
    {
        if (!(drawnUnits > 0f) || !(metersPerUnit > 0f))
            return 1f;
        return 2f * distance * MathF.Tan(halfAngleDeg * DegToRad) / (drawnUnits * metersPerUnit);
    }

    /// <summary>The orbiting plane fades out over the back of its orbit so it never shows through the globe.</summary>
    public static float OrbitAlpha(float depthOverRadius)
    {
        var t = Math.Clamp(depthOverRadius / OrbitFadeDepth, 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    /// <summary>Direction of star <paramref name="i"/> of <paramref name="count"/> on the flight screen's star sphere
    /// round the player (unit, y up): an even golden-angle spread over the whole sphere, nudged a little per star so
    /// no rows show.</summary>
    public static Vector3 StarPoint(int i, int count)
    {
        var n = Math.Max(count, 1);
        var y = 1f - 2f * (i + 0.5f) / n;
        var r = MathF.Sqrt(MathF.Max(0f, 1f - y * y));
        var yaw = i * 137.508f * DegToRad;
        var p = new Vector3(r * MathF.Sin(yaw), y, r * MathF.Cos(yaw));
        // Tangent nudge of up to a third of the mean spacing, in a direction and length hashed per star: a golden
        // spiral left even shows its spiral arms in the headset.
        var spacing = MathF.Sqrt(4f * MathF.PI / n);
        var east = r > 1e-4f ? new Vector3(MathF.Cos(yaw), 0f, -MathF.Sin(yaw)) : Vector3.UnitX;
        var north = Vector3.Cross(p, east);
        var a = Hash(i, 1f) * 2f * MathF.PI;
        p +=
            0.35f
            * spacing
            * MathF.Sqrt(Hash(i, 2f))
            * (MathF.Cos(a) * east + MathF.Sin(a) * north);
        return Vector3.Normalize(p);
    }

    /// <summary>Land added to the flight globe, whose own land art (Earth/Water/Land) covers only the top the flat
    /// screen shows: patches cut from that art, each turned so its land points where it should go, shrunk, placed
    /// apart and mirrored differently, so the globe reads as a whole planet and no patch as a copy. Two in the south,
    /// two smaller ones either side of the middle band (the plane's orbit passes over the top only). Turn in degrees
    /// (counter-clockwise), scale against the original, centre in globe radii from the globe's.</summary>
    public static readonly LandPatch[] ExtraLand =
    {
        new(200f, 0.7f, -0.36f, -0.44f, false),
        new(160f, 0.55f, 0.39f, -0.46f, true),
        new(95f, 0.45f, -0.42f, 0.04f, true),
        new(268f, 0.4f, 0.45f, -0.06f, false),
    };

    /// <summary>How far the land in the game's land art sits from its rect's centre, in globe radii at scale 1 (the
    /// original, 252 units up on a 1000-unit globe, shows its land at about 0.6).</summary>
    public const float LandReach = 0.35f;

    /// <summary>Where the land in a patch ends up from the patch's centre, as a unit direction: the art's land sits
    /// toward the top of its own rect, so it is that direction turned by the patch.</summary>
    public static Vector2 LandDirection(float turnDeg)
    {
        var a = turnDeg * DegToRad;
        return new Vector2(-MathF.Sin(a), MathF.Cos(a));
    }

    /// <summary>Where a land image's land sits on the globe, in globe radii from its centre.</summary>
    public static Vector2 LandPoint(float x, float y, float turnDeg, float scale) =>
        new Vector2(x, y) + LandReach * MathF.Abs(scale) * LandDirection(turnDeg);

    /// <summary>The globe third a point (globe radii) falls in: 1 top, 0 middle, -1 bottom.</summary>
    public static int LandThird(float y) =>
        y > 1f / 3f ? 1
        : y < -1f / 3f ? -1
        : 0;

    /// <summary>The local offset that a child turned by <paramref name="turnDeg"/> and scaled by
    /// (<paramref name="scaleX"/>, <paramref name="scaleY"/>) needs to move by <paramref name="parentOffset"/> in its
    /// parent: a UI shadow is offset in local space, so a turned copy keeps its shadow falling the original's way.
    /// Zero for a zero scale.</summary>
    public static Vector2 LocalOffset(
        Vector2 parentOffset,
        float turnDeg,
        float scaleX,
        float scaleY
    )
    {
        if (scaleX == 0f || scaleY == 0f)
            return Vector2.Zero;
        var a = -turnDeg * DegToRad;
        var x = parentOffset.X * MathF.Cos(a) - parentOffset.Y * MathF.Sin(a);
        var y = parentOffset.X * MathF.Sin(a) + parentOffset.Y * MathF.Cos(a);
        return new Vector2(x / scaleX, y / scaleY);
    }

    /// <summary>Size of star <paramref name="i"/> against the game's own star, 0.5 to 1.2.</summary>
    public static float StarSize(int i) => 0.5f + 0.7f * Hash(i, 3f);

    // A per-star value in [0, 1) uncorrelated with the spiral's order.
    private static float Hash(int i, float salt) =>
        Frac(MathF.Sin(i * 12.9898f + salt * 78.233f) * 43758.5453f);

    private static float Frac(float x) => x - MathF.Floor(x);

    /// <summary>Golden-angle spread of the white void's motes around the player (metres, y up).</summary>
    public static Vector3 MotePoint(int i, int count)
    {
        var n = Math.Max(count, 1);
        var f = i * 0.618034f;
        var radius = 2.5f + 3.5f * (f - MathF.Floor(f));
        var yaw = i * 137.508f * DegToRad;
        var height = 0.4f + 2.2f * ((i + 0.5f) / n);
        return new Vector3(radius * MathF.Sin(yaw), height, radius * MathF.Cos(yaw));
    }
}
