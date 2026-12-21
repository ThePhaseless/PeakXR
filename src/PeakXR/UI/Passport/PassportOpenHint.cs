using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.UI.Controllers;
using PeakXR.VR;

namespace PeakXR.UI.Passport;

/// <summary>
/// The closed passport answers the free hand (#432): only the holding hand's trigger opens it
/// (A/Action_Passport.cs:5 ToggleOpen), and a touch or a joining grip of the other hand got nothing but the join's
/// tick. While that hand is on it, the holding hand gets one notice that names its trigger. The game's own "open"
/// button label (ButtonLabels) is passive and did not answer the attempt.
/// </summary>
internal static class PassportOpenHint
{
    private static readonly ClosedPassportHint Hint = new();
    private static string text;

    public static void Reset() => Hint.Reset();

    /// <summary>The notice's text for a passport in the <paramref name="bookLeft"/> hand. Allocates.</summary>
    internal static string Text(bool bookLeft)
    {
        _ = ControllerLabels.ForAction(
            VRAction.UsePrimary,
            VRInput.LeftHanded,
            bookLeft,
            out bool left,
            out var control
        );
        return DenyText.PassportClosed(left, ControllerGhosts.Glyph(control, left));
    }

    /// <summary>Per frame in VR, after HeldPassport.Update; <paramref name="bookLeft"/> is the holding hand.</summary>
    public static void Tick(VRRig rig, bool bookLeft)
    {
        var c = Character.localCharacter;
        var item = c != null && c.data != null ? c.data.currentItem : null;
        bool closed = item != null && HeldPassport.Held && !HandBook.PassportOpen;
        float gap = float.PositiveInfinity;
        if (closed && rig.Aim(!bookLeft) != null && VRInput.Hand(!bookLeft).Tracked)
            gap = PhysicalInteraction.HeldSurfaceGap(
                item,
                DrawnHands.PokeTip(rig, !bookLeft),
                out _
            );
        if (!Hint.Update(closed, bookLeft, gap, closed && LocalHold.TwoHand))
        {
            text = null;
            return;
        }
        var hand = rig.Hand(bookLeft);
        if (hand == null)
            return;
        text ??= Text(bookLeft); // once per visit, not per frame
        // Asked each frame while the hand is on it: a refusal just felt on the holding hand holds a notice back.
        if (
            !Affordance.Inform(
                bookLeft,
                hand.position,
                DenyReason.Coach,
                DenyHint.On(hand),
                text,
                forceText: true
            )
        )
            return;
        Hint.Told();
        Plugin.Log.LogDebug("[ui.passport] told the holding hand how the closed passport opens");
    }
}
