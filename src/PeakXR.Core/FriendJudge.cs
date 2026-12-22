using System;
using System.Globalization;

namespace PeakXR.Core;

/// <summary>
/// What the friend's own body showed over one step: the state tools/mp-check.sh reads from B's observer, read here from
/// the self-test's dummy friend instead.
/// </summary>
public readonly record struct FriendObservation
{
    /// <summary>A feed cast on the friend started: <c>SendFeedDataRPC</c> named it (sent at the cast's start,
    /// Item.cs:986), also when the cast was cancelled before it fed. The no-feed steps fail on this, as mp-check.sh
    /// does.</summary>
    public bool FeedStarted { get; init; }

    /// <summary>The feed finished on the friend: its own <c>GetFedItemRPC</c> ran (Character.cs:1680-1683).</summary>
    public bool FedReached { get; init; }

    /// <summary>The friend's last consumed item changed over the step.</summary>
    public bool Consumed { get; init; }

    public float HungerBefore { get; init; }
    public float HungerAfter { get; init; }

    /// <summary>The Injury a heal had to take off.</summary>
    public float InjuryBefore { get; init; }

    /// <summary>The friend's lowest Injury over the step: dummy.heal injures them again between its heals.</summary>
    public float InjuryAfter { get; init; }

    /// <summary>The feeder's hand was empty after the feed (the consumed food left A's slot).</summary>
    public bool FeederHandEmpty { get; init; }

    /// <summary>The friend's Web status at the end of the step; null when it was not read, which fails the steps that
    /// judge it (as a missing localWeb does in mp-check.sh).</summary>
    public float? Web { get; init; }

    /// <summary>Seconds since a friend last grabbed this one; null when it was not read, which fails the catch steps
    /// (0 would read as a grab just now).</summary>
    public float? SinceGrab { get; init; }

    /// <summary>A friend grabbed this one during the step (its <c>sinceGrabFriend</c> went back down, CharacterGrabbing.cs:275):
    /// the catch of a step that holds on long after it, which <see cref="SinceGrab"/> read at the end misses.</summary>
    public bool GrabbedInStep { get; init; }

    public bool Dead { get; init; }
    public bool Fell { get; init; }
    public bool PalJumped { get; init; }

    /// <summary>Seconds between the lift and the put-down.</summary>
    public float CarriedSeconds { get; init; }

    public bool WokeWhileCarried { get; init; }

    /// <summary>The friend still wears a pack at the end of the step.</summary>
    public bool WearsPack { get; init; }
}

/// <summary>
/// The friend-side verdict of a two-client step, the same clauses tools/mp-check.sh judges on B, so a step run on the
/// self-test's dummy friend is judged as it would be on a real second client.
/// </summary>
public static class FriendJudge
{
    /// <summary>A Web status at or below this counts as freed; a webbed friend reads well above it (mp-check.sh:545).</summary>
    public const float FreedWeb = 0.05f;

    /// <summary>A grab within this many seconds is this step's catch, not an earlier one (mp-check.sh:547).</summary>
    public const float GrabRecent = 5f;

    /// <summary>A carry this long means the friend was really carried, not lifted and dropped at once (mp-check.sh:660).</summary>
    public const float CarryMin = 1.5f;

