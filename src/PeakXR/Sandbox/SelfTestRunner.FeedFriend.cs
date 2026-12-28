using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// The feed steps of the two-client test and the dummy (#415): A stands at a talking distance from the host and holds an
/// item before their drawn mouth (<see cref="SocialHands.Spot"/>), never against their body. Distances are world units from
/// A's eye, over its body, to the host's middle on the level. The stands and gaps are chosen so that at world scales 0.97 to
/// 1.19 the hand is held out by 0.19 m, the item is nearer the host's mouth than A's own (by 0.045 m in <c>feed</c>, 0.2 m
/// elsewhere) and the hand stays on a bent arm.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How the item lay the last time <see cref="HoldBefore"/> had it in place, for the steps' notes.</summary>
    string feedPoseNote;

    /// <summary>The hand and the held item now, by the measures the hand-over judges them with.</summary>
    static string FeedPose(bool left, Item item)
    {
        if (item == null)
            return "the item is gone";
        var hand = VRInput.Hand(left).Position;
        var shoulder = SocialHands.Shoulder(left).U();
        float own = Interact.Physical.HeldGestures.OwnMouthGap(
            VRRig.Instance.Hand(left),
            left,
            Interact.Physical.HeldGestures.OwnMouth(VRRig.Instance.Head)
        );
        return F(
            $"{item.name}: the hand {shoulder.y - hand.y:0.00} m under the shoulder and {Vector3.Distance(shoulder, hand):0.00} m from it, the item {own:0.00} m (real) from A's own mouth"
        );
    }

    /// <summary>
    /// Carries the held item to a stand <paramref name="apart"/> m from the host, in front of them, facing them: the eye over
    /// the body, 0.02 m nearer to 0.1 m farther. SKIP when A cannot stand there.
    /// </summary>
    /// <param name="carry">Where the hand is on the way (tracking space); carried back by default.</param>
    IEnumerator FeedStand(float apart, Vector3? carry = null)
    {
        bool left = LocalHold.ItemInLeftHand;
        yield return MoveTrack(left, carry ?? CarriedBack(left), 0.3f);
        yield return WalkTo(HostCenter, apart + 0.1f, true);
        if (!stepOk)
            yield break;
        yield return MpToHostFront(Host());
        if (!stepOk || stepSkip != null)
            yield break;
        yield return FeedStep(apart);
    }

    /// <summary>The last of <see cref="FeedStand"/>, along the line A stands on.</summary>
    IEnumerator FeedStep(float apart)
    {
        var host = Host();
        yield return StepsTo(
            () => host.Center,
            () => HostPart(host, BodypartType.Head),
            () => apart,
            -0.02f,
            0.1f
        );
        if (stepsLanded)
            mpFrontNote += F($", {apart + stepsOff:0.00} m from them");
        else
            SetupSkip(
                F(
                    $"could not stand {apart:0.00} m from the host: {apart + stepsOff:0.00} m; {mpFrontNote}"
                )
            );
    }

    /// <summary>How <see cref="StepsTo"/> ended: in its band, and how far (m) past the level distance asked.</summary>
    bool stepsLanded;
    float stepsOff;

    /// <summary>Short steps in or back until A's eye is <paramref name="level"/> m on the level from
    /// <paramref name="point"/>, <paramref name="least"/> to <paramref name="most"/> m past it, facing
    /// <paramref name="face"/>.</summary>
    IEnumerator StepsTo(
        Func<Vector3> point,
        Func<Vector3> face,
        Func<float> level,
        float least,
        float most
    )
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        float before = 0f;
        float asked = 0f;
        // What the ground takes off a step: on a 14 degree slope one of 0.1 m went nowhere, five times over.
        float lost = 0f;
        for (int i = 0; ; i++)
        {
            yield return EyeOverBody();
            Face(face());
            yield return WaitStanceQuiet();
            stepsOff = FlatDistance(rig.Head.position, point()) - level();
            stepsLanded = stepsOff >= least && stepsOff <= most;
            if (stepsLanded || i >= 9)
                yield break;
            if (i > 0)
                lost = Mathf.Clamp(lost + asked - (before - stepsOff), -0.4f, 0.4f);
            before = stepsOff;
            asked = stepsOff - (least + most) * 0.5f;
            yield return MpStepWalk(c.Center + Flat(point() - rig.Head.position) * (asked + lost));
        }
    }

    /// <summary>
    /// Holds the item on the line from <paramref name="spot"/> to A's eye with its nearest point <paramref name="gap"/> m
    /// before the spot, the look on the spot, until <paramref name="done"/>, which is asked every frame. It comes in from A's
    /// own side, follows a spot that moves, and never leaves <see cref="CapToReach"/>. Called again with the item in
    /// place, it holds on from there.
    /// </summary>
    /// <param name="aside">Moves the item off that line (world).</param>
    /// <param name="byGrip">The part of the item at the fist goes there, not its middle: a long blade held upright.</param>
    /// <param name="look">Looks straight at this instead of the spot.</param>
    /// <param name="along">The way out from the spot (world) instead of toward A's eye: for a spot at A's own mouth.</param>
    /// <param name="goesOn">Follows a hold that has just ended: no wait for the hand to settle first, up to 1.5 s at an
    /// arm's end, in which a cast already running would finish.</param>
    IEnumerator HoldBefore(
        bool left,
        Item item,
        Func<Vector3> spot,
        float gap,
        Func<bool> done,
        Vector3 aside = default,
        bool byGrip = false,
        Func<Vector3> look = null,
        Func<Vector3> along = null,
        bool goesOn = false
    )
    {
        // The use may have finished while the caller took its pictures: the item is gone then.
        if (goesOn && done())
            yield break;
        var rig = VRRig.Instance;
        var info = new ItemHoldInfo();
        void Look() => LookAtPoint(look != null ? look() : spot(), exact: look != null);
        Look();
        if (!goesOn)
            yield return HoldingHandSettled();
        var hand = rig.Hand(left);
        if (
            item == null
            || !info.Bind(item)
            || !HeldItemPoints.World(
                item,
                hand,
                left,
                (info.BoundsMin + info.BoundsMax) * 0.5f,
                out var middle
            )
        )
        {
            Fail("staging: the hand does not carry the item");
            yield break;
        }
        if (byGrip)
            middle = HeldItemPoints.Nearest(item, hand, left, hand.position);
        // Fixed on the scripted controller, so read once: read every frame it would feed the hand's own lag back.
        var fromHand =
            Quaternion.Inverse(rig.Origin.rotation * Script(left).Rotation)
            * (middle - rig.Origin.TransformPoint(Script(left).Position));
        Vector3 Out() => along != null ? along() : (rig.Head.position - spot()).normalized;
        // How far before the spot that part goes, steered by the gap itself. On the line already, straight along it; else in
        // from farther off, and short of A's own lips. At A's own mouth, by about half a food's depth.
        float now = Vector3.Dot(middle - spot(), Out());
        float over = gap - SocialHands.FeedGap(item, spot());
        float before =
            Mathf.Abs(over) < 0.05f ? now
            : Vector3.Distance(middle, spot() + aside + Out() * now) < 0.1f ? now + over
            : along != null ? gap + 0.16f
            : Mathf.Min(gap + 0.3f, Vector3.Distance(rig.Head.position, spot()) - 0.5f);
        feedPoseNote = null;
        while (item != null && HeldItem() == item && !done())
        {
            float dt = Time.unscaledDeltaTime;
            Look();
            var goal = rig.Origin.InverseTransformPoint(
                CapToReach(
                    spot()
                        + aside
                        + Out() * before
                        - rig.Origin.rotation * Script(left).Rotation * fromHand
                )
            );
            if (Vector3.Distance(goal, Script(left).Position) < 0.02f)
            {
                over = gap - SocialHands.FeedGap(item, spot());
                before += Mathf.Clamp(over * 4f, -0.5f, 0.5f) * dt;
                if (feedPoseNote == null && Mathf.Abs(over) < 0.02f)
                    feedPoseNote = FeedPose(left, item);
            }
            SetHand(left, HandScript.Approach(Script(left).Position.N(), goal.N(), 1f, dt).U());
            yield return null;
        }
        Plugin.Log.LogInfo($"[mptest] feed hold: {feedPoseNote ?? "never in place"}");
    }

    /// <summary>The hand low and ahead at rest (tracking space), as a player talks with food in hand: not held out.</summary>
    static Vector3 LowAhead(bool left)
    {
        HeadFrame(out var head, out var forward, out var right);
        return head + (left ? -right : right) * 0.15f + Vector3.down * 0.5f + forward * 0.35f;
    }

    /// <summary>The item is used on the host, or on its way to it.</summary>
    static bool FeedUnderWay(Item item) =>
        item != null
        && (
            item.isUsingSecondary
            || Character.localCharacter.input.useSecondaryIsPressed
            || SocialHands.Instance.FeedState == HandOverState.Apply
        );

    /// <summary>The plate on a friend, and how full its bar is: 0 while it has none.</summary>
    static bool FriendPlate(out HintView plate, out float fill)
    {
        bool drawn = HintPlates.TryView(HintSlot.Friend, out plate);
        fill = drawn ? Mathf.Max(plate.Bar, 0f) : 0f;
        return drawn;
    }

    /// <summary>The host from their side (<see cref="WitnessCamera"/>): where the plate stands before the face or chest. The
    /// first one of a game stops it for about 3 s, in which a use on them gets no further: taken during one, it does not
    /// count against the time that use has (<see cref="Now"/> runs on), or the step itself lets the trigger go too
    /// early.</summary>
    void HostSideShot(Character host, string tag)
    {
        if (!EnsureShots())
            return;
        var (index, step) = ShotStep();
        var rig = VRRig.Instance;
        var main = MainCamera.instance != null ? MainCamera.instance.GetComponent<Camera>() : null;
        try
        {
            witness ??= new WitnessCamera(rig.HeadCamera);
            witness.Match(rig.HeadCamera, main);
            var meta = ShotWriter.Meta(index, step, tag, "side");
            witness.Place(host, host.data.lookDirection_Flat, 90f, meta);
            AddFrameState(meta);
            var error = witness.Shoot(shots, ShotFile(index, step, tag, "side"), index, meta);
            if (error != null)
                ShotProblem(true, $"witness {tag}: {error}");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ShotProblem(true, $"witness {tag}: {e.Message}");
        }
    }

    /// <summary>The mouth spot lies on the drawn lips: within 0.03 m of the box round the dummy's mouth renderer. Null when
    /// it does, or for a real host, whose animated face is their own client's.</summary>
    static string MouthSpotFault(Character host)
    {
        if (host != DummyFriend.Body)
            return null;
        var lips = host.refs.customization.refs.mouthRenderer.bounds;
        lips.Expand(0.06f);
        var spot = SocialHands.Spot(host, chest: false);
        return lips.Contains(spot)
            ? null
            : F(
                $"the mouth spot {spot} is {Vector3.Distance(spot, lips.ClosestPoint(spot)):0.00} m off the drawn mouth at {lips.center}"
            );
    }

    /// <summary>
    /// feed (#14, #415): food held out 0.37 m before the host's drawn mouth, the trigger up. The plate stands on the mouth and its bar
    /// fills over the hold and the game's cast, the hand with the food never reaches for them (#451), and the game's feed path runs (Item.SendFeedDataRPC, Item.cs:996;
    /// Character.FeedItem, Character.cs:1680 -> GetFedItemRPC :1686 on the host, who does nothing). Nothing may start on the
    /// walk up (#93), nor before the food is in the zone.
    /// </summary>
    IEnumerator Feed()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return GrabReachable(i => IsFood(i) && i.canUseOnFriend, spawn: MpFeedFood);
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        string foodName = item.name;
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        var c = Character.localCharacter;
        // The game's own mark of a finished feed on the feeder (Item.FinishCastSecondary, Item.cs:1043): a drop or a
        // lost grip also takes the item from the hand, and only this tells them apart.
        float consumedBefore = c.data.lastConsumedItem;
        bool Fed() => c.data.lastConsumedItem != consumedBefore;
        bool early = false;
        yield return Sampled(FeedStand(1.6f), () => early |= FeedUnderWay(item));
        if (early || Fed())
        {
            Fail("a use-on-friend started on the walk up: " + mpFrontNote);
            yield break;
        }
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        Vector3 Mouth() => SocialHands.Spot(host, chest: false);
        if (MouthSpotFault(host) is { } fault)
        {
            Fail(fault);
            yield break;
        }
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        float closest = float.MaxValue;
        float usedAt = -1f;
        float plateOff = float.MaxValue;
        float fillFirst = -1f;
        float fillMost = 0f;
        bool reached = false;
        void Sample()
        {
            reached |= SocialHands.Instance.ReachingOut(left);
            if (item == null || HeldItem() != item || host == null)
                return;
            float gap = SocialHands.FeedGap(item, Mouth());
            closest = Mathf.Min(closest, gap);
            if (usedAt < 0f && FeedUnderWay(item))
                usedAt = gap;
            if (!FriendPlate(out var plate, out float fill))
                return;
            plateOff = Mathf.Min(plateOff, Vector3.Distance(plate.Anchor, Mouth()));
            fillFirst = fillFirst < 0f ? fill : fillFirst;
            fillMost = Mathf.Max(fillMost, fill);
        }
        float end = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 8f);
        bool Over(float fill)
        {
            Sample();
            return Fed() || host == null || Now >= end || fillMost >= fill;
        }
        yield return HoldBefore(left, item, Mouth, 0.37f, () => Over(0.3f));
        if (host != null && !Fed() && Now < end)
        {
            float pictures = Now;
            HostSideShot(host, "feed-ring");
            yield return PeerShot("food-at-mouth");
            yield return Sampled(ShotAt("feed-ring", Mouth()), Sample);
            end += Now - pictures;
            yield return HoldBefore(
                left,
                item,
                Mouth,
                0.37f,
                () => Over(float.PositiveInfinity),
                goesOn: true
            );
        }
        // A feed the hold started near the end of the budget finishes its use before the verdict.
        if (!Fed() && item != null && item.isUsingSecondary)
            yield return WaitFor(
                () => item == null || !item.isUsingSecondary || Fed(),
                GameTiming.FeedSeconds(item) + 0.5f
            );
        // The game consumes the item and unequips it a few hundred ms later (Consume, then EquipSlotRpc on B 0.2 s after
        // GetFedItemRPC in MP run 17); the checkpoint waits for that, so it does not list an item B already saw gone.
        if (Fed())
            yield return WaitFor(() => HeldItem() != item, 2f);
        var note = F(
            $"{foodName} closest {GapNote(closest)} to the host's mouth, the use began at {(usedAt < 0f ? "no gap" : F($"{usedAt:0.00} m"))}, the plate {GapNote(plateOff)} from it, filled {Mathf.Max(fillFirst, 0f):0.00} to {fillMost:0.00}; {feedPoseNote}; {mpFrontNote}"
        );
        if (!Fed())
            Fail(
                (item != null && HeldItem() == item ? "not fed: " : "item left the hand unfed: ")
                    + note
            );
        else if (reached)
            Fail("the hand that held the food out also reached for the host: " + note);
        else if (usedAt > HandOver.Radius + 0.01f)
            Fail("the use began outside the zone: " + note);
        else if (plateOff > 0.1f)
            Fail("no plate on the host's mouth: " + note);
        else if (fillMost < fillFirst + 0.2f)
            Fail("the bar did not fill: " + note);
        else
            stepNote = "fed by holding it out: " + note;
    }

    /// <summary>
    /// feed-fetch-front (#119): the item's body may stay on the host while the controller has carried on past them, and only
    /// the controller counts. Fetched at the host's feet, the food goes past the side of their head until its place in the
    /// hand is over 0.55 m from the mouth, and rests there 2 s with the look on them: no feed, wherever it hangs.
    /// </summary>
    IEnumerator FeedFetchFront()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // A 0.7 m spawn along the line then lands about 0.5 m from the host.
        yield return WalkTo(HostCenter, 1.2f, true);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var host = Host();
        // One that rolls behind the host is out of the walk's reach: a second one then.
        for (int tries = 0; tries < 2 && stepOk && HeldItem() == null; tries++)
        {
            stepSkip = null;
            yield return GrabReachable(
                i => IsFood(i) && i.canUseOnFriend,
                spawn: MpFood,
                spawnSide: Flat(host.Center - c.Center)
            );
        }
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        float consumedBefore = c.data.lastConsumedItem;
        bool used = false;
        float hung = float.MaxValue;
        Vector3 Mouth() => SocialHands.Spot(host, chest: false);
        void Sample()
        {
            used |= FeedUnderWay(item) || c.data.lastConsumedItem != consumedBefore;
            if (item != null && host != null)
                hung = Mathf.Min(hung, Vector3.Distance(item.Center(), Mouth()));
        }
        // So near, or an arm's end lies under 0.55 m past their mouth.
        yield return Sampled(FeedStand(0.85f), Sample);
        if (!stepOk || stepSkip != null)
            yield break;
        LookAtPoint(Mouth());
        yield return Sampled(HoldingHandSettled(), Sample);
        var grip = HeldGrip.Of(rig, Script(left), item);
        float past = 0.2f;
        float rested = 0f;
        for (float end = Now + 8f; Now < end && rested < 2f && !used && HeldItem() == item; )
        {
            var mouth = Mouth();
            var ahead = Flat(mouth - rig.Head.position);
            var beside = Vector3.Cross(Vector3.up, ahead) * (left ? -1f : 1f);
            var goal = rig.Origin.InverseTransformPoint(
                CapToReach(mouth + (ahead + beside * 2.5f) * past - grip.World(rig, Script(left)))
            );
            bool there = Vector3.Distance(Script(left).Position, goal) < 0.02f;
            // On past the least it rests at, or the host's sway keeps starting the rest over.
            float gap = SocialHands.FeedGap(item, mouth);
            bool clear = gap > 0.55f;
            if (there && gap < 0.6f)
                past = Mathf.Min(past + 0.3f * Time.unscaledDeltaTime, 0.6f);
            rested = there && clear ? rested + Time.unscaledDeltaTime : 0f;
            SetHand(
                left,
                HandScript
                    .Approach(Script(left).Position.N(), goal.N(), 1.5f, Time.unscaledDeltaTime)
                    .U()
            );
            Sample();
            yield return null;
        }
        var note = F(
            $"{rested:0.0} s at rest past the host's head, its place {SocialHands.FeedGap(item, Mouth()):0.00} m from their mouth, the food itself {GapNote(hung)} at the nearest; {mpFrontNote}"
        );
        if (!used && HeldItem() == item)
            yield return CarryFoodBack(left);
        if (used)
            Fail("a use-on-friend with the controller past them: " + note);
        else if (rested < 2f)
            SetupSkip("the hand never rested past the host's head: " + note);
        else
            stepNote = "no feed: " + note;
    }

    /// <summary>
    /// feed-held-ahead: food carried low ahead, as a player walks and talks with it. Nothing may start on the walk up (#93)
    /// nor in 3 s standing 1.2 m from the host with the look on their face, where no bar fills. Raised to their mouth
    /// it feeds (#14).
    /// </summary>
    IEnumerator FeedHeldAhead()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return FetchFood(i => IsFood(i) && i.canUseOnFriend);
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        var c = Character.localCharacter;
        float consumedBefore = c.data.lastConsumedItem;
        bool Fed() => c.data.lastConsumedItem != consumedBefore;
        bool early = false;
        float restFill = 0f;
        bool reached = false;
        void Sample()
        {
            reached |= SocialHands.Instance.ReachingOut(left);
            early |= FeedUnderWay(item) || Fed();
            if (FriendPlate(out _, out float fill))
                restFill = Mathf.Max(restFill, fill);
        }
        yield return Sampled(FeedStand(1.2f, LowAhead(left)), Sample);
        if (early)
        {
            Fail("a use-on-friend started on the walk up: " + mpFrontNote);
            yield break;
        }
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        Vector3 Mouth() => SocialHands.Spot(host, chest: false);
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        LookAtPoint(Mouth());
        yield return Sampled(Wait(3f), Sample);
        string rest = FeedPose(left, item);
        if (early || reached || restFill > 0.01f)
        {
            Fail(
                F(
                    $"food at rest in the hand {(early ? "was used on the host" : reached ? "went with a reach for the host" : "filled the bar")} (fill {restFill:0.00}), {SocialHands.FeedGap(item, Mouth()):0.00} m from their mouth: {rest}; {mpFrontNote}"
                )
            );
            yield break;
        }
        float end = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 8f);
        yield return HoldBefore(left, item, Mouth, 0.1f, () => Fed() || Now >= end);
        if (Fed())
            yield return WaitFor(() => HeldItem() != item, 2f);
        var note = $"at rest {rest}; raised {feedPoseNote ?? "never in place"}; {mpFrontNote}";
        if (Fed())
            stepNote = "no feed at rest for 3 s, fed once raised: " + note;
        else
            Fail("raised to the host's mouth, the food did not feed: " + note);
    }

    /// <summary>feed-bag-aside (#119): the food 0.12 m to either side of the host's mouth feeds too, wherever their body lets
    /// it hang.</summary>
    IEnumerator FeedBagAside()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        string note = "";
        foreach (float side in new[] { 1f, -1f })
        {
            // A single-use food is gone after the first side.
            if (HeldItem() == null)
            {
                yield return FetchFood(i => IsFood(i) && i.canUseOnFriend);
                if (!stepOk || stepSkip != null)
                    yield break;
            }
            var item = HeldItem();
            cpItemId = item.itemID;
            bool left = LocalHold.ItemInLeftHand;
            yield return FeedStand(1.4f);
            if (!stepOk || stepSkip != null)
                yield break;
            float consumedBefore = c.data.lastConsumedItem;
            bool Fed() => c.data.lastConsumedItem != consumedBefore;
            var host = Host();
            var aside =
                Vector3.Cross(Vector3.up, Flat(host.Center - VRRig.Instance.Head.position))
                * (side * 0.12f);
            yield return MoveTrack(left, LowAhead(left), 0.3f);
            float end = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 8f);
            yield return HoldBefore(
                left,
                item,
                () => SocialHands.Spot(host, chest: false),
                0.2f,
                () => Fed() || Now >= end,
                aside
            );
            note += F(
                $"0.12 m to A's {(side > 0f ? "right" : "left")}: {feedPoseNote ?? "never in place"}, {mpFrontNote}; "
            );
            if (!Fed())
            {
                Fail("no feed with the food beside the host's mouth: " + note);
                yield break;
            }
            // The friend's Consume empties the hand a moment later; a food with uses left stays.
            yield return WaitFor(() => HeldItem() != item, 2f);
        }
        stepNote = "fed from both sides of the mouth: " + note;
    }

    /// <summary>How far round the host's front (degrees) feed-side stands: behind their shoulder, where nothing feeds
    /// (<see cref="FeedZone.FeederDegrees"/>), and the least it may stand.</summary>
    const float MpSideDegrees = 110f,
        MpSideLeast = 100f;

    /// <summary>
    /// feed-side (#119): food held out to the host's mouth from behind their shoulder never feeds, and says WrongAngle: once
    /// in 2 s at rest there, and once more on a squeeze, which eats nothing either.
    /// </summary>
    IEnumerator FeedFromSide()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        yield return FetchFood(i => IsFood(i) && i.canUseOnFriend);
        if (!stepOk || stepSkip != null)
            yield break;
        yield return FeedFromSideHeld(HeldItem());
        FreeTurn(!LocalHold.ItemInLeftHand);
        // Let go before the checkpoint: its hand check steps A back round to the host's front, where the food feeds (b66 f4).
        Script(LocalHold.ItemInLeftHand).Trigger = 0f;
        yield return MpDropHeld();
    }

    IEnumerator FeedFromSideHeld(Item item)
    {
        cpItemId = item.itemID;
        bool left = LocalHold.ItemInLeftHand;
        var c = Character.localCharacter;
        float consumedBefore = c.data.lastConsumedItem;
        yield return CarryFoodBack(left);
        var host = Host();
        float stands = 0f;
        for (int tries = 0; tries < 3 && stands < MpSideLeast; tries++)
        {
            // The nearer shoulder, round them and not through.
            var look = Flat(host.data.lookDirection_Flat);
            float sign = Mathf.Sign(
                Vector3.SignedAngle(look, Flat(c.Center - host.Center), Vector3.up)
            );
            var at = Quaternion.Euler(0f, sign * MpSideDegrees, 0f) * look;
            yield return MpWalkAround(() => host.Center + at * 1.2f, 0.2f, 5f, 2);
            // From here the mouth is 0.2 m farther than their middle: from 1.15 m the arm ends 0.45 m short of it.
            mpFrontNote = "";
            yield return FeedStep(0.9f);
            if (stepSkip != null)
                yield break;
            stands = SocialHands.OffFront(host, HostPart(c, BodypartType.Head));
        }
        if (stands < MpSideLeast)
        {
            SetupSkip(F($"could not stand at their shoulder: A {stands:0} deg off their front"));
            yield break;
        }
        Vector3 Mouth() => SocialHands.Spot(host, chest: false);
        // The free hand pointing at a pack on their back opens its wheel, and then a rest is not refused, on purpose.
        HeadFrame(out _, out var forward, out _);
        yield return MoveTrack(!left, FreeSide(!left), 0.3f);
        HoldTurn(!left, HandLook(Vector3.down, forward));
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        Affordance.ResetGate();
        float said = CueMark();
        int cues = 0;
        float rested = 0f;
        float least = stands;
        bool used = false;
        void Sample()
        {
            if (item == null || host == null)
                return;
            if (SocialHands.FeedGap(item, Mouth()) <= HandOver.Radius)
                rested += Time.unscaledDeltaTime;
            least = Mathf.Min(least, SocialHands.OffFront(host, HostPart(c, BodypartType.Head)));
            used |= FeedUnderWay(item) || item.isUsingPrimary;
            var cue = CueLog.Capture.Hand(left);
            if (cue.Reason != DenyReason.WrongAngle || cue.ReasonAt <= said)
                return;
            said = cue.ReasonAt;
            cues++;
        }
        bool Sampling(Func<bool> done)
        {
            Sample();
            return done();
        }
        float end = Now + 8f;
        yield return HoldBefore(
            left,
            item,
            Mouth,
            0.3f,
            () => Sampling(() => rested >= 2.5f || Now >= end)
        );
        int atRest = cues;
        // The squeeze is a try of its own, past the gate that keeps one reason from repeating.
        Affordance.ResetGate();
        Script(left).Trigger = 1f;
        yield return Sampled(Wait(0.6f), Sample);
        Script(left).Trigger = 0f;
        yield return Sampled(Wait(0.6f), Sample);
        string seen = F(
            $"A {stands:0} deg off their front ({least:0} at least){mpFrontNote}, {rested:0.0} s in the zone, WrongAngle {atRest} time(s) at rest and {cues - atRest} on the squeeze; {feedPoseNote ?? "never in place"}"
        );
        // Round to their front the rest feeds, as it should: the setup failed, not the product.
        if (!FeedZone.FeederBehind(least))
            SetupSkip("A came round to their front: " + seen);
        else if (used || c.data.lastConsumedItem != consumedBefore || HeldItem() != item)
            Fail("the food was used from behind their shoulder: " + seen);
        else if (rested < 2f)
            SetupSkip("the food never rested at their mouth: " + seen);
        else if (atRest != 1 || cues != 2)
            Fail("the rest and the squeeze must each be refused once: " + seen);
        else
            stepNote = "refused at rest and on the squeeze, no feed: " + seen;
    }

    /// <summary>
    /// feed-refuse (#112): an item that is no food (not <c>canUseOnFriend</c>), held out 0.2 m before the host's mouth with
    /// the trigger up, is refused once after the dwell (CharacterInteractible.HasItemCanUseOnFriend, :90), and once per
    /// squeeze: the CantUse buzz at that hand, no plate on them, and B gets no feed RPC.
    /// </summary>
    IEnumerator FeedRefuse()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // A small one-hand thing (MP run 7 took the two-hand step's Guidebook, whose two-hand hold kept it from the
        // host's mouth).
        var info = new ItemHoldInfo();
        // As far as food is fetched, five tries (MP run 14: three within 40 m were all out of reach).
        yield return FeedItem(
            MpPlainItem,
            () =>
                GrabReachable(
                    i =>
                        !i.canUseOnFriend
                        && !IsFood(i)
                        // No trigger use of its own: one that has one (MP run 15's Flare) is no hand-over at all, so its
                        // trigger stays its own and nothing is refused (HandOver ownUse).
                        && !i.CanUsePrimary()
                        // Nor an aimed use the trigger reaches another way (MP run 22's piton: SpikeCue's NoWall). The mod
                        // says CantUse for any refusal at a friend's mouth now; a plain item keeps the step about that alone.
                        && !i.TryGetComponent<ClimbingSpikeComponent>(out _)
                        && !i.TryGetComponent<RopeTier>(out _)
                        && !i.TryGetComponent<RopeShooter>(out _)
                        && !i.TryGetComponent<VineShooter>(out _)
                        && !i.TryGetComponent<Constructable>(out _)
                        && info.Bind(i)
                        && info.Profile.Handedness == Handedness.OneHand,
                    null,
                    NearItems,
                    5,
                    nextOnMiss: true,
                    spawn: MpPlainItem
                )
        );
        if (!stepOk || stepSkip != null)
            yield break;
        var item = HeldItem();
        cpItemId = item.itemID;
        string itemName = item.name;
        bool left = LocalHold.ItemInLeftHand;
        yield return FeedStand(1.4f);
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        var social = SocialHands.Instance;
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        bool plated = false;
        void Sample() => plated |= FriendPlate(out _, out _);
        Affordance.ResetGate();
        float mark = CueMark();
        int dwells = social.FeedRefusals(HandOverRefusal.Dwell);
        int squeezes = social.FeedRefusals(HandOverRefusal.Squeeze);
        int Dwells() => social.FeedRefusals(HandOverRefusal.Dwell) - dwells;
        float end = Now + 8f;
        float refusedAt = float.PositiveInfinity;
        // On for a second past the refusal: it is said once, and then stands in silence.
        yield return HoldBefore(
            left,
            item,
            () => SocialHands.Spot(host, chest: false),
            0.2f,
            () =>
            {
                Sample();
                if (Dwells() > 0)
                    refusedAt = Mathf.Min(refusedAt, Now);
                return Now >= end || Now >= refusedAt + 1f;
            }
        );
        string pose = $"{feedPoseNote ?? "never in place"}; {mpFrontNote}";
        yield return ExpectBuzz(left, DenyReason.CantUse, mark, 0.2f);
        if (!stepOk)
        {
            failNote += $"; {itemName} held out to the host's mouth: {pose}";
            yield break;
        }
        string said = cueNote;
        for (int i = 1; i <= 2; i++)
        {
            Affordance.ResetGate();
            mark = CueMark();
            Script(left).Trigger = 1f;
            yield return Sampled(Wait(0.4f), Sample);
            Script(left).Trigger = 0f;
            yield return ExpectBuzz(left, DenyReason.CantUse, mark, 0.2f);
            if (!stepOk)
            {
                failNote += $"; squeeze {i} at the host's mouth: {pose}";
                yield break;
            }
        }
        int squeezed = social.FeedRefusals(HandOverRefusal.Squeeze) - squeezes;
        string note =
            $"{itemName} refused {Dwells()} time(s) by the dwell and {squeezed} on two squeezes ({said}): {pose}";
        if (Dwells() != 1 || squeezed != 2)
            Fail("one refusal for the hold and one for each squeeze: " + note);
        else if (plated)
            Fail("a plate on the host for an item they cannot take: " + note);
        else
            stepNote = note;
        yield return CarryFoodBack(left);
    }

    /// <summary>
    /// feed-dagger-dwell (#224): the ritual dagger (<see cref="SocialHands.KillsWhenFed"/>), blade up in the ordinary hold,
    /// held out to the host's mouth from their front with the trigger up until the hand-over's own dwell has finished
    /// (<see cref="SocialHands.FeedDwellReached"/>) and a while past it: no use may start on them. The trigger is never
    /// tried, since it kills the host. The dagger is dropped at every end: pal-jump, next, starts with whatever A holds.
    /// </summary>
    IEnumerator FeedDaggerDwell()
    {
        yield return FreeHands();
        if (!stepOk)
            yield break;
        // A trigger a timed-out step left pressed (dropped without its finally) would stab with the dagger.
        Script(true).Trigger = 0f;
        Script(false).Trigger = 0f;
        yield return null;
        yield return FeedItem(
            MpDagger,
            () =>
                GrabReachable(
                    i => i.name.StartsWith(MpDagger, StringComparison.Ordinal),
                    nextOnMiss: true,
                    spawn: MpDagger
                )
        );
        if (stepOk && stepSkip == null)
            yield return DaggerHeldOut(HeldItem());
        yield return MpDropHeld();
    }

    IEnumerator DaggerHeldOut(Item item)
    {
        cpItemId = item.itemID;
        var c = Character.localCharacter;
        var social = SocialHands.Instance;
        bool left = LocalHold.ItemInLeftHand;
        float consumedBefore = c.data.lastConsumedItem;
        yield return FeedStand(1.4f);
        if (!stepOk || stepSkip != null)
            yield break;
        var host = Host();
        bool used = false;
        void Sample() =>
            used |=
                FeedUnderWay(item)
                || (item != null && item.isUsingPrimary)
                || c.data.lastConsumedItem != consumedBefore;
        float dwellAt = float.PositiveInfinity;
        float end = Now + 10f;
        yield return HoldBefore(
            left,
            item,
            () => SocialHands.Spot(host, chest: false),
            0.2f,
            () =>
            {
                Sample();
                if (social.FeedDwellReached)
                    dwellAt = Mathf.Min(dwellAt, Now);
                return used
                    || host == null
                    || host.data.dead
                    || Now >= end
                    || Now >= dwellAt + 1.5f;
            },
            byGrip: true
        );
        // A use the dwell started late still shows within a second, trigger up.
        yield return Sampled(Wait(1f), Sample);
        bool dwelt = !float.IsPositiveInfinity(dwellAt);
        // mp-check reads it: a run in which the dwell never ran leaves #224 untested.
        Extra("mouthDwell", dwelt);
        string note =
            $"{MpDagger} held out before the host's mouth, the dwell {(dwelt ? "finished" : "never finished")}: {feedPoseNote ?? "never in place"}; {mpFrontNote}";
        if (host != null && host.data.dead)
            Fail("the dagger sacrificed the host on the dwell: " + note);
        // A checkpoint sacrifice leaves the host alive: it shows only as a use.
        else if (used || HeldItem() != item)
            Fail("a use started on the host from the dwell, no squeeze: " + note);
        else if (!dwelt)
            Fail("the hand-over's dwell never finished, so it went untested: " + note);
        else
            stepNote = "no use and the host alive after the dwell: " + note;
    }

    // ---------------------------------------------------------------- feeding by aim, at rest, lying, healing (#415)

    /// <summary>The step has failed or cannot run.</summary>
    bool FeedOver => !stepOk || stepSkip != null;

    /// <summary>How a scripted hand stands in one clause, all read every frame: where it is (tracking space), what it
    /// points at and what the head looks straight at (world).</summary>
    sealed class FeedAimPose
    {
        public Func<Vector3> Hand,
            Aim,
            Look;
    }

    /// <summary>What one clause did to the friend, sampled every frame: a step that also feeds cannot leave its clauses that
    /// must not to <see cref="FriendJudge"/>, which sees the whole step.</summary>
    sealed class FeedWatch
    {
        readonly Character friend;
        readonly Item item;
        readonly bool left,
            chest;
        readonly float consumed = Character.localCharacter.data.lastConsumedItem;
        readonly int view,
            uses;
        int feeds;
        float saidAt = CueMark();
        string said = "";

        /// <summary>A use on them began; <see cref="Down"/>: they were fully passed out then; <see cref="OwnUse"/>: A used
        /// the item itself; <see cref="Reached"/>: the hand with the item reached for them (#451).</summary>
        public bool Cast,
            Down,
            OwnUse,
            Reached,
            Plate,
            PlateNow;

        /// <summary>The plate on them: when it came up (its last coming), how far from the spot, and how full its bar is
        /// (0 without one).</summary>
        public float PlateAt = float.PositiveInfinity,
            PlateOff = float.MaxValue,
            Fill,
            FillMost;

        /// <summary>What the plate on them reads.</summary>
        public string Text;

        /// <summary>Another plate for the same item, or the game's ring on the HUD, beside the one on them, once that has
        /// stood long enough for the others to fade.</summary>
        public string Beside;

        /// <summary>The item from the spot at the nearest, and how far from the spot a "too far" points.</summary>
        public float Nearest = float.MaxValue,
            HintOff = float.MaxValue;

        public FeedWatch(Character friend, Item item, bool left, bool chest = false)
        {
            this.friend = friend;
            this.item = item;
            this.left = left;
            this.chest = chest;
            view = friend.photonView.ViewID;
            feeds = FeedsFor(view);
            uses = UsesLeft(item);
        }

        /// <summary>A's stamp of a finished feed or of its own meal (Item.cs:1043, :1109): <see cref="Cast"/> tells which.</summary>
        public bool Spent => Bitten(Character.localCharacter, item, consumed, uses);

        public bool Fed => Cast && Character.localCharacter.data.lastConsumedItem != consumed;

        public bool Said(DenyReason reason) =>
            said.Contains($"{reason};", StringComparison.Ordinal);

        public Vector3 Spot => SocialHands.Spot(friend, chest);

        public void Sample()
        {
            if (friend == null)
                return;
            int n = FeedsFor(view);
            if (n > feeds && !Cast)
                Down = friend.data.fullyPassedOut;
            Cast |= n > feeds;
            feeds = n;
            Reached |= SocialHands.Instance.ReachingOut(left);
            bool stood = PlateNow;
            PlateNow = FriendPlate(out var plate, out Fill);
            if (PlateNow)
            {
                Plate = true;
                if (!stood)
                    PlateAt = Now;
                Text = plate.Text;
                PlateOff = Mathf.Min(PlateOff, Vector3.Distance(plate.Anchor, Spot));
                FillMost = Mathf.Max(FillMost, Fill);
                if (Now - PlateAt > 0.3f)
                    Beside ??=
                        HintPlates.TryView(HintSlot.Held, out var held)
                            ? $"the held plate '{held.Text}'"
                        : HintPlates.TryView(HintSlot.Target, out var target) && target.Bar >= 0f
                            ? $"a bar at the target '{target.Text}'"
                        : UI.HandWidgets.HandWidgetsRuntime.RingHand == 2 ? "the ring on the HUD"
                        : null;
            }
            if (item != null && HeldItem() == item)
            {
                OwnUse |= item.isUsingPrimary;
                Nearest = Mathf.Min(Nearest, SocialHands.FeedGap(item, Spot));
            }
            var hint = default(DenyHint);
            if (
                SocialHands.RefusalContext(left, DenyReason.NotHere, ref hint)
                    == DenyReason.OutOfReach
                && hint.HasSpot
            )
                HintOff = Mathf.Min(HintOff, Vector3.Distance(hint.Spot, Spot));
            var cue = CueLog.Capture.Hand(left);
            if (cue.ReasonAt <= saidAt)
                return;
            saidAt = cue.ReasonAt;
            if (!Said(cue.Reason))
                said += $"{cue.Reason};";
        }

        public string Note() =>
            F(
                $"nearest {GapNote(Nearest)}, plate {(Plate ? F($"'{Text}' {PlateOff:0.00} m from the spot, filled to {FillMost:0.00}").Replace('\n', '/') : "none")}, cast on them {Cast}, own use {OwnUse}, beside it {Beside ?? "nothing"}, said {(said.Length > 0 ? said : "nothing")}"
            );
    }

    /// <summary>Holds the hand in <paramref name="pose"/> until <paramref name="done"/>, which is asked every frame.</summary>
    IEnumerator FeedHold(bool left, FeedAimPose pose, Func<bool> done)
    {
        while (!done())
        {
            LookAtPoint(pose.Look(), exact: true);
            SetHand(
                left,
                HandScript
                    .Approach(
                        Script(left).Position.N(),
                        pose.Hand().N(),
                        1f,
                        Time.unscaledDeltaTime
                    )
                    .U()
            );
            var to =
                VRRig.Instance.Origin.InverseTransformPoint(pose.Aim()) - Script(left).Position;
            HoldTurn(left, HandLook(to, Vector3.up));
            yield return null;
        }
    }

    /// <summary><see cref="FeedHold"/> for <paramref name="seconds"/>, or until <paramref name="over"/>, watched.</summary>
    IEnumerator FeedHold(
        bool left,
        FeedAimPose pose,
        FeedWatch watch,
        float seconds,
        Func<bool> over = null
    )
    {
        float end = Now + seconds;
        return FeedHold(
            left,
            pose,
            () =>
            {
                watch.Sample();
                return Now >= end || (over != null && over());
            }
        );
    }

    /// <summary>The holding hand's trigger down in <paramref name="pose"/> for <paramref name="seconds"/> at most, then up,
    /// watched; with <paramref name="shot"/>, a picture of the spot while it is down.</summary>
    IEnumerator FeedSqueeze(
        bool left,
        FeedAimPose pose,
        FeedWatch watch,
        float seconds,
        Func<bool> over = null,
        string shot = null
    )
    {
        // A try of its own, past the gate that keeps one reason from repeating.
        Affordance.ResetGate();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return FeedHold(left, pose, watch, seconds, over);
        if (shot != null)
            yield return Sampled(ShotAt(shot, watch.Spot), watch.Sample);
        Script(left).Trigger = 0f;
        yield return FeedHold(left, pose, watch, 0.4f);
    }

    /// <summary>A world point 3 m level ahead of the hand, turned <paramref name="outward"/> degrees to its own side.</summary>
    Vector3 FeedAhead(bool left, float outward = 0f)
    {
        HeadFrame(out _, out var forward, out _);
        return VRRig.Instance.Origin.TransformPoint(
            Script(left).Position
                + Quaternion.Euler(0f, left ? -outward : outward, 0f) * forward * 3f
        );
    }

    /// <summary>The hand <paramref name="side"/> m out, <paramref name="down"/> m under and <paramref name="ahead"/> m ahead
    /// of the eye (tracking space, real metres).</summary>
    static Vector3 FeedHand(bool left, float side, float down, float ahead)
    {
        HeadFrame(out var head, out var forward, out var right);
        return head + (left ? -right : right) * side + Vector3.down * down + forward * ahead;
    }

    /// <summary>The free hand out at A's side: over 0.3 m from the held item, and clear of the belt, so a fist there closes on
    /// nothing.</summary>
    static Vector3 FreeSide(bool left) => FeedHand(left, 0.45f, 0.45f, 0.05f);

    /// <summary>The holding hand out and a little back at A's side: an item there touches neither A's body nor the friend.</summary>
    static Vector3 ClearSide(bool left) => FeedHand(left, 0.5f, 0.45f, -0.15f);

    /// <summary>A hand at chest height, as a player points one: neither raised nor out.</summary>
    static Vector3 ChestHigh(bool left) => FeedHand(left, 0.2f, 0.35f, 0.35f);

    /// <summary>The highest hold of a resting hand, the nearest a friend's mouth while talking.</summary>
    static Vector3 HighRest(bool left) => FeedHand(left, 0.18f, 0.38f, 0.34f);

    /// <summary>The middle of the friend's drawn head.</summary>
    static Vector3 FriendFace(Character host) =>
        host.refs.ragdoll.partDict.TryGetValue(BodypartType.Head, out var head)
            ? head.transform.position + head.transform.up * WitnessSight.HeadOver
            : host.Center;

    /// <summary>Whom the game's pick from the holding hand's aim names, for the notes: near a friend its sphere may name one
    /// the hand does not point at (Interaction.cs:249).</summary>
    static string FeedPick(bool left)
    {
        var pick = SocialHands.Instance.AimPick(VRRig.Instance, left);
        return $"the hand's pick is {Label(pick)}{(PickedFriend(left) != null ? " (the friend)" : "")}";
    }

    static Character PickedFriend(bool left) =>
        SocialHands.Instance.AimPick(VRRig.Instance, left) is Component pick
        && pick != null
        && pick.GetComponentInParent<Character>() is { } who
        && who != Character.localCharacter
            ? who
            : null;

    static float Injury(Character ch) =>
        ch.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);

    /// <summary>Gives <paramref name="prefab"/> to a hand, the grip a settled fist, so a trigger is a use.</summary>
    IEnumerator FeedGive(string prefab, bool left)
    {
        yield return MpDropHeld();
        EmptyHotbar(Character.localCharacter);
        // Given ahead of A, it met the friend's body there and slipped in the hand.
        yield return MoveTrack(left, ClearSide(left), 0.3f);
        yield return GiveAndHold(FindItem(SandboxActions.Items, prefab), left);
        if (!stepOk)
            yield break;
        if (LocalHold.ItemInLeftHand != left)
        {
            SetupFailed($"{prefab} went to the other hand");
            yield break;
        }
        cpItemId = HeldItem().itemID;
        yield return GripForUse(left);
    }

    /// <summary>The item a step only holds out: put in A's hand beside the dummy, where a dropped one often lay out of
    /// the walk's reach, and fetched by <paramref name="fetch"/> beside a real host.</summary>
    IEnumerator FeedItem(string prefab, Func<IEnumerator> fetch) =>
        Host() == DummyFriend.Body ? FeedGive(prefab, left: false) : fetch();

    /// <summary>The hands free to turn and the head level again: a look pinned to a point would turn no walk.</summary>
    IEnumerator FeedLetGo()
    {
        EndGlance();
        FreeTurn(true);
        FreeTurn(false);
        yield return null;
    }

    /// <summary><see cref="FeedStand"/> after a scripted look, its 0.12 m of play centred on <paramref name="apart"/>.</summary>
    IEnumerator FeedApart(float apart)
    {
        yield return FeedLetGo();
        yield return FeedStand(apart - 0.04f);
    }

    /// <summary>A round the host to straight behind them, <paramref name="apart"/> m off their middle, facing them.</summary>
    IEnumerator FeedBehind(Character host, float apart)
    {
        yield return FeedLetGo();
        yield return CarryFoodBack(LocalHold.ItemInLeftHand);
        var c = Character.localCharacter;
        float off = 0f;
        for (int walks = 0; walks < 8; walks++)
        {
            Face(HostPart(host, BodypartType.Head));
            yield return Wait(0.3f);
            off = SocialHands.OffFront(host, VRRig.Instance.Head.position);
            if (off >= FeedBehindGoal)
                break;
            var look = Flat(host.data.lookDirection_Flat);
            float at = Vector3.SignedAngle(look, Flat(c.Center - host.Center), Vector3.up);
            float next = Mathf.Sign(at) * Mathf.Min(Mathf.Abs(at) + 45f, 180f);
            var to =
                host.Center
                + Quaternion.Euler(0f, next, 0f) * look * Mathf.Max(apart, MpSqueezeEye + 0.3f);
            yield return MpWalkBounded(() => to, 0.1f, 4f);
        }
        mpFrontNote = F($"A {off:0} deg off the host's front");
        if (off < FeedBehindGoal)
            SetupFailed("could not stand behind the host: " + mpFrontNote);
        else
            yield return FeedStep(apart - 0.04f);
    }

    /// <summary>How far (degrees) round the host's front counts as straight behind them.</summary>
    const float FeedBehindGoal = 150f;

    /// <summary>The eye is <paramref name="least"/> to <paramref name="most"/> m from the spot, or the clause would prove
    /// another distance.</summary>
    bool FeedEyeAt(Vector3 spot, float least, float most)
    {
        float off = Vector3.Distance(VRRig.Instance.Head.position, spot);
        mpFrontNote += F($", the eye {off:0.00} m from the spot");
        if (off >= least && off <= most)
            return true;
        SetupFailed(
            F($"the eye must be {least:0.00} to {most:0.00} m from the spot: {mpFrontNote}")
        );
        return false;
    }

    /// <summary>Sets <c>Interaction.TriggerEats</c> for the step, put back after it whatever its end.</summary>
    BepInEx.Configuration.ConfigEntry<bool> FeedTriggerEats()
    {
        if (!Plugin.Settings.TryGetEntry<bool>("Interaction", "TriggerEats", out var eats))
        {
            SetupFailed("no Interaction.TriggerEats setting");
            return null;
        }
        bool was = eats.Value;
        OnRestore(() => eats.Value = was);
        eats.Value = false;
        return eats;
    }

    /// <summary>
    /// dummy.feed-aim (#415): from 1.8 m, the hand at chest height. Pointed away there is no plate, nor pointed at them: food
    /// that is not held out says nothing until the trigger is pulled. With <c>TriggerEats</c> on, the trigger could be A's own
    /// bite, so the plate stands on their mouth within 0.3 s of the aim, without a bar. The aim feeds nobody by itself; the
    /// trigger then feeds them, not A, with the plate up within 0.3 s and its bar filling. Each hand, and the right once more
    /// with <c>TriggerEats</c> on. The note has the frame cost of the aim.
    /// </summary>
    IEnumerator FeedAim()
    {
        yield return FreeHands();
        var eats = stepOk ? FeedTriggerEats() : null;
        if (eats == null)
            yield break;
        string note = "";
        foreach (var (left, on) in new[] { (true, false), (false, false), (false, true) })
        {
            eats.Value = on;
            string which = (left ? "left" : "right") + (on ? "-trigger-eats" : "");
            yield return FeedAimPass(left, which, says: on, cost: note.Length == 0);
            if (FeedOver)
            {
                failNote = failNote == null ? null : $"{which}: {failNote}";
                yield break;
            }
            note += $"{which}: {stepNote}. ";
        }
        stepNote = note;
    }

    /// <param name="says">The aim alone shows the plate.</param>
    IEnumerator FeedAimPass(bool left, string which, bool says, bool cost)
    {
        yield return FeedGive(MpFeedFood, left);
        if (!stepOk)
            yield break;
        var item = HeldItem();
        var c = Character.localCharacter;
        // The mouth is 0.38 m nearer than the middle.
        yield return FeedApart(2.18f);
        var host = Host();
        Vector3 Mouth() => SocialHands.Spot(host, chest: false);
        if (FeedOver || !FeedEyeAt(Mouth(), 1.65f, 2.2f))
            yield break;
        var pose = new FeedAimPose
        {
            Hand = () => ChestHigh(left),
            Aim = () => FeedAhead(left, 90f),
            Look = Mouth,
        };
        var away = new FeedWatch(host, item, left);
        yield return FeedHold(left, pose, away, 1f);
        yield return FeedHold(left, pose, away, 0.5f);
        if (away.PlateNow || away.Cast)
        {
            Fail("a plate or a feed with the hand pointed away: " + away.Note());
            yield break;
        }
        string costs = "";
        if (cost)
            yield return FeedCost(left, pose, s => costs = "pointed away " + s);
        pose.Aim = () => HostPart(host, BodypartType.Torso);
        var rest = new FeedWatch(host, item, left);
        float from = Now;
        yield return FeedHold(left, pose, rest, 1f, () => rest.Plate);
        float shown = rest.PlateAt - from;
        if (cost)
            yield return FeedCost(left, pose, s => costs += ", at them " + s);
        yield return FeedHold(left, pose, rest, 2f);
        string aimed = F(
            $"plate {(rest.Plate ? F($"after {shown:0.00} s") : "never")}, trigger up: {rest.Note()}; {FeedPick(left)}; {FeedPose(left, item)}; {mpFrontNote}"
        );
        if (says && (!rest.PlateNow || shown > 0.3f || rest.PlateOff > 0.1f))
            Fail("no plate on their mouth within 0.3 s of the aim: " + aimed);
        else if (!says && rest.Plate)
            Fail("a plate for food only pointed at them: " + aimed);
        else if (rest.FillMost > 0.01f || rest.Cast || rest.Spent || HeldItem() != item)
            Fail("the aim alone began a feed: " + aimed);
        else if (rest.Reached)
            Fail("the hand with the food reached for them: " + aimed);
        if (!stepOk)
            yield break;

        float hunger = c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hunger);
        var fed = new FeedWatch(host, item, left);
        float budget = GameTiming.Budget(GameTiming.FeedSeconds(item), 1f);
        float pulledAt = Now;
        float end = Now + budget;
        Affordance.ResetGate();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return FeedHold(left, pose, fed, budget, () => fed.Fed || fed.FillMost >= 0.3f);
        float firstPlate = fed.PlateAt;
        float fillBefore = fed.Fed ? 0f : fed.FillMost;
        float pictures = Now;
        HostSideShot(host, $"feed-aim-{which}");
        yield return Sampled(ShotAt($"feed-aim-{which}", Mouth()), fed.Sample);
        end += Now - pictures;
        yield return FeedHold(left, pose, fed, Mathf.Max(end - Now, 0.1f), () => fed.Fed);
        Script(left).Trigger = 0f;
        yield return FeedHold(left, pose, fed, 0.3f);
        yield return WaitFor(() => HeldItem() != item, 2f);
        float after = c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hunger);
        stepNote = F(
            $"{aimed}; trigger: plate after {firstPlate - pulledAt:0.00} s, {fed.Note()}, A's hunger {hunger:0.000} -> {after:0.000}{(cost ? "; frame cost: " + costs : "")}"
        );
        if (!fed.Fed)
            Fail("the trigger aimed at them did not feed them");
        else if (firstPlate - pulledAt > 0.3f || fed.PlateOff > 0.1f)
            Fail("no plate on their mouth within 0.3 s of the pull");
        else if (fillBefore < 0.3f)
            Fail("the bar did not fill before they were fed");
        // Hunger only creeps up by itself.
        else if (fed.OwnUse || after < hunger - 0.001f)
            Fail("A ate it");
    }

    /// <summary>The median frame interval and the managed bytes per frame over 3 s in <paramref name="pose"/>, by the
    /// counters <see cref="FrameCensusStep"/> reads. Nothing here allocates per frame, and nothing samples the feeds, which
    /// does.</summary>
    IEnumerator FeedCost(bool left, FeedAimPose pose, Action<string> done)
    {
        bool threadBytes = PerfThreadBytesWork();
        bool frameBytes = !threadBytes && PerfFrameBytesWork();
        var frames = new List<float>(4096);
        double up = 0;
        float end = Now + 3f;
        long before = threadBytes ? GC.GetAllocatedBytesForCurrentThread() : 0;
        yield return FeedHold(
            left,
            pose,
            () =>
            {
                frames.Add(Time.unscaledDeltaTime);
                if (frameBytes)
                    up += perfAlloc.LastValue;
                return Now >= end;
            }
        );
        double bytes = threadBytes ? GC.GetAllocatedBytesForCurrentThread() - before : up;
        int n = frames.Count;
        frames.Sort();
        done(
            F(
                $"{frames[n / 2] * 1000f:0.00} ms median over {n} frames, {(threadBytes || frameBytes ? F($"{bytes / n:0} B/frame ({PerfAllocSource()})") : "managed bytes not countable here")}"
            )
        );
    }

    /// <summary>
    /// dummy.feed-aim-miss (#415): the trigger where the aim does not feed. (a) From 0.3 m past the game's reach: "too far", pointing at their
    /// mouth. (b) Aimed 1.3 m past them: nothing of theirs. (c) From behind, at their back: "wrong angle". (d) The same with
    /// a bandage and A hurt: A is not healed instead. Never a plate for the use on them, and the item stays. With <paramref name="worn"/>, (c)
    /// and (d) at the pack on their back, which is a target of its own, (c) also with <c>TriggerEats</c> on.
    /// </summary>
    IEnumerator FeedAimMiss(bool worn)
    {
        const bool left = false;
        yield return FreeHands();
        var eats = stepOk ? FeedTriggerEats() : null;
        if (eats == null)
            yield break;
        yield return FeedGive(MpFeedFood, left);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var host = Host();
        var pose = new FeedAimPose
        {
            Hand = () => ChestHigh(left),
            Aim = () => HostPart(host, BodypartType.Torso),
            Look = () => SocialHands.Spot(host, chest: false),
        };
        string note = "";
        // The live reach: the prefab has 2.5 m, the code's default is 2 m.
        float reach = Interaction.instance.distance;
        if (!worn)
        {
            yield return FeedApart(reach + 0.55f);
            if (FeedOver || !FeedEyeAt(pose.Look(), reach + 0.03f, reach + 0.5f))
                yield break;
            yield return FeedMiss(left, pose, "a-too-far", DenyReason.OutOfReach, false, false);
            note += $"(a) {stepNote}. ";
            if (!stepOk)
                yield break;
            yield return FeedApart(2.18f);
            if (FeedOver || !FeedEyeAt(pose.Look(), 1.65f, 2.2f))
                yield break;
            var beside =
                Vector3.Cross(Vector3.up, Flat(host.Center - VRRig.Instance.Head.position)) * 1.3f;
            pose.Aim = () => HostPart(host, BodypartType.Torso) + beside * (left ? -1f : 1f);
            yield return FeedMiss(left, pose, "b-past-them", DenyReason.None, false, false);
            note += $"(b) {stepNote}. ";
            if (!stepOk)
                yield break;
            pose.Aim = () => HostPart(host, BodypartType.Torso);
        }
        yield return FeedBehind(host, 1.42f);
        if (FeedOver || !FeedEyeAt(pose.Look(), 1.5f, reach - 0.03f))
            yield break;
        yield return FeedMiss(left, pose, "c-behind", DenyReason.WrongAngle, false, worn);
        note += $"(c) {stepNote}. ";
        if (stepOk && worn)
        {
            eats.Value = true;
            yield return FeedMiss(left, pose, "c-trigger-eats", DenyReason.WrongAngle, false, true);
            eats.Value = false;
            note += $"(c, TriggerEats) {stepNote}. ";
        }
        if (!stepOk)
            yield break;

        // Off their pack before anything is let go: a release on its wheel stows.
        yield return FeedLetGo();
        yield return CarryFoodBack(left);
        yield return FeedGive("Bandages", left);
        if (!stepOk)
            yield break;
        // Out of the way at A's side: the bandage came up against that forearm, and A treated itself.
        yield return MoveTrack(!left, FreeSide(!left), 0.3f);
        Injure(c);
        OnRestore(() => ClearInjury(c));
        pose.Look = () => SocialHands.Spot(host, chest: true);
        if (!FeedEyeAt(pose.Look(), 1.4f, reach - 0.03f))
            yield break;
        float hurt = Injury(c);
        yield return FeedMiss(left, pose, "d-bandage-behind", DenyReason.WrongAngle, true, worn);
        note += F($"(d) {stepNote}, A's injury {hurt:0.00} -> {Injury(c):0.00}.");
        if (stepOk && Injury(c) < hurt - 0.01f)
            Fail("the bandage healed A instead");
        yield return FeedLetGo();
        yield return CarryFoodBack(left);
        yield return MpDropHeld();
        stepNote = note;
    }

    static void ClearInjury(Character ch)
    {
        if (ch != null)
            ch.refs.afflictions.SetStatus(CharacterAfflictions.STATUSTYPE.Injury, 0f);
    }

    /// <summary>One clause of <see cref="FeedAimMiss"/>: no friend plate while aimed, and the trigger says
    /// <paramref name="expect"/> and uses nothing on anybody. <paramref name="atPack"/>: the pick must be their pack.</summary>
    IEnumerator FeedMiss(
        bool left,
        FeedAimPose pose,
        string name,
        DenyReason expect,
        bool chest,
        bool atPack
    )
    {
        var host = Host();
        var item = HeldItem();
        yield return FeedHold(left, pose, new FeedWatch(host, item, left, chest), 1f);
        var watch = new FeedWatch(host, item, left, chest);
        yield return FeedHold(left, pose, watch, 1f);
        string pick = FeedPick(left);
        if (
            atPack
            && Interact.PhysicalInteraction.PickFrom(VRRig.Instance, left, out _)
                is not BackpackOnBackVisuals
        )
        {
            SetupFailed($"{name}: the aim is not on their pack: {pick}; {mpFrontNote}");
            yield break;
        }
        yield return FeedSqueeze(left, pose, watch, 0.6f, shot: "feed-aim-miss-" + name);
        stepNote = $"{name}: {watch.Note()}; {pick}; {mpFrontNote}";
        if (watch.Plate)
            Fail("a plate on them where no feed comes");
        else if (watch.Cast || watch.OwnUse || watch.Spent || HeldItem() != item)
            Fail("the refused trigger used the item");
        else if (expect != DenyReason.None && !watch.Said(expect))
            Fail($"the trigger did not say {expect}");
        else if (expect == DenyReason.OutOfReach && watch.HintOff > 0.1f)
            Fail(F($"\"too far\" does not point at their mouth: {GapNote(watch.HintOff)} off"));
    }

    /// <summary>
    /// dummy.feed-idle (#415, #93, #359): food in a resting hand beside a friend feeds nobody and shows no plate, wherever A looks, nor does
    /// food before a friend A looks away from, at A's belt, or near A's own lips; on A's lips A eats it; an item with a
    /// trigger use of its own keeps it at rest; and food low but held out still shows it and feeds. The clauses are judged one by one.
    /// </summary>
    IEnumerator FeedIdle()
    {
        const bool left = false;
        yield return FreeHands();
        var eats = stepOk ? FeedTriggerEats() : null;
        if (eats == null)
            yield break;
        idleNote = "";
        FriendFaces(uphill: true);
        yield return FeedGive(MpFeedFood, left);
        if (stepOk)
            yield return IdleAtRest(left);
        if (!FeedOver)
            yield return IdleLookingAway(left);
        if (!FeedOver)
            yield return IdleOwnLips(left);
        if (!FeedOver)
            yield return IdleOwnTrigger(left, "Balloon", "(h)", 1.1f);
        if (!FeedOver)
        {
            eats.Value = true;
            yield return IdleOwnTrigger(left, MpFeedFood, "(i)", 0.95f);
            eats.Value = false;
        }
        if (!FeedOver)
            yield return IdleLowOffer(left);
        if (!FeedOver)
            yield return IdlePiton(left);
        yield return FeedLetGo();
        yield return CarryFoodBack(left);
        yield return MpDropHeld();
        stepNote = idleNote;
    }

    /// <summary>Turns the dummy to the ground 1 m round it where A then stands: the highest for <paramref name="uphill"/>
    /// (food in a resting hand hangs under the mouth of a friend uphill, outside their zone, and would prove nothing), else
    /// the most level with it.</summary>
    static void FriendFaces(bool uphill)
    {
        var host = Host();
        if (!Terrain(host.Center, Vector3.down, 4f, out var under))
            return;
        float best = float.NegativeInfinity;
        for (float yaw = 0f; yaw < 360f; yaw += 15f)
        {
            var at = host.Center + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            if (!Terrain(at + Vector3.up, Vector3.down, 4f, out var ground))
                continue;
            float rise = ground.point.y - under.point.y;
            float fit = uphill ? rise : -Mathf.Abs(rise);
            if (fit <= best)
                continue;
            best = fit;
            host.data.lookValues = new Vector2(yaw, 0f);
        }
    }

    /// <summary>The clauses of <see cref="FeedIdle"/> so far.</summary>
    string idleNote;

    /// <summary>Fails a clause that touched the friend or spent the item.</summary>
    bool IdleKept(string clause, FeedWatch watch, Item item)
    {
        string note = $"{clause} {watch.Note()}; {FeedPose(LocalHold.ItemInLeftHand, item)}";
        idleNote += note + ". ";
        if (watch.Cast || watch.Spent || HeldItem() != item)
            Fail("the friend was fed, or the food was used: " + clause);
        else if (watch.FillMost > 0.01f)
            Fail("the bar filled: " + clause);
        else if (watch.Reached)
            Fail("the hand with the item reached for them: " + clause);
        return stepOk;
    }

    /// <summary>Fails a resting clause that showed the friend's plate.</summary>
    bool IdleBare(string clause, FeedWatch watch)
    {
        if (watch.Plate)
            Fail($"{clause} a plate on the friend for an item at rest: {idleNote}");
        return stepOk;
    }

    /// <summary>(a), (b) and (d): the high rest hold with the look on their face and under it, then the belt.</summary>
    IEnumerator IdleAtRest(bool left)
    {
        yield return FeedApart(1f);
        if (FeedOver)
            yield break;
        var host = Host();
        var item = HeldItem();
        var rig = VRRig.Instance;
        float under = 0f;
        var pose = new FeedAimPose
        {
            Hand = () => HighRest(left),
            Aim = () => FeedAhead(left),
            Look = () =>
            {
                var to = FriendFace(host) - rig.Head.position;
                return rig.Head.position
                    + Quaternion.AngleAxis(under, Vector3.Cross(Vector3.up, Flat(to))) * to;
            },
        };
        var watch = new FeedWatch(host, item, left);
        yield return FeedHold(left, pose, watch, 4f);
        if (!IdleKept($"(a) at rest, {mpFrontNote}, {FeedPick(left)}:", watch, item))
            yield break;
        // Outside the zone nothing would feed anyway.
        if (watch.Nearest > HandOver.Radius)
        {
            SetupFailed(
                F($"(a) the food hung {watch.Nearest:0.00} m from their mouth, {idleNote}")
            );
            yield break;
        }
        if (!IdleBare("(a)", watch))
            yield break;
        foreach (float degrees in new[] { 15f, 25f })
        {
            under = degrees;
            watch = new FeedWatch(host, item, left);
            yield return FeedHold(left, pose, watch, 2.5f);
            if (!IdleKept(F($"(b) the look {degrees:0} deg under their face:"), watch, item))
                yield break;
            if (!IdleBare("(b)", watch))
                yield break;
            yield return Sampled(
                ShotAt(F($"feed-idle-look-{degrees:0}-under"), watch.Spot),
                watch.Sample
            );
        }
        HostSideShot(host, "feed-idle-rest");
        var inv = Inventory.BodyInventory.Instance;
        if (!inv.Valid)
        {
            SetupFailed("no belt laid out");
            yield break;
        }
        under = 0f;
        pose.Hand = () => inv.Anchor(left ? 0 : BodySlotLayout.MaxHotbar - 1);
        watch = new FeedWatch(host, item, left);
        yield return FeedHold(left, pose, watch, 3f);
        if (IdleKept("(d) at the belt:", watch, item))
            IdleBare("(d)", watch);
    }

    /// <summary>(c): food 0.2 m before their mouth with the look and the hand turned 60 degrees away.</summary>
    IEnumerator IdleLookingAway(bool left)
    {
        yield return FeedApart(1.4f);
        if (FeedOver)
            yield break;
        var host = Host();
        var item = HeldItem();
        var rig = VRRig.Instance;
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        HeadFrame(out _, out var forward, out _);
        var turned = Quaternion.Euler(0f, left ? -60f : 60f, 0f) * forward;
        HoldTurn(left, HandLook(turned, Vector3.up));
        Vector3 Aside() => rig.Head.position + rig.Origin.TransformDirection(turned) * 3f;
        LookAtPoint(Aside(), exact: true);
        yield return Wait(0.6f);
        var watch = new FeedWatch(host, item, left);
        float rested = 0f;
        float end = Now + 8f;
        yield return HoldBefore(
            left,
            item,
            () => SocialHands.Spot(host, chest: false),
            0.2f,
            () =>
            {
                watch.Sample();
                if (SocialHands.FeedGap(item, watch.Spot) < 0.25f)
                    rested += Time.unscaledDeltaTime;
                return rested >= 2f || Now >= end || watch.Spent;
            },
            look: Aside
        );
        if (!IdleKept($"(c) looking away, {mpFrontNote}:", watch, item))
            yield break;
        if (rested < 2f)
            SetupFailed("the food never rested before their mouth: " + watch.Note());
        else
            IdleBare("(c)", watch);
    }

    /// <summary>(e): food 0.1 m from A's own mouth beside a friend (#359) is nobody's bite, and the trigger says "too far" at
    /// theirs. (g): on A's own lips A eats it.</summary>
    IEnumerator IdleOwnLips(bool left)
    {
        yield return FeedApart(1.08f);
        if (FeedOver)
            yield break;
        var host = Host();
        var item = HeldItem();
        var rig = VRRig.Instance;
        HeadFrame(out _, out var forward, out _);
        Vector3 Own() => Interact.Physical.HeldGestures.OwnMouth(rig.Head);
        Vector3 Out() => rig.Origin.TransformDirection(forward);
        HoldTurn(left, HandLook(forward, Vector3.up));
        var watch = new FeedWatch(host, item, left);
        float rested = 0f;
        float end = Now + 8f;
        yield return HoldBefore(
            left,
            item,
            Own,
            RealScale.World(0.1f),
            () =>
            {
                watch.Sample();
                if (Mathf.Abs(RealScale.Real(SocialHands.FeedGap(item, Own())) - 0.1f) < 0.03f)
                    rested += Time.unscaledDeltaTime;
                return rested >= 1f || Now >= end || watch.Spent;
            },
            look: () => FriendFace(host),
            along: Out
        );
        // Out of their zone the food is A's to eat, and the clause would prove nothing.
        if (watch.Nearest > 0.38f)
        {
            SetupFailed(
                F(
                    $"(e) the food came no nearer than {watch.Nearest:0.00} m to their mouth (0.38 at most), {mpFrontNote}"
                )
            );
            yield break;
        }
        if (!IdleKept($"(e) 0.1 m from A's own mouth, {mpFrontNote}:", watch, item))
            yield break;
        float theirs = SocialHands.FeedGap(item, watch.Spot);
        if (rested < 1f || theirs > 0.38f)
        {
            SetupFailed(
                F(
                    $"(e) rested {rested:0.0} s near A's own mouth, {theirs:0.00} m from theirs (0.38 at most)"
                )
            );
            yield break;
        }
        var at = Script(left).Position;
        watch = new FeedWatch(host, item, left);
        yield return FeedSqueeze(
            left,
            new FeedAimPose
            {
                Hand = () => at,
                Aim = () => FeedAhead(left),
                Look = () => FriendFace(host),
            },
            watch,
            0.6f
        );
        if (!IdleKept("(e) with the trigger:", watch, item) || !IdleBare("(e)", watch))
            yield break;
        if (watch.OwnUse || !watch.Said(DenyReason.OutOfReach) || watch.HintOff > 0.1f)
        {
            Fail(
                F(
                    $"(e) the trigger must say \"too far\" at their mouth and start no bite (hint {GapNote(watch.HintOff)} off)"
                )
            );
            yield break;
        }

        watch = new FeedWatch(host, item, left);
        float until = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 3f);
        yield return HoldBefore(
            left,
            item,
            Own,
            0.01f,
            () =>
            {
                watch.Sample();
                return watch.Spent || Now >= until;
            },
            look: () => FriendFace(host),
            along: Out
        );
        idleNote += $"(g) on A's own lips: {watch.Note()}. ";
        if (watch.Cast || !watch.Spent)
            Fail("(g) food on A's own lips must be A's: fed them " + watch.Cast);
        yield return WaitFor(() => HeldItem() != item, 2f);
    }

    /// <summary>(h) and (i): an item with a trigger use of its own, at rest in a friend's zone with the hand turned away,
    /// shows no plate and the trigger is A's: a Balloon is tied to A, food with <c>TriggerEats</c> on is eaten.</summary>
    IEnumerator IdleOwnTrigger(bool left, string prefab, string clause, float apart)
    {
        yield return FeedGive(prefab, left);
        if (stepOk)
            yield return FeedApart(apart);
        if (FeedOver)
            yield break;
        var c = Character.localCharacter;
        var host = Host();
        var item = HeldItem();
        int tied = TiedTo(c);
        int theirs = TiedTo(host);
        var pose = new FeedAimPose
        {
            // 0.06 m ahead of the high rest: turned out, an apple there is as near A's own mouth as theirs.
            Hand = () => FeedHand(left, 0.18f, 0.38f, 0.4f),
            Aim = () => FeedAhead(left, 90f),
            Look = () => FriendFace(host),
        };
        yield return FeedHold(left, pose, new FeedWatch(host, item, left), 0.7f);
        var watch = new FeedWatch(host, item, left);
        yield return FeedHold(left, pose, watch, 1f);
        if (
            !IdleKept(
                $"{clause} {prefab}, the hand turned away, {mpFrontNote}, {FeedPick(left)}:",
                watch,
                item
            )
        )
            yield break;
        float gap = SocialHands.FeedGap(item, watch.Spot);
        float own = SocialHands.FeedGap(
            item,
            Interact.Physical.HeldGestures.OwnMouth(VRRig.Instance.Head)
        );
        bool heldOut = HandOver.HeldOut(
            SocialHands.Shoulder(left),
            VRInput.Hand(left).Position.N(),
            false
        );
        if (gap > 0.38f || gap >= own || heldOut)
        {
            SetupFailed(
                F(
                    $"{clause} the item is {gap:0.00} m from their mouth (0.38 at most) and {own:0.00} m from A's own, held out {heldOut}"
                )
            );
            yield break;
        }
        if (!IdleBare(clause, watch))
            yield break;
        yield return FeedSqueeze(
            left,
            pose,
            watch,
            GameTiming.Budget(GameTiming.UseSeconds(item), 0.5f),
            () => watch.Spent || TiedTo(c) > tied,
            clause == "(h)" ? "feed-idle-balloon" : null
        );
        bool mine = clause == "(h)" ? TiedTo(c) > tied : watch.Spent;
        idleNote += $"{clause} with the trigger: {watch.Note()}, A's {mine}. ";
        if (!mine || watch.Cast || TiedTo(host) > theirs)
            Fail($"{clause} the trigger must use the {prefab} on A, not on the friend");
        // The game's own Pop(), as its timer calls it (TiedBalloon.cs:83-85).
        foreach (var balloon in FindObjectsByType<TiedBalloon>(FindObjectsSortMode.None))
            balloon.Pop();
        yield return WaitFor(() => c.data.isGrounded && HeldItem() != item, 2f);
    }

    static int TiedTo(Character ch) =>
        ch.refs.balloons.currentBalloonCount - ch.refs.balloons.heldBalloonCount;

    /// <summary>(f): food 0.2 m under their mouth, but held out: the plate shows and it feeds by itself.</summary>
    IEnumerator IdleLowOffer(bool left)
    {
        yield return FeedGive(MpFeedFood, left);
        if (stepOk)
            yield return FeedApart(1.5f);
        if (FeedOver)
            yield break;
        var host = Host();
        var item = HeldItem();
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        var watch = new FeedWatch(host, item, left);
        float end = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 8f);
        yield return HoldBefore(
            left,
            item,
            () => SocialHands.Spot(host, chest: false),
            0.2f,
            () =>
            {
                watch.Sample();
                return watch.Fed || Now >= end;
            },
            Vector3.down * 0.2f
        );
        idleNote +=
            $"(f) low but held out, {mpFrontNote}: {watch.Note()}; {feedPoseNote ?? "never in place"}. ";
        if (!watch.Fed)
            Fail("(f) food held out 0.2 m under their mouth did not feed");
        else if (watch.PlateOff > 0.1f || watch.FillMost < 0.3f)
            Fail("(f) no filling plate on their mouth: " + watch.Note());
        yield return WaitFor(() => HeldItem() != item, 2f);
    }

    /// <summary>(j): a piton at rest beside a friend, no wall in reach, keeps its own reason.</summary>
    IEnumerator IdlePiton(bool left)
    {
        var spike = FindItemComponent<ClimbingSpikeComponent>();
        if (spike == null)
        {
            SetupFailed("no climbing spike item");
            yield break;
        }
        yield return FeedGive(spike.name, left);
        if (stepOk)
            yield return FeedApart(1f);
        if (FeedOver)
            yield break;
        var host = Host();
        var item = HeldItem();
        var rig = VRRig.Instance;
        var held = item.GetComponent<ClimbingSpikeComponent>();
        float pitch = 0f;
        var pose = new FeedAimPose
        {
            Hand = () => HighRest(left),
            Aim = () => FeedAhead(left) + Vector3.up * pitch,
            Look = () => FriendFace(host),
        };
        // The blade, not the hand, is what looks for a wall: up until it meets none.
        bool clear = false;
        for (; pitch <= 6f && !clear; pitch += clear ? 0f : 1.5f)
        {
            yield return FeedHold(left, pose, new FeedWatch(host, item, left), 0.5f);
            clear =
                HeldRay(rig, left, out var from, out var dir)
                && !Physics.Raycast(
                    from,
                    dir,
                    held.climbingSpikeStartDistanceGrounded + 1f,
                    HelperFunctions.GetMask(HelperFunctions.LayerType.TerrainMap)
                );
        }
        if (!clear)
        {
            SetupFailed("(j) the piton meets terrain however it is held");
            yield break;
        }
        var watch = new FeedWatch(host, item, left);
        // The watch keeps a frame's last reason only: a CantUse just before the piton's own shows in this count.
        int squeezes = SocialHands.Instance.FeedRefusals(HandOverRefusal.Squeeze);
        yield return FeedSqueeze(left, pose, watch, 0.6f);
        squeezes = SocialHands.Instance.FeedRefusals(HandOverRefusal.Squeeze) - squeezes;
        idleNote +=
            $"(j) {item.name} at rest, {mpFrontNote}: {watch.Note()}, last reason {Affordance.LastReason}, {squeezes} hand-over refusal(s). ";
        if (
            Affordance.LastReason != DenyReason.NoWall
            || !watch.Said(DenyReason.NoWall)
            || watch.Said(DenyReason.CantUse)
            || squeezes != 0
        )
            Fail("(j) a piton at rest beside a friend must say NoWall");
    }

    /// <summary>
    /// dummy.heal (#415, #147): a bandage held out before a friend's chest heals them, also while the free hand makes a
    /// fist; pulled back mid-cast it stops, though the hand still points at them; aimed from 1.8 m the trigger heals them;
    /// at rest it does nothing; and on A's own forearm or chest it is A's, beside a friend who is hurt too. While the
    /// trigger would go to them, the plate on them names the use and is the only one (<see cref="HealSaid"/>).
    /// </summary>
    IEnumerator HealFriend()
    {
        const bool left = false;
        var c = Character.localCharacter;
        yield return Guard(HostOnOpenGround("heal"), Now + 30f, _ => { });
        FriendFaces(uphill: false);
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var host = Host();
        OnRestore(() =>
        {
            ClearInjury(c);
            ClearInjury(host);
        });
        healNote = "";
        yield return HealHeldOut(left, fist: false);
        if (!FeedOver)
            yield return HealHeldOut(left, fist: true);
        if (!FeedOver)
            yield return HealDrawnBack(left);
        if (!FeedOver)
            yield return HealAimed(left);
        if (!FeedOver)
            yield return HealAtRest(left);
        if (!FeedOver)
            yield return HealSelf(left, 1f, forearm: true, trigger: false);
        if (!FeedOver)
            yield return HealSelf(left, 0.9f, forearm: false, trigger: false);
        if (!FeedOver)
            yield return HealSelf(left, 1f, forearm: true, trigger: true);
        yield return FeedLetGo();
        yield return CarryFoodBack(left);
        yield return MpDropHeld();
        stepNote = healNote;
    }

    /// <summary>The clauses of <see cref="HealFriend"/> so far.</summary>
    string healNote;

    /// <summary>A bandage in hand, the friend hurt, A in front of them.</summary>
    IEnumerator HealReady(bool left, float apart)
    {
        if (HeldItem() == null)
            yield return FeedGive("Bandages", left);
        if (!stepOk)
            yield break;
        Injure(Host());
        yield return FeedLetGo();
        // Clear of both bodies, or a use starts on the way and runs into the clause: food's place at the hip treats A, and
        // a hand straight out at the side is in the friend's zone from 0.9 m.
        yield return FeedStand(apart - 0.04f, ClearSide(left));
    }

    /// <summary>The plate on the friend has the game's own words for the bandage on them ("heal" and their name), and nothing
    /// else speaks of the bandage or fills beside it.</summary>
    bool HealSaid(FeedWatch watch, Character host, Item item)
    {
        string want = $"{host.refs.interactible.GetItemPrompt(item)}\n{HintText.GiveHold}";
        if (watch.Text != want)
            Fail($"the plate on them must read '{want.Replace('\n', '/')}': {watch.Note()}");
        else if (watch.Beside != null)
            Fail("the plate on them must be the only one: " + watch.Note());
        return stepOk;
    }

    /// <summary>The bandage took at least a tenth off <see cref="DummyInjury"/>.</summary>
    static bool HealDone(Character ch) => Injury(ch) < DummyInjury - 0.1f;

    IEnumerator HealHeldOut(bool left, bool fist)
    {
        yield return HealReady(left, 1.4f);
        if (FeedOver)
            yield break;
        var host = Host();
        var item = HeldItem();
        bool free = !left;
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        // At A's side, clear of the bandage: nearer it would be the forearm A bandages.
        yield return MoveTrack(free, FreeSide(free), 0.3f);
        var watch = new FeedWatch(host, item, left, chest: true);
        float end = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 8f);
        float castAt = float.PositiveInfinity;
        bool closed = false;
        float fillStop = fist ? float.PositiveInfinity : 0.3f;
        IEnumerator Hold(bool goesOn) =>
            HoldBefore(
                left,
                item,
                () => watch.Spot,
                0.37f,
                () =>
                {
                    watch.Sample();
                    if (watch.Cast)
                        castAt = Mathf.Min(castAt, Now);
                    bool shut = fist && Now >= castAt + 1f && Now < castAt + 1.5f;
                    closed |= shut;
                    Script(free).Grip = shut ? 1f : 0f;
                    return watch.Fed || Now >= end || watch.FillMost >= fillStop;
                },
                look: () => watch.Spot,
                goesOn: goesOn
            );
        yield return Hold(goesOn: false);
        if (!fist && !watch.Fed && Now < end)
        {
            float pictures = Now;
            HostSideShot(host, "heal-ring");
            yield return Sampled(ShotAt("heal-ring", watch.Spot), watch.Sample);
            end += Now - pictures;
            fillStop = float.PositiveInfinity;
            yield return Hold(goesOn: true);
        }
        Script(free).Grip = 0f;
        yield return Wait(0.5f);
        healNote +=
            F(
                $"held out{(fist ? " with a fist" : "")}: {watch.Note()}, injury {Injury(host):0.00}; "
            ) + $"{feedPoseNote ?? "never in place"}, {mpFrontNote}. ";
        if (!watch.Fed || !HealDone(host))
            Fail(
                $"a bandage held out before their chest did not heal them{(fist ? " while the free hand closed" : "")}"
            );
        else if (fist && !closed)
            SetupFailed("the free hand never closed during the cast");
        else if (watch.PlateOff > 0.1f || watch.FillMost < 0.3f)
            Fail("no filling plate on their chest");
        else if (watch.Reached)
            Fail("the hand with the bandage reached for them");
        else
            HealSaid(watch, host, item);
    }

    /// <summary>A use the hold began ends once the item leaves them, wherever the hand points: the aim carries only the
    /// trigger's (<see cref="HandOver.Update"/>).</summary>
    IEnumerator HealDrawnBack(bool left)
    {
        yield return HealReady(left, 1.6f);
        if (FeedOver)
            yield break;
        var host = Host();
        var item = HeldItem();
        // The clause needs the hand to go on pointing at them: from the eye through a hand beside the item its ray passed
        // their body, and a suitcase behind them won the pick.
        void Aim() =>
            HoldTurn(
                left,
                HandLook(
                    VRRig.Instance.Origin.InverseTransformPoint(HostPart(host, BodypartType.Torso))
                        - Script(left).Position,
                    Vector3.up
                )
            );
        yield return MoveTrack(left, LowAhead(left), 0.3f);
        var watch = new FeedWatch(host, item, left, chest: true);
        float end = Now + 8f;
        float castAt = float.PositiveInfinity;
        yield return HoldBefore(
            left,
            item,
            () => watch.Spot,
            0.36f,
            () =>
            {
                Aim();
                watch.Sample();
                if (watch.Cast)
                    castAt = Mathf.Min(castAt, Now);
                return Now >= castAt + 1f || Now >= end;
            },
            look: () => watch.Spot
        );
        if (item == null || !item.isUsingSecondary)
        {
            Fail("held out before their chest, the bandage was not in use 1 s on: " + watch.Note());
            yield break;
        }
        float leftAt = float.PositiveInfinity;
        float endedAt = float.PositiveInfinity;
        float until = Now + 3.5f;
        float looked = 0f;
        int off = 0;
        yield return HoldBefore(
            left,
            item,
            () => watch.Spot,
            0.65f,
            () =>
            {
                Aim();
                watch.Sample();
                if (SocialHands.FeedGap(item, watch.Spot) > HandOver.ExitRadius)
                    leftAt = Mathf.Min(leftAt, Now);
                if (!item.isUsingSecondary)
                    endedAt = Mathf.Min(endedAt, Now);
                if (Now >= looked)
                {
                    looked = Now + 0.25f;
                    off += PickedFriend(left) == host ? 0 : 1;
                }
                return Now >= until;
            },
            look: () => watch.Spot,
            goesOn: true
        );
        string note = F(
            $"drawn back: {watch.Note()}, the use ended {endedAt - leftAt:0.00} s after the bandage left them, now {(item != null ? SocialHands.FeedGap(item, watch.Spot) : -1f):0.00} m off, plate {watch.PlateNow} fill {watch.Fill:0.00}, injury {Injury(host):0.00}, off their aim {off} time(s), {FeedPick(left)}; {mpFrontNote}. "
        );
        healNote += note;
        if (off > 0 || float.IsPositiveInfinity(leftAt))
            SetupFailed("the bandage must leave them with the hand still on them: " + note);
        else if (watch.Spent || HealDone(host) || HeldItem() != item)
            Fail("the bandage drawn back healed them");
        else if (!(endedAt - leftAt <= 0.7f))
            Fail("the use went on after the bandage was drawn back");
        else if (!watch.PlateNow || watch.Fill > 0.01f)
            Fail("the plate must stay while they are aimed at, without a bar");
        else
            HealSaid(watch, host, item);
    }

    IEnumerator HealAimed(bool left)
    {
        yield return HealReady(left, 2.05f);
        var host = Host();
        if (FeedOver || !FeedEyeAt(SocialHands.Spot(host, chest: true), 1.6f, 2.2f))
            yield break;
        var item = HeldItem();
        var watch = new FeedWatch(host, item, left, chest: true);
        var pose = new FeedAimPose
        {
            Hand = () => ChestHigh(left),
            Aim = () => HostPart(host, BodypartType.Torso),
            Look = () => watch.Spot,
        };
        yield return FeedHold(left, pose, watch, 1.5f);
        if (watch.Cast || !watch.PlateNow || watch.FillMost > 0.01f)
            Fail("a bandage aimed at them must show the plate, no bar, and wait: " + watch.Note());
        if (!stepOk || !HealSaid(watch, host, item))
            yield break;
        yield return FeedSqueeze(
            left,
            pose,
            watch,
            GameTiming.Budget(GameTiming.FeedSeconds(item), 1f),
            () => watch.Fed
        );
        healNote += F(
            $"aimed: {watch.Note()}, injury {Injury(host):0.00}; {FeedPick(left)}; {mpFrontNote}. "
        );
        if (!watch.Fed || !HealDone(host))
            Fail("the trigger aimed at them did not heal them");
        else if (watch.FillMost < 0.3f)
            Fail("no filling plate on their chest");
        else
            HealSaid(watch, host, item);
    }

    IEnumerator HealAtRest(bool left)
    {
        yield return HealReady(left, 1f);
        if (FeedOver)
            yield break;
        var host = Host();
        var item = HeldItem();
        var watch = new FeedWatch(host, item, left, chest: true);
        yield return FeedHold(
            left,
            new FeedAimPose
            {
                Hand = () => LowAhead(left),
                Aim = () => FeedAhead(left),
                Look = () => FriendFace(host),
            },
            watch,
            3.5f
        );
        healNote += $"at rest: {watch.Note()}, {mpFrontNote}. ";
        if (watch.Cast || watch.Spent || HealDone(host))
            Fail("a bandage at rest was used on them");
        else if (watch.OwnUse)
            Fail("a bandage at rest was used on A");
    }

    /// <summary>A bandage on A's own body, held so that without the own-body rule it would be held out to the friend: in the
    /// zone at their chest, with their chest in the middle of the look. A is healed and they are not.</summary>
    IEnumerator HealSelf(bool left, float apart, bool forearm, bool trigger)
    {
        yield return HealReady(left, apart);
        if (FeedOver)
            yield break;
        var c = Character.localCharacter;
        var host = Host();
        var item = HeldItem();
        bool free = !left;
        // The fog's Cold (FogSphere, 0.0105/s) and Hunger from the steps before, on top of the Injury, passed A out in A's own
        // cast: each clause starts at the Injury alone.
        SandboxActions.ClearAll(c);
        Injure(c);
        float theirs = Injury(host);
        string what = $"on A's own {(forearm ? "forearm" : "chest")}{(trigger ? ", trigger" : "")}";
        var watch = new FeedWatch(host, item, left, chest: true);
        LookAtPoint(watch.Spot, exact: true);
        HeadFrame(out var head, out var forward, out _);
        // On the front of A's chest (0.22 m round its axis), which puts the bandage in the friend's zone too.
        // No lower: with the look 45 degrees down it is at A's belt, which keeps the item (#147).
        var goal = FeedHand(left, 0.05f, 0.38f, 0.14f);
        if (forearm)
        {
            // Its forearm lies 0.05 to 0.3 m behind the grip (BodyZones.ForearmStart, ForearmEnd).
            var arm = head + forward * 0.5f + Vector3.down * 0.35f;
            yield return Sampled(MoveTrack(free, arm, 0.4f), watch.Sample);
            HoldTurn(free, HandLook(forward, Vector3.up));
            goal = arm - forward * 0.17f;
        }
        yield return Sampled(MoveTrack(left, goal, 0.6f), watch.Sample);
        float placed = Now;
        float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 3f);
        float gap = -1f;
        float angle = 0f;
        bool atBody = false;
        bool handAtBody = false;
        // Resting at A's own slot starts no use, on purpose (#147): the hand must be clear of one.
        int slot = -1;
        while (Now < end && !HealDone(c) && !watch.Spent && item != null && HeldItem() == item)
        {
            // Not on the bandage: their chest is then 38 degrees off the look, and nothing would be offered to them.
            LookAtPoint(watch.Spot, exact: true);
            watch.Sample();
            // The look has turned, and the press's own 0.6 s are not over.
            if (gap < 0f && Now >= placed + 0.4f)
            {
                var eye = VRRig.Instance.Head;
                gap = SocialHands.FeedGap(item, watch.Spot);
                angle = Vector3.Angle(eye.forward, watch.Spot - eye.position);
                atBody = Interact.Physical.HeldGestures.AtBody;
                handAtBody = Interact.Physical.HeldGestures.HandAtBody;
                slot = Inventory.BodyInventory.Instance.HeldSlot(c, left);
            }
            if (trigger && Now >= placed + 0.45f)
                Script(left).Trigger = 1f;
            yield return null;
        }
        Script(left).Trigger = 0f;
        yield return Wait(0.5f);
        watch.Sample();
        string note = F(
            $"{what}: {watch.Note()}, {gap:0.00} m from their chest, which is {angle:0} deg off the look, at the body {atBody}, the hand too {handAtBody}, at A's slot {slot}, the look {VRRig.Instance.Head.eulerAngles.x:0} deg down, A's injury {Injury(c):0.00}, A's statuses {c.refs.afflictions.statusSum:0.00} (Cold {c.refs.afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Cold):0.00}, in fog {c.data.isInFog}), theirs {Injury(host):0.00}; {mpFrontNote}. "
        );
        healNote += note;
        yield return FeedLetGo();
        yield return MoveTrack(free, FreeSide(free), 0.3f);
        if (watch.Cast || Injury(host) < theirs - 0.01f)
            Fail("the bandage went to the friend: " + what);
        else if (gap < 0f || gap > HandOver.Radius || angle > HandOver.OfferLook)
            SetupFailed("the friend would not have been offered it anyway: " + note);
        else if (c.data.passedOut || c.data.fullyPassedOut)
            SetupFailed("A passed out during the cast: " + note);
        else if (!HealDone(c))
            Fail("A was not healed: " + what);
    }

    /// <summary>
    /// dummy.feed-lying (#415): a friend fully passed out on the ground. The mouth spot and its plate lie on the drawn mouth.
    /// From 1.5 m the aim alone shows no plate; the trigger feeds them, and a fist of the free hand meanwhile starts no carry; food held down to them,
    /// with the look on it, feeds them by itself.
    /// </summary>
    IEnumerator FeedLying()
    {
        const bool left = false;
        yield return FreeHands();
        if (!stepOk)
            yield break;
        var host = Host();
        Vector3 Mouth() => SocialHands.Spot(host, chest: false);
        string note = "";

        yield return FeedGive(MpFeedFood, left);
        if (stepOk)
            yield return LyingReady(host);
        if (FeedOver)
            yield break;
        // How far off on the level the eye is that far from the mouth: up a slope a lying head is only 0.6 m under it.
        float Level(float eyeOff, float mostUnder = float.PositiveInfinity)
        {
            float under = Mathf.Min(VRRig.Instance.Head.position.y - Mouth().y, mostUnder);
            return Mathf.Sqrt(Mathf.Max(eyeOff * eyeOff - under * under, 0.16f));
        }
        yield return FeedOverHead(host, () => Level(1.5f));
        if (FeedOver || !FeedEyeAt(Mouth(), 1.2f, 1.8f))
            yield break;
        if (MouthSpotFault(host) is { } fault)
        {
            Fail("lying: " + fault);
            yield break;
        }
        var item = HeldItem();
        bool free = !left;
        yield return MoveTrack(free, FreeSide(free), 0.3f);
        var pose = new FeedAimPose
        {
            Hand = () => ChestHigh(left),
            Aim = () => FriendFace(host),
            Look = Mouth,
        };
        var watch = new FeedWatch(host, item, left);
        yield return FeedHold(left, pose, watch, 1.5f);
        if (watch.Cast || watch.Plate)
        {
            Fail(
                $"food only pointed at the lying friend must show nothing and wait: {watch.Note()}; {FeedPick(left)}; {mpFrontNote}"
            );
            yield break;
        }
        int carries = SocialHands.CarryStarts;
        float castAt = float.PositiveInfinity;
        bool closed = false;
        bool Fed()
        {
            if (watch.Cast)
                castAt = Mathf.Min(castAt, Now);
            closed |= Now >= castAt + 0.2f;
            Script(free).Grip = closed ? 1f : 0f;
            return watch.Fed;
        }
        float budget = GameTiming.Budget(GameTiming.FeedSeconds(item), 1f);
        float fedBy = Now + budget;
        Affordance.ResetGate();
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        yield return FeedHold(left, pose, watch, budget, () => Fed() || watch.FillMost >= 0.3f);
        float pictures = Now;
        HostSideShot(host, "feed-lying-ring");
        yield return Sampled(
            ShotAt("feed-lying-ring", Mouth()),
            () =>
            {
                watch.Sample();
                Fed();
            }
        );
        fedBy += Now - pictures;
        yield return FeedHold(left, pose, watch, Mathf.Max(fedBy - Now, 0.1f), Fed);
        Script(left).Trigger = 0f;
        yield return FeedHold(left, pose, watch, 0.4f);
        // The fist stays closed past the feed: nothing of it may fire late either.
        yield return Wait(0.5f);
        Script(free).Grip = 0f;
        yield return Wait(0.3f);
        note += $"aimed: {watch.Note()}; {mpFrontNote}. ";
        if (!LyingFed(watch, "aimed at the lying friend, the trigger", note))
            yield break;
        if (watch.PlateOff > 0.1f || watch.FillMost < 0.3f)
        {
            Fail("the trigger must bring a filling plate on the lying friend's mouth: " + note);
            yield break;
        }
        if (!closed || SocialHands.CarryStarts != carries || host.data.carrier != null)
        {
            Fail($"a fist during the feed must start no carry (closed {closed}): {note}");
            yield break;
        }

        yield return WaitFor(() => HeldItem() != item, 2f);
        yield return FeedGive(MpFeedFood, left);
        if (stepOk)
            yield return LyingReady(host);
        if (FeedOver)
            yield break;
        // Down a slope a lying mouth is up to 1.45 m under a standing eye, out of an arm's reach: A then stoops over them, as a
        // player does. The level distance is for that eye.
        const float Over = 0.2f;
        // Nearer, the food is as near A's own mouth as theirs, and nobody's.
        yield return FeedOverHead(host, () => Level(1.2f, RealScale.World(StoopReach) + Over));
        if (FeedOver)
            yield break;
        item = HeldItem();
        var held = new FeedWatch(host, item, left);
        float offeredAt = float.PositiveInfinity,
            castStart = float.PositiveInfinity;
        void Watch()
        {
            held.Sample();
            if (held.PlateNow)
                offeredAt = Mathf.Min(offeredAt, Now);
            if (held.Cast)
                castStart = Mathf.Min(castStart, Now);
        }
        // Watched from the way there on: low ahead of A the food is already held out to someone on the ground, and the
        // 0.5 s hold can run out while HoldBefore still waits for the hand to settle.
        yield return Sampled(StoopOver(Mouth() + Vector3.up * Over, 0.5f), Watch);
        yield return Sampled(MoveTrack(left, LowAhead(left), 0.3f), Watch);
        float end = Now + GameTiming.Budget(GameTiming.FeedSeconds(item), 8f);
        yield return Sampled(
            HoldBefore(left, item, Mouth, 0.3f, () => held.Fed || Now >= end, look: Mouth),
            Watch
        );
        note += F(
            $"held down, stooped {headDrop:0.00} m: plate {castStart - offeredAt:0.00} s before the use, {held.Note()}; {feedPoseNote ?? "never in place"}; {mpFrontNote}."
        );
        if (!LyingFed(held, "food held down to the lying friend", note))
            yield break;
        // No trigger here: a plate before the cast is the offer's.
        if (!(offeredAt < castStart) || held.PlateOff > 0.1f)
        {
            Fail("food held down to the lying friend must show the plate before the use: " + note);
            yield break;
        }
        yield return WaitFor(() => HeldItem() != item, 2f);
        yield return StandUp(left);
        yield return FeedLetGo();
        yield return MpRest();
        stepNote = note;
    }

    bool LyingFed(FeedWatch watch, string what, string note)
    {
        if (!watch.Fed)
            Fail($"{what} did not feed them: {note}");
        else if (!watch.Down)
            SetupFailed("the friend had come round before the feed: " + note);
        return stepOk;
    }

    /// <summary>The friend fully passed out and staying so: with full Hunger alone the first feed would bring the statuses
    /// under 1, and the game wakes the body (Character.cs:577-583). They sum to 2 at most.</summary>
    IEnumerator LyingReady(Character host)
    {
        if (!host.data.passedOut)
            yield return Ask(MpRequest.PassOut);
        if (!stepOk)
            yield break;
        var statuses = host.refs.afflictions;
        statuses.AddStatus(CharacterAfflictions.STATUSTYPE.Injury, 1f);
        // A downed body has 60 s.
        host.data.deathTimer = 0f;
        yield return WaitFor(() => host.data.fullyPassedOut && statuses.statusSum >= 1.5f, 8f);
        if (!host.data.fullyPassedOut || host.data.dead || statuses.statusSum < 1.5f)
            SetupFailed(
                F(
                    $"the friend is not out for good: fully passed out {host.data.fullyPassedOut}, dead {host.data.dead}, statuses {statuses.statusSum:0.00}"
                )
            );
    }

    /// <summary>A beyond the lying friend's head, where no limb is in the way, the eye <paramref name="level"/> m from
    /// their mouth on the level, facing it.</summary>
    IEnumerator FeedOverHead(Character host, Func<float> level)
    {
        yield return FeedLetGo();
        yield return CarryFoodBack(LocalHold.ItemInLeftHand);
        Vector3 Mouth() => SocialHands.Spot(host, chest: false);
        Vector3 Beyond() =>
            Mouth() + Flat(HostPart(host, BodypartType.Head) - host.Center) * level();
        yield return MpWalkAround(Beyond, 0.15f, 5f, 2);
        yield return StepsTo(Mouth, Mouth, level, -0.1f, 0.1f);
        if (stepsLanded)
            mpFrontNote = F($"A {level() + stepsOff:0.00} m level from the lying friend's mouth");
        else
            SetupFailed(F($"could not stand over the lying friend's head: {stepsOff:0.00} m off"));
    }
}
