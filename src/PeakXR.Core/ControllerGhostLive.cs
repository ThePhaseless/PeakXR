using System;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>A physical control of the controller model. Unlike <see cref="VRControl"/>, which names what a hint asks for,
/// this names what the finger is on: one stick, and the pad, thumbrest and stylus of their own. <see cref="East"/>,
/// <see cref="West"/> and <see cref="North"/> are a Steam Frame's three buttons behind <see cref="Secondary"/>, by their
/// place around <see cref="Primary"/> at the bottom.</summary>
public enum GhostControl
{
    Body,
    Trigger,
    Grip,
    Primary,
    Secondary,
    Stick,
    Pad,
    Menu,
    Thumbrest,
    Stylus,
    East,
    West,
    North,
    Bumper,
}

/// <summary>
/// What one control of the real controller does right now, for the live controller model (#466). Read from the raw
/// <see cref="ControllerSample"/>: a hand's state holds what the game may act on (a latched grip, a guessed trigger
/// touch), the model shows what the fingers do.
/// </summary>
public struct GhostInput
{
    /// <summary>A change smaller than this moves nothing the eye can see.</summary>
    const float Step = 0.002f;

    /// <summary>How far the control is pressed, 0 to 1.</summary>
    public float Press;

    /// <summary>Force past the stop, 0 to 1.</summary>
    public float Force;

    /// <summary>A finger rests on it: only from a real sensor, never guessed.</summary>
    public bool Touch;

    /// <summary>The stick's tilt or the finger on the pad (+Y forward); on the trigger, the finger's curl and
    /// slide; on the bottom, east, west and north buttons, which way they lean if they are the arms of one D-pad.</summary>
    public Vector2 Axes;

    public static GhostInput Of(GhostControl c, in ControllerLayout l, in ControllerSample s)
    {
        // A Vive wand's pad arrives as its stick; a WMR pad stands in for the face buttons by zone.
        bool wand = l.EmulateFaceButtons && l.PadIsStick;
        bool wmr = l.EmulateFaceButtons && !l.PadIsStick;
        var i = default(GhostInput);
        switch (c)
        {
            case GhostControl.Trigger:
                i.Press = ControllerMap.Trigger(l, s);
                i.Force = s.TriggerForce;
                i.Touch = s.TriggerTouch;
                // A controller that does not say where the finger lies gets it flat on the middle, which FingerAt puts
                // on the trigger's own spot.
                i.Axes = l.HasTriggerFinger
                    ? new Vector2(s.TriggerCurl, s.TriggerSlide)
                    : new Vector2(1f, 0.5f);
                break;
            case GhostControl.Grip:
                i.Press = ControllerMap.Grip(l, s);
                i.Force = s.GripForce;
                break;
            case GhostControl.Primary:
                i.Press = Down(wmr ? PadClicked(s, PadZone.Down) : s.Primary && !l.SelectIsGrip);
                i.Touch = !wmr && s.PrimaryTouch;
                i.Axes = Rock(s);
                break;
            case GhostControl.Secondary:
                i.Press = Down(wmr ? PadClicked(s, PadZone.Up) : s.Secondary && !l.SelectIsGrip);
                i.Touch = !wmr && s.SecondaryTouch;
                break;
            case GhostControl.Pad when wmr:
                i.Press = Down(PadClicked(s, PadZone.Center));
                i.Touch = s.PadTouch;
                i.Axes = s.Pad;
                break;
            case GhostControl.Pad when !wand:
                i.Press = MathF.Max(s.PadForce, Down(s.PadClick));
                i.Force = s.PadForce;
                i.Touch = s.PadTouch;
                i.Axes = s.Pad;
                break;
            case GhostControl.Stick:
            case GhostControl.Pad:
                i.Press = Down(s.StickClick);
                i.Touch = s.StickTouch;
                i.Axes = s.Stick;
                break;
            case GhostControl.Menu:
                i.Press = Down(s.Menu);
                i.Touch = s.MenuTouch;
                break;
            case GhostControl.Thumbrest:
                i.Force = s.ThumbrestForce;
                i.Touch = s.ThumbrestTouch;
                break;
            case GhostControl.Stylus:
                i.Press = s.StylusForce;
                break;
            case GhostControl.East:
                i.Press = Down(Upper(s, s.East));
                i.Touch = UpperTouch(s, s.EastTouch);
                i.Axes = Rock(s);
                break;
            case GhostControl.West:
                i.Press = Down(Upper(s, s.West));
                i.Touch = UpperTouch(s, s.WestTouch);
                i.Axes = Rock(s);
                break;
            case GhostControl.North:
                i.Press = Down(Upper(s, s.North));
                i.Touch = UpperTouch(s, s.NorthTouch);
                i.Axes = Rock(s);
                break;
            case GhostControl.Bumper:
                i.Press = Down(s.Bumper);
                i.Touch = s.BumperTouch;
                break;
        }
        return i;
    }