    /// <summary>The verdict for <paramref name="mpId"/> (the two-client id, <see cref="MpSteps.MpId"/>), or null when the
    /// step has no friend-side clause. <paramref name="note"/> says why.</summary>
    public static bool? Judge(string mpId, FriendObservation o, out string note)
    {
        switch (mpId)
        {
            // mp-check.sh:493-502; the hand: Item.cs:1110-1118.
            case "feed"
            or "feed-held-ahead"
            or "feed-bag-aside"
            or "look-feed"
            or "feed-aim"
            or "feed-idle"
            or "feed-lying":
                return Feed(o, out note);
            // dummy.heal only (MpSteps.DummyOnly).
            case "heal":
                return Heal(o, out note);
            // mp-check.sh:506-520.
            case "feed-fetch-front" or "feed-side" or "feed-refuse" or "feed-aim-miss":
                return Verdict(
                    !o.FeedStarted,
                    o.FeedStarted
                        ? "a feed cast started on the friend"
                        : "no feed reached the friend",
                    out note
                );
            // mp-check.sh:526-534.
            case "feed-dagger-dwell":
                return Verdict(
                    !o.FeedStarted && !o.Dead,
                    o.FeedStarted ? "a feed cast started on the friend"
                        : o.Dead ? "the friend died"
                        : "no feed reached the friend and it stayed alive",
                    out note
                );
            // mp-check.sh:429-431 and :540-542. The dummy cannot fall from its own slide or landing: both call Fall
            // only for a local body (CharacterClimbing.cs:514, CharacterMovement.cs:836), so only falls A causes count.
            case "vr.321b-mp-drop-on-friend" or "reach-deny":
                return Verdict(
                    !o.Fell,
                    o.Fell ? "the friend fell" : "the friend did not fall",
                    out note
                );
            // mp-check.sh:543-549, :560-564.
            case "reach" or "vr.424-reach-out-far":
                if (o.Web is not { } web || o.SinceGrab is not { } since)
                    return Verdict(false, "no Web or grab state read on the friend", out note);
                return Verdict(
                    web <= FreedWeb && since <= GrabRecent,
                    Invariant($"the friend's Web {web:0.00}, last grabbed {since:0.00} s before"),
                    out note
                );
            // mp-check.sh:550-554.
            case "vr.586-cannibal-hold":
                return Verdict(
                    !o.Dead,
                    o.Dead ? "the friend died" : "the friend was not eaten",
                    out note
                );
            // mp-check.sh:555-559.
            case "vr.421-reach-out-cone"
            or "vr.422-reach-out-idle"
            or "vr.423-reach-out-hands-full"
            or "vr.425-reach-out-grace-fist":
                if (o.Web is not { } webbed)
                    return Verdict(false, "no Web state read on the friend", out note);
                return Verdict(
                    webbed > FreedWeb,
                    Invariant($"the friend's Web {webbed:0.00}"),
                    out note
                );
            // mp-check.sh:565-568.
            // dummy.vr.451 only (MpSteps.DummyOnly): its held phase keeps the grip 3 s after the catch, so the
            // friend's last grab is past GrabRecent at the step's end however well it caught.
            case "vr.451-reach-out-real-arm"
            or "vr.451b-pull-up-button"
            or "vr.451c-pull-up-right"
            or "vr.451d-pull-up-left":
                return Verdict(
                    o.GrabbedInStep,
                    o.GrabbedInStep
                        ? Invariant(
                            $"the friend was grabbed during the step (last {o.SinceGrab ?? -1f:0.00} s before its end)"
                        )
                        : "the friend was never grabbed during the step",
                    out note
                );
            // The friend is the helper there.
            case "vr.451e-pulled-up" or "vr.451f-pulled-up-still":
                return Verdict(
                    !o.Dead && !o.Fell,
                    o.Dead || o.Fell
                        ? "the friend fell as they pulled"
                        : "the friend kept their feet",
                    out note
                );
            case "vr.420-reach-out-ledge":
                if (o.SinceGrab is not { } grabbed)
                    return Verdict(false, "no grab state read on the friend", out note);
                return Verdict(
                    grabbed <= GrabRecent,
                    Invariant($"the friend was last grabbed {grabbed:0.00} s before"),
                    out note
                );
            // mp-check.sh:646-650.
            case "kick-mode":
                return Verdict(
                    o.Fell,
                    o.Fell ? "the friend fell" : "the friend never fell",
                    out note
                );
            // mp-check.sh:651-664.
            case "carry":
                return Verdict(
                    o.CarriedSeconds >= CarryMin && !o.WokeWhileCarried,
                    o.WokeWhileCarried
                        ? "the friend woke while carried"
                        : Invariant($"the friend was carried {o.CarriedSeconds:0.00} s"),
                    out note
                );
            // mp-check.sh:569-580, the pack still worn only: whether an item went in (RPCAddItemToCharacterBackpack on
            // B) is read on a real B alone.
            case "pack":
                return Verdict(
                    o.WearsPack,
                    o.WearsPack
                        ? "the friend still wears its pack"
                        : "the friend lost its pack to the grip",
                    out note
                );
            // mp-check.sh:667-669, the lift only: on the dummy the lift drops A's pack, which is also the dummy's
            // (RPCA_StartCarry), so whether the friend still wears it is judged on a real B alone.
            case "carry-pack":
                return Verdict(
                    o.CarriedSeconds > 0f && !o.WokeWhileCarried,
                    o.WokeWhileCarried ? "the friend woke while carried"
                        : o.CarriedSeconds > 0f
                            ? Invariant($"the friend was lifted, carried {o.CarriedSeconds:0.00} s")
                        : "the friend was never lifted",
                    out note
                );
            // mp-check.sh:665-671.
            case "pal-jump":
                return Verdict(
                    o.PalJumped,
                    o.PalJumped ? "the friend was pal-jumped" : "the friend was never pal-jumped",
                    out note
                );
            default:
                note = null;
                return null;
        }
    }

    static bool Feed(FriendObservation o, out string note)
    {
        // mp-check.sh:493-497 needs both RPCs.
        if (!o.FeedStarted)
            return Verdict(false, "no feed reached the friend", out note);
        if (!o.FedReached)
            return Verdict(
                false,
                "the feed cast started but never finished on the friend",
                out note
            );
        if (!o.Consumed && o.HungerAfter >= o.HungerBefore)
            return Verdict(
                false,
                Invariant(
                    $"the friend's hunger did not fall ({o.HungerBefore:0.00} -> {o.HungerAfter:0.00}) and nothing was consumed"
                ),
                out note
            );
        // Consume empties the feeder's slot (Item.cs:1110-1118); a multi-use food spends a use and stays
        // (Action_ReduceUses.cs:13-15).
        if (o.Consumed && !o.FeederHandEmpty)
            return Verdict(
                false,
                "the fed food stayed in A's hand after the friend consumed it",
                out note
            );
        return Verdict(
            true,
            o.Consumed
                ? "the friend consumed the food and A's hand emptied"
                : Invariant(
                    $"the food was not consumed (hunger {o.HungerBefore:0.00} -> {o.HungerAfter:0.00}), so A's hand was not required to empty"
                ),
            out note
        );
    }

    static bool Heal(FriendObservation o, out string note)
    {
        if (!o.FeedStarted)
            return Verdict(false, "no healing item was used on the friend", out note);
        if (!o.FedReached)
            return Verdict(false, "the cast started but never finished on the friend", out note);
        bool healed = o.Consumed || o.InjuryAfter < o.InjuryBefore;
        return Verdict(
            healed,
            Invariant(
                $"the friend's injury {(o.InjuryAfter < o.InjuryBefore ? "fell" : "did not fall")} ({o.InjuryBefore:0.00} -> {o.InjuryAfter:0.00}), item consumed {o.Consumed}"
            ),
            out note
        );
    }

    static bool Verdict(bool ok, string why, out string note)
    {
        note = why;
        return ok;
    }

    static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
