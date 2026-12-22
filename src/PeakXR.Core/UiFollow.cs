using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Yaw of a body-locked panel that lazily follows the head: it stays put while the head turns
/// within <see cref="Threshold"/>, then eases back in front until it is within <see cref="Settle"/>.
/// Keeps the HUD readable without swimming with every small head motion.
/// </summary>
public sealed class LazyYawFollow
{
    /// <summary>Degrees the head may turn away before the panel starts following.</summary>
    public float Threshold = 35f;

    /// <summary>Degrees from the head yaw at which following stops.</summary>
    public float Settle = 2f;

    /// <summary>Exponential catch-up rate (1/s).</summary>
    public float Rate = 4f;

    bool _initialized;

    /// <summary>Current panel yaw in degrees, (-180, 180].</summary>
    public float Yaw { get; private set; }
    public bool Catching { get; private set; }

    public float Update(float targetYaw, float dt)
    {
        if (!_initialized)
        {
            Snap(targetYaw);
            return Yaw;
        }

        float delta = LookMath.WrapDegrees(targetYaw - Yaw);
        if (!Catching && MathF.Abs(delta) > Threshold)
            Catching = true;

        if (Catching)
        {
            float alpha = ExpSmooth.Factor(Rate, dt);
            Yaw = LookMath.WrapDegrees(Yaw + delta * alpha);
            if (MathF.Abs(LookMath.WrapDegrees(targetYaw - Yaw)) <= Settle)
                Catching = false;
        }
        return Yaw;
    }

    public void Snap(float yaw)
    {
        Yaw = LookMath.WrapDegrees(yaw);
        Catching = false;
        _initialized = true;
    }
}

/// <summary>
/// Eased fade level: moves linearly toward the target at one full sweep per <see cref="Seconds"/>
/// and reports a smoothstep of that, so fades start and end gently.
/// </summary>
public sealed class FadeEaser
{
    public float Seconds = 0.3f;

    /// <summary>Linear progress, 0..1.</summary>
    public float Linear { get; private set; }

    /// <summary>Eased output, 0 = clear, 1 = black.</summary>
    public float Alpha => Linear * Linear * (3f - 2f * Linear);

    public float Update(float target, float dt)
    {
        target = Math.Clamp(target, 0f, 1f);
        if (Seconds <= 0f)
            Linear = target;
        else
        {
            float step = dt / Seconds;
            Linear =
                Linear < target
                    ? MathF.Min(target, Linear + step)
                    : MathF.Max(target, Linear - step);
        }
        return Alpha;
    }

    /// <summary>Jump straight to a level, e.g. black right after a hard cut the mod could not fade.</summary>
    public void Snap(float alpha) => Linear = Math.Clamp(alpha, 0f, 1f);
}

/// <summary>World-panel placement math in Unity's convention (yaw 0 = +Z, 90 = +X, Y up).</summary>
public static class PanelMath
{
    /// <summary>Heading of a head pose in degrees. When looking straight up or down, the head's
    /// up vector says where the face points.</summary>
    public static float YawOf(Vector3 forward, Vector3 up)
    {
        float x = forward.X,
            z = forward.Z;
        if (x * x + z * z < 1e-4f)
        {
            float sign = forward.Y < 0f ? 1f : -1f;
            x = up.X * sign;
            z = up.Z * sign;
        }
        return MathF.Atan2(x, z) * UnityQuat.Rad2Deg;
    }

