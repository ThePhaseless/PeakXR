using PeakXR.UI.Lobby;
using PeakXR.UI.Passport;
using UnityEngine;

namespace PeakXR.UI.Common;

/// <summary>What a hand holds up to read: a canvas page (the boarding card or the open passport) or the open guidebook,
/// whose pages are meshes. It draws after all hand UI (<see cref="Core.DrawOrder.HeldPage"/>), so none of that lies over
/// its face (#371, #374, #375).</summary>
internal static class HeldPage
{
    /// <summary>The <paramref name="left"/> hand holds a page up: the boarding card, or the passport or guidebook open at
    /// the hand. All three hang at the controller, whatever the held item does meanwhile.</summary>
    public static bool HeldIn(bool left)
    {
        if (PassCard.HeldIn(left))
            return true;
        return PassportFeature.Settings is { } cfg
            && HandBook.BookInLeftHand() == left
            && (
                (cfg.PassportAtHand.Value && HandBook.PassportOpen)
                || (cfg.GuidebookAtHand.Value && HandBook.OpenGuidebook() != null)
            );
    }

    /// <summary><paramref name="root"/> is the page a hand holds up: the boarding card or the open passport.</summary>
    public static bool Is(Canvas root)
    {
        if (PassCard.HeldIn(true) || PassCard.HeldIn(false))
            return PassCard.Instance.CardRect.IsChildOf(root.transform);
        return HandBook.PassportOpen
            && HandBook.PassportCanvas == root
            && PassportFeature.Settings.PassportAtHand.Value;
    }
}
