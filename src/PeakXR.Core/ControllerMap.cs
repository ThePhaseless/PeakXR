using System.Collections.Generic;
using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// How a controller's usages feed a hand, decided once per connect from its usage names. Profiles differ:
/// the Vive wand has no face buttons and its trackpad is its stick, WMR has no face buttons but a separate
/// touchpad, the Khronos simple profile has no trigger or grip axis.
/// </summary>
public struct ControllerLayout
{
    /// <summary>An analog trigger; without one the trigger reads its button.</summary>
    public bool HasTrigger;

    /// <summary>An analog grip; without one the grip reads its button.</summary>
    public bool HasGrip;

    /// <summary>No face buttons: they come from trackpad clicks.</summary>
    public bool EmulateFaceButtons;

    /// <summary>No separate clickable trackpad (Secondary2DAxis with a click), so the stick is the pad.</summary>
    public bool PadIsStick;

    /// <summary>A clickable trackpad next to real face buttons: its click is the menu button.</summary>
    public bool PadMenuClick;

    /// <summary>A firm trackpad squeeze next to real face buttons is the menu button.</summary>
    public bool PadMenuForce;

    /// <summary>Khronos simple profile: select (reported as PrimaryButton) is the only press, and with no grip
    /// a player could never climb or grab, so a held select is the grip and not A/X.</summary>
    public bool SelectIsGrip;

    /// <summary>A trigger touch sensor (<c>TriggerTouch</c>, or <c>IndexTouch</c> on some runtimes).</summary>
    public bool HasTriggerTouch;

    /// <summary>The controller knows where the finger lies on the trigger (Touch Plus and Pro).</summary>
    public bool HasTriggerFinger;

    public static ControllerLayout From(IReadOnlyList<string> usages)
    {
        bool Has(string name) => XRUsageNames.Find(usages, name) != null;

        var l = default(ControllerLayout);
        l.HasTrigger = Has("Trigger");
        l.HasGrip = Has("Grip");
        l.EmulateFaceButtons = !Has("PrimaryButton") && !Has("SecondaryButton");
        l.PadIsStick = !(Has("Secondary2DAxis") && Has("Secondary2DAxisClick"));
        // SteamVR keeps the Index system button (the profile's MenuButton) for its dashboard, so an Index
        // player would have no pause or recenter. A trackpad next to real face buttons is otherwise unbound.
        l.PadMenuClick = !l.EmulateFaceButtons && !l.PadIsStick;
        l.PadMenuForce = !l.EmulateFaceButtons && Has("Secondary2DAxisForce");
        l.SelectIsGrip =
            Has("PrimaryButton")
            && !l.HasTrigger
            && !l.HasGrip
            && !Has("TriggerButton")
            && !Has("GripButton");
        l.HasTriggerTouch = Has("TriggerTouch") || Has("IndexTouch");
        l.HasTriggerFinger = Has("TriggerCurl") || Has("TriggerSlide");
        return l;
    }
}

/// <summary>One frame of raw controller usages; a usage the device lacks reads zero/false. Pad is the
/// separate trackpad (Secondary2DAxis), not the stick.</summary>
public struct ControllerSample
{
    public float Trigger;
    public float Grip;
    public float PadForce;
    public bool TriggerButton;
    public bool GripButton;
    public bool TriggerTouch;
    public bool Primary;
    public bool PrimaryTouch;
    public bool Secondary;
    public bool SecondaryTouch;
    public bool StickClick;
    public bool StickTouch;

    /// <summary>The Touch controller's thumbrest is touched (<c>ThumbrestTouch</c>).</summary>
    public bool ThumbrestTouch;
    public bool Menu;
    public bool PadClick;

    /// <summary>A thumb on the separate trackpad (<c>Secondary2DAxisTouch</c>, the Index and WMR pads).</summary>
    public bool PadTouch;
    public Vector2 Stick;
    public Vector2 Pad;

    /// <summary>Squeeze past a fully closed grip (<c>GripForce</c>, the Index).</summary>
    public float GripForce;

    /// <summary>Pull past the trigger's stop (<c>TriggerForce</c>, Touch Plus).</summary>
    public float TriggerForce;

    /// <summary>How flat the finger lies on the trigger (<c>TriggerCurl</c>): 0 pointed, 1 flat.</summary>
    public float TriggerCurl;

    /// <summary>How far the fingertip is drawn back along the trigger (<c>TriggerSlide</c>): 0 flat, 1 fully back.</summary>
    public float TriggerSlide;

    /// <summary>Thumb pressure on the thumbrest (<c>ThumbrestForce</c>, Touch Pro).</summary>
    public float ThumbrestForce;

    /// <summary>Pressure on the stylus tip at the end of the handle (<c>StylusForce</c>, Touch Pro).</summary>
    public float StylusForce;

    /// <summary>A finger on the menu button (<c>MenuTouch</c>).</summary>
    public bool MenuTouch;

    /// <summary>Which of the buttons behind <see cref="Secondary"/> it is, by its place around <see cref="Primary"/> at the
    /// bottom, and the bumper. Only a Steam Frame on OpenXR tells them, and only the controller model reads them.</summary>
    public bool East;
    public bool EastTouch;
    public bool West;
    public bool WestTouch;
    public bool North;
    public bool NorthTouch;
    public bool Bumper;
    public bool BumperTouch;
}