    /// <summary>
    /// A head-placed card <paramref name="raiseDeg"/> degrees above the gaze, toward the head's own up (so it rides a
    /// tilted head too): the unit direction from the eye to it and the card's up, perpendicular to that direction.
    /// A card turned to look along the direction with that up faces the eye squarely and reads upright in view at any
    /// pitch, yaw or roll. An up along the gaze falls back to world up.
    /// </summary>
    public static (Vector3 Direction, Vector3 Up) RaisedView(
        Vector3 gaze,
        Vector3 headUp,
        float raiseDeg
    )
    {
        var g = Vector3.Normalize(gaze);
        var u = headUp - Vector3.Dot(headUp, g) * g;
        if (u.LengthSquared() < 1e-6f)
            u = Vector3.UnitY - g.Y * g;
        if (u.LengthSquared() < 1e-6f)
            u = Vector3.UnitZ - g.Z * g;
        u = Vector3.Normalize(u);
        float r = raiseDeg * UnityQuat.Deg2Rad;
        float c = MathF.Cos(r),
            s = MathF.Sin(r);
        return (g * c + u * s, u * c - g * s);
    }

    /// <summary>Offset from the eyes to a panel <paramref name="distance"/> metres away along
    /// <paramref name="yaw"/>, dropped <paramref name="tiltDeg"/> degrees below eye level.</summary>
    public static Vector3 InFront(float yaw, float distance, float tiltDeg)
    {
        float y = yaw / UnityQuat.Rad2Deg,
            t = tiltDeg / UnityQuat.Rad2Deg;
        float flat = distance * MathF.Cos(t);
        return new Vector3(MathF.Sin(y) * flat, -distance * MathF.Sin(t), MathF.Cos(y) * flat);
    }

    /// <summary>Space left between a panel and the wall that pulled it in, metres.</summary>
    public const float WallGap = 0.1f;

    /// <summary>Nearest any world panel is placed, metres: nearer, the eyes strain to converge on it.</summary>
    public const float ComfortFloor = 0.5f;

    /// <summary>A wall never pulls a menu nearer than this: inside laser and poke reach, and enough above
    /// <see cref="ComfortFloor"/> for the few centimetres newer menus stack in front of older ones.</summary>
    public const float NearestMenuDistance = 0.6f;

    /// <summary>
    /// The one rule for a world panel (menu, HUD, end report, cinema screen, keyboard, banner) that wants to sit
    /// <paramref name="wanted"/> metres away when the nearest geometry along its sight lines is
    /// <paramref name="wallDistance"/> away (infinity for none): at <paramref name="wanted"/> when that clears, else
    /// <paramref name="margin"/> in front of the wall, never nearer than <paramref name="floor"/> (a wanted distance
    /// already nearer is kept). Held where the margin is not kept, it is drawn on top with no depth test, so it
    /// reads clearly instead of clipping into the rock.
    /// </summary>
    public static (float Distance, bool OnTop) FitBeforeWall(
        float wanted,
        float wallDistance,
        float floor = ComfortFloor,
        float margin = WallGap
    )
    {
        float before = wallDistance - margin;
        float distance = before < wanted ? MathF.Min(wanted, MathF.Max(floor, before)) : wanted;
        return (distance, distance > before);
    }

    /// <summary>
    /// Which of several headings (ordered by preference, straight ahead first) a menu should open toward, given
    /// the nearest wall depth along each: the first with room for the panel at
    /// <see cref="NearestMenuDistance"/>, else the most open one. Keeps a menu out of a wall at your face.
    /// </summary>
    public static int PickOpenYaw(float[] wallDepths)
    {
        int best = 0;
        for (int i = 0; i < wallDepths.Length; i++)
        {
            if (HasRoom(wallDepths[i]))
                return i;
            if (wallDepths[i] > wallDepths[best])
                best = i;
        }
        return best;
    }

    /// <summary>A wall <paramref name="wallDepth"/> metres ahead leaves room for a menu at
    /// <see cref="NearestMenuDistance"/> or farther, its gap kept.</summary>
    public static bool HasRoom(float wallDepth) => wallDepth - WallGap >= NearestMenuDistance;

    /// <summary>
    /// Depth along the panel's centre line of a wall hit <paramref name="hit"/> metres along the ray to a panel
    /// point <paramref name="sampleDistance"/> from the eye, for a panel <paramref name="distance"/> away. A
    /// pulled-in panel keeps its angular size, so every point stays on its own ray and this depth is what it must
    /// clear, whatever the panel's tilt.
    /// </summary>
    public static float DepthAlong(float hit, float distance, float sampleDistance) =>
        sampleDistance > 1e-6f ? hit * distance / sampleDistance : hit;

