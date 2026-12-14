using PeakXR.UI.Lobby;
using PeakXR.UI.Passport;
using UnityEngine;

namespace PeakXR.UI.Common;

/// <summary>The canvas page a hand holds up to read: the boarding card or the open passport. Hand UI behind it must not
/// draw over it (#371, #374). The guidebook is no canvas: its pages are meshes.</summary>
internal static class HeldPage
{
    /// <summary>The page's rect, or null while no hand holds one.</summary>
    public static RectTransform Rect
    {
        get
        {
            if (PassCard.HeldIn(true) || PassCard.HeldIn(false))
                return PassCard.Instance.CardRect;
            var passport = HandBook.PassportCanvas;
            return
                passport != null
                && HandBook.PassportOpen
                && PassportFeature.Settings.PassportAtHand.Value
                ? (RectTransform)passport.transform
                : null;
        }
    }
}