/// <summary>The button and axis part of a hand's state, the same on every profile.</summary>
public struct ControllerButtons
{
    public float Trigger;
    public float Grip;
    public Vector2 Stick;
    public bool TriggerTouch;
    public bool Primary;
    public bool Secondary;
    public bool PrimaryTouch;
    public bool SecondaryTouch;
    public bool StickClick;
    public bool StickTouch;

    /// <summary>A thumb rests on the thumbrest: resting, not lifted.</summary>
    public bool ThumbrestTouch;
    public bool Menu;

    /// <summary>The controller cannot sense a finger on the trigger (Vive wand, WMR, Reverb G2, Khronos simple), so
    /// <see cref="TriggerTouch"/> only means a pull and a finger off the trigger is unknown, not straight.</summary>
    public bool NoTriggerTouch;
}

/// <summary>Maps raw usages to hand buttons by <see cref="ControllerLayout"/>.</summary>
public static class ControllerMap
{
    /// <summary>A firm trackpad squeeze, well above a resting thumb.</summary>
    public const float PadMenuForce = 0.6f;

    /// <summary>Grip at or above which the hand is closed: a pad press starting then is the thumb bearing down with the
    /// grip (a climb hold, a throw), not the menu (issue #86).</summary>
    public const float PadMenuGrip = 0.5f;

    /// <summary>Trigger pull that counts as a touch on controllers without a trigger touch sensor.</summary>
    public const float TriggerTouchPull = 0.05f;

    /// <summary>The trigger's pull, from its button where it has no axis.</summary>
    public static float Trigger(in ControllerLayout l, in ControllerSample s) =>
        l.HasTrigger ? s.Trigger : (s.TriggerButton ? 1f : 0f);

    /// <summary>The grip's squeeze, from its button (or select) where it has no axis.</summary>
    public static float Grip(in ControllerLayout l, in ControllerSample s) =>
        l.HasGrip ? s.Grip
        : l.SelectIsGrip ? (s.Primary ? 1f : 0f)
        : (s.GripButton ? 1f : 0f);

    /// <param name="moveHand">This hand walks (the off hand); only the Vive wand pad uses it.</param>
    /// <param name="wand">The hand's click memory for a Vive wand pad (<see cref="WandPadLatch"/>); null maps each
    /// frame alone.</param>
    /// <param name="padMenu">The hand's pad menu memory (<see cref="PadMenuLatch"/>); null refuses the pad menu
    /// whenever the grip is closed.</param>
    public static ControllerButtons Map(
        in ControllerLayout l,
        in ControllerSample s,
        bool moveHand,
        WandPadLatch wand = null,
        PadMenuLatch padMenu = null
    )
    {
        var b = default(ControllerButtons);
        b.Trigger = Trigger(l, s);
        b.Grip = Grip(l, s);
        b.TriggerTouch = s.TriggerTouch || b.Trigger > TriggerTouchPull;
        b.NoTriggerTouch = !l.HasTriggerTouch;
        b.Stick = s.Stick;
        b.StickTouch = s.StickTouch;
        // A thumb on the trackpad rests like one on the thumbrest: not lifted, so no thumb-up point.
        b.ThumbrestTouch = s.ThumbrestTouch || s.PadTouch;
        bool padMenuPress =
            (l.PadMenuClick && s.PadClick) || (l.PadMenuForce && s.PadForce > PadMenuForce);
        bool gripping = b.Grip >= PadMenuGrip;
        // Every frame, before the menu button can short-circuit it, so the latch never keeps a stale pad press.
        bool padMenuDown =
            padMenu != null ? padMenu.Update(padMenuPress, gripping) : padMenuPress && !gripping;
        b.Menu = s.Menu || padMenuDown;
        b.PrimaryTouch = s.PrimaryTouch;
        b.SecondaryTouch = s.SecondaryTouch;
        b.StickClick = s.StickClick;

        if (l.EmulateFaceButtons && l.PadIsStick)
        {
            // Vive wand: the pad is the only stick and it reports a resting thumb, so everything takes a click.
            var pad =
                wand != null
                    ? wand.Map(s.Stick, s.StickClick, moveHand)
                    : WandPad.Map(s.Stick, s.StickClick, moveHand);
            b.Stick = pad.Stick;
            b.Primary = pad.Primary;
            b.Secondary = pad.Secondary;
            b.StickClick = pad.StickClick;
        }
        else if (l.EmulateFaceButtons)
        {
            var zone = TrackpadButtons.Zone(s.Pad);
            b.Secondary = s.PadClick && zone == PadZone.Up;
            b.Primary = s.PadClick && zone == PadZone.Down;
        }
        else if (!l.SelectIsGrip)
        {
            b.Primary = s.Primary;
            b.Secondary = s.Secondary;
        }
        return b;
    }
}

/// <summary>
/// The trackpad stands in for the menu button next to real face buttons (the Index, whose system button SteamVR
/// keeps). A thumb bears down on the pad as the hand grips hard on a climb or a throw, so a pad press that starts
/// with the grip closed is no menu for as long as it lasts, even once the hand opens (issue #86: it paused or
/// recentered mid-climb). One that starts with the hand open stays the menu if the grip then closes.
/// </summary>
public sealed class PadMenuLatch
{
    private bool down;
    private bool refused;

    /// <returns>The pad's menu press this frame.</returns>
    public bool Update(bool pad, bool gripping)
    {
        if (pad && !down)
            refused = gripping;
        down = pad;
        return pad && !refused;
    }
}