    /// <summary>The model has to be posed again for this input after <paramref name="o"/>.</summary>
    public readonly bool Differs(in GhostInput o) =>
        Touch != o.Touch
        || MathF.Abs(Press - o.Press) > Step
        || MathF.Abs(Force - o.Force) > Step
        || MathF.Abs(Axes.X - o.Axes.X) > Step
        || MathF.Abs(Axes.Y - o.Axes.Y) > Step;

    static float Down(bool pressed) => pressed ? 1f : 0f;

    /// <summary>A runtime that does not tell the three upper buttons apart reports only Secondary: then each shows
    /// it.</summary>
    static bool Upper(in ControllerSample s, bool own) =>
        own || (s.Secondary && !(s.East || s.West || s.North));

    /// <inheritdoc cref="Upper"/>
    static bool UpperTouch(in ControllerSample s, bool own) =>
        own || (s.SecondaryTouch && !(s.EastTouch || s.WestTouch || s.NorthTouch));

    /// <summary>Which way a D-pad leans: its arms are one piece, so each needs all four. Separate buttons have no such
    /// move and ignore it.</summary>
    static Vector2 Rock(in ControllerSample s) =>
        new(Down(s.East) - Down(s.West), Down(Upper(s, s.North)) - Down(s.Primary));

    static bool PadClicked(in ControllerSample s, PadZone zone) =>
        s.PadClick && TrackpadButtons.Zone(s.Pad) == zone;
}

/// <summary>One end pose of a model part as a rigid move from its rest pose, in Unity grip space: a turn about a pivot
/// that travels from <see cref="From"/> to <see cref="To"/>.</summary>
public struct GhostMove
{
    /// <summary>The model has this end pose and it differs from rest.</summary>
    public bool Has;
    public Vector3 From;
    public Vector3 To;
    public Quaternion Turn;

    /// <summary>Appends this move at <paramref name="t"/> (0 rest, 1 the end pose) inside the ones already in
    /// <paramref name="pos"/> and <paramref name="rot"/>, as a child node moves in its parent.</summary>
    public readonly void Apply(float t, ref Vector3 pos, ref Quaternion rot)
    {
        // At rest nothing is touched, so an idle part stays exactly where it was baked.
        if (!Has || t <= 0f)
            return;
        t = MathF.Min(t, 1f);
        var turn = Quaternion.Slerp(Quaternion.Identity, Turn, t);
        var shift = Vector3.Lerp(From, To, t) - UnityQuat.Rotate(turn, From);
        pos += UnityQuat.Rotate(rot, shift);
        rot = UnityQuat.Mul(rot, turn);
    }
}

/// <summary>How a control is drawn. <see cref="Hint"/> and up: a hint means it. <see cref="HintPress"/> is the physical
/// part pressed, not the hinted action done: a stick hinted for up stays <see cref="Hint"/> while tilted.</summary>
public enum GhostLook
{
    Rest,
    Press,
    Hint,
    HintPress,
}