    /// <summary>Points of a panel face tested for walls: a 5 x 3 grid, so a curved wall that cuts only a
    /// corner, a pillar between the centre and an edge, or a floor under the bottom row is seen.</summary>
    public const int PanelSamples = 15;

    /// <summary>
    /// Offset of sample <paramref name="index"/> (0 to <see cref="PanelSamples"/> - 1) from the panel centre,
    /// in the panel plane, for a panel <paramref name="halfWidth"/> by <paramref name="halfHeight"/> half
    /// extents.
    /// </summary>
    public static Vector2 PanelSample(int index, float halfWidth, float halfHeight) =>
        new((index % 5 - 2) * 0.5f * halfWidth, (index / 5 - 1) * halfHeight);

    /// <summary>Scale that makes a canvas <paramref name="widthPixels"/> wide span
    /// <paramref name="widthMeters"/>. Falls back to 1 mm per pixel for an empty canvas.</summary>
    public static float MetersPerPixel(float widthMeters, float widthPixels) =>
        widthPixels > 0f ? widthMeters / widthPixels : 0.001f;

    /// <summary>Angular size cap for one canvas pixel on a menu. The pause menu's 24 px buttons read 1.39 degrees tall
    /// at it (about 24 mm at 1 m), the usual VR reading size, and at least <see cref="ReadableText.MinDegrees"/> at the
    /// page's edge, so small menus grow to it and no further (0.07 made them 1.68: too big, #433).</summary>
    public const float MaxMenuDegreesPerPixel = 0.058f;

    /// <summary><c>UI.MenuDistance</c> default, metres.</summary>
    public const float DefaultMenuDistance = 1.8f;

    /// <summary><c>UI.MenuWidth</c> default, metres: 63 degrees at <see cref="DefaultMenuDistance"/>, under 65 with the
    /// plate's margin (menus sized by this width always keep their plate; <see cref="MenuBackplate.MaxSpanDegrees"/>
    /// judges only placed screens such as the title). 2.4 m (67 degrees) was too big to take in (#433), 1.6 m
    /// (48 degrees) too small to read. The widest pages' 24 px text is about a degree at it, so a page brings its small
    /// text up to <see cref="ReadableText.MinDegrees"/> itself (<see cref="ReadableText.FloorPixels"/>).</summary>
    public const float DefaultMenuWidth = 2.2f;

    /// <summary>Tallest menu content as a fraction of the menu width: 1.65 m at the 2.2 m default, about 49
    /// degrees at 1.8 m, so a tall menu is read with the eyes and a small nod.</summary>
    public const float MenuHeightRatio = 0.75f;

    /// <summary>
    /// Metres per canvas pixel for a menu whose visible content spans <paramref name="contentWidth"/> by
    /// <paramref name="contentHeight"/> canvas pixels: the content fits <paramref name="maxWidthMeters"/> wide
    /// (and <see cref="MenuHeightRatio"/> of that tall) but never exceeds the text-size cap at
    /// <paramref name="distance"/>. Full-screen content sizes exactly like <see cref="MetersPerPixel"/>.
    /// </summary>
    public static float MenuMetersPerPixel(
        float contentWidth,
        float contentHeight,
        float maxWidthMeters,
        float distance
    )
    {
        float fitWidth = maxWidthMeters / MathF.Max(contentWidth, 1f);
        float fitHeight = maxWidthMeters * MenuHeightRatio / MathF.Max(contentHeight, 1f);
        float cap = distance * MathF.Tan(MaxMenuDegreesPerPixel / UnityQuat.Rad2Deg);
        return MathF.Min(cap, MathF.Min(fitWidth, fitHeight));
    }
}

