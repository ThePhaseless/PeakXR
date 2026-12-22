using System;

namespace PeakXR.Core;

/// <summary>
/// Size and height of a loading screen floating in the VR loading room. With its backing card gone a screen's
/// art can reach far past the flat screen edge (the plane screen's globe and polar grid hang ~2800 units below
/// its centre), so the art is scaled to fit a comfortable view and lifted to stay above the floor.
/// </summary>
public readonly struct LoadingLayout
{
    /// <summary>Vertical half angle the art may span, seen from the panel distance.</summary>
    public const float MaxHalfAngleV = 24f;

    /// <summary>Horizontal half angle the art may span.</summary>
    public const float MaxHalfAngleH = 35f;

    /// <summary>Lowest the art may come to the room floor, in metres: the progress ring (0.41 m at the panel distance)
    /// with its gap and floor room still fits under it, also for a seated eye.</summary>
    public const float FloorMargin = 0.55f;

    /// <summary>The progress and skip rings' size from the eye. The game's thin ring at the old 0.12 m drew 2.3 degrees
    /// (about 12 px of the eye shot, where the bar it replaced ran 100 px): too small to tell a load is running.</summary>
    public const float RingDegrees = 8f;

    /// <summary>Inner and outer edge of the drawn ring band, as shares of the ring's half width: where the game's
    /// <c>UI_Ring_Thin</c> crosses half its peak alpha, measured in its texture, so the ring keeps its thickness.</summary>
    public const float RingInner = 0.655f;
    public const float RingOuter = 0.82f;

    /// <summary>Gap between the art's bottom and the ring's top, and least room under the ring, in metres: the old
    /// 0.12 m ring sat 0.1 m under the art and never lower than 0.15 m.</summary>
    private const float RingGap = 0.04f;
    private const float RingFloor = 0.09f;

    /// <summary>How far out the splash's skip ring stands, in metres. The splash logo reaches about 19 degrees under
    /// the eye; at the panel distance a ring that far down would hit the floor limit and ride back up into the logo,
    /// while this near the same angular ring fits between the logo and the floor.</summary>
    public const float SplashRingDistance = 1.5f;

    /// <summary>Degrees under the eye's level of the resting splash logo's bottom (its LandCrab image rect, measured by
    /// vr.05c at 18.8 on 2026-12-02). The canvas is centred on the eye, so this holds at any eye height; the logo
    /// grows to it after the splash is adopted, so it cannot be measured then.</summary>
    public const float SplashLogoDegrees = 19f;

    /// <summary>Panel scale: metres per canvas unit.</summary>
    public readonly float MetersPerUnit;

    /// <summary>Height of the canvas centre above the floor, in metres.</summary>
    public readonly float CenterHeight;

    /// <summary>Height of the art's lowest point above the floor, in metres.</summary>
    public readonly float ContentBottom;

    /// <summary>Sideways shift of the canvas centre (metres, + to the viewer's right) that puts the art's middle
    /// straight ahead.</summary>
    public readonly float CenterX;

    public LoadingLayout(
        float metersPerUnit,
        float centerHeight,
        float contentBottom,
        float centerX = 0f
    )
    {
        MetersPerUnit = metersPerUnit;
        CenterHeight = centerHeight;
        ContentBottom = contentBottom;
        CenterX = centerX;
    }

    /// <summary>The ring's alpha at <paramref name="d"/> from its centre (a share of its half width):
    /// a solid band with edges one <paramref name="texel"/> wide.</summary>
    public static float RingAlpha(float d, float texel) =>
        SlotCell.Edge(MathF.Max(RingInner - d, d - RingOuter), texel);

    /// <summary>Height above the floor of the centre of a ring <paramref name="size"/> metres across: its top just under
    /// the art, its bottom clear of the floor.</summary>
    public float RingCenter(float size) =>
        MathF.Max(ContentBottom - RingGap - size * 0.5f, RingFloor + size * 0.5f);

    /// <summary>Height above the floor of the point <paramref name="degrees"/> under the eye's level,
    /// <paramref name="distance"/> out.</summary>
    public static float UnderEye(float eyeHeight, float degrees, float distance) =>
        eyeHeight - distance * MathF.Tan(degrees * MathF.PI / 180f);

    /// <summary>Canvas point (<paramref name="x"/>, <paramref name="y"/>) straight ahead at
    /// <paramref name="eyeHeight"/>: the flight screen centres its globe, not its art, so the globe and the sky behind
    /// it share one centre seen from the eye. Off the art's middle one edge of the art
    /// (<paramref name="minX"/>..<paramref name="maxY"/>) comes further out, so the scale shrinks until that edge is
    /// back inside <see cref="MaxHalfAngleV"/> and <see cref="MaxHalfAngleH"/> at <paramref name="distance"/>; it
    /// never grows. No floor lift: that look has no floor, so its art may reach under the room's floor level.</summary>
    public LoadingLayout CenteredOn(
        float x,
        float y,
        float minX,
        float maxX,
        float minY,
        float maxY,
        float distance,
        float eyeHeight
    )
    {
        var mpu = MetersPerUnit;
        var halfHeight = MathF.Max(maxY - y, y - minY);
        var halfWidth = MathF.Max(maxX - x, x - minX);
        var maxHalfHeight = distance * MathF.Tan(MaxHalfAngleV * MathF.PI / 180f);
        var maxHalfWidth = distance * MathF.Tan(MaxHalfAngleH * MathF.PI / 180f);
        if (halfHeight * mpu > maxHalfHeight)
            mpu = maxHalfHeight / halfHeight;
        if (halfWidth * mpu > maxHalfWidth)
            mpu = maxHalfWidth / halfWidth;
        var center = eyeHeight - y * mpu;
        return new LoadingLayout(mpu, center, center + minY * mpu, -x * mpu);
    }

    /// <summary>
    /// Fits art spanning <paramref name="minX"/>..<paramref name="maxX"/>, <paramref name="minY"/>..
    /// <paramref name="maxY"/> (canvas units around the canvas centre). Never larger than the default scale
    /// (<paramref name="defaultWidth"/> metres for <paramref name="canvasWidth"/> units); the art's centre goes
    /// straight ahead at eye height, then up if its bottom would sink below <see cref="FloorMargin"/>.
    /// </summary>
    public static LoadingLayout Fit(
        float minX,
        float maxX,
        float minY,
        float maxY,
        float canvasWidth,
        float defaultWidth,
        float distance,
        float eyeHeight
    )
    {
        var mpu = canvasWidth > 0f ? defaultWidth / canvasWidth : 0.001f;
        var height = maxY - minY;
        // The art's middle goes straight ahead (a screen composed off its canvas centre would sit to one side).
        var halfWidth = (maxX - minX) * 0.5f;
        var midX = (minX + maxX) * 0.5f;
        if (height <= 0f && halfWidth <= 0f)
            return new LoadingLayout(mpu, eyeHeight, eyeHeight);

        var maxHeight = 2f * distance * MathF.Tan(MaxHalfAngleV * MathF.PI / 180f);
        var maxHalfWidth = distance * MathF.Tan(MaxHalfAngleH * MathF.PI / 180f);
        if (height * mpu > maxHeight)
            mpu = maxHeight / height;
        if (halfWidth * mpu > maxHalfWidth)
            mpu = maxHalfWidth / halfWidth;

        var center = eyeHeight - (minY + maxY) * 0.5f * mpu;
        var bottom = center + minY * mpu;
        if (bottom < FloorMargin)
        {
            center += FloorMargin - bottom;
            bottom = FloorMargin;
        }
        return new LoadingLayout(mpu, center, bottom, -midX * mpu);
    }
}

/// <summary>
/// Hold a button to confirm (skip the boot splash): fills over <see cref="HoldSeconds"/>, drains twice as fast
/// when released, fires once per hold. A button already down when armed must be released first, so picking a
/// controller up with a finger on the trigger never skips.
/// </summary>
public sealed class HoldToConfirm
{
    public float HoldSeconds = 0.6f;

    private bool waitRelease;
    private bool fired;

    public float Progress { get; private set; }

    public void Arm(bool held)
    {
        Progress = 0f;
        fired = false;
        waitRelease = held;
    }

    /// <summary>True on the frame the hold completes.</summary>
    public bool Update(float dt, bool held)
    {
        if (!held)
        {
            waitRelease = false;
            fired = false;
            Progress = MathF.Max(0f, Progress - dt * 2f / HoldSeconds);
            return false;
        }
        if (waitRelease || fired)
            return false;
        Progress = MathF.Min(1f, Progress + dt / HoldSeconds);
        fired = Progress >= 1f;
        return fired;
    }
}