/// <summary>
/// The live controller model's two signs (#466): a control's colour says what it does (pressed, hinted, both), and a
/// small finger dot says that a finger rests on it, and where. Colours are sRGB.
/// </summary>
public static class GhostLooks
{
    /// <summary>A press colours the control from here, and until it falls below <see cref="ReleaseAt"/>, so a trigger
    /// held near the middle does not flicker.</summary>
    public const float PressAt = 0.5f;
    public const float ReleaseAt = 0.4f;

    /// <summary>The white core's share of the finger dot.</summary>
    public const float FingerCore = 0.7f;

    /// <summary>Opacity of everything but a control at rest.</summary>
    public const float LitAlpha = 0.95f;

    const float BodyAlpha = 0.32f;
    const float Dot = 0.015f;
    const float FingerDot = 0.009f;
    const float FingerDotOnLit = 0.006f;

    /// <summary>A dot smaller than this is sensor noise.</summary>
    const float MinDot = 0.0005f;

    static readonly Vector3 Ghost = new(0.85f, 0.92f, 1f);

    // Dark plastic, lit by the scene: the title's sun shows it well brighter than this. Most controllers are as dark, and
    // amber, cyan and green stay clear on it.
    static readonly Vector3 Solid = new(0.20f, 0.21f, 0.23f);
    static readonly Vector3 Amber = new(1f, 0.65f, 0.15f);
    static readonly Vector3 Green = new(0.4f, 1f, 0.4f);

    /// <summary>The finger dot's core.</summary>
    public static readonly Vector3 Finger = Vector3.One;

    /// <summary>The finger dot's rim: white alone is 1.1:1 over snow, on this rim it is 8.3:1 or better whatever lies
    /// behind.</summary>
    public static readonly Vector3 FingerRim = MenuBackplate.Color;

    /// <param name="was">The look of the last update (press hysteresis).</param>
    public static GhostLook Of(in GhostInput i, bool hinted, GhostLook was)
    {
        bool wasPressed = was is GhostLook.Press or GhostLook.HintPress;
        bool pressed = i.Press >= (wasPressed ? ReleaseAt : PressAt);
        if (hinted)
            return pressed ? GhostLook.HintPress : GhostLook.Hint;
        return pressed ? GhostLook.Press : GhostLook.Rest;
    }

    /// <param name="solid">The model stands in for the hand instead of ghosting over it.</param>
    public static Vector3 Color(GhostLook look, bool solid) =>
        look switch
        {
            GhostLook.Press => Amber,
            GhostLook.Hint => ButtonLabelStyle.GlyphColor,
            GhostLook.HintPress => Green,
            _ => solid ? Solid : Ghost,
        };

    /// <inheritdoc cref="Color"/>
    public static float Alpha(GhostLook look, bool solid) =>
        look != GhostLook.Rest ? LitAlpha
        : solid ? 1f
        : BodyAlpha;

    /// <summary>Size of the dot that stands for a control with no mesh; 0 hides it. The grip and the stylus grow with the
    /// squeeze, since they have no part that could move.</summary>
    public static float DotMeters(GhostControl c, in GhostInput i, bool hinted)
    {
        float size = c switch
        {
            GhostControl.Grip or GhostControl.Stylus => Dot
                * ((hinted ? 1f + 0.5f * i.Press : i.Press) + 0.5f * i.Force),
            // The thumbrest cannot be pressed or hinted.
            GhostControl.Thumbrest => 0f,
            _ => hinted || i.Press > 0f ? Dot : 0f,
        };
        return size < MinDot ? 0f : size;
    }

    /// <summary>Size of the finger dot, 0 with no finger on the control. Force past the stop grows it by up to
    /// half.</summary>
    /// <param name="onLit">The part under it is coloured: a face button is 8.5 mm across, so the dot shrinks to leave
    /// the colour a rim.</param>
    public static float FingerMeters(in GhostInput i, bool onLit) =>
        i.Touch ? (onLit ? FingerDotOnLit : FingerDot) * (1f + 0.5f * i.Force) : 0f;
}