/// <summary>
/// The HUD's drawn-on-top flag with hysteresis. <see cref="PanelMath.FitBeforeWall"/> flips it the moment the wall
/// margin is crossed, so a climber's HUD at the edge of it switched between on top and depth tested at every wall test
/// (flicker, and text sinking into the rock). On at once; off only once the wall has stood
/// <see cref="ClearMargin"/> beyond the point where it would hold the panel at the comfort floor, for
/// <see cref="ClearSeconds"/>.
/// </summary>
public sealed class WallOnTopHold
{
    public const float ClearMargin = 0.05f;
    public const float ClearSeconds = 0.3f;

    private float clearFor;

    public bool OnTop { get; private set; }

    /// <param name="wanted">The panel's wanted distance, metres.</param>
    /// <param name="wallDistance">This test's wall depth (infinity for none), as fed to
    /// <see cref="PanelMath.FitBeforeWall"/>.</param>
    /// <param name="dt">Seconds since the last test.</param>
    public bool Update(float wanted, float wallDistance, float dt)
    {
        var (_, onTop) = PanelMath.FitBeforeWall(wanted, wallDistance);
        // How far the wall's margin is past the nearest the panel may sit. Measured against the panel's own distance
        // it read 0 whenever the wall pulled the panel in (the panel sits right at the margin), so a HUD stayed on
        // top for a whole climb.
        float spare = wallDistance - PanelMath.WallGap - MathF.Min(wanted, PanelMath.ComfortFloor);
        if (onTop)
        {
            OnTop = true;
            clearFor = 0f;
        }
        else if (OnTop)
        {
            clearFor = spare >= ClearMargin ? clearFor + dt : 0f;
            OnTop = clearFor < ClearSeconds;
        }
        return OnTop;
    }
}

/// <summary>
/// The eye point a world-locked menu is placed from, kept with the head when the view itself is carried away (a
/// spectate or cutscene view moving, the body sliding while a menu is open): past <see cref="DeadZone"/> it glides to
/// the head until within <see cref="Settle"/>, inside <see cref="LazyFollow.CatchUpBudget"/> for a few metres, so a
/// menu never ends up beside or behind the player. Leaning in to read stays inside the dead zone and keeps the panel
/// still. While held (as <see cref="LazyFollow"/>) it never moves.
/// </summary>
public sealed class EyeFollow
{
    /// <summary>Metres the head may move from the eye point before it follows: past a lean, short of a step.</summary>
    public float DeadZone = 0.5f;

    /// <summary>Metres from the head at which a glide ends.</summary>
    public float Settle = 0.02f;

    /// <summary>Exponential catch-up rate, per second: 3 m closes in about 0.6 s.</summary>
    public float Rate = 8f;

    /// <summary>Seconds the head must stand still (within <see cref="StillRadius"/>) past the dead zone before a glide
    /// starts; 0 starts at once, walking or not.</summary>
    public float Dwell;

    /// <summary>Metres a standing head sways.</summary>
    public const float StillRadius = 0.05f;

    private Vector3 stood;
    private float stillFor;

    public bool Gliding { get; private set; }

    /// <returns>The eye point after this frame.</returns>
    public Vector3 Update(Vector3 eye, Vector3 head, bool hold, float dt)
    {
        if (hold || dt <= 0f)
        {
            if (hold)
            {
                Gliding = false;
                stillFor = 0f;
            }
            return eye;
        }
        stillFor += dt;
        if (Vector3.Distance(stood, head) > StillRadius)
        {
            stood = head;
            stillFor = 0f;
        }
        float gap = Vector3.Distance(eye, head);
        if (!Gliding && (gap <= DeadZone || stillFor < Dwell))
            return eye;
        Gliding = true;
        eye = Vector3.Lerp(eye, head, ExpSmooth.Factor(Rate, dt));
        if (Vector3.Distance(eye, head) <= Settle)
        {
            Gliding = false;
            return head;
        }
        return eye;
    }
}
