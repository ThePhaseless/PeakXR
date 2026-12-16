using System.Collections;
using PeakXR.Core;
using PeakXR.UI.HandWidgets;
using PeakXR.VR;
using PeakXR.XRInput;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.613 (#220): the game's friend feed rides on the hand set by <c>UI.Hand.FriendFeed</c>. One client stages it:
/// <c>GameUtils.StartFeed</c> is a plain local call (decomp GameUtils.cs:87-97), <c>GUIManager.OnUpdatedFeedData</c>
/// adds a <c>UI_UseItemProgressFriend</c> row under <c>friendProgressTF</c> for the local receiver
/// (GUIManager.cs:476-488), and the row's <c>Init</c> reads only the item icon (UI_UseItemProgressFriend.cs:21-32), so
/// a made-up giver id works. <c>EndFeed</c> (GameUtils.cs:104-114) takes the row away again.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>A giver id no PhotonView has.</summary>
    const int FriendFeedGiver = -4242;

    IEnumerator FriendFeedStep()
    {
        var cfg = HandWidgetsFeature.Settings;
        var gui = GUIManager.instance;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (cfg == null || cfg.Feed.Value == FeedPlacement.Hud || gui == null)
        {
            stepSkip =
                cfg == null ? "ui.hand not installed"
                : gui == null ? "no GUIManager"
                : "UI.Hand.FriendFeed is Hud";
            yield break;
        }
        if (gui.friendProgressTF == null || GameUtils.instance == null || apple == null)
        {
            stepSkip =
                gui.friendProgressTF == null ? "no friendProgressTF"
                : apple == null ? "no Apple item"
                : "no GameUtils";
            yield break;
        }
        OnRestore(() =>
        {
            if (GameUtils.instance != null)
                GameUtils.instance.EndFeed(FriendFeedGiver);
        });
        GameUtils.instance.StartFeed(
            FriendFeedGiver,
            Character.localCharacter.photonView.ViewID,
            apple.itemID,
            5f
        );

        // The feed hand out in front, clear of the face, where the feed rides on it rather than parked low in view.
        var feedAt = cfg.Feed.Value;
        bool left =
            feedAt == FeedPlacement.LeftHand
            || (feedAt == FeedPlacement.OffHand && VRInput.OffHandLeft);
        var rig = VRRig.Instance;
        HeadFrame(out var head, out var forward, out var right);
        SetHand(
            left,
            head + forward * 0.55f + Vector3.down * 0.15f + (left ? -right : right) * 0.15f
        );
        yield return Wait(0.3f);
        var hand = rig.Hand(left);
        if (Vector3.Distance(hand.position, rig.Head.position) <= HandWidgetPlace.ClearFace + 0.05f)
        {
            Fail("setup: feed hand within ClearFace of the eye");
            yield break;
        }

        var feed = (RectTransform)gui.friendProgressTF;
        yield return WaitFor(() => FriendFeedRows(feed) > 0, 1f);
        if (FriendFeedRows(feed) == 0)
        {
            Fail("no friend feed row within 1 s of StartFeed");
            yield break;
        }
        var centre = feed.TransformPoint(feed.rect.center);
        float off = Vector3.Distance(centre, hand.position);
        // The box faces along the eye's line to it (HandWidgetsRuntime MovedWidget.Pose): a canvas reads from behind
        // its forward.
        float facing = Vector3.Angle(feed.forward, centre - rig.Head.position);
        if (off > 0.3f)
            Fail(F($"the friend feed is {off:0.00} m from the {(left ? "left" : "right")} hand"));
        else if (facing > 40f)
            Fail(F($"the friend feed is turned {facing:0} deg away from the eye"));

        LookAtHand(left);
        yield return GlanceSettled(0.5f);
        yield return ShotAt("vr-613-friend-feed", feed.TransformPoint(feed.rect.center));

        GameUtils.instance.EndFeed(FriendFeedGiver);
        yield return WaitFor(() => FriendFeedRows(feed) == 0, 1.5f);
        if (FriendFeedRows(feed) > 0)
            Fail("the friend feed row stayed 1.5 s after EndFeed");
        Note(
            F(
                $"feed row {off:0.00} m from the {(left ? "left" : "right")} hand, {facing:0} deg off the eye line"
            )
        );
    }

    /// <summary>
    /// vr.613b (#402 F49): vr.613 for a left-handed player (<c>Input.DominantHand</c> Left, back after the step, a
    /// timeout too): the default <c>FeedPlacement.OffHand</c> resolves to the right hand
    /// (<c>VRInput.OffHandLeft</c> false, or the step fails), and the feed row sits within 0.3 m of that hand. Red when
    /// OffHand is read as a fixed left hand. Skipped when <c>UI.Hand.FriendFeed</c> is not OffHand.
    /// </summary>
    IEnumerator FriendFeedLeftHandedStep()
    {
        var dominant = XRInputFeature.DominantHand;
        var cfg = HandWidgetsFeature.Settings;
        if (dominant == null || cfg == null || cfg.Feed.Value != FeedPlacement.OffHand)
        {
            stepSkip =
                dominant == null ? "xr.input not installed"
                : cfg == null ? "ui.hand not installed"
                : "UI.Hand.FriendFeed is not OffHand";
            yield break;
        }
        string was = dominant.Value;
        OnRestore(() => dominant.Value = was);
        dominant.Value = "Left";
        yield return Wait(0.2f);
        if (VRInput.OffHandLeft)
        {
            Fail("the off hand of a left-handed player resolved to the left hand");
            yield break;
        }
        yield return FriendFeedStep();
    }

    /// <summary>Active feed rows under the game's container.</summary>
    static int FriendFeedRows(Transform feed) =>
        feed == null ? 0 : feed.GetComponentsInChildren<UI_UseItemProgressFriend>(false).Length;
}
