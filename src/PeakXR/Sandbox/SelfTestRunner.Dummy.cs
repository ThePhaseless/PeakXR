using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The friend dummy's block (<see cref="DummyFriend"/>): the two-client friend steps run against a second body in this
/// process, after every step that assumes a solo player.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The dummy block: god mode off, scripted hands on, the steps, then the hands, the dummy and the body put
    /// back whether the steps passed, failed or timed out.</summary>
    IEnumerator DummySteps()
    {
        if (
            SelfTestFeature.Hold
            || (filter != null && (filter.Complete || !filter.MayMatchUnder(MpSteps.DummyPrefix)))
        )
            yield break;
        var c = Character.localCharacter;
        if (!VRSession.Active || c == null)
        {
            // Nothing set up, so nothing to tear down: the steps record why (a flat launch the filter names, VR not
            // active, no character; VRStepRuns).
            yield return VRStep("dummy.spawn", 40f, DummySpawnCheck());
            yield return DummyFriendSteps();
            yield break;
        }
        SandboxActions.SetGodMode(false);
        EmptyHotbar(c);
        SnapshotItems();
        BeginHands();
        yield return VRStep("dummy.spawn", 40f, DummySpawnCheck());
        yield return DummyFriendSteps();
        // The ScriptedHandsStep teardown (SelfTestRunner.Hands.cs).
        yield return Guard(
            HandsRelease(),
            Now + 5f,
            e =>
                Plugin.Log.LogWarning(
                    $"[selftest] dummy teardown: {(e == null ? "timeout" : e.Message)}"
                )
        );
        EndHands();
        ClosePause();
        yield return Guard(DropHeld(), Now + 4f, _ => { });
        yield return Wait(0.3f);
        Safe("dummy.items", Despawn);
        Safe("dummy.sweep", SweepNewItems);
        Recover();
        Safe("dummy.despawn", DummyFriend.Despawn);
        Safe("dummy.restore", RestoreSocial);
        yield return Wait(0.5f);
    }

    /// <summary>A live dummy, spawning one 2 m ahead of the player when there is none. A dead one is despawned and
    /// replaced, never revived: the revive RPC writes reconnect data under the player's user id
    /// (Character.cs:1842-1864).</summary>
    static bool EnsureDummy(out string why)
    {
        why = null;
        var body = DummyFriend.Body;
        if (body != null && body.data.dead)
            DummyFriend.Despawn();
        if (DummyFriend.Active)
            return true;
        var c = Character.localCharacter;
        if (c == null)
        {
            why = "no local character";
            return false;
        }
        var forward = c.data.lookDirection_Flat;
        forward = forward.sqrMagnitude > 0.01f ? forward.normalized : Vector3.forward;
        if (
            !Physics.Raycast(
                c.Center + forward * 2f + Vector3.up,
                Vector3.down,
                out var hit,
                4f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            why = "no ground 2 m ahead";
            return false;
        }
        var at = hit.point + Vector3.up * 0.5f;
        var toA = c.Center - at;
        return DummyFriend.Spawn(at, Mathf.Atan2(toA.x, toA.z) * Mathf.Rad2Deg, out why);
    }

    /// <summary>dummy.spawn: the dummy stands as a friend (not local, owned, not a bot, the runner's host) while the
    /// player keeps its identity (local character, registration, global data), and its despawn leaves no trace.</summary>
    IEnumerator DummySpawnCheck()
    {
        var a = Character.localCharacter;
        if (a == null)
        {
            Fail("no character");
            yield break;
        }
        int count = Character.AllCharacters.Count;
        int actor = PhotonNetwork.LocalPlayer.ActorNumber;
        a.TryGetGlobalPlayerData(out var global);
        int exceptions = report.VanillaExceptions;
        if (!EnsureDummy(out var why))
        {
            Fail("the dummy did not spawn: " + why);
            yield break;
        }
        var d = DummyFriend.Body;
        var problems = new List<string>();
        void Identity(string when)
        {
            if (Character.localCharacter != a || !a.gameObject.activeInHierarchy)
                problems.Add(when + ": the player is no longer the active local character");
            if (!PlayerHandler.TryGetCharacter(actor, out var registered) || registered != a)
                problems.Add(when + ": PlayerHandler no longer returns the player");
        }

        Identity("spawned");
        if (!Character.AllCharacters.Contains(d))
            problems.Add("the dummy is not in AllCharacters");
        if (d.IsLocal || !d.photonView.IsMine || d.isBot)
            problems.Add($"dummy local {d.IsLocal}, mine {d.photonView.IsMine}, bot {d.isBot}");
        if (Host() != d)
            problems.Add("Host() is not the dummy");
        // It shares A's actor: a pose meant for A must not drive its arms.
        if (AvatarPoseDriver.Of(d) is { HasFreshPose: true })
            problems.Add("the dummy has a fresh pose");

        yield return WaitFor(() => d == null || (d.data.isGrounded && !d.data.passedOut), 3f);
        if (d == null)
        {
            Fail("the dummy vanished: " + string.Join("; ", problems));
            yield break;
        }
        if (!d.data.isGrounded || d.data.passedOut)
            problems.Add($"dummy grounded {d.data.isGrounded}, passed out {d.data.passedOut}");
        if (d.input.movementInput != Vector2.zero)
            problems.Add($"the dummy reads input {d.input.movementInput}");
        if (!RigDriver.ViewOnBody)
            problems.Add("the view left the player's body");
        // The dummy's Start methods (IsMine branches) and any pose through the shared actor have run by now.
        yield return Wait(1f);
        Identity("idle");
        if (AvatarPoseDriver.Of(d) is { HasFreshPose: true })
            problems.Add("idle: the dummy has a fresh pose");
        yield return ShotNow("dummy");

        DummyFriend.Despawn();
        if (Character.AllCharacters.Contains(d) || Host() != null)
            problems.Add("the dummy is still listed after the despawn");
        // Unity destroys at the end of the frame; one more frame for Character.OnDestroy and CharacterData.OnDestroy.
        yield return WaitFor(() => d == null, 1f);
        yield return null;
        if (d != null)
            problems.Add("the dummy was not destroyed");
        else if (DummyFriend.Leaving != null)
            problems.Add("the CharacterData guard did not run");
        Identity("despawned");
        if (Character.AllCharacters.Count != count)
            problems.Add($"AllCharacters {Character.AllCharacters.Count}, was {count}");
        if (!a.TryGetGlobalPlayerData(out var after) || after != global)
            problems.Add("the player's global data is gone");
        int thrown = report.VanillaExceptions - exceptions;
        if (thrown > 0)
            problems.Add($"{thrown} vanilla exceptions");

        if (problems.Count > 0)
            Fail(string.Join("; ", problems));
        else
            Note(
                "spawned as a friend, player kept; despawn: out of the list at once, destroyed, guard ran, registry intact, no new vanilla exceptions"
            );
    }

    /// <summary>The two-client friend steps on the dummy, with MpScript's and MpSocialSteps' budgets and the calls
    /// between them (SelfTestRunner.MpTest.cs:209, 219-223, 5304-5353).</summary>
    IEnumerator DummyFriendSteps()
    {
        yield return DummyStep("dummy.walk-to-host", 60f, () => WalkTo(HostCenter, 1.5f, true));
        yield return DummyStep("dummy.vr.321b-mp-drop-on-friend", 120f, MpDropOnFriendFoot);
        yield return DummyStep("dummy.feed", 180f, Feed);
        yield return DummyStep("dummy.feed-fetch-front", 90f, FeedFetchFront);
        yield return DummyStep("dummy.feed-held-ahead", 120f, FeedHeldAhead);
        yield return DummyStep("dummy.look-feed", 180f, LookFeed);
        yield return DummyStep("dummy.feed-bag-aside", 180f, FeedBagAside);
        yield return DummyStep("dummy.feed-side", 120f, FeedFromSide);
        yield return DummyStep("dummy.feed-refuse", 150f, FeedRefuse);
        yield return DummyStep("dummy.feed-aim", 180f, FeedAim);
        yield return DummyStep("dummy.feed-aim-miss", 180f, () => FeedAimMiss(worn: false));
        yield return DummyStep("dummy.feed-idle", 240f, () => OnFlatGround("feed-idle", FeedIdle));
        yield return DummyStep("dummy.heal", 240f, HealFriend);
        yield return DummyStep("dummy.reach-deny", 40f, ReachDeny);
        yield return DummyStep("dummy.reach-look", 75f, MpReachLook);
        yield return DummyStep("dummy.reach", 50f, MpReach);
        yield return DummyStep("dummy.vr.586-cannibal-hold", 60f, CannibalHoldStep);
        yield return DummyStep("dummy.vr.421-reach-out-cone", 75f, MpReachOutCone);
        yield return DummyStep("dummy.vr.422-reach-out-idle", 120f, MpReachOutIdle);
        yield return DummyStep("dummy.vr.423-reach-out-hands-full", 160f, MpReachOutHandsFull);
        yield return DummyStep("dummy.vr.425-reach-out-grace-fist", 60f, MpReachOutGraceFist);
        yield return DummyStep("dummy.vr.424-reach-out-far", 150f, MpReachOutFar);
        yield return HostWake();
        yield return DummyStep("dummy.kick-mode", 85f, KickModeAsHost);
        // Off the lip of the look-down's step before carry: left there A carried from the foot of the face (combined run).
        yield return WarpHome();
        yield return DummyStep("dummy.carry", 90f, () => OnFlatGround("carry", MpCarry));
        yield return DummyStep("dummy.feed-lying", 180f, FeedLying);
        yield return HostWake();
        yield return DummyStep("dummy.feed-dagger-dwell", 120f, FeedDaggerDwell);
        yield return HostWake();
        yield return DummyStep("dummy.pal-jump", 90f, PalJump);
        // A timed-out step is dropped without its finally: put the head back from the crouch dip.
        if (VRSession.Active && VRInput.TestOverride != null)
            VRInput.TestOverride = applyHands;
        yield return DummyStep("dummy.vr.420-reach-out-ledge", 120f, MpReachOutLedge);
        // Outside the step, so a timeout or SKIP still brings A back from the lip.
        yield return WarpHome();
        yield return HostWake();
        // vr.420's lip again with the left hand, posed as a player's arm: hanging, then held out (#451).
        yield return DummyStep(
            "dummy.vr.451-reach-out-real-arm",
            150f,
            () => MpReachOutLedge(RealArmReach)
        );
        yield return WarpHome();
        yield return HostWake();
        // On a real rock wall, up onto the ledge: the game's own button first, then an open palm of each hand, then A pulled
        // up by the friend (#451).
        yield return DummyStep("dummy.vr.451b-pull-up-button", 90f, () => MpPullUp(null));
        yield return WarpHome();
        yield return DummyStep("dummy.vr.451c-pull-up-right", 90f, () => MpPullUp(false));
        yield return WarpHome();
        yield return DummyStep("dummy.vr.451d-pull-up-left", 90f, () => MpPullUp(true));
        yield return WarpHome();
        yield return DummyStep("dummy.vr.451e-pulled-up", 90f, () => MpPulledUp(false));
        yield return WarpHome();
        yield return DummyStep("dummy.vr.451f-pulled-up-still", 90f, () => MpPulledUp(true));
        yield return WarpHome();
        yield return HostWake();
        // WarpHome moves only A: the pulled-up friend still stood on the shelf, up to 120 m off, and A walked there and ended
        // under the rock for every step below (both long runs of 2026-12-27).
        if (DummyFriend.Active)
        {
            yield return HostOntoA(optional: true);
            yield return WaitFor(() => Host() == null || !Host().warping, 3f);
        }
        // Last: A wears the dummy's pack for it (they share a Player). A grip on the middle of the pack as drawn opens it
        // (#411), then a lift drops that pack at the body.
        yield return DummyStep("dummy.pack", MpPackBudget, MpPack);
        // The feeds from the side and the refused ones again with a pack on the dummy's back (#411): its pick wraps the
        // pack, and no two-client feed step runs with one worn.
        yield return DummyStep(
            "dummy.feed-side.worn-pack",
            120f,
            () => WithFriendPack(FeedFromSide)
        );
        yield return DummyStep(
            "dummy.feed-refuse.worn-pack",
            150f,
            () => WithFriendPack(FeedRefuse)
        );
        yield return DummyStep(
            "dummy.feed-aim-miss.worn-pack",
            180f,
            () => WithFriendPack(() => FeedAimMiss(worn: true))
        );
        yield return DummyStep("dummy.carry-pack", 90f, MpCarryPack);
        yield return HostWake();
    }

    /// <summary><paramref name="body"/> on the flattest ground near, not only open: a long run drifts down the beach, where
    /// food at rest hangs outside the zone of a friend uphill, and A slides off its stand beside a lying one.</summary>
    IEnumerator OnFlatGround(string id, Func<IEnumerator> body)
    {
        yield return Guard(HostOnOpenGround(id, flattest: true), Now + 30f, _ => { });
        yield return body();
    }

    /// <summary><paramref name="body"/> with the friend wearing a pack (<see cref="FriendWearsPack"/>), taken off
    /// after the step.</summary>
    IEnumerator WithFriendPack(Func<IEnumerator> body)
    {
        yield return FriendWearsPack();
        if (!stepOk || stepSkip != null)
            yield break;
        yield return body();
    }

    /// <summary>A two-client step on the dummy: the same body and checkpoint walk as on B (<see cref="MpStep"/>), with
    /// the friend's own side judged as mp-check judges B's (<see cref="Judged"/>). A dummy that cannot spawn FAILs the
    /// step: that is a harness red, not a step that does not apply.</summary>
    IEnumerator DummyStep(string id, float timeout, Func<IEnumerator> body)
    {
        if (!VRStepRuns(id))
            yield break;
        // Before MpStep, which reads MpReady (a live dummy) to settle A, trace a feed and stage the host.
        if (!EnsureDummy(out var why))
        {
            yield return Run(id, timeout, NoDummy(why));
            yield break;
        }
        // What the steps before left on A made vr.586 skip, at a status sum of 1.25.
        SandboxActions.ClearAll(Character.localCharacter);
        yield return MpStep(id, timeout, true, Judged(MpSteps.MpId(id), body()));
    }

    IEnumerator NoDummy(string why)
    {
        SetupFailed("the dummy did not spawn: " + why);
        yield return null;
    }

    /// <summary>The Hunger a fed dummy starts at: a fresh one is at 0, where a real B had played, and a feed must have
    /// room to show a fall (as the hunger eat gives A, #312).</summary>
    const float DummyFeedHunger = 0.3f;

    /// <summary>The Injury a heal has to take off.</summary>
    const float DummyInjury = 0.3f;

    /// <summary>Brings <paramref name="ch"/> up to <see cref="DummyInjury"/>, never down.</summary>
    static void Injure(Character ch)
    {
        var afflictions = ch.refs.afflictions;
        float injury = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);
        if (injury < DummyInjury)
            afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Injury, DummyInjury - injury);
    }

    /// <summary>
    /// Runs <paramref name="body"/> while watching the dummy every frame (feed starts, falls, pal jumps, the longest
    /// carry), then judges the friend's own state as tools/mp-check.sh judges B's (<see cref="FriendJudge"/>). Judged
    /// only when the step reached its action (passed, not skipped): a negative clause would pass on a step that never
    /// acted.
    /// </summary>
    IEnumerator Judged(string mpId, IEnumerator body)
    {
        var d = DummyFriend.Body;
        var a = Character.localCharacter;
        if (d == null || a == null)
        {
            SetupFailed("no dummy or no character");
            yield break;
        }
        var afflictions = d.refs.afflictions;
        bool feed =
            mpId
            is "feed"
                or "feed-held-ahead"
                or "feed-bag-aside"
                or "look-feed"
                or "feed-aim"
                or "feed-idle"
                or "feed-lying";
        bool heal = mpId == "heal";
        if (heal)
            Injure(d);
        float injuryBefore = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury);
        float injuryLeast = injuryBefore;
        float hunger = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hunger);
        if (feed && hunger < DummyFeedHunger)
            afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Hunger, DummyFeedHunger - hunger);
        float hungerBefore = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hunger);
        // A fresh dummy's sinceGrabFriend starts at 0 (CharacterData.cs:225) and reads as a catch just now; a real B's has
        // grown since its last grab (Character.cs:1270). Only this step's catch may bring it back under GrabRecent.
        if (d.data.sinceGrabFriend <= FriendJudge.GrabRecent)
            d.data.sinceGrabFriend = FriendJudge.GrabRecent + 1f;
        float dummyConsumed = d.data.lastConsumedItem;
        float aConsumed = a.data.lastConsumedItem;
        int view = d.photonView.ViewID;
        int feeds = FeedsFor(view);
        float pal = d.data.sincePalJump;
        float grab = d.data.sinceGrabFriend;
        bool grabbed = false;
        float carriedSince = -1f;
        float carried = 0f;
        bool feedStarted = false;
        bool fell = false;
        bool palJumped = false;
        bool woke = false;
        bool watching = true;
        int serial = stepSerial;
        // Every frame, not Sampled's once per yield: a Wait(0.3f) there would hide a short fall. A timed-out body is
        // dropped here, so the watch also ends with its step.
        StartCoroutine(
            EveryFrame(
                () => watching && stepSerial == serial && d != null,
                () =>
                {
                    // SendFeedDataRPC adds the feed at the cast's start (Item.cs:986, GameUtils.cs:87-96).
                    int n = FeedsFor(view);
                    feedStarted |= n > feeds;
                    feeds = n;
                    if (heal)
                        injuryLeast = Mathf.Min(
                            injuryLeast,
                            afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Injury)
                        );
                    fell |= d.data.fallSeconds > 0f;
                    // JumpRpc(true) zeroes it on the boosted body (CharacterMovement.cs:629); it only grows otherwise.
                    palJumped |= d.data.sincePalJump < pal;
                    pal = d.data.sincePalJump;
                    // Reach zeroes it on the caught body (CharacterGrabbing.cs:275); it only grows otherwise (Character.cs:1270).
                    grabbed |= d.data.sinceGrabFriend < grab;
                    grab = d.data.sinceGrabFriend;
                    if (!d.data.isCarried)
                    {
                        carriedSince = -1f;
                        return;
                    }
                    if (carriedSince < 0f)
                        carriedSince = Time.time;
                    carried = Mathf.Max(carried, Time.time - carriedSince);
                    woke |= !d.data.passedOut;
                }
            )
        );
        yield return body;
        // mp-check reads B's window past the checkpoint, so the watch runs on after an acted step. A kick's fall lands
        // kickDelay (0.6 s) after isKicking, where KickMode returns (CharacterGrabbing.cs:27, :206, :232).
        if (stepOk && stepSkip == null)
        {
            if (mpId == "kick-mode")
                yield return WaitFor(() => fell, 2f);
            else
                yield return Wait(1f);
        }
        watching = false;
        // feed-bag-aside ends as soon as A's lastConsumedItem changes (A's FinishCastSecondary, Item.cs:1043), before
        // the friend's Consume (one frame later, Item.cs:1091) and A's unequip (CharacterItems.cs:507). A multi-use
        // food that keeps uses never consumes: the first wait then runs out.
        if ((feed || heal) && a.data.lastConsumedItem != aConsumed)
        {
            yield return WaitFor(
                () =>
                    DummyFriend.Body == null
                    || DummyFriend.Body.data.lastConsumedItem != dummyConsumed,
                1f
            );
            if (d != null && d.data.lastConsumedItem != dummyConsumed)
                yield return WaitFor(() => HeldItem() == null, 2f);
        }
        if (!stepOk || stepSkip != null)
        {
            stepExtras.Add("friend side not judged");
            yield break;
        }
        if (d == null || DummyFriend.Body != d)
        {
            Fail("the dummy was gone before its side was read");
            yield break;
        }
        float hungerAfter = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Hunger);
        bool consumed = d.data.lastConsumedItem != dummyConsumed;
        var o = new FriendObservation
        {
            FeedStarted = feedStarted,
            // Only GetFedItemRPC on the dummy makes it the fed item's holder (Character.cs:1686-1711), which both the
            // food's hunger action and DummyConsumePatch's stamp need; a multi-use food clears the holder inside the
            // RPC, so its hunger fall is its only trace here.
            FedReached = consumed || hungerAfter < hungerBefore || injuryLeast < injuryBefore,
            Consumed = consumed,
            HungerBefore = hungerBefore,
            HungerAfter = hungerAfter,
            InjuryBefore = injuryBefore,
            InjuryAfter = injuryLeast,
            FeederHandEmpty = HeldItem() == null,
            Web = afflictions.GetCurrentStatus(CharacterAfflictions.STATUSTYPE.Web),
            SinceGrab = d.data.sinceGrabFriend,
            GrabbedInStep = grabbed,
            Dead = d.data.dead,
            Fell = fell,
            PalJumped = palJumped,
            CarriedSeconds = carried,
            WokeWhileCarried = woke,
            WearsPack = Social.SocialHands.WearsPack(d),
        };
        var verdict = FriendJudge.Judge(mpId, o, out var why);
        if (verdict == false)
            Fail("friend: " + why);
        else if (verdict == true)
            stepExtras.Add("friend: " + why);
    }

    /// <summary>The open feeds on the character with this view (test code: the game's lookup allocates).</summary>
    static int FeedsFor(int view) =>
        GameUtils.instance != null ? GameUtils.instance.GetFeedDataForReceiver(view).Count : 0;

    static IEnumerator EveryFrame(Func<bool> running, Action sample)
    {
        while (running())
        {
            sample();
            yield return null;
        }
    }

    /// <summary>kick-mode and dummy.kick-mode: kick mode is a run setting the host picks (CharacterGrabbing.cs:33). Where
    /// A hosts (the dummy, and the two-client layouts with A as host) and the run has none, the step sets it on A alone
    /// (<see cref="SandboxActions.SetHostRunSetting"/>, in memory), and MpStep puts it back after the step on any verdict.
    /// Where B hosts, B's own run decides, and <see cref="KickMode"/> skips without it.</summary>
    IEnumerator KickModeAsHost()
    {
        if (
            RunSettings.GetValue(RunSettings.SETTINGTYPE.HelpingHand) != 1
            && PhotonNetwork.IsMasterClient
        )
        {
            if (!SandboxActions.SetHostRunSetting(RunSettings.SETTINGTYPE.HelpingHand, 1))
            {
                Fail("setup failed: kick mode could not be set on the host");
                yield break;
            }
            bodyRestore += SandboxActions.RestoreRunSettings;
            // Also when the step ends mid-kick: a kick left set stops A walking for the rest of the run.
            bodyRestore += () =>
            {
                if (Character.localCharacter != null)
                    Character.localCharacter.data.isKicking = false;
            };
            // A failure, not KickMode's skip: mp-check accepts a kick-mode SKIP (NA_OK), so a set that did not take
            // would pass as proof.
            if (RunSettings.GetValue(RunSettings.SETTINGTYPE.HelpingHand) != 1)
            {
                Fail("setup failed: kick mode was set, but the run still reads none");
                yield break;
            }
        }
        yield return KickMode();
        // The game ends a kick only while kick mode is on (CharacterGrabbing.cs:93-101), and a kick stops all walking
        // (Character.CheckMovement, Character.cs:1508). The restore turns the mode off right after the shove, so the kick
        // never ended and A crawled at 0.12 m/s through every later step (carry, feed-dagger-dwell, pal-jump stuck short).
        var c = Character.localCharacter;
        yield return WaitFor(() => c == null || !c.data.isKicking, 2f);
        if (c != null && c.data.isKicking)
            Fail("the kick never ended with kick mode on, so A could not walk after it");
    }

    /// <summary>
    /// The dummy's answer to a request A would send B (<see cref="MpRequest"/>), done to the dummy in place of B's own
    /// character. <see cref="Ask"/> has already waited for the dummy's warp to end. Warps need no answer: A is the
    /// master offline and sends them itself (SelfTestRunner.MpStaging.cs:57-75). Anything else is refused, so an
    /// unexpected request shows as a harness failure.
    /// </summary>
    static bool DummyAnswer(string what, Vector3 dir, string item, out string note)
    {
        var d = DummyFriend.Body;
        var afflictions = d.refs.afflictions;
        switch (what)
        {
            case MpRequest.Web:
                // tools/MpObserver/Observer.cs:904-911.
                bool webbed = afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Web, 0.6f);
                note = webbed ? "webbed" : "the game refused Web (airport?)";
                return webbed;
            case MpRequest.PassOut:
                // Observer.cs:882-903, on the dummy: the game's PassOut command starves and passes out the local
                // character (Character.cs:1025-1030, CharacterAfflictions.cs:1420-1423). Injury fills a refused Hunger.
                if (d.data.passedOut || d.data.dead)
                {
                    note = "already down";
                    return true;
                }
                afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Hunger, 1f);
                bool hunger = afflictions.statusSum >= 1f;
                if (!hunger)
                    afflictions.AddStatus(CharacterAfflictions.STATUSTYPE.Injury, 1f);
                d.refs.view.RPC("RPCA_PassOut", RpcTarget.All);
                float sum = afflictions.statusSum;
                note =
                    (hunger ? "passed out" : "passed out (Hunger refused, Injury added)")
                    + ", statuses "
                    + F(sum);
                return sum >= 1f;
            case MpRequest.Wake:
                // Never the revive RPC: it writes reconnect data under the player's user id (Character.cs:1842-1864).
                // Cleared statuses let the owner un-pass itself 3 s on (Character.cs:577-583); a dead dummy goes, and
                // the next step's EnsureDummy spawns a fresh one.
                afflictions.ClearAllStatus(excludeCurse: false, excludePetrify: false);
                if (d.data.dead)
                {
                    DummyFriend.Despawn();
                    note = "dead: despawned";
                }
                else
                    note = "awake";
                return true;
            case MpRequest.StartClimb:
                // Observer.cs:1239-1278: the face between the dummy and the player, then the game's climb-start RPC
                // (CharacterClimbing.StartClimbRpc).
                // The asked heading (the lip's inward one, vr.420) when given, else toward the player.
                var to =
                    dir.sqrMagnitude > 1e-4f ? dir
                    : Character.localCharacter != null ? Character.localCharacter.Center - d.Center
                    : Vector3.zero;
                to.y = 0f;
                if (
                    to.sqrMagnitude < 1e-4f
                    || !Physics.Raycast(
                        d.Center,
                        to.normalized,
                        out var hit,
                        1.2f,
                        HelperFunctions.terrainMapMask,
                        QueryTriggerInteraction.Ignore
                    )
                )
                {
                    note = "no face toward the remote player";
                    return false;
                }
                d.refs.view.RPC("StartClimbRpc", RpcTarget.All, hit.point, hit.normal);
                note = "climbing";
                return true;
            case MpRequest.SpawnItem:
                // Asked whenever MpAHosts is false (GrabReachable, SelfTestRunner.MpTest.cs:4155-4170), as in every
                // dummy run; A is the master, so it spawns as it does when it hosts.
                if (item == null)
                {
                    note = "no item named";
                    return false;
                }
                return MpSpawnItem(item, dir, out note);
            default:
                note = "not asked of the dummy";
                return false;
        }
    }
}
