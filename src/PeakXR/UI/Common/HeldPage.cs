using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Lobby;
using PeakXR.UI.Passport;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.Common;

/// <summary>What a hand holds up to read: a canvas page (the boarding card or the open passport) or the open guidebook,
/// whose pages are meshes. Hand UI behind it must not draw over it (#371, #374, #375).</summary>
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

    /// <summary>The canvas page's rect, or null while no hand holds one.</summary>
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

    /// <summary>The page's world corners, as <see cref="RectTransform.GetWorldCorners"/> orders them; false while no
    /// hand holds one up.</summary>
    public static bool TryCorners(Vector3[] corners)
    {
        var page = Rect;
        if (page != null)
        {
            page.GetWorldCorners(corners);
            return true;
        }
        if (!OpenBook(out var centre, out var rotation, out var half))
            return false;
        var across = rotation * new Vector3(half.x, 0f, 0f);
        var up = rotation * new Vector3(0f, half.y, 0f);
        corners[0] = centre - across - up;
        corners[1] = centre - across + up;
        corners[2] = centre + across + up;
        corners[3] = centre + across - up;
        return true;
    }

    /// <summary>The open guidebook may hide part of something <paramref name="halfWidth"/> metres to either side of
    /// <paramref name="at"/>.</summary>
    public static bool BookMayHide(Vector3 at, float halfWidth)
    {
        var rig = VRRig.Instance;
        return rig != null
            && rig.Head != null
            && OpenBook(out var centre, out var rotation, out var half)
            && PageCover.MayHide(
                rig.Head.position.N(),
                at.N(),
                halfWidth,
                centre.N(),
                rotation.N(),
                half.N()
            );
    }

    private static bool OpenBook(out Vector3 centre, out Quaternion rotation, out Vector2 half)
    {
        centre = default;
        rotation = Quaternion.identity;
        half = default;
        var book = HandBook.OpenGuidebook();
        if (book == null || book.bookTransform == null)
            return false;
        half = HandBook.HalfExtents(false);
        // The hand's pose, not the transform: the game pulls the book toward the view every LateUpdate
        // (A/Guidebook.cs:180-181) and HandBook puts it back only after the wrist is posed.
        if (
            PassportFeature.Settings is { } cfg
            && cfg.GuidebookAtHand.Value
            && HandBook.TryPose(
                VRRig.Instance,
                HandBook.BookInLeftHand(),
                false,
                out centre,
                out rotation
            )
        )
            return true;
        centre = book.bookTransform.position;
        rotation = book.bookTransform.rotation;
        return true;
    }
}
