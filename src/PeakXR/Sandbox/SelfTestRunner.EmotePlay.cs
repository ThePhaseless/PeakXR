using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Emotes;
using PeakXR.Framework;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.UI.Wheels;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>Emotes played by hand from the emote wheel (#219 part b): arm suspension under each tracked-arms setting,
/// and the backflip fade.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Restoring: each step pins emote settings and puts them back through <see cref="bodyRestore"/>.</summary>
    IEnumerator EmotePlaySteps()
    {
        yield return Restoring("vr.582-emote-arms", 90f, EmotePlayArmsStep());
        yield return Restoring("vr.583-backflip-fade", 45f, EmotePlayFadeStep());
    }

    const string EmotePlayDead = "A_Scout_Emote_PlayDead";

    /// <summary>Most a tracked (unsuspended) drawn hand may sit off its controller during an emote, m.</summary>
    const float EmotePlayMaxHandGap = 0.06f;

    /// <summary>How long each emote is watched: past <c>EmoteState</c>'s 2.5 s safety net (EmotesFeature.cs:131).</summary>
    const float EmotePlayWatch = 2.6f;

    /// <summary>The game's slices sit 22.5 degrees off their own up (UIWheelSlice.cs offsetRotation); the hand steers
    /// by that turned direction (RadialWheels.Steer).</summary>
    const float EmotePlaySliceTurn = 22.5f;

    /// <summary>The backflip's launch, s after the emote starts (CharacterAnimations.cs:435): before it, no other
    /// fade owner (a comfort launch, the ragdoll) has a reason to darken the view.</summary>
    const float EmotePlayLaunch = 0.35f;

    /// <summary>The emote the last <see cref="EmotePlayPick"/> played, and when it started (<see cref="Now"/>).</summary>
    EmoteWheelData emotePlayData;
    float emotePlayStart;

    /// <summary><see cref="VRFade.Target"/> on the frame the emote started: <c>EmoteState.Begin</c> sets its hold
    /// synchronously, before the pick's hand move back delays the first read.</summary>
    float emotePlayStartFade;

    /// <summary>Whether a pick flipped the wheel's page (the game's own page button, not the laser).</summary>
    bool emotePlayFlipped;

    /// <summary>vr.582: under TrackedUnlessFullBody, AlwaysTracked and AlwaysAnimated with the default full-body list,
    /// then TrackedUnlessFullBody with the list naming the wheel emote, one wheel emote and the backflip are each picked
    /// by hand on the wheel. While each plays, <see cref="AvatarPoseDriver.ArmsSuspended"/> must equal Core
    /// <see cref="EmoteArms.SuspendArms"/>; unsuspended, tracked and still, each drawn hand stays on its controller
    /// on every frame the view shows (the backflip's own fade is black from its start to its end, vr.583, and one
    /// frame of the flip's turn-round under it read as still with the hands 0.21-0.27 m off);
    /// 2.6 s in, the arms are back on the controllers. The game ends an emote early once the body leaves the ground
    /// (CharacterAnimations.cs:278: the backflip launch), so suspension is judged only on frames it still plays.</summary>
    IEnumerator EmotePlayArmsStep()
    {
        var c = Character.localCharacter;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (EmotesFeature.Mode == null || driver == null || c.refs.ragdoll == null)
        {
            stepSkip = "avatar.emotes off, or no pose driver or ragdoll";
            yield break;
        }
        EmotePlayPin();
        string mode = EmotesFeature.Mode.Value;
        string list = EmotesFeature.FullBody.Value;
        bodyRestore += () =>
        {
            EmotesFeature.Mode.Value = mode;
            EmotesFeature.FullBody.Value = list;
        };
        var fails = new List<string>();
        var notes = new List<string>();
        if (!DrawnHands.Drawn)
            fails.Add("hands not drawn in VR");
        bool hand = !VRInput.LeftHanded;
        string wheelAnim = null;
        EmoteArmsMode[] modes =
        {
            EmoteArmsMode.TrackedUnlessFullBody,
            EmoteArmsMode.AlwaysTracked,
            EmoteArmsMode.AlwaysAnimated,
            EmoteArmsMode.TrackedUnlessFullBody,
        };
        for (int i = 0; i < modes.Length; i++)
        {
            EmotesFeature.Mode.Value = modes[i].ToString();
            // The last run lists the wheel emote as full-body, and so leaves the backflip off the list.
            bool listed = i == modes.Length - 1;
            EmotesFeature.FullBody.Value = listed ? wheelAnim : EmoteArms.DefaultFullBody;
            string label = listed ? $"{modes[i]}+list" : modes[i].ToString();
            yield return EmotePlayRun(hand, wheelAnim, label, true, fails, notes);
            if (!stepOk)
                yield break;
            wheelAnim ??= emotePlayData.anim;
            yield return EmotePlayRun(
                hand,
                EmotesFeature.PlayEmote.BackFlip,
                label,
                false,
                fails,
                notes
            );
            if (!stepOk)
                yield break;
        }
        if (emotePlayFlipped)
            notes.Add("pages were turned with the game's page button, not the laser");
        var all = string.Join("; ", notes);
        if (fails.Count > 0)
            Fail(string.Join("; ", fails) + " | " + all);
        else
            stepNote = all;
    }

    /// <summary>vr.583: with <c>Emotes.FadeDuringBackflip</c> on, the backflip picked on the wheel holds
    /// <see cref="VRFade.Target"/> at black within 0.3 s and lets go by 2.2 s; with it off, the emote never holds the
    /// fade (<see cref="EmoteState.Fading"/>) and the view stays clear up to the launch. The launch itself takes
    /// comfort.events' Launch treatment, which may fade, so the off leg's peak after it is only noted. Last, with it on
    /// again, the backflip picked 0.6 s into another emote: the game plays it with no flip (CharacterAnimations.cs:425,
    /// <c>!emoting</c>), so the emote must not hold the fade either (#403 F19).</summary>
    IEnumerator EmotePlayFadeStep()
    {
        var c = Character.localCharacter;
        if (EmotesFeature.FadeBackflip == null || c == null)
        {
            stepSkip = "avatar.emotes off, or no character";
            yield break;
        }
        EmotePlayPin();
        bool fade = EmotesFeature.FadeBackflip.Value;
        bodyRestore += () => EmotesFeature.FadeBackflip.Value = fade;
        bool hand = !VRInput.LeftHanded;
        string flip = EmotesFeature.PlayEmote.BackFlip;

        EmotesFeature.FadeBackflip.Value = true;
        yield return EmotePlayPick(hand, flip);
        if (!stepOk)
            yield break;
        float black = emotePlayStartFade >= 0.99f ? 0f : -1f;
        float cleared = -1f;
        float last = 0f;
        // The emote's own hold, not every owner's: the flip's launch brings comfort.events' return fade, which had
        // risen to 0.23 by 2.2 s in one run after the emote's fade had cleared at 1.2 s, and any other owner's fade
        // overlapping the flip would keep the view from clearing. Judged on the frame the emote let go of its hold.
        var onState = c.GetComponent<EmoteState>();
        bool ownHeld = onState != null && onState.Fading;
        float ownCleared = -1f;
        while (Now - emotePlayStart < 2.2f)
        {
            float t = Now - emotePlayStart;
            last = VRFade.Target;
            if (black < 0f && last >= 0.99f)
                black = t;
            else if (black >= 0f && cleared < 0f && last < 0.05f)
                cleared = t;
            bool fading = onState != null && onState.Fading;
            ownHeld |= fading;
            if (ownHeld && !fading && ownCleared < 0f)
                ownCleared = t;
            yield return null;
        }
        last = VRFade.Target;
        bool ownLate = onState != null && onState.Fading;
        var on = F(
            $"on: black {(black < 0f ? "never" : $"at {black:0.00} s")}, clear {(cleared < 0f ? "never" : $"at {cleared:0.00} s")} (all fade owners), the emote's own fade {(!ownHeld ? "never held" : ownLate ? "still held" : $"let go at {ownCleared:0.00} s")}, {last:0.00} at 2.2 s asked by {VRFade.Holder}"
        );

        EmotesFeature.FadeBackflip.Value = false;
        // The first flip launches the body. With ComfortEvents.Launch on ThirdPerson (no longer the default) the chase
        // view stays until the body lands and comes back through a fade. The fix3 runs picked the off flip about 1.5 s after the
        // landing, still in the chase view (eyes u 0.55), and its return fade read 1.00 from the flip's start. Start
        // the off leg on the body with the view clear for a second.
        float settled = Now;
        float clearSince = -1f;
        while (Now - settled < 6f && (clearSince < 0f || Now - clearSince < 1f))
        {
            bool clear = RigDriver.ViewOnBody && !RigDriver.EventDetach && VRFade.Target < 0.05f;
            clearSince = clear ? (clearSince < 0f ? Now : clearSince) : -1f;
            yield return null;
        }
        settled = Now - settled;
        bool startClear = clearSince >= 0f;
        yield return EmotePlayPick(hand, flip);
        if (!stepOk)
            yield break;
        var state = c.GetComponent<EmoteState>();
        bool emoteFaded = state != null && state.Fading;
        float before = emotePlayStartFade;
        float after = 0f;
        while (Now - emotePlayStart < 1.5f)
        {
            float target = VRFade.Target;
            emoteFaded |= state != null && state.Fading;
            if (Now - emotePlayStart < EmotePlayLaunch)
                before = Mathf.Max(before, target);
            else
                after = Mathf.Max(after, target);
            yield return null;
        }

        EmotesFeature.FadeBackflip.Value = true;
        var mid = new EmotePlayMid();
        yield return EmotePlayMidLeg(hand, mid);
        if (!stepOk)
            yield break;
        var note = F(
            $"{on}; off: {(startClear ? $"on the body and clear after {settled:0.0} s" : $"view not back on the body and clear in 6 s (fade {VRFade.Target:0.00}, detached {RigDriver.EventDetach})")}, the emote's own fade {(emoteFaded ? "held" : "never held")}, peak {before:0.00} before the launch, {after:0.00} after it (all fade owners); {mid.Note()}"
        );
        if (black < 0f || black > 0.3f)
            Fail("the backflip did not fade to black within 0.3 s with the setting on: " + note);
        else if (!ownHeld)
            Fail("the backflip never held its own fade with the setting on: " + note);
        else if (ownLate || ownCleared < 0f)
            Fail("the backflip fade had not cleared by 2.2 s: " + note);
        else if (emoteFaded)
            Fail("the backflip faded with the setting off: " + note);
        else if (!startClear)
            Fail(
                "could not set up: the off leg never started from a clear view on the body: " + note
            );
        else if (before >= 0.05f)
            Fail(
                "the view darkened before the launch with the setting off (not the emote's own hold): "
                    + note
            );
        else if (mid.Other == null || !mid.Emoting)
            Fail("could not set up: no other emote played before the mid-emote backflip: " + note);
        else if (!mid.Reached)
            Fail("could not set up: the mid-emote backflip never reached the game: " + note);
        else if (mid.Flipped)
            Fail(
                "could not set up: the mid-emote backflip flipped, so no emote window held it: "
                    + note
            );
        else if (mid.Faded)
            Fail(
                "a backflip picked inside another emote's window held the fade with no flip: "
                    + note
            );
        else
            stepNote = note;
    }

    /// <summary>What vr.583's mid-emote leg saw.</summary>
    sealed class EmotePlayMid
    {
        /// <summary>The emote played first, straight through the game's call, or null when the wheel has none.</summary>
        public string Other;

        /// <summary>The game counted it as emoting when the hand let go of the backflip.</summary>
        public bool Emoting;

        /// <summary><c>sinceEmoteStart</c> then, and once the pick was done: lower after means the backflip's RPC ran
        /// (CharacterAnimations.cs:431).</summary>
        public float SinceBefore = -1f;
        public float SinceAfter = -1f;
        public bool Faded;
        public bool Airborne;

        /// <summary>The game started its BackflipRoutine for the pick (<see cref="SelfTestBackflipProbe"/>). Leaving
        /// the ground is no sign of it: the backflip animation alone lifts the body about a metre with no flip.</summary>
        public bool Flipped;
        public float Peak;

        public bool Reached => SinceBefore >= 0f && SinceAfter >= 0f && SinceAfter < SinceBefore;

        public string Note() =>
            FormattableString.Invariant(
                $"mid-emote: '{Other ?? "none"}' first, emoting at the release {Emoting}, sinceEmoteStart {SinceBefore:0.00} -> {SinceAfter:0.00} s, the game's flip {(Flipped ? "ran" : "never ran")}, left the ground {Airborne}, the emote's own fade {(Faded ? "held" : "never held")}, peak {Peak:0.00} (all fade owners)"
            );
    }

    /// <summary>vr.583's last leg: another wheel emote played through the game's own call, 0.6 s later the backflip
    /// picked on the wheel, then 1.5 s watched.</summary>
    IEnumerator EmotePlayMidLeg(bool hand, EmotePlayMid mid)
    {
        var c = Character.localCharacter;
        var emoting = EmotesFeature.PlayEmote.Emoting;
        var since = GameMember.Field<CharacterAnimations, float>("sinceEmoteStart");
        var play = GameMember.Delegate<Action<CharacterAnimations, string>>(
            typeof(CharacterAnimations),
            "PlayEmote",
            new[] { typeof(string) }
        );
        mid.Other = EmotePlayOther();
        IEnumerator First()
        {
            if (mid.Other == null)
                yield break;
            play(c.refs.animations, mid.Other);
            yield return WaitFor(() => emoting(c.refs.animations), 1f);
            // Well inside the game's 2 s window, and long enough that the backflip's restart shows.
            yield return Wait(0.6f);
            mid.Emoting = emoting(c.refs.animations);
            mid.SinceBefore = since(c.refs.animations);
        }
        int flips = SelfTestBackflipProbe.Count;
        yield return EmotePlayPick(hand, EmotesFeature.PlayEmote.BackFlip, First);
        if (!stepOk)
            yield break;
        mid.SinceAfter = since(c.refs.animations);
        var state = c.GetComponent<EmoteState>();
        while (Now - emotePlayStart < 1.5f)
        {
            mid.Faded |= state != null && state.Fading;
            mid.Airborne |= c.data.sinceGrounded > 0.2f;
            mid.Peak = Mathf.Max(mid.Peak, VRFade.Target);
            yield return null;
        }
        mid.Flipped = SelfTestBackflipProbe.Count != flips;
    }

    /// <summary>The first wheel emote that is neither Play Dead nor the backflip, or null.</summary>
    static string EmotePlayOther()
    {
        var gui = GUIManager.instance;
        var wheel =
            gui != null && gui.emoteWheel != null
                ? gui.emoteWheel.GetComponentInChildren<EmoteWheel>(true)
                : null;
        if (wheel == null)
            return null;
        foreach (var d in wheel.data)
        {
            if (d != null && d.anim != EmotePlayDead && d.anim != EmotesFeature.PlayEmote.BackFlip)
                return d.anim;
        }
        return null;
    }

    /// <summary>Turns the gesture emotes off for the step (a raised hand can wave, a fist thumbs-up, which would
    /// replace the emote under test) and puts the wheel back on the page it showed.</summary>
    void EmotePlayPin()
    {
        bool gestures = EmotesFeature.Gestures.Value;
        var gui = GUIManager.instance;
        var wheel =
            gui != null && gui.emoteWheel != null
                ? gui.emoteWheel.GetComponentInChildren<EmoteWheel>(true)
                : null;
        var page = GameMember.Field<EmoteWheel, int>("page");
        int shown = wheel != null ? page(wheel) : 0;
        EmotesFeature.Gestures.Value = false;
        emotePlayFlipped = false;
        bodyRestore += () =>
        {
            EmotesFeature.Gestures.Value = gestures;
            // The wheel is shut by now; its next OnEnable re-inits the slices from this page (EmoteWheel.cs:44-58).
            if (wheel != null)
                page(wheel) = shown;
        };
    }

    /// <summary>One emote played from the wheel, then watched for <see cref="EmotePlayWatch"/> s. Frames 0.3-1.5 s in
    /// that the game still plays it are judged; <paramref name="wheel"/> needs judged tracked frames when the arms are
    /// expected tracked (a backflip leaves the ground, so it may have none).</summary>
    IEnumerator EmotePlayRun(
        bool hand,
        string anim,
        string label,
        bool wheel,
        List<string> fails,
        List<string> notes
    )
    {
        var c = Character.localCharacter;
        var driver = AvatarPoseDriver.Of(c);
        var emoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        yield return EmotePlayPick(hand, anim);
        if (!stepOk)
            yield break;
        anim = emotePlayData.anim;
        bool expect = EmoteArms.SuspendArms(
            EmoteArms.ParseMode(EmotesFeature.Mode.Value),
            anim,
            EmotesFeature.FullBody.Value
        );
        var hip = c.refs.hip != null ? c.refs.hip.Rig : null;
        var endOfFrame = new WaitForEndOfFrame();
        int frames = 0,
            wrong = 0,
            judged = 0,
            unjudged = 0,
            hidden = 0;
        float firstWrong = -1f,
            firstFrame = -1f,
            lastFrame = -1f,
            worst = 0f,
            worstAt = -1f,
            hiddenGap = 0f,
            suspendedGap = 0f;
        while (Now - emotePlayStart < EmotePlayWatch)
        {
            // The drawn bones are posed late in the frame (DrawnHands).
            yield return endOfFrame;
            float t = Now - emotePlayStart;
            if (t < 0.3f || t > 1.5f || !emoting(c.refs.animations))
                continue;
            if (frames++ == 0)
                firstFrame = t;
            lastFrame = t;
            bool suspended = driver.ArmsSuspended;
            if (suspended != expect)
            {
                wrong++;
                if (firstWrong < 0f)
                    firstWrong = t;
            }
            bool still =
                c.data.isGrounded && (hip == null || hip.linearVelocity.sqrMagnitude <= 0.09f);
            bool tracked = !suspended && driver.ArmWeight >= 1f && still;
            bool black = FadeView.Alpha >= 0.99f;
            for (int s = 0; s < 2; s++)
            {
                if (!EmotePlayHandGap(c, driver, s == 0, out float gap))
                    continue;
                if (tracked && black)
                {
                    hidden++;
                    hiddenGap = Mathf.Max(hiddenGap, gap);
                }
                else if (tracked)
                {
                    judged++;
                    if (gap > worst)
                    {
                        worst = gap;
                        worstAt = t;
                    }
                }
                else if (suspended)
                    suspendedGap = Mathf.Max(suspendedGap, gap);
                else
                    unjudged++;
            }
        }
        bool stuck = driver.ArmsSuspended;
        string run = $"{label} {anim}";
        notes.Add(
            F(
                $"{run}: suspend {expect} expected, {frames} playing frames from {firstFrame:0.00} to {lastFrame:0.00} s, {wrong} off; tracked hand gap max {worst:0.000} m at {worstAt:0.00} s over {judged} hand frames ({unjudged} moving or limp, not judged; {hidden} under a black view, not judged, at most {hiddenGap:0.000} m); suspended hand gap max {suspendedGap:0.000} m; suspended at {EmotePlayWatch:0.0} s {stuck}"
            )
        );
        if (frames == 0)
            fails.Add($"{run}: no frame of the emote playing 0.3-1.5 s in");
        if (wrong > 0)
            fails.Add(
                F(
                    $"{run}: arms suspended {!expect} on {wrong} of {frames} frames from {firstWrong:0.00} s, EmoteArms.SuspendArms says {expect}"
                )
            );
        if (worst > EmotePlayMaxHandGap)
            fails.Add(
                F(
                    $"{run}: a tracked drawn hand {worst:0.000} m off its controller > {EmotePlayMaxHandGap:0.00} m"
                )
            );
        if (wheel && !expect && judged == 0)
            fails.Add($"{run}: no tracked, still frame to judge the hands on");
        if (stuck)
            fails.Add(
                F($"{run}: arms still suspended {EmotePlayWatch:0.0} s after the emote began")
            );
    }

    /// <summary>
    /// Opens the emote wheel on <paramref name="hand"/>, hovers the slice playing <paramref name="anim"/> (null: the
    /// first emote on the page shown that is neither Play Dead nor the backflip) by moving the hand across it, and lets
    /// go. Sets <see cref="emotePlayData"/> and <see cref="emotePlayStart"/>, and brings the hand back to where it was.
    /// A wrong hover is taken back to the centre before the release: Play Dead would fall for 3 s.
    /// <paramref name="beforeRelease"/> runs with the slice hovered, just before the hand lets go.
    /// </summary>
    IEnumerator EmotePlayPick(bool hand, string anim, Func<IEnumerator> beforeRelease = null)
    {
        emotePlayData = null;
        var c = Character.localCharacter;
        var gui = GUIManager.instance;
        var rig = VRRig.Instance;
        if (gui == null || gui.emoteWheel == null || rig == null)
        {
            Fail("no GUIManager emote wheel or rig");
            yield break;
        }
        var emoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        // The backflip only launches from a standing, conscious body not already emoting (CharacterAnimations.cs:426).
        yield return Until(
            () =>
                c.data.isGrounded
                && c.data.fallSeconds <= 0f
                && c.data.fullyConscious
                && !emoting(c.refs.animations),
            6f,
            "not standing still before the emote"
        );
        if (!stepOk)
            yield break;
        var start = Script(hand).Position;
        Script(hand).Secondary = true;
        yield return Until(() => gui.emoteWheel.activeInHierarchy, 2f, "emote wheel did not open");
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        var wheel = gui.emoteWheel.GetComponentInChildren<EmoteWheel>(true);
        var sliceData = GameMember.Field<EmoteWheelSlice, EmoteWheelData>("emoteData");
        var slice = wheel != null ? EmotePlaySlice(wheel, anim, sliceData) : null;
        if (slice == null && wheel != null && anim != null && EmotePlayFlip(wheel, anim))
        {
            yield return null;
            slice = EmotePlaySlice(wheel, anim, sliceData);
        }
        if (slice == null)
        {
            Script(hand).Secondary = false;
            Fail($"no '{anim ?? "wheel emote"}' slice on the emote wheel");
            yield break;
        }
        var want = sliceData(slice);
        var chosenEmote = GameMember.Field<EmoteWheel, EmoteWheelData>("chosenEmoteData");
        // Most of the way across the drawn ring (WheelSize is its outer diameter), along the slice's steer direction.
        float travel = UIWheelsFeature.Size.Value * 0.5f * 0.85f;
        var across =
            Quaternion.AngleAxis(EmotePlaySliceTurn, slice.transform.forward) * slice.transform.up;
        yield return MoveTrack(
            hand,
            start + rig.Origin.InverseTransformVector(across * travel),
            0.3f
        );
        yield return Wait(0.3f);
        var chosen = chosenEmote(wheel);
        if (chosen != want)
        {
            yield return MoveTrack(hand, start, 0.3f);
            yield return Wait(0.3f);
            Script(hand).Secondary = false;
            Fail(
                $"the hand hovered '{(chosen != null ? chosen.anim : "nothing")}', not '{want.anim}' (now '{(chosenEmote(wheel) != null ? chosenEmote(wheel).anim : "nothing")}' at the release)"
            );
            yield break;
        }
        if (beforeRelease != null)
            yield return beforeRelease();
        Script(hand).Secondary = false;
        yield return Until(
            () => !gui.emoteWheel.activeInHierarchy,
            1f,
            "emote wheel did not close"
        );
        if (!stepOk)
            yield break;
        yield return Until(() => emoting(c.refs.animations), 1f, $"'{want.anim}' did not start");
        if (!stepOk)
            yield break;
        emotePlayStart = Now;
        emotePlayStartFade = VRFade.Target;
        emotePlayData = want;
        // Back to the rest the wheel opened at, before the 0.3 s mark the judges start at.
        yield return MoveTrack(hand, start, 0.2f);
    }

    /// <summary>The slice on the wheel's current page playing <paramref name="anim"/>, or with null the first other
    /// emote (not Play Dead or the backflip).</summary>
    static EmoteWheelSlice EmotePlaySlice(
        EmoteWheel wheel,
        string anim,
        AccessTools.FieldRef<EmoteWheelSlice, EmoteWheelData> data
    )
    {
        foreach (var slice in wheel.slices)
        {
            var d = slice != null ? data(slice) : null;
            if (d == null)
                continue;
            if (
                anim != null
                    ? d.anim == anim
                    : d.anim != EmotePlayDead && d.anim != EmotesFeature.PlayEmote.BackFlip
            )
                return slice;
        }
        return null;
    }

    /// <summary>Turns the open wheel to the page holding <paramref name="anim"/> with its own page buttons
    /// (EmoteWheel.cs:68-83; slices show data[slice + 8 * page]). False when no page holds it.</summary>
    bool EmotePlayFlip(EmoteWheel wheel, string anim)
    {
        int at = -1;
        for (int i = 0; i < wheel.data.Length && at < 0; i++)
            if (wheel.data[i] != null && wheel.data[i].anim == anim)
                at = i;
        if (at < 0 || wheel.slices.Length == 0)
            return false;
        var page = GameMember.Field<EmoteWheel, int>("page");
        int target = at / wheel.slices.Length;
        for (int i = 0; i < wheel.pages && page(wheel) != target; i++)
            (page(wheel) < target ? wheel.nextButton : wheel.prevButton).onClick.Invoke();
        emotePlayFlipped = true;
        return page(wheel) == target;
    }

    /// <summary>The drawn hand's grip off its controller, m, by vr.08's measure (<see cref="JudgeDrawnHand"/>).
    /// False when there is nothing to measure, or the controller is past the drawn arm's reach.</summary>
    static bool EmotePlayHandGap(Character c, AvatarPoseDriver driver, bool left, out float gap)
    {
        gap = 0f;
        var parts = c.refs.ragdoll.partDict;
        var pose = driver.Pose;
        var rig = driver.HandRigOf(left);
        if (
            !DrawnHands.Drawn
            || rig == null
            || !(left ? pose.HasLeftHand : pose.HasRightHand)
            || !parts.TryGetValue(left ? BodypartType.Arm_L : BodypartType.Arm_R, out var upper)
            || !parts.TryGetValue(left ? BodypartType.Elbow_L : BodypartType.Elbow_R, out var fore)
            || !parts.TryGetValue(left ? BodypartType.Hand_L : BodypartType.Hand_R, out var hand)
        )
            return false;
        var controller = left ? pose.LeftHandPosition : pose.RightHandPosition;
        var shoulder = upper.transform.position;
        var elbow = fore.transform.position;
        float arm =
            Vector3.Distance(shoulder, elbow) + Vector3.Distance(elbow, hand.transform.position);
        if (Vector3.Distance(shoulder, controller) >= ArmReach.DrawnReach(arm) - 0.03f)
            return false;
        rig.ControllerToBone(out var lp, out var lr);
        var proxy = DrawnHands.DrawnBone(hand.transform);
        gap = Vector3.Distance(
            proxy.position - proxy.rotation * (Quaternion.Inverse(lr) * lp) * DrawnHands.Factor,
            controller
        );
        return true;
    }
}
