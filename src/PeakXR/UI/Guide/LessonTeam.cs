using System;
using HarmonyLib;
using PeakXR.Core;
using PeakXR.Sandbox;
using PeakXR.Social;
using PeakXR.UI.Settings;
using UnityEngine;

namespace PeakXR.UI.Guide;

/// <summary>Pinging, an emote, and what a player does for a friend: feeding, pulling them out of a web and carrying. The
/// friend is a second scout on this machine (<see cref="DummyFriend"/>), there while the lesson runs. Without one, the
/// steps with a friend are left out and the board says so.</summary>
internal sealed class LessonTeam : LessonStation
{
    internal const string FriendName = "Scout";
    internal const string FoodName = LessonHands.AppleName;

    /// <summary>The friend's, for the eating to show.</summary>
    internal const float StagedHunger = 0.3f;

    private const float CarrySeconds = 1f;

    /// <summary><c>PointPinger._timeLastPinged</c> (PointPinger.cs:18, private).</summary>
    internal static AccessTools.FieldRef<PointPinger, float> LastPinged;

    /// <summary><c>CharacterAnimations.emoting</c> (CharacterAnimations.cs:117, private).</summary>
    internal static AccessTools.FieldRef<CharacterAnimations, bool> Emoting;

    private Item food;
    private Vector3 foodSpot;
    private PointPinger pinger;
    private bool friendless;
    private string step;
    private float pingedBefore;

    /// <summary>The player was seen without an emote or not carrying, or the friend in the web.</summary>
    private bool seen;

    /// <summary>A palm is held out to the friend already, so no web comes yet.</summary>
    private bool stillOut;
    private string lower;
    private float fedBefore;
    private float carried;

    public LessonTeam()
        : base(LessonId.Team) { }

    private static Character Friend => DummyFriend.Body;

    private static bool Carrying => Friend != null && Body.data.carriedPlayer == Friend;

    /// <summary>The food's table to the left, the friend to the right and farther out, with room to lie down.</summary>
    internal override void Open()
    {
        pinger = Body.GetComponent<PointPinger>();
        lower = Loc.Text("PEAKXR_TRAINING_LOWER", LessonTable.LowerHand);
        food = Kind(FoodName);
        foodSpot = Table(Ahead(1.3f, -15f));
        Put(food, foodSpot);
        BringFriend();
    }

    /// <summary>A new friend at the station, facing the standing spot, in place of one that is there.</summary>
    private void BringFriend()
    {
        DummyFriend.Despawn();
        var spot = Ahead(2.4f, 12f);
        float yaw = Quaternion.LookRotation(Stand - spot, Vector3.up).eulerAngles.y;
        if (DummyFriend.Spawn(spot + Vector3.up * 0.5f, yaw, out var why, FriendName))
        {
            // As for the player: the game gives nobody a status in the airport.
            GuideFeature.InAirport(Friend.refs.afflictions) = false;
            return;
        }
        friendless = true;
        Plugin.Log.LogWarning("[ui.guide] no friend for the Team lesson: " + why);
    }

    internal override string Shortfall =>
        friendless
            ? Loc.Text(
                "PEAKXR_TRAINING_NO_FRIEND",
                "Your practice friend could not come, so the steps with a friend are left out."
            )
            : null;

    internal override bool Offers(string step) =>
        !friendless || step is not ("feed" or "web" or "carry");

    internal override void Tick()
    {
        if (friendless)
            return;
        if (Lost(Friend))
        {
            BringFriend();
            if (step != null && Offers(step))
                Enter(step);
        }
        // A passed-out scout dies when this reaches 1 (Character.cs:594), and the end of a run would follow.
        if (Friend != null)
            Friend.data.deathTimer = 0f;
    }

    private bool Lost(Character friend) =>
        friend == null
        || friend.data.dead
        || (
            !Carrying
            && (
                !Near(friend.refs.head)
                || TrainingIsland.InWater(friend.Center.y - TrainingIsland.Centre.Y)
            )
        );

    protected override void Enter(string step)
    {
        this.step = step;
        seen = stillOut = false;
        switch (step)
        {
            case "ping":
                pingedBefore = LastPinged(pinger);
                break;
            case "feed":
                fedBefore = Friend.data.lastConsumedItem;
                Friend.refs.afflictions.SetStatus(
                    CharacterAfflictions.STATUSTYPE.Hunger,
                    StagedHunger
                );
                break;
            case "carry":
                carried = 0f;
                break;
        }
    }

    internal override bool Done(string step, float dt)
    {
        switch (step)
        {
            case "ping":
                return LastPinged(pinger) != pingedBefore;
            case "wave":
                bool emoting = Emoting(Body.refs.animations);
                seen |= !emoting;
                return seen && emoting;
            case "feed":
                Keep(food, foodSpot, dt);
                return Friend.data.lastConsumedItem != fedBefore;
            case "web":
                bool webbed =
                    Friend.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Web)
                    > 0f;
                // A palm that reaches for them already, from the last time or at rest, would free them at once.
                stillOut =
                    !seen
                    && !webbed
                    && (
                        SocialHands.Instance.HeldOutTo(Friend, true)
                        || SocialHands.Instance.HeldOutTo(Friend, false)
                    );
                // Until it holds: the game refuses any status for a moment after a warp.
                if (!stillOut && !seen && !webbed)
                    webbed = DummyFriend.Web();
                seen |= webbed;
                return seen && !webbed;
            case "carry":
                if (!Friend.data.passedOut && !Friend.data.fullyPassedOut)
                    DummyFriend.PassOut(out _);
                seen |= !Carrying;
                carried = seen && Carrying ? carried + dt : 0f;
                return carried >= CarrySeconds;
            default:
                throw new ArgumentOutOfRangeException(nameof(step), step, null);
        }
    }

    /// <summary>Also after a skipped carry: the friend gets up, which ends a carry too (CharacterCarrying.cs:29).</summary>
    internal override void Over()
    {
        step = null;
        if (Friend != null)
            DummyFriend.Wake();
    }

    internal override float Partial =>
        step switch
        {
            "feed" when Body.data.currentItem is { isUsingSecondary: true } held =>
                held.castProgress,
            "carry" => carried / CarrySeconds,
            _ => 0f,
        };

    internal override LessonTarget? Target
    {
        get
        {
            // The feed has its own bar on the friend, and a carried friend needs no hint.
            if (Partial > 0f)
                return null;
            switch (step)
            {
                case "feed":
                    var held = Body.data.currentItem;
                    return food != null && held != null && held.itemID == food.itemID
                        ? new LessonTarget(SocialHands.Spot(Friend, chest: false), 0.2f, Hint)
                        : At(Nearest(food), 0.2f);
                case "web" when stillOut:
                    return new LessonTarget(Friend.Center, 0.4f, lower);
                case "web" when seen:
                case "carry" when !Carrying:
                    return new LessonTarget(Friend.Center, 0.4f, Hint);
                default:
                    return null;
            }
        }
    }

    internal override void Exit()
    {
        DummyFriend.Despawn();
        base.Exit();
    }
}
