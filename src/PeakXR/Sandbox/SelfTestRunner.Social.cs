using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using Photon.Pun;
using TMPro;
using UnityEngine;
using STATUS = CharacterAfflictions.STATUSTYPE;

namespace PeakXR.Sandbox;

/// <summary>
/// WP4 (social) steps that need no second player, run solo with the sandbox: interact.social picks thorns and ticks
/// by hand wherever the head looks, refuses a pluck while stuck, feels each struggle stroke and guards giving up while
/// passed out. The steps with a friend (help-up, carry, kick, pack, feed) are in the two-client script
/// (SelfTestRunner.MpTest.cs).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Off the vanilla thorn cone: 5° plus 15° solo (ThornOnMe.cs:131-133), with margin.</summary>
    const float OffViewDegrees = 25f;

    /// <summary>A thorn a hand can pinch without reaching behind the head (run 34 drew one at 168°).</summary>
    const float OffViewMaxDegrees = 120f;

    /// <summary>vr.100: the chest's turn (degrees) allowed while a hand has hold of a thorn on the body: the chest is
    /// held, so this is slack for a glance past the neck's end only.</summary>
    const float ThornChestMost = 5f;

    /// <summary>No <paramref name="feel"/> on that hand since <paramref name="since"/>: nothing recorded at all. A
    /// recorded but undelivered pulse still counts as a cue that played.</summary>
    static bool Unfelt(bool left, CueFeel feel, float since) =>
        !UI.Affordances.CueLog.Capture.Felt(left, feel, since, out var why)
        && why.StartsWith("no ", System.StringComparison.Ordinal);

    IEnumerator SocialSteps()
    {
        yield return SocialStep("vr.100-thorn-pluck", 30f, ThornPluckStep());
        yield return SocialStep("vr.101-thorn-stuck", 30f, ThornStuckStep());
        yield return SocialStep("vr.102-tick-pluck", 30f, TickPluckStep());
        yield return SocialStep("vr.104-struggle", 30f, StruggleStep());
        yield return SocialStep("vr.105-give-up", 40f, GiveUpStep());
        // After vr.105 the body is dead or down: the settle revives it and waits out the eye guard first (run 51 timed out
        // at 15 s inside that settle), so the budget starts from the settle's own. vr.105b leaves it down too.
        yield return SocialStep(
            "vr.105b-give-up-fists-closed",
            Budget(15f),
            GiveUpClosedFistsStep()
        );
        // vr.105b leaves the body down as well: the same settle budget.
        yield return SocialStep(
            "vr.105c-give-up-grips-no-triggers",
            Budget(15f),
            GiveUpGripsNoTriggersStep()
        );
        // vr.105c leaves the body down too.
        yield return SocialStep(
            "vr.105d-dying-bar-by-stamina",
            Budget(30f),
            DyingBarByStaminaStep()
        );
        yield return HandStep("vr.106-social-clean", Budget(10f), SocialCleanStep());
    }

    /// <summary>GUIManager.currentInteractable (GUIManager.cs:300, internal getter).</summary>
    static System.Func<GUIManager, IInteractible> guiHovered;

    // Resolved on first use, so a renamed member fails this step only, not the runner's type.
    static IInteractible GuiHovered(GUIManager gui) =>
        (
            guiHovered ??= GameMember.Delegate<System.Func<GUIManager, IInteractible>>(
                typeof(GUIManager),
                "get_currentInteractable"
            )
        )(gui);

    /// <summary>
    /// vr.106: after the social steps the player is clean (no thorn stuck in, no stuck part) and vanilla's hover is
    /// whole: GUIManager has caught up with Interaction's hover (GUIManager.LateUpdate, :363-366, which a throwing
    /// HoverExit would stall every frame), no hold of the game's is left running with both hands open (a pluck the mod
    /// never let go, Interaction.cs:128-143) and no vanilla exception is logged in a quiet 1.5 s. The thorn and stuck
    /// counts only guard <see cref="RestoreSocial"/>, which clears both after every step.
    /// </summary>
    IEnumerator SocialCleanStep()
    {
        var c = Character.localCharacter;
        int stuckThorns = 0;
        foreach (var thorn in c.refs.afflictions.physicalThorns)
        {
            if (thorn != null && thorn.stuckIn)
                stuckThorns++;
        }
        int before = report.VanillaExceptions;
        yield return Wait(1.5f);
        var gui = GUIManager.instance;
        var interaction = Interaction.instance;
        bool caughtUp =
            gui == null
            || interaction == null
            || ReferenceEquals(GuiHovered(gui), interaction.currentHovered);
        int thrown = report.VanillaExceptions - before;
        var lingering = interaction != null ? interaction.currentHeldInteractible : null;
        bool pressed = c.input.interactIsPressed;
        var note =
            $"thorns stuck {stuckThorns}, stuck {c.IsStuck()}, hover caught up {caughtUp}, hold left {(lingering != null ? lingering.GetType().Name : "none")}, interact held {pressed}, vanilla exceptions {thrown}";
        if (
            stuckThorns > 0
            || c.IsStuck()
            || !caughtUp
            || lingering != null
            || pressed
            || thrown > 0
        )
            Fail(note);
        else
            stepNote = note;
    }

    /// <summary>A hand step with god mode off (its tick clears thorns and statuses), then the body put back: no
    /// thorns, ticks, webs or stuck parts, god mode on. Runs whether the step passed, failed or timed out.</summary>
    IEnumerator SocialStep(string id, float timeout, IEnumerator body)
    {
        // A filtered run skips the wrapper's setup and teardown too, not only the step.
        if (Filtered(id))
            yield break;
        if (VRRun && VR.VRSession.Active)
            SandboxActions.SetGodMode(false);
        yield return HandStep(id, timeout, body);
        Safe("social.restore", RestoreSocial);
    }

    static void RestoreSocial()
    {
        var c = Character.localCharacter;
        if (c == null)
            return;
        if (c.IsStuck())
            c.refs.view.RPC("RPCA_Unstick", RpcTarget.All);
        var bugs = new List<Bugfix>();
        foreach (var bug in Bugfix.AllAttachedBugs)
        {
            if (bug.Key != null && bug.Value == c)
                bugs.Add(bug.Key);
        }
        foreach (var bug in bugs)
            PhotonNetwork.Destroy(bug.gameObject);
        c.refs.afflictions.RemoveAllThorns();
        SandboxActions.ClearAll(c);
        SandboxActions.SetGodMode(true);
    }

    /// <summary>
    /// A spot on the player's own body the <paramref name="left"/> hand can pinch: within arm's reach of the head
    /// (<see cref="MpArmReach"/>; a thorn on the shin is 1.2 m down) and not on that hand's own arm, which no hand can
    /// pinch (<see cref="Social.SocialHands.OnArm"/>).
    /// </summary>
    static bool SelfReachable(Character c, Vector3 at, bool left, Vector3 head) =>
        Vector3.Distance(at, head) <= MpArmReach && !Social.SocialHands.OnArm(c, at, left);

    /// <summary>
    /// The only thorn stuck in the local body, between <paramref name="minAngle"/> and <paramref name="maxAngle"/>
    /// from the camera's aim and within reach of the <paramref name="left"/> hand (<see cref="SelfReachable"/>).
    /// Every stuck thorn is taken out first (RemoveThorn, CharacterAfflictions.cs:1799), so the hand's nearest-thorn
    /// pick (SocialHands.Find) cannot take a neighbour, then one free thorn spot that fits, picked at random among
    /// those, or with <paramref name="across"/> the one farthest to the other hand's side, is stuck in by its index
    /// (AddThorn, :1723). Random spots (AddThorn's own pick) missed the reachable few
    /// 16 times running (run 10, vr.101). Null with <paramref name="why"/> when no spot fits or the game refuses it.
    /// </summary>
    static ThornOnMe OffViewThorn(
        Character c,
        float minAngle,
        float maxAngle,
        bool left,
        bool across,
        out float angle,
        out string why
    )
    {
        angle = 0f;
        why = null;
        var cam = MainCamera.instance != null ? MainCamera.instance.transform : null;
        if (cam == null)
        {
            why = "no main camera";
            return null;
        }
        var a = c.refs.afflictions;
        var thorns = a.physicalThorns;
        foreach (var thorn in thorns)
        {
            if (thorn != null && thorn.stuckIn)
                a.RemoveThorn(thorn, removedByPlayer: false);
        }
        int pick = -1;
        int fits = 0;
        int free = 0;
        float farthest = float.NegativeInfinity;
        for (int i = 0; i < thorns.Count; i++)
        {
            var thorn = thorns[i];
            if (thorn == null || thorn.stuckIn || thorn.type != 0)
                continue;
            free++;
            float off = Vector3.Angle(thorn.transform.position - cam.position, cam.forward);
            if (
                off <= minAngle
                || off > maxAngle
                || !SelfReachable(c, thorn.transform.position, left, cam.position)
            )
                continue;
            fits++;
            float side =
                Vector3.Dot(thorn.transform.position - cam.position, cam.right) * (left ? 1f : -1f);
            if (across ? side > farthest : Random.Range(0, fits) == 0)
            {
                farthest = side;
                pick = i;
                angle = off;
            }
        }
        if (pick < 0)
        {
            why = F(
                $"none of {free} free thorn spots lies {minAngle:0}-{maxAngle:0} deg off the view within {MpArmReach:0.00} m of the eye, off that hand's arm (eye {Vector3.Distance(cam.position, c.Head):0.00} m from the head)"
            );
            return null;
        }
        a.AddThorn(0, (ushort)pick);
        if (!thorns[pick].stuckIn)
        {
            why = "AddThorn did not stick that spot (" + BodyState(c) + ")";
            return null;
        }
        return thorns[pick];
    }

    /// <summary>
    /// vr.100: a thorn on the player's own body, well off the view, is pinched and pulled back 14 cm; it comes out
    /// in the game's hold time (ThornOnMe.GetInteractTime, :192; removal :201). Vanilla's 5° camera cone
    /// (ThornOnMe.cs:121-138) would refuse it; the hand pick (SocialPatches.HandPick) aims the check at the thorn.
    /// Asserts the contact tick on the pinch, the game's hold on that thorn (a thorn can also pop out by itself,
    /// ThornOnMe.cs:70-90), the progress ramp while it comes out, the thorn gone, and the chest still from the pinch to
    /// there (SocialHands.HoldsChest): the spot farthest across is on the other arm, where the reach swung the chest 60
    /// degrees and took the thorn off the closing hand (#350, red in 5 of 16 b61 launches).
    /// </summary>
    IEnumerator ThornPluckStep()
    {
        var c = Character.localCharacter;
        const bool left = false;
        var thorn = OffViewThorn(
            c,
            OffViewDegrees,
            OffViewMaxDegrees,
            left,
            across: true,
            out float angle,
            out var why
        );
        if (thorn == null)
        {
            SetupSkip("no thorn off the view within the right hand's reach: " + why);
            yield break;
        }
        yield return MoveTo(left, () => thorn.transform.position, 0.6f);
        float touch = CueMark();
        float chest = AvatarPatches.BodyFacing.Heading;
        yield return GripTo(left, 1f, 0.1f);
        yield return ExpectFeel(left, CueFeel.Contact, touch);
        float swung = Mathf.Abs(Mathf.DeltaAngle(chest, AvatarPatches.BodyFacing.Heading));
        if (!stepOk)
        {
            stepNote = F(
                $"hand {Vector3.Distance(VRRig.Instance.Hand(left).position, thorn.transform.position):0.00} m from the thorn, the chest turned {swung:0} deg since the grip began closing; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
            );
            yield break;
        }
        var away = thorn.transform.position - c.Center;
        away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.forward;
        float pull = CueMark();
        yield return MoveTo(left, () => thorn.transform.position + away * 0.14f, 0.3f);
        bool held = false;
        float end = Now + GameTiming.Budget(GameTiming.InteractSeconds(thorn, c), 1f);
        while (thorn.stuckIn && Now < end)
        {
            held |=
                Interaction.instance != null
                && ReferenceEquals(Interaction.instance.currentHeldInteractible, thorn);
            swung = Mathf.Max(
                swung,
                Mathf.Abs(Mathf.DeltaAngle(chest, AvatarPatches.BodyFacing.Heading))
            );
            yield return null;
        }
        if (thorn.stuckIn)
        {
            var hand = VRRig.Instance.Hand(left).position;
            Fail(
                $"thorn {angle:0}° off the view still stuck after the pull (hand {Vector3.Distance(hand, thorn.transform.position):0.00} m from it, game hold started {held})"
            );
            yield break;
        }
        if (!held)
        {
            Fail(
                $"thorn {angle:0}° off the view came out without the game's hold on it (popped out by itself?)"
            );
            yield break;
        }
        // NaN (no heading: the body keeps to the look) fails too.
        if (!(swung <= ThornChestMost))
        {
            Fail(
                F(
                    $"the chest turned {swung:0.0} deg between the pinch and the thorn coming out (at most {ThornChestMost:0}): the reach swings the thorn off the hand"
                )
            );
            yield break;
        }
        yield return ExpectFeel(left, CueFeel.Progress, pull);
        if (stepOk)
            stepNote = F(
                $"thorn {angle:0}° off the view plucked by pinch and pull, the chest turned {swung:0.0} deg meanwhile; {cueNote}"
            );
    }

    /// <summary>
    /// vr.101: stuck (a foot held by the game's own stick, Character.TryStickBodypart, :2168), a pinch on a thorn is
    /// refused as the game refuses it (ThornOnMe.cs:123): the Stuck buzz at that hand (no ring), and
    /// the thorn stays.
    /// </summary>
    IEnumerator ThornStuckStep()
    {
        var c = Character.localCharacter;
        const bool left = false;
        // Any angle a hand can reach, never behind the head.
        var thorn = OffViewThorn(c, 0f, OffViewMaxDegrees, left, across: false, out _, out var why);
        if (thorn == null)
        {
            SetupSkip("no thorn within the right hand's reach could be added: " + why);
            yield break;
        }
        var stick = GameMember.Method(
            typeof(Character),
            "TryStickBodypart",
            [typeof(Bodypart), typeof(Vector3), typeof(STATUS), typeof(float)]
        );
        if (!c.refs.ragdoll.partDict.TryGetValue(BodypartType.Foot_R, out var foot))
        {
            Fail("no right foot");
            yield break;
        }
        // The game refuses a new stick within 3 s of the last unstick (Character.cs:2216).
        float end = Now + 5f;
        while (!c.IsStuck() && Now < end)
        {
            stick.Invoke(c, [foot, foot.transform.position, STATUS.Injury, 0f]);
            yield return Wait(0.5f);
        }
        if (!c.IsStuck())
        {
            Fail("could not stick the foot");
            yield break;
        }
        // The player watches the hand go to the thorn (run 48: the glance began after the reach, 85 deg off).
        LookAtHand(left);
        yield return MoveTo(left, () => thorn.transform.position, 0.6f);
        float mark = CueMark();
        int refusalsBefore = UI.Affordances.Affordance.Count;
        // The stuck body sways on its pinned foot, carrying the thorn with it: the hand stays on the thorn while the
        // grip closes, as a player's would (run 54: the grip closed 0.24 m off it and the press found no thorn).
        var rig = VRRig.Instance;
        float startGrip = Now;
        float onThorn = float.MaxValue;
        while (Now - startGrip < 0.15f)
        {
            SetHand(left, rig.Origin.InverseTransformPoint(thorn.transform.position));
            Script(left).Grip = Mathf.Clamp01((Now - startGrip) / 0.1f);
            onThorn = Vector3.Distance(rig.Hand(left).position, thorn.transform.position);
            yield return null;
        }
        Script(left).Grip = 1f;
        yield return ExpectBuzz(left, DenyReason.Stuck, mark);
        if (!stepOk)
        {
            // Which stage: was the hand on the thorn as it closed, what did the pinch see, and what was refused since.
            int since = UI.Affordances.Affordance.Count - refusalsBefore;
            stepNote = F(
                $"hand {onThorn:0.00} m from the thorn as the grip closed; {since} refusal(s) since the pinch{(since > 0 ? $", last {UI.Affordances.Affordance.LastReason}" : "")}; stuck {c.IsStuck()}; {PeakXR.Interact.PhysicalInteraction.LastGripNote}"
            );
            yield break;
        }
        yield return Wait(1.5f);
        if (!thorn.stuckIn)
            Fail("the thorn came out while stuck");
        else
            stepNote = "stuck: pinch refused; " + cueNote;
    }

    /// <summary>
    /// vr.102: a tick on the player's knee (sandbox BugfixOnYou, Bugfix.AttachBug) is pinched off by hand wherever the
    /// head looks: vanilla's 2° camera cone (Bugfix.cs:123-132) follows the hand, the game's Interact
    /// (Bugfix.cs:134) puts the bug item in the hand and removes the tick.
    /// </summary>
    IEnumerator TickPluckStep()
    {
        var c = Character.localCharacter;
        if (!SandboxActions.SpawnMob("BugfixOnYou"))
        {
            SetupFailed("could not spawn a tick: " + SandboxActions.LastMessage);
            yield break;
        }
        Bugfix tick = null;
        yield return Until(
            () =>
            {
                foreach (var bug in Bugfix.AllAttachedBugs)
                {
                    if (bug.Key != null && bug.Value == c)
                        tick = bug.Key;
                }
                return tick != null;
            },
            5f,
            "the tick never attached"
        );
        if (!stepOk)
            yield break;
        var cam = MainCamera.instance.transform;
        float angle = Vector3.Angle(tick.transform.position - cam.position, cam.forward);
        // On the right knee (Bugfix.cs:103), about 1.2 m below a standing head: the player bends for it.
        float reach = Vector3.Distance(tick.transform.position, cam.position);
        ushort bugId = tick.bugItem != null ? tick.bugItem.itemID : (ushort)0;
        const bool left = true;
        var knee = tick.transform.position;
        yield return ReachDown(left, () => tick != null ? tick.transform.position : knee, 0.6f);
        var over = OverReach(left);
        if (over != null)
        {
            Fail("stooped to the tick on the knee, " + over);
            yield break;
        }
        float mark = CueMark();
        yield return GripTo(left, 1f, 0.1f);
        yield return ExpectFeel(left, CueFeel.Contact, mark);
        if (!stepOk)
            yield break;
        yield return Until(() => tick == null, 3f, $"tick {angle:0}° off the view not taken");
        if (!stepOk)
            yield break;
        // The pluck is the game's Interact: the master spawns the bug item into the hand (GameUtils.cs:263-277), so a
        // tick that only vanished (destroyed some other way) leaves the hand empty.
        yield return Until(
            () => HeldItem() != null && HeldItem().itemID == bugId,
            2f,
            $"tick gone but the hand holds {(HeldItem() != null ? HeldItem().name : "nothing")}, not the bug"
        );
        if (!stepOk)
            yield break;
        // The pinching hand keeps it (SocialHands.BeginPress, PhysicalInteraction.ExpectItemIn), not the other one.
        if (LocalHold.ItemInLeftHand != left)
            Fail($"the left hand pinched the tick but {HeldItem().name} went to the right hand");
        else
            stepNote =
                $"tick {angle:0}° off the view, {reach:0.00} m from the standing head, stooped and pinched off; holding {HeldItem().name} in the left hand";
    }

    /// <summary>
    /// vr.104: webbed (sandbox AddStatus Web 0.5; isStruggling, CharacterAfflictions.cs:199), hands shaken up and
    /// down: each stroke is a jump press, which tears 0.05 of the web (CharacterMovement.cs:657), and each is felt as
    /// a progress tick on the off hand only (a body cue).
    /// </summary>
    IEnumerator StruggleStep()
    {
        var c = Character.localCharacter;
        var a = c.refs.afflictions;
        if (!SandboxActions.AddStatus(STATUS.Web, 0.5f))
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        yield return Until(() => a.isStruggling, 3f, "not struggling after the web");
        if (!stepOk)
            yield break;
        // Hands still first: the web must hold, so a drop later is the strokes' (Web does not decay by itself,
        // CharacterAfflictions.cs:495-525).
        float still = a.GetCurrentStatus(STATUS.Web);
        yield return Wait(0.6f);
        float before = a.GetCurrentStatus(STATUS.Web);
        if (before < still)
        {
            Fail($"web fell {still:0.00} to {before:0.00} with the hands still");
            yield break;
        }
        float mark = CueMark();
        HeadFrame(out var head, out var forward, out var right);
        var l = Rest(head, forward, -right).Position;
        var r = Rest(head, forward, right).Position;
        var up = Vector3.up * 0.15f;
        // Each stroke is one jump press (SocialHands.UpdateStruggle), each jump tears 0.05 (CharacterMovement.cs:657);
        // a drop with no press in the last 0.3 s came from somewhere else.
        int presses = 0;
        int unexplained = 0;
        float lastPress = -10f;
        float web = before;
        for (int i = 0; i < 12 && a.isStruggling; i++)
        {
            var dy = i % 2 == 0 ? up : -up;
            // Both hands in about 0.1 s: ~3 m/s, well over the stroke speed (StruggleGesture.MinSpeed).
            float start = Now;
            var l0 = Script(true).Position;
            var r0 = Script(false).Position;
            for (float end = start + 0.15f; Now < end; )
            {
                float t = Mathf.Clamp01((Now - start) / 0.1f);
                SetHand(true, Vector3.Lerp(l0, l + dy, t));
                SetHand(false, Vector3.Lerp(r0, r + dy, t));
                yield return null;
                if (c.input.jumpWasPressed)
                {
                    presses++;
                    lastPress = Now;
                }
                float now = a.GetCurrentStatus(STATUS.Web);
                if (now < web - 0.001f && Now - lastPress > 0.3f)
                    unexplained++;
                web = now;
            }
        }
        float after = a.GetCurrentStatus(STATUS.Web);
        if (after >= before && a.isStruggling)
        {
            Fail($"web {before:0.00} did not drop ({after:0.00}) from the shaking");
            yield break;
        }
        if (presses == 0 || unexplained > 0)
        {
            Fail(
                $"web {before:0.00} to {after:0.00} with {presses} stroke press(es) and {unexplained} drop(s) no stroke explains"
            );
            yield break;
        }
        // 0.05 per jump; a stroke can land on a frame the jump is refused, never tear more than its share.
        if (before - after > presses * 0.05f + 0.01f)
        {
            Fail(
                $"web fell {before - after:0.00}, more than {presses} stroke(s) tear ({presses * 0.05f:0.00})"
            );
            yield break;
        }
        bool off = VRInput.OffHandLeft;
        yield return ExpectFeel(off, CueFeel.Progress, mark, 0f);
        if (stepOk && !Unfelt(!off, CueFeel.Progress, mark))
            Fail("the struggle ramp also played on the main hand (body cues go to the off hand)");
        if (stepOk)
            stepNote =
                $"web {before:0.00} to {after:0.00} by {presses} stroke(s), held still with the hands still; off hand {cueNote}";
    }

    /// <summary>
    /// vr.105: passed out (sandbox PassOut, Character.PassOut), a single grip must not speed up dying
    /// (Character.cs:1217-1221): it is refused with the NeedsTwoHands buzz on that hand and one tick on the other (no
    /// ring), and interact stays up. Both grips and both triggers
    /// give up on purpose once held through the arming second (issue #80): interact stays up for 0.7 s while the
    /// ring fills (its ramp on the off hand only), then is held, and the death timer runs at the give-up rate.
    /// </summary>
    IEnumerator GiveUpStep()
    {
        var c = Character.localCharacter;
        if (!SandboxActions.PassOut())
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        yield return Until(() => c.data.fullyPassedOut, 6f, "never fully passed out");
        if (!stepOk)
            yield break;
        float mark = CueMark();
        yield return GripTo(false, 1f, 0.1f);
        yield return ExpectBuzz(false, DenyReason.NeedsTwoHands, mark);
        if (!stepOk)
            yield break;
        yield return ExpectFeel(true, CueFeel.Contact, mark);
        if (!stepOk)
            yield break;
        // The death timer's slope (game seconds) is the outcome: 0.33/s while interact is held, else at most 0.1/s
        // (Character.cs:1217-1228).
        float t0 = Time.time;
        float d0 = c.data.deathTimer;
        for (float end = Now + 0.6f; Now < end; )
        {
            if (c.input.interactIsPressed)
            {
                Fail("a single grip held interact while passed out");
                yield break;
            }
            yield return null;
        }
        float gripRate = (c.data.deathTimer - d0) / Mathf.Max(Time.time - t0, 1e-3f);
        if (gripRate > GiveUpRate * 0.5f)
        {
            Fail(
                $"the death timer ran {gripRate:0.00}/s under a single grip (giving up runs {GiveUpRate:0.00}/s)"
            );
            yield break;
        }
        float squeeze = CueMark();
        Script(true).Grip = 1f;
        Script(true).Trigger = Script(false).Trigger = 1f;
        // Issue #80: two resting fists are not a choice, so the squeeze arms for a second (its ring fills) first.
        float armStart = Now;
        for (float end = Now + 0.7f; Now < end; )
        {
            if (c.input.interactIsPressed)
            {
                Fail($"the squeeze gave up {Now - armStart:0.00} s in, before its arming second");
                yield break;
            }
            yield return null;
        }
        bool off = VRInput.OffHandLeft;
        yield return ExpectFeel(off, CueFeel.Progress, squeeze);
        if (stepOk && !Unfelt(!off, CueFeel.Progress, squeeze))
            Fail("the give-up ramp also played on the main hand (body cues go to the off hand)");
        if (!stepOk)
            yield break;
        yield return Until(
            () => c.input.interactIsPressed,
            1f,
            "all four inputs did not hold interact"
        );
        float armed = Now - armStart;
        float squeezeRate = 0f;
        if (stepOk)
        {
            float t1 = Time.time;
            float d1 = c.data.deathTimer;
            yield return Wait(0.6f);
            squeezeRate = (c.data.deathTimer - d1) / Mathf.Max(Time.time - t1, 1e-3f);
            if (squeezeRate < GiveUpRate * 0.8f)
                Fail(
                    $"the squeeze held interact but the death timer ran only {squeezeRate:0.00}/s (giving up runs {GiveUpRate:0.00}/s)"
                );
        }
        Script(true).Trigger = Script(false).Trigger = 0f;
        Script(true).Grip = Script(false).Grip = 0f;
        if (stepOk)
            stepNote =
                $"single grip refused (death timer {gripRate:0.00}/s), squeeze armed {armed:0.00} s then gives up ({squeezeRate:0.00}/s, timer {c.data.deathTimer:0.00})";
    }

    /// <summary>
    /// vr.105b (issue #80): fists already closed when the body passes out are not a choice. The held chord is refused
    /// with "Not yet / Open your hands first" (a NotNow plate at both hands, SocialHands.GuardGiveUp's DenyKept block) and never
    /// arms, however long it is held. Opening all four and closing them again is a fresh chord, which arms and gives up
    /// as in vr.105.
    /// </summary>
    IEnumerator GiveUpClosedFistsStep()
    {
        var c = Character.localCharacter;
        if (!SandboxActions.PassOut())
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        // Closed before fullyPassedOut flips: GuardGiveUp resets the chord until then (SocialHands.cs:1129-1135), so
        // NeedsOpen latches. Closed while standing they would press a fallback Interact (GripIntent.cs:297-299).
        Script(true).Grip = Script(false).Grip = 1f;
        Script(true).Trigger = Script(false).Trigger = 1f;
        // The NotNow cue fires once, on the frame GuardGiveUp first sees fullyPassedOut: mark the cue clock on every
        // frame before it, so the mark never lands after the cue whatever frame this body resumes on.
        float since = CueMark();
        for (float end = Now + 6f; !c.data.fullyPassedOut; )
        {
            if (Now > end)
            {
                Fail("never fully passed out");
                yield break;
            }
            since = CueMark();
            yield return null;
        }
        if (
            VRInput.Left.Grip <= 0.6f
            || VRInput.Right.Grip <= 0.6f
            || VRInput.Left.Trigger <= 0.6f
            || VRInput.Right.Trigger <= 0.6f
        )
        {
            Fail("staging: fists not closed at pass-out");
            yield break;
        }
        float holdStart = Now;
        float t0 = Time.time;
        float d0 = c.data.deathTimer;
        // Both hands are told in the same frame; the body is faded to black, so the ring is unseen (as Affordance.cs:136).
        yield return ExpectCue(true, DenyReason.NotNow, since, 0.5f, seen: false);
        string refusedNote = cueNote;
        if (stepOk)
            yield return ExpectCue(false, DenyReason.NotNow, since, 0.5f, seen: false);
        if (stepOk)
            yield return PlateReads(HintSlot.RefusalLeft, HintText.GiveUpFistsClosed);
        if (stepOk)
            yield return PlateReads(HintSlot.RefusalRight, HintText.GiveUpFistsClosed);
        if (!stepOk)
            yield break;
        // Held 2 s, past the 1 s arming second: a chord that armed anyway holds interact within it.
        while (Now < holdStart + 2f)
        {
            if (c.input.interactIsPressed)
            {
                Fail($"closed fists gave up {Now - holdStart:0.00} s in");
                yield break;
            }
            yield return null;
        }
        float heldRate = (c.data.deathTimer - d0) / Mathf.Max(Time.time - t0, 1e-3f);
        if (heldRate > GiveUpRate * 0.5f)
        {
            Fail(
                $"the death timer ran {heldRate:0.00}/s under the refused chord (giving up runs {GiveUpRate:0.00}/s)"
            );
            yield break;
        }
        // A fresh chord: open all four, then close them again.
        Script(true).Grip = Script(false).Grip = 0f;
        Script(true).Trigger = Script(false).Trigger = 0f;
        yield return Wait(0.3f);
        float squeeze = CueMark();
        Script(true).Grip = Script(false).Grip = 1f;
        Script(true).Trigger = Script(false).Trigger = 1f;
        float armStart = Now;
        for (float end = Now + 0.7f; Now < end; )
        {
            if (c.input.interactIsPressed)
            {
                Fail(
                    $"the fresh chord gave up {Now - armStart:0.00} s in, before its arming second"
                );
                yield break;
            }
            yield return null;
        }
        bool off = VRInput.OffHandLeft;
        yield return ExpectFeel(off, CueFeel.Progress, squeeze);
        if (stepOk && !Unfelt(!off, CueFeel.Progress, squeeze))
            Fail("the give-up ramp also played on the main hand (body cues go to the off hand)");
        if (!stepOk)
            yield break;
        yield return Until(
            () => c.input.interactIsPressed,
            1f,
            "the fresh chord did not hold interact after the refused one"
        );
        float armed = Now - armStart;
        float squeezeRate = 0f;
        if (stepOk)
        {
            float t1 = Time.time;
            float d1 = c.data.deathTimer;
            yield return Wait(0.6f);
            squeezeRate = (c.data.deathTimer - d1) / Mathf.Max(Time.time - t1, 1e-3f);
            if (squeezeRate < GiveUpRate * 0.8f)
                Fail(
                    $"the fresh chord held interact but the death timer ran only {squeezeRate:0.00}/s (giving up runs {GiveUpRate:0.00}/s)"
                );
        }
        Script(true).Trigger = Script(false).Trigger = 0f;
        Script(true).Grip = Script(false).Grip = 0f;
        if (stepOk)
            stepNote =
                $"closed fists refused for 2 s (death timer {heldRate:0.00}/s; {refusedNote}), fresh chord armed {armed:0.00} s then gives up ({squeezeRate:0.00}/s, timer {c.data.deathTimer:0.00})";
    }

    /// <summary>
    /// vr.105c (issue #437): passed out, the game's give-up prompt names the VR chord where its keyboard key was
    /// (InputGlyphPatch shows <see cref="GiveUpHold.Prompt"/> on the dying bar's InputIcon) and overlaps no text beside
    /// it. Both grips closed without the triggers get no cue for 0.25 s (no NeedsTwoHands buzz on a two-grip close,
    /// nothing before the dwell), then "Pull both triggers" (a Coach cue) at the hands within 1 s, one plate when both would stand in one place; interact stays up
    /// and the death timer stays under half the give-up rate. Three shots: the passed-out view (the reported grey
    /// screen), the prompt and the hint.
    /// </summary>
    IEnumerator GiveUpGripsNoTriggersStep()
    {
        var c = Character.localCharacter;
        if (!SandboxActions.PassOut())
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        Script(true).Grip = Script(false).Grip = 0f;
        Script(true).Trigger = Script(false).Trigger = 0f;
        yield return Until(() => c.data.fullyPassedOut, 6f, "never fully passed out");
        if (!stepOk)
            yield break;
        for (float end = Now + 3f; VRFade.Target >= 0.01f && Now < end; )
            yield return null;
        string fadeNote =
            VRFade.Target < 0.01f
                ? "view clear"
                : $"fade still {VRFade.Target:0.00} by {VRFade.Holder}";
        yield return Shot("vr-105c-passed-out");
        if (GiveUpPromptFault(out string promptNote, out var prompt) is { } fault)
        {
            Fail(fault);
            yield break;
        }
        yield return ShotAt(
            "vr-105c-give-up-prompt",
            prompt.transform.TransformPoint(prompt.textBounds.center)
        );
        // Open long enough for GiveUpHold to count the grips as opened since the pass-out.
        yield return Wait(0.2f);
        float mark = CueMark();
        float holdStart = Now;
        float t0 = Time.time;
        float d0 = c.data.deathTimer;
        Script(true).Grip = Script(false).Grip = 1f;
        yield return ExpectNoCue(true, mark, 0.25f);
        if (stepOk)
            yield return ExpectNoCue(false, mark, 0.25f);
        if (!stepOk)
            yield break;
        // Out of view in the spectate camera depending on the head; the hint shot carries the visual.
        yield return ExpectCue(true, DenyReason.Coach, mark, 1f, seen: false);
        string leftNote = cueNote;
        if (!stepOk)
            yield break;
        // Hands side by side: the left plate stands where both would, and the right hand's own steps aside.
        bool same =
            HintPlates.TryView(HintSlot.CoachLeft, out var told)
            && told.Text == GiveUpHold.TriggersHint;
        string rightNote = "told by the left hand's plate";
        if (!CueLog.Capture.Fired(false, DenyReason.Coach, mark, out string why))
        {
            if (!same || CueLog.Capture.Hand(false).PulseAt < mark)
                Fail($"Coach cue on the right hand: {why}, and the left hand's does not say it");
        }
        else
            rightNote = why;
        if (!stepOk)
            yield break;
        var rig = VRRig.Instance;
        if (rig != null)
            yield return ShotAt(
                "vr-105c-triggers-hint",
                (rig.Hand(true).position + rig.Hand(false).position) * 0.5f
            );
        // Held past the 1 s arming second: grips alone that armed the chord would hold interact by then.
        do
        {
            if (c.input.interactIsPressed)
            {
                Fail($"grips without triggers held interact {Now - holdStart:0.00} s in");
                yield break;
            }
            yield return null;
        } while (Now < holdStart + 1.5f);
        float heldRate = (c.data.deathTimer - d0) / Mathf.Max(Time.time - t0, 1e-3f);
        Script(true).Grip = Script(false).Grip = 0f;
        if (heldRate > GiveUpRate * 0.5f)
        {
            Fail(
                $"the death timer ran {heldRate:0.00}/s under grips without triggers (giving up runs {GiveUpRate:0.00}/s)"
            );
            yield break;
        }
        stepNote =
            $"{fadeNote}; {promptNote}; hint left {leftNote}, right {rightNote}; death timer {heldRate:0.00}/s";
    }

    /// <summary>vr.105c's prompt check: some InputIcon under the dying bar draws <see cref="GiveUpHold.Prompt"/>, and
    /// its letters overlap no other drawn text under the icon's parent (compared in the prompt's own plane, as they
    /// share a canvas). Null when it holds; <paramref name="note"/> names the icon, its font size and width.</summary>
    static string GiveUpPromptFault(out string note, out TMP_Text prompt)
    {
        note = null;
        prompt = null;
        var gui = GUIManager.instance;
        if (gui == null || gui.dyingBarObject == null)
            return "no GUIManager dying bar";
        var icons = gui.dyingBarObject.GetComponentsInChildren<InputIcon>(true);
        if (icons.Length == 0)
            return "no InputIcon under the dying bar";
        var seen = new List<string>();
        foreach (var icon in icons)
        {
            if (!icon.TryGetComponent(out TMP_Text text))
                continue;
            seen.Add(
                $"'{ScenePath(icon.transform)}' {(text.isActiveAndEnabled ? "drawn" : "hidden")} '{text.text}'"
            );
            if (text.isActiveAndEnabled && text.text == GiveUpHold.Prompt)
                prompt = text;
        }
        if (prompt == null)
            return "the give-up prompt does not name the VR chord: " + string.Join("; ", seen);
        var t = prompt.transform;
        var own = prompt.textBounds;
        note =
            $"prompt '{ScenePath(t)}' font {prompt.fontSize:0.#}, {t.TransformVector(own.size.x, 0f, 0f).magnitude:0.000} m wide";
        // An empty box overlaps nothing, so the overlap check below would pass blind.
        if (own.size.x <= 0f || own.size.y <= 0f)
            return $"the give-up prompt has no letters laid out ({note})";
        if (t.parent == null)
            return null;
        int compared = 0;
        var mine = new Rect(own.min.x, own.min.y, own.size.x, own.size.y);
        foreach (var other in t.parent.GetComponentsInChildren<TMP_Text>())
        {
            if (
                other == prompt
                || !other.isActiveAndEnabled
                || string.IsNullOrWhiteSpace(other.GetParsedText())
            )
                continue;
            var b = other.textBounds;
            var o = other.transform;
            Vector2 lo = new(float.MaxValue, float.MaxValue);
            Vector2 hi = new(float.MinValue, float.MinValue);
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? b.min.x : b.max.x,
                    (i & 2) == 0 ? b.min.y : b.max.y,
                    0f
                );
                Vector2 p = t.InverseTransformPoint(o.TransformPoint(corner));
                lo = Vector2.Min(lo, p);
                hi = Vector2.Max(hi, p);
            }
            if (mine.Overlaps(Rect.MinMaxRect(lo.x, lo.y, hi.x, hi.y)))
                return $"give-up prompt overlaps '{other.GetParsedText()}' ({note})";
            compared++;
        }
        note += $", clear of {compared} other text(s)";
        return null;
    }

    /// <summary>Death timer per game second while a passed-out player holds interact (Character.cs:1221).</summary>
    const float GiveUpRate = 0.33f;
}
