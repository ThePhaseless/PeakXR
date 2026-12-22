using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Emotes;
using PeakXR.Framework;
using PeakXR.Interact.Ping;
using PeakXR.UI.Affordances;
using PeakXR.UI.Controllers;
using PeakXR.UI.Spatial;
using PeakXR.UI.Wheels;
using PeakXR.Voice;
using PeakXR.VR;
using PeakXR.XRInput;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>Steps owned by WP6 (talk, ping, menus, prompts). Already wired into <c>HandSteps</c> after the
/// affordance steps, so the package adds steps here and never edits the step list.</summary>
internal sealed partial class SelfTestRunner
{
    IEnumerator CommsSteps()
    {
        // ---- WP6 slice A: ping and voice
        yield return HandStep("vr.110-ping", 25f, PingAimStep());
        yield return Restoring("vr.111-ping-refused", 40f, PingRefusedStep());
        yield return HandStep("vr.112-ptt", 25f, PushToTalkStep());
        yield return HandStep("vr.444-talk-fist-no-interact", 20f, TalkFistNoInteractStep());
        yield return HandStep("vr.113-mute", 25f, PalmMuteStep());
        yield return HandStep("vr.188-ptt-button", 20f, PushToTalkButtonStep());
        // ---- end WP6 slice A
        // ---- WP6 slice B: emotes, pause, spectate
        yield return HandStep("vr.114-emote-refused", 20f, EmoteRefusedStep());
        yield return HandStep("vr.115-gesture-emote", 20f, GestureEmoteStep());
        yield return HandStep("vr.117-pause-refused", 20f, PauseRefusedStep());
        yield return HandStep("vr.185-menu-recenter", 20f, MenuRecenterStep());
        yield return HandStep("vr.248-menu-follow-text", 75f, MenuFollowTextStep());
        yield return HeadPlacedSteps();
        yield return PromptGlyphSteps();
        // ---- WP6 gap round: ping
        yield return HandStep("vr.123-ping-dotted", 20f, PingDottedStep());
        yield return HandStep("vr.124-button-ping-preview", 25f, ButtonPingPreviewStep());
        yield return HandStep("vr.124b-rest-touch-hint", 25f, RestTouchHintStep());
        yield return HandStep("vr.461-point-squeeze-no-ping", 20f, PointSqueezeNoPingStep());
        yield return HandStep("vr.462-empty-drop-cue", 15f, EmptyDropCueStep());
        yield return HandStep("vr.448-ping-aim-open-point", 25f, PingAimOpenPointStep());
        // ---- WP6 gap round: wheels
        yield return WheelGapSteps();
    }

    // ================================================================ WP6 gap round: ping

    /// <summary>Ground items within this distance of the body can be in reach of a pointing grip's interact.</summary>
    const float StrayItemRadius = 3f;

    /// <summary>
    /// A pointing grip interacts with what the hand points at, as interact.physical intends. vr37's vr.110 aimed at the
    /// ground where an earlier step's Compass lay (dropped at the end of use.Compass and never swept) and picked it
    /// up. The ping steps start from clear ground: world items near the body that no step holds are removed, each one
    /// logged.
    /// </summary>
    static void ClearStrayItems()
    {
        var c = Character.localCharacter;
        if (c == null)
            return;
        foreach (var item in FindObjectsByType<Item>(FindObjectsSortMode.None))
        {
            if (
                item.itemState != ItemState.Ground
                || Vector3.Distance(item.transform.position, c.Center) > StrayItemRadius
            )
                continue;
            var view = item.GetComponent<Photon.Pun.PhotonView>();
            if (view == null || !(view.IsMine || Photon.Pun.PhotonNetwork.IsMasterClient))
                continue;
            Plugin.Log.LogInfo(
                $"[selftest] ping steps: removed stray {item.name} {Vector3.Distance(item.transform.position, c.Center):0.0} m from the body"
            );
            Photon.Pun.PhotonNetwork.Destroy(item.gameObject);
        }
    }

    /// <summary>vr.123: the thumb resting on the ping button, its hand aimed at the ground ahead, draws the aim as a row
    /// of dots from the hand to the landing mark (<see cref="PingPreview.RayDots"/>, <see cref="PingMarkShown"/>), not
    /// a solid line; aiming alone refuses nothing.</summary>
    IEnumerator PingDottedStep()
    {
        ClearStrayItems();
        if (!PingButtonHand(out bool left))
            yield break;
        if (!RestShowsPreview(left))
        {
            stepSkip = "Steam Frame: touch alone shows no ping preview (#438); vr.124b checks it";
            yield break;
        }
        var aim = PingGround();
        float mark = CueMark();
        yield return ButtonAim(left, aim, 0.5f);
        int dots = PingPreview.RayDots;
        bool landing = PingMarkShown(out _, out var markHow);
        // The dots and landing mark are thin, so no pixel proof: PingPreview's own counts and the reticle's pose.
        RecordOnly("ping dots from PingPreview's own state");
        yield return ShotAt("vr-123-ping-dotted", aim);
        Script(left).SecondaryTouch = false;
        yield return ExpectNoCue(left, mark, 0f);
        if (!stepOk)
            yield break;
        var note =
            $"{dots} ray dots, landing {markHow} {landing}, from the {(PingPreview.FromLeft ? "left" : "right")} hand";
        if (dots < 3 || !landing || PingPreview.FromLeft != left)
            Fail(note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.124: the thumb resting on the layout's ping button (Ping, off-hand B/Y tap in BindingTable.Default) shows the
    /// aim preview from the hand a tap pings from (<c>PingRules.ButtonHandLeft</c>); the tap pings
    /// (<c>_timeLastPinged</c>, PointPinger.cs:68-71) with a contact tick and no refusal. A long press (the emote
    /// wheel on the same button) hides the preview until the thumb lets go.
    /// </summary>
    IEnumerator ButtonPingPreviewStep()
    {
        ClearStrayItems();
        var pinger = LocalPinger();
        if (pinger == null || PingInput.LastPinged == null)
        {
            stepSkip = "no PointPinger or interact.ping not installed";
            yield break;
        }
        if (
            !ControllerLabels.ForAction(
                VRAction.Ping,
                VRInput.LeftHanded,
                LocalHold.ItemInLeftHand,
                out bool button,
                out var control
            )
            || control != VRControl.Secondary
        )
        {
            stepSkip = "the layout's ping is not on an upper face button";
            yield break;
        }
        if (!RestShowsPreview(button))
        {
            stepSkip = "Steam Frame: touch alone shows no ping preview (#438); vr.124b checks it";
            yield break;
        }
        // The game reticle marks the preview's end (the default, pinned again in case a run changed it).
        var cfg = UI.World.UIWorldFeature.Settings;
        if (cfg != null && cfg.Reticle.Value != UI.World.ReticleMode.Hand)
        {
            var was = cfg.Reticle.Value;
            cfg.Reticle.Value = UI.World.ReticleMode.Hand;
            OnRestore(() => cfg.Reticle.Value = was);
        }
        // No hand points, so the tap aims from the button's own hand.
        bool aimLeft = button;
        var rig = VRRig.Instance;
        var aim = PingGround();
        yield return PingCooldownOver(pinger);
        Script(button).SecondaryTouch = true;
        for (float until = Now + 0.4f; Now < until; )
        {
            AimHand(rig, aimLeft, aim);
            yield return null;
        }
        bool previewed = PingInput.ButtonAiming(out bool fromLeft) && PingMarkShown(out _, out _);
        int dots = PingPreview.RayDots;
        // The end mark reads at least as well as the old 1.2 deg dot.
        var root = UI.World.HudSplit.ReticleRoot;
        bool edged = false;
        float markDeg =
            root != null && UI.World.HudSplit.ReticleShown
                ? ReticleDegrees(
                    root,
                    rig.Head.position,
                    UI.World.HudSplit.ReticlePoint,
                    out _,
                    out edged
                )
                : 0f;
        string markNote = F($"end reticle {markDeg:0.00} deg, dark edge {edged}");
        RecordOnly("ping preview from PingPreview's own state");
        yield return ShotAt("vr-124-button-ping-preview", aim);
        Affordance.ResetGate();
        float mark = CueMark();
        float gameMark = Time.time;
        var oldMarker = PingMarker(pinger);
        Script(button).Secondary = true;
        for (float until = Now + 0.15f; Now < until; )
        {
            AimHand(rig, aimLeft, aim);
            yield return null;
        }
        Script(button).Secondary = false;
        yield return Until(
            () => PingInput.LastPinged(pinger) >= gameMark,
            2f,
            "the button tap did not ping (PointPinger._timeLastPinged unchanged)"
        );
        if (!stepOk)
            yield break;
        var landing = PingLanding(pinger, oldMarker, aim, aimLeft, out float landed);
        if (landing != null)
        {
            Fail("button tap: " + landing);
            yield break;
        }
        yield return ExpectFeel(aimLeft, CueFeel.Contact, mark);
        string feel = cueNote;
        yield return ExpectNoCue(aimLeft, mark, 0.3f);
        if (!stepOk)
            yield break;
        float tapped = PingInput.LastPinged(pinger);

        // The long press opens the emote wheel instead: the preview goes and stays gone while the thumb rests.
        Script(button).Secondary = true;
        yield return Wait(new ActionMapper().LongPressSeconds + 0.2f);
        bool hiddenHeld = !PingInput.ButtonAiming(out _);
        var gui = GUIManager.instance;
        bool wheelOpened = gui != null && gui.emoteWheel != null && gui.emoteWheel.activeSelf;
        Script(button).Secondary = false;
        yield return Wait(0.2f);
        bool hiddenAfter = !PingInput.ButtonAiming(out _);
        Script(button).SecondaryTouch = false;
        yield return Wait(0.3f);
        // The long press is the emote wheel's, never a second ping (cooldown 0 in the prefab, so one would show).
        if (PingInput.LastPinged(pinger) != tapped)
        {
            Fail("the emote long press on the ping button also pinged");
            yield break;
        }

        var note =
            $"preview {previewed} from the {(fromLeft ? "left" : "right")} hand ({dots} dots), pinged {landed:0.00} m from the aim; {feel}; "
            + $"long press hid it {hiddenHeld}, still hidden after {hiddenAfter}, opened the emote wheel {wheelOpened}; {markNote}";
        if (!previewed || fromLeft != aimLeft)
            Fail(
                "no aim preview from the tap's hand while the thumb rested on the button: " + note
            );
        else if (markDeg < MinReticleDegrees || !edged)
            Fail(
                F(
                    $"the preview's end reticle is under {MinReticleDegrees:0.00} deg or has no dark edge: "
                ) + note
            );
        else if (!hiddenHeld || !hiddenAfter)
            Fail("the preview stayed on through the emote long press: " + note);
        else if (!wheelOpened)
            Fail("the long press on the ping button did not open the emote wheel: " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.461: the old finger gun (grip closed, index straight, thumb lifted) on an empty hand aimed at clear ground,
    /// then a full trigger squeeze. Ping is a button only: no aim preview shows and no ping goes out
    /// (<c>PointPinger._timeLastPinged</c> unchanged), and nothing is refused.
    /// </summary>
    IEnumerator PointSqueezeNoPingStep()
    {
        ClearStrayItems();
        var pinger = LocalPinger();
        if (pinger == null || PingInput.LastPinged == null)
        {
            stepSkip = "no PointPinger or interact.ping not installed";
            yield break;
        }
        bool left = VRInput.LeftHanded;
        var aim = PingGround();
        yield return PingCooldownOver(pinger);
        float before = PingInput.LastPinged(pinger);
        float mark = CueMark();
        int emotes = GestureEmotes.PlayCount;
        yield return PointAim(left, aim, 0.5f);
        // The ray dots too: with the game reticle at the hand, a ground hit draws no PeakXR dot.
        bool preview = PingPreview.DotShown || PingPreview.RayDots > 0;
        yield return PointSqueeze(left, aim);
        yield return Wait(0.5f);
        bool pinged = PingInput.LastPinged(pinger) != before;
        yield return GripTo(left, 0f, 0.1f);
        string emoted =
            GestureEmotes.PlayCount != emotes ? $", emote {GestureEmotes.LastPlayed} played" : "";
        yield return ExpectNoCue(left, mark, 0f);
        if (!stepOk)
        {
            failNote += emoted;
            yield break;
        }
        var note = $"aim preview {preview}, pinged {pinged}{emoted}";
        if (preview || pinged)
            Fail("pointing and squeezing the trigger still pings: " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.462 (#130): a tap on the drop button with nothing in hand. The game ignores it (CharacterItems.cs:259), and
    /// it is the same button as the other hand's ping, so it gets NothingHeld at that hand, and no ping goes out. An
    /// item with <c>UIData.canDrop</c> off gets CantDrop and stays in the hand. No line of the label is under
    /// <see cref="ReadableText.MinDegrees"/> (#459).
    /// </summary>
    IEnumerator EmptyDropCueStep()
    {
        ClearStrayItems();
        var pinger = LocalPinger();
        if (pinger == null || PingInput.LastPinged == null)
        {
            stepSkip = "no PointPinger or interact.ping not installed";
            yield break;
        }
        yield return DropHeld();
        if (HeldItem() != null)
        {
            Fail("leftover: a hand still holds something after the drop");
            yield break;
        }
        if (
            !ButtonName.TryParse(
                Interact.InteractConfig.Instance.DropButton,
                VRInput.LeftHanded,
                out bool left,
                out var control
            )
            || control != VRControl.Secondary
        )
        {
            stepSkip = "Interaction.DropButton is not an upper button";
            yield break;
        }
        yield return PingCooldownOver(pinger);
        float before = PingInput.LastPinged(pinger);
        Affordance.ResetGate();
        LookAtHand(left);
        yield return Wait(0.3f);
        float mark = CueMark();
        yield return TapDrop();
        yield return ExpectCue(left, DenyReason.NothingHeld, mark);
        // The label names the ping button and side for the controller in hand (#448); it is forced, so it shows on
        // every firing, not only NothingHeld's first.
        string labelNote = "";
        if (stepOk)
        {
            ControllerLabels.ForAction(
                VRAction.Ping,
                VRInput.LeftHanded,
                LocalHold.ItemInLeftHand,
                out bool pingLeft,
                out var pingControl
            );
            string device = XRInputSampler.ControllerName(pingLeft);
            string glyph =
                XRInputSampler.ControllerUsages(pingLeft).Length > 0
                    ? ControllerGhosts.PrintedGlyph(pingControl, pingLeft)
                    : null;
            string want =
                glyph != null
                    ? ReadableText.LiftSmall(
                        DenyText.NothingHeld(pingLeft, glyph),
                        AffordanceRuntime.HintDegrees
                    )
                    : null;
            string frameName = pingLeft ? "Ping: left D-PAD UP" : "Ping: right B/X/Y";
            if (want != null)
                yield return WaitFor(
                    () => AffordanceRuntime.LabelShown && AffordanceRuntime.LabelText == want,
                    0.5f
                );
            // A Steam Frame always prints its face buttons, so a missing name there is the regression to catch.
            if (want == null && ControllerProfiles.IsSteamFrame(device))
                Fail(
                    $"no printed ping button on a Steam Frame ('{device}'), expected '{frameName}'"
                );
            // No printed ping button (Vive wand, WMR) or no device: the stock first-time hint, nothing to compare.
            else if (want == null)
                labelNote = $"; no printed ping button on {device ?? "no device"}, stock hint";
            else if (!AffordanceRuntime.LabelShown || AffordanceRuntime.LabelText != want)
                Fail(
                    $"NothingHeld label reads '{AffordanceRuntime.LabelText ?? "none"}' (shown {AffordanceRuntime.LabelShown}), not '{want}' for '{device ?? "no device"}'"
                );
            else if (
                ControllerProfiles.IsSteamFrame(device)
                && !want.Contains(frameName, System.StringComparison.Ordinal)
            )
                Fail($"NothingHeld label on a Steam Frame does not read '{frameName}': '{want}'");
            else
            {
                // The label's mesh follows its text at the next render.
                yield return null;
                var label = AffordanceRuntime.Label;
                GlyphEms(label, out float least, out float most);
                float small = ReadableText.Degrees(
                    least * Mathf.Abs(label.transform.lossyScale.y),
                    Vector3.Distance(VRRig.Instance.Head.position, label.transform.position)
                );
                float floor = ReadableText.MinDegrees * SpatialRuntime.TextScale;
                labelNote = F(
                    $"; label '{want.Replace('\n', ' ')}' on {device ?? "no device"}, smallest text {small:0.00} deg"
                );
                if (!(most > 0f))
                    Fail("the NothingHeld label draws no glyph");
                else if (!(small >= floor - 0.05f))
                    Fail(
                        F(
                            $"the NothingHeld label's smallest text is {small:0.00} deg, under {floor:0.00} deg"
                        )
                    );
                yield return ShotAt("vr-462-label", label.transform.position);
            }
        }
        EndGlance();
        if (stepOk && PingInput.LastPinged(pinger) != before)
            Fail("the tap on the drop button pinged");
        if (!stepOk)
            yield break;
        string emptyNote = cueNote + labelNote;
        // An item the game will not drop: said too, and still in the hand. The stock RescueHook_Infinite has it
        // off (#235); forced on an apple here.
        yield return GiveAndHold(FindItem(SandboxActions.Items, AppleFragment));
        if (!stepOk)
            yield break;
        var kept = HeldItem();
        bool hold = LocalHold.ItemInLeftHand;
        kept.UIData.canDrop = false;
        try
        {
            Affordance.ResetGate();
            mark = CueMark();
            yield return TapDrop();
            yield return ExpectCue(hold, DenyReason.CantDrop, mark);
        }
        finally
        {
            if (kept != null)
                kept.UIData.canDrop = true;
        }
        if (stepOk && HeldItem() != kept)
            Fail("the item the game keeps left the hand: " + cueNote);
        else if (stepOk)
            stepNote = emptyNote + "; an item the game keeps: " + cueNote;
        yield return DropHeld();
    }

    /// <summary>
    /// vr.448 (decision on #89): with <c>Interaction.Ping.Hand = Pointing</c>, the other hand aims the ping in the
    /// ping-aim point, made with the grip open (index straight off the trigger, thumb lifted; Core
    /// <c>GripIntent.IsPingAimPoint</c>). The button hand taps its ping button: the ping must land where the pointing
    /// hand aims, and that hand must make no grip (<c>PhysicalInteraction.HandAction</c> None) and press no interact
    /// (<c>GripInteractActive</c>), so aiming a ping never touches what it points at.
    /// </summary>
    IEnumerator PingAimOpenPointStep()
    {
        ClearStrayItems();
        var pinger = LocalPinger();
        if (pinger == null || PingInput.LastPinged == null)
        {
            stepSkip = "no PointPinger or interact.ping not installed";
            yield break;
        }
        if (PingConfig.Instance.Hand != PingAimHand.Pointing)
        {
            stepSkip = "Interaction.Ping.Hand is not Pointing";
            yield break;
        }
        if (!PingButtonHand(out bool button))
            yield break;
        bool aimLeft = !button;
        var rig = VRRig.Instance;
        var aim = PingGround();
        yield return PingCooldownOver(pinger);
        HandBesideHead(aimLeft);
        OpenPoint(aimLeft);
        bool acted = false,
            pressed = false;
        for (float until = Now + 0.4f; Now < until; )
        {
            AimHand(rig, aimLeft, aim);
            yield return null;
        }
        float gameMark = Time.time;
        var oldMarker = PingMarker(pinger);
        Script(button).Secondary = true;
        for (float until = Now + 0.15f; Now < until; )
        {
            AimHand(rig, aimLeft, aim);
            acted |= Interact.PhysicalInteraction.HandAction(aimLeft) != GripPressAction.None;
            pressed |= Interact.PhysicalInteraction.GripInteractActive;
            yield return null;
        }
        Script(button).Secondary = false;
        yield return Until(
            () => PingInput.LastPinged(pinger) >= gameMark,
            2f,
            "the button tap did not ping (PointPinger._timeLastPinged unchanged)"
        );
        if (!stepOk)
            yield break;
        var landing = PingLanding(pinger, oldMarker, aim, aimLeft, out float landed);
        var note = F(
            $"landed {landed:0.00} m from the aim, pointing hand gripped {acted}, grip interact pressed {pressed}"
        );
        if (landing != null)
            Fail("the open pointing hand did not aim the ping: " + landing + "; " + note);
        else if (acted || pressed)
            Fail("aiming the ping made a grip or pressed interact: " + note);
        else
            stepNote = note;
    }

    /// <summary>The ping-aim point on <paramref name="left"/>: grip open, index off the trigger, thumb off every
    /// button.</summary>
    void OpenPoint(bool left)
    {
        ref var s = ref Script(left);
        s.Grip = 0f;
        s.Trigger = 0f;
        s.TriggerTouch = false;
        s.PrimaryTouch = s.SecondaryTouch = s.StickTouch = s.ThumbrestTouch = false;
    }

    // ================================================================ end WP6 gap round: ping

    // ---------------------------------------------------------------- WP6 slice B: emotes, pause, spectate

    /// <summary>The emote binding's long press (<c>ActionMapper.LongPressSeconds</c>) plus a margin.</summary>
    static float EmoteOpenSeconds => new ActionMapper().LongPressSeconds + 0.5f;

    /// <summary>
    /// vr.114: the emote binding held while the pause menu blocks input (GUIManager.cs:591, windowBlockingInput :438)
    /// keeps the wheel shut and gives the opening hand the NotNow buzz (no ring). Then, unpaused, the wheel opens and a release with the
    /// hand still in its empty centre plays nothing and gives a Cancel tick, no refusal.
    /// </summary>
    IEnumerator EmoteRefusedStep()
    {
        var c = Character.localCharacter;
        var gui = GUIManager.instance;
        if (gui == null || gui.emoteWheel == null)
        {
            Fail("no GUIManager emote wheel");
            yield break;
        }
        var emoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        bool hand = RadialWheels.OpeningHandLeft(VRAction.Emote);
        c.input.pauseWasPressed = true;
        gui.UpdatePaused();
        yield return Until(() => GUIManager.InPauseMenu, 3f, "pause menu did not open");
        if (!stepOk)
            yield break;
        float mark = CueMark();
        Script(hand).Secondary = true;
        yield return ExpectBuzz(hand, DenyReason.NotNow, mark, EmoteOpenSeconds);
        bool openedPaused = gui.emoteWheel.activeInHierarchy;
        Script(hand).Secondary = false;
        if (!stepOk)
            yield break;
        string refused = cueNote;
        if (openedPaused || emoting(c.refs.animations))
        {
            Fail(
                openedPaused
                    ? "emote wheel opened over the pause menu"
                    : "an emote played over the pause menu"
            );
            yield break;
        }
        ClosePause();
        yield return Until(() => !GUIManager.InPauseMenu, 2f, "pause menu did not close");
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);

        Script(hand).Secondary = true;
        yield return Until(() => gui.emoteWheel.activeInHierarchy, 2f, "emote wheel did not open");
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        int denials = Affordance.Count;
        mark = CueMark();
        Script(hand).Secondary = false;
        yield return ExpectFeel(hand, CueFeel.Cancel, mark, 1f);
        if (!stepOk)
            yield break;
        if (Affordance.Count != denials)
            Fail($"centre release was refused ({Affordance.LastReason}), not cancelled");
        else if (emoting(c.refs.animations))
            Fail("the centre release played an emote");
        else
            stepNote = $"paused: {refused}; centre release: {cueNote}";
    }

    /// <summary>
    /// vr.115: an open hand raised to the side of the head and swung side to side (WaveGesture) plays the game's wave
    /// emote through CharacterAnimations.PlayEmote (CharacterAnimations.cs:410; emoting :432); the emote itself is the
    /// answer, so that hand gets no PeakXR cue.
    /// </summary>
    IEnumerator GestureEmoteStep()
    {
        if (!EmotesFeature.Gestures.Value)
        {
            stepSkip = "Emotes.GestureEmotes off";
            yield break;
        }
        yield return Wait(0.2f);
        if (GestureEmotes.WaveAnim == null)
        {
            Fail("no wave emote in EmoteWheel.data");
            yield break;
        }
        var c = Character.localCharacter;
        var emoting = GameMember.Field<CharacterAnimations, bool>("emoting");
        bool hand = !VRInput.LeftHanded;
        ref var s = ref Script(hand);
        s.Grip = 0f;
        s.TriggerTouch = false;
        HeadFrame(out var head, out var forward, out var right);
        var side = hand ? -right : right;
        var centre = head + side * 0.3f + forward * 0.2f + Vector3.up * 0.05f;
        yield return MoveTrack(hand, centre, 0.3f);
        float mark = CueMark();
        int before = GestureEmotes.PlayCount;
        bool started = false;
        // 1.5 Hz, 10 cm each way: a relaxed wave.
        for (float t = 0f; t < 2.5f && !started; t += Time.unscaledDeltaTime)
        {
            Script(hand).Position = centre + right * (0.1f * Mathf.Sin(2f * Mathf.PI * 1.5f * t));
            yield return null;
            started =
                emoting(c.refs.animations)
                && GestureEmotes.PlayCount != before
                && GestureEmotes.LastPlayed == GestureEmotes.WaveAnim;
        }
        if (!started)
        {
            Fail(
                $"no wave emote after 2.5 s of waving (last gesture emote '{GestureEmotes.LastPlayed}')"
            );
            yield break;
        }
        yield return ExpectNoCue(hand, mark, 0f);
        if (stepOk)
            stepNote = $"waved: played {GestureEmotes.LastPlayed}, no cue";
    }

    /// <summary>
    /// vr.117: a menu tap while the emote wheel is open is refused by the game (GUIManager.cs:450); the hand that
    /// pressed it gets the NotNow buzz (no ring) and the pause menu stays shut. With the wheel closed the same tap pauses, so the refusal
    /// is the wheel's and not a dead menu button.
    /// </summary>
    IEnumerator PauseRefusedStep()
    {
        var gui = GUIManager.instance;
        if (gui == null || gui.emoteWheel == null)
        {
            Fail("no GUIManager emote wheel");
            yield break;
        }
        bool hand = RadialWheels.OpeningHandLeft(VRAction.Emote);
        Script(hand).Secondary = true;
        yield return Until(() => gui.emoteWheel.activeInHierarchy, 2f, "emote wheel did not open");
        if (!stepOk)
            yield break;
        yield return Wait(0.3f);
        // The left controller always has a menu button; a tap is a release before the recenter hold.
        float mark = CueMark();
        Script(true).Menu = true;
        yield return Wait(0.15f);
        Script(true).Menu = false;
        yield return ExpectBuzz(true, DenyReason.NotNow, mark, 1f);
        // A few frames for a pause that would open late.
        yield return Wait(0.3f);
        bool paused = GUIManager.InPauseMenu;
        Script(hand).Secondary = false;
        if (stepOk && paused)
            Fail("pause menu opened over the emote wheel");
        if (!stepOk)
            yield break;
        string refused = cueNote;
        yield return Until(() => !gui.wheelActive, 1f, "emote wheel did not close");
        if (!stepOk)
            yield break;
        yield return Wait(0.2f);
        Script(true).Menu = true;
        yield return Wait(0.15f);
        Script(true).Menu = false;
        yield return Until(
            () => GUIManager.InPauseMenu,
            1.5f,
            "the same menu tap with no wheel open did not pause"
        );
        if (stepOk)
            stepNote = refused + "; unrefused tap paused";
    }

    /// <summary>
    /// vr.185: holding a menu button for <c>Camera.RecenterHoldSeconds</c> recenters the view (RigDriver's recenter
    /// hold, <c>VRRig.Recentered</c>), not before the hold time, and letting go does not also pause (the pause binding
    /// is a tap, ActionMapper.MenuHoldSeconds). Mid-hold the progress ring sits just above the held (left) controller,
    /// not head-locked.
    /// </summary>
    IEnumerator MenuRecenterStep()
    {
        var rig = VRRig.Instance;
        if (GUIManager.InPauseMenu)
        {
            ClosePause();
            yield return Until(() => !GUIManager.InPauseMenu, 2f, "pause menu did not close");
            if (!stepOk)
                yield break;
            yield return Wait(0.3f);
        }
        int recentered = 0;
        // Sonar misses that the local function writes the captured counter the waits below read.
#pragma warning disable S2123
        void Count() => recentered++;
#pragma warning restore S2123
        float hold = PeakXR.Rig.CameraFeature.RecenterSeconds;
        rig.Recentered += Count;
        try
        {
            Script(true).Menu = true;
            yield return Wait(hold * 0.6f);
            bool early = recentered > 0;
            var cue = PeakXR.Rig.RigDriver.RecenterCue;
            bool ringShown = cue != null && cue.Visible;
            float ringToHand = ringShown
                ? Vector3.Distance(cue.Position, rig.Hand(true).position)
                : -1f;
            yield return WaitFor(() => recentered > 0, hold * 0.4f + 1.5f);
            Script(true).Menu = false;
            // A pause that would open on the release.
            yield return Wait(0.4f);
            if (early)
                Fail($"the menu press recentered before its {hold:0.0} s hold");
            else if (recentered == 0)
                Fail($"holding the menu button {hold + 1.5f:0.0} s did not recenter");
            else if (GUIManager.InPauseMenu)
                Fail("the recenter hold also opened the pause menu");
            else if (!ringShown)
                Fail("no recenter hold ring mid-hold");
            else if (ringToHand > 0.15f)
                Fail($"the recenter hold ring sat {ringToHand:0.00} m from the held controller");
            else
                stepNote =
                    $"recentered after the {hold:0.0} s menu hold, no pause; ring {ringToHand:0.00} m from the left controller";
        }
        finally
        {
            rig.Recentered -= Count;
        }
    }

    /// <summary>
    /// vr.188: <c>Voice.PushToTalkButton</c> set to DominantPrimary (the jump button) talks while held in Push To Talk:
    /// the game's key (<c>pushToTalkPressed</c>, CharacterVoiceHandler.cs:269) opens the recorder that sends (:270),
    /// with the radio click and the open mic icon, and the button does not also jump (LocomotionInput reserves it);
    /// letting go closes the mic. The settings are put back.
    /// </summary>
    IEnumerator PushToTalkButtonStep()
    {
        var setting = MicSetting();
        var c = Character.localCharacter;
        var voice = c != null ? c.refs.voice : null;
        var cfg = VoiceFeature.Settings;
        if (setting == null || voice == null || cfg == null)
        {
            stepSkip = "no PushToTalkSetting, voice handler or voice feature";
            yield break;
        }
        var mode = setting.Value;
        string button = cfg.PushToTalkButton.Value;
        bool talk = cfg.HandToMouthTalk.Value;
        bool hand = VRInput.LeftHanded;
        try
        {
            // Only the button talks here: the hands rest away from the mouth anyway.
            cfg.HandToMouthTalk.Value = false;
            cfg.PushToTalkButton.Value = "DominantPrimary";
            SetMicMode(setting, PushToTalkSetting.PushToTalkType.PushToTalk);
            yield return Wait(0.3f);
            float mark = CueMark();
            bool jumped = false;
            Script(hand).Primary = true;
            for (float until = Now + 1f; Now < until; )
            {
                jumped |= c.input.jumpWasPressed || c.input.jumpIsPressed;
                if (c.input.pushToTalkPressed && voice.transmitting && RecorderIs(voice, true))
                    break;
                yield return null;
            }
            bool pressed = c.input.pushToTalkPressed;
            bool sending = voice.transmitting && RecorderIs(voice, true);
            var click = CueLog.Capture.LastSound(CueSound.Transmit);
            var glyph = VoiceRuntime.GlyphShown;
            Script(hand).Primary = false;
            for (float until = Now + 0.3f; Now < until; )
            {
                jumped |= c.input.jumpWasPressed || c.input.jumpIsPressed;
                yield return null;
            }
            if (!pressed)
                Fail("holding the push-to-talk button did not press the game's key");
            else if (!sending)
                Fail(
                    $"push-to-talk pressed but the mic did not send (transmitting {voice.transmitting})"
                );
            else if (click.At < mark)
                Fail("no radio click as the mic opened");
            else if (glyph != MicGlyph.Open)
                Fail($"mic icon shows {glyph}, not Open");
            else if (jumped)
                Fail("the push-to-talk button also jumped");
            if (!stepOk)
                yield break;
            yield return Until(
                () => !c.input.pushToTalkPressed && !voice.transmitting && RecorderIs(voice, false),
                1f,
                "the mic kept sending after the button let go"
            );
            if (stepOk)
                stepNote =
                    $"{(VoiceAllowed(voice) ? "recorder sent" : "platform blocks voice")} while held, click, icon, no jump; closed on release";
        }
        finally
        {
            SetMicMode(setting, mode);
            cfg.PushToTalkButton.Value = button;
            cfg.HandToMouthTalk.Value = talk;
        }
    }

    /// <summary>
    /// vr.124b (#438): a thumb resting on the ping button (also the emote button) shows the emote picture and the ping
    /// aim preview for RestTouch.Seconds only, then neither until the thumb lifts; a press shows both at once, even after
    /// that. On a Steam Frame (no thumbrest; its D-pad reads touched under a resting thumb) touch alone shows neither and
    /// only the press does.
    /// </summary>
    IEnumerator RestTouchHintStep()
    {
        ClearStrayItems();
        var pinger = LocalPinger();
        if (pinger == null || PingInput.LastPinged == null)
        {
            stepSkip = "no PointPinger or interact.ping not installed";
            yield break;
        }
        if (!PingButtonHand(out bool left))
            yield break;
        if (
            !ControllerLabels.ForAction(
                VRAction.Emote,
                VRInput.LeftHanded,
                LocalHold.ItemInLeftHand,
                out bool emoteLeft,
                out var emoteControl
            )
            || emoteLeft != left
            || emoteControl != VRControl.Secondary
        )
        {
            stepSkip = "the layout's emote is not on the ping button";
            yield break;
        }
        string device = XRInputSampler.ControllerName(left);
        bool rest = RestShowsPreview(left);
        var aim = PingGround();
        yield return PingCooldownOver(pinger);
        yield return ButtonAim(left, aim, 0.4f); // thumb down
        bool restHint = RadialWheels.EmoteHintShown,
            restAim = PingInput.ButtonAiming(out _);
        // The thumb never lifts: ButtonAim only sets the touch again.
        yield return ButtonAim(left, aim, RestTouch.Seconds + 0.3f);
        bool lateHint = RadialWheels.EmoteHintShown,
            lateAim = PingInput.ButtonAiming(out _);
        Script(left).Secondary = true; // a tap, under the long press
        for (float until = Now + 0.15f; Now < until; )
        {
            AimHand(VRRig.Instance, left, aim);
            yield return null;
        }
        bool pressHint = RadialWheels.EmoteHintShown,
            pressAim = PingInput.ButtonAiming(out _);
        Script(left).Secondary = false;
        yield return ButtonAim(left, aim, 0.3f); // still resting after the tap
        bool afterHint = RadialWheels.EmoteHintShown,
            afterAim = PingInput.ButtonAiming(out _);
        Script(left).SecondaryTouch = false;
        yield return Wait(0.2f); // lift
        yield return ButtonAim(left, aim, 0.3f); // touch again
        bool againHint = RadialWheels.EmoteHintShown,
            againAim = PingInput.ButtonAiming(out _);
        Script(left).SecondaryTouch = false;
        var note = F(
            $"{(rest ? "rest touch" : "Steam Frame")} on '{device ?? "no device"}': rest {restHint}/{restAim}, after {RestTouch.Seconds:0.0} s {lateHint}/{lateAim}, press {pressHint}/{pressAim}, resting after the tap {afterHint}/{afterAim}, touched again {againHint}/{againAim} (emote picture/ping preview)"
        );
        if (restHint != rest || restAim != rest)
            Fail(
                (
                    rest
                        ? "a resting thumb did not show the hint: "
                        : "a resting thumb showed the hint on a Steam Frame: "
                ) + note
            );
        else if (lateHint || lateAim)
            Fail("the hint stayed up past the rest-touch timeout: " + note);
        else if (!pressHint || !pressAim)
            Fail("a press did not show the hint: " + note);
        else if (afterHint || afterAim)
            Fail("the hint came back with the thumb resting after a tap: " + note);
        else if (againHint != rest || againAim != rest)
            Fail("lifting and touching again did not re-arm the hint as expected: " + note);
        else
            stepNote = note;
    }

    // ================================================================ WP6 slice A: ping and voice

    /// <summary>
    /// vr.110: the thumb resting on the layout's ping button (off-hand B/Y) with that hand aimed at the ground ahead.
    /// The aim preview marks the aimed spot (<see cref="PingMarkShown"/>); the tap pings: PointPinger stamps
    /// <c>_timeLastPinged</c> only on a hit (PointPinger.cs:68-71). A hit gets a contact tick and no refusal, and the
    /// hand picks nothing up.
    /// </summary>
    IEnumerator PingAimStep()
    {
        ClearStrayItems();
        var pinger = LocalPinger();
        if (pinger == null || PingInput.LastPinged == null)
        {
            stepSkip = "no PointPinger or interact.ping not installed";
            yield break;
        }
        if (!PingButtonHand(out bool left))
            yield break;
        var aim = PingGround();
        yield return PingCooldownOver(pinger);
        bool rest = RestShowsPreview(left);
        yield return ButtonAim(left, aim, 0.5f);
        bool shown = PingMarkShown(out var markAt, out var markHow);
        float off = Vector3.Distance(markAt, aim);
        Affordance.ResetGate();
        Diagnostics.PingProbe.Last = null;
        float mark = CueMark();
        float gameMark = Time.time;
        var oldMarker = PingMarker(pinger);
        yield return ButtonTap(left, aim);
        yield return Until(
            () => PingInput.LastPinged(pinger) >= gameMark,
            2f,
            "the button tap did not ping (PointPinger._timeLastPinged unchanged)"
        );
        if (!stepOk)
            yield break;
        var landing = PingLanding(pinger, oldMarker, aim, left, out float landed);
        // While the marker is up (2 s, PointPinger.cs:104): #130 had never seen one drawn.
        yield return ShotAt("vr-110-ping", aim);
        yield return WaitFor(() => Diagnostics.PingProbe.Last != null, 0.5f);
        string drawn = Diagnostics.PingProbe.Last?.Line ?? "probe wrote nothing";
        yield return ExpectFeel(left, CueFeel.Contact, mark);
        string feel = cueNote;
        yield return ExpectNoCue(left, mark, 0.5f);
        if (!stepOk)
            yield break;
        var held = HeldItem();
        if (rest && !shown)
            Fail($"no aim preview mark ({markHow}) while the thumb rested on the ping button");
        else if (rest && off > PingLandRadius)
            Fail($"preview {markHow} {off:0.00} m from the aimed spot");
        else if (landing != null)
            Fail(landing);
        else if (held != null)
            Fail($"the ping tap picked up {held.name} instead of only pinging");
        else
            stepNote =
                (rest ? "" : "Steam Frame: no preview on touch (#438); ")
                + $"preview {markHow} {off:0.00} m from the aim, ping marker {landed:0.00} m; {feel}; {drawn}";
    }

    /// <summary>The ping cooldown (s) vr.111 gives a pinger that has less: the second tap comes about 0.4 s after the
    /// first ping, so a slow frame still lands inside it.</summary>
    const float TestPingCooldown = 2f;

    /// <summary>
    /// vr.111: pings the game drops silently get a cue. The sky (TryGetPingHit misses, PointPinger.cs:68) gives NoWall
    /// at the ray end (ring, no tint); a second ping inside <c>PointPinger.coolDown</c> gives the TooSoon buzz and
    /// sends nothing. Both are button taps from the layout's ping hand. shortcut: the prefab's cooldown is 0, so the
    /// step raises this pinger's to <see cref="TestPingCooldown"/> for the second part and puts it back (#330).
    /// </summary>
    IEnumerator PingRefusedStep()
    {
        ClearStrayItems();
        var pinger = LocalPinger();
        if (pinger == null || PingInput.LastPinged == null)
        {
            stepSkip = "no PointPinger or interact.ping not installed";
            yield break;
        }
        if (!PingButtonHand(out bool left))
            yield break;
        var notes = new List<string>();
        var rig = VRRig.Instance;

        // Sky: straight up from the hand.
        yield return PingCooldownOver(pinger);
        float before = PingInput.LastPinged(pinger);
        HandBesideHead(left);
        yield return null;
        var sky = rig.Hand(left).position + Vector3.up * 200f;
        // The player looks along the aimed hand at what they ping (run 48: the ring sat 89 deg off a level view).
        LookAtHand(left, along: true);
        yield return ButtonAim(left, sky, 0.3f);
        bool skyPreview = PingPreview.DotRed;
        bool skySign = PingPreview.DotSigned;
        Affordance.ResetGate();
        float mark = CueMark();
        yield return ButtonTap(left, sky);
        yield return ExpectCue(left, DenyReason.NoWall, mark);
        if (!stepOk)
            yield break;
        notes.Add("sky: " + cueNote);
        if (RestShowsPreview(left))
        {
            if (!skyPreview)
                Fail("the preview dot was not red while aimed at the sky");
            else if (!skySign)
                Fail(
                    "the red sky dot had no ring-and-slash sign: colour alone told the ping would fail"
                );
        }
        else
            notes.Add("Steam Frame: no sky preview on touch (#438)");
        if (PingInput.LastPinged(pinger) != before)
            Fail("a ping went out at the sky");
        if (!stepOk)
            yield break;
        yield return ShotAt("vr-111-ping-sky", PingPreview.DotPosition);

        // Cooldown: ping the ground, then again at once.
        var ground = PingGround();
        yield return PingCooldownOver(pinger);
        float gameMark = Time.time;
        yield return ButtonAim(left, ground, 0.3f);
        yield return ButtonTap(left, ground);
        yield return Until(
            () => PingInput.LastPinged(pinger) >= gameMark,
            2f,
            "the first ping did not go out"
        );
        if (!stepOk)
            yield break;
        // The prefab's coolDown is 0 (vr43), so no player meets TooSoon on this game build: the step gives this pinger
        // one, read by the game (PointPinger.cs:24) and by PingInput alike.
        float coolDown = pinger.coolDown;
        if (coolDown < TestPingCooldown)
        {
            OnRestore(() =>
            {
                if (pinger != null)
                    pinger.coolDown = coolDown;
            });
            pinger.coolDown = TestPingCooldown;
        }
        Affordance.ResetGate();
        mark = CueMark();
        float sent = PingInput.LastPinged(pinger);
        yield return ButtonAim(left, ground, 0.15f);
        yield return ButtonTap(left, ground);
        float tapped = Time.time - sent;
        yield return ExpectBuzz(left, DenyReason.TooSoon, mark);
        if (PingInput.LastPinged(pinger) != sent)
            Fail("a second ping went out inside the cooldown");
        if (!stepOk)
        {
            failNote += F(
                $"; second tap over {tapped:0.00} s after the first ping, cooldown {pinger.coolDown:0.00} s"
            );
            yield break;
        }
        notes.Add(
            F($"cooldown {pinger.coolDown:0.00} s")
                + (
                    coolDown < TestPingCooldown
                        ? F($" (shortcut: the game's is {coolDown:0.00} s)")
                        : ""
                )
                + ": "
                + cueNote
        );
        Script(left).SecondaryTouch = false;
        stepNote = string.Join("; ", notes);
    }

    /// <summary>
    /// vr.112: Push To Talk. A closed hand held at the mouth presses the game's key (<c>pushToTalkPressed</c>, read by
    /// CharacterVoiceHandler.cs:269), plays the radio click, ticks the hand and lights the mic icon; taking it away
    /// plays the closing click and hides the icon. In Voice Activation the same move gets the one-time notice
    /// (MicAlwaysOn: the key does nothing there). The game's mode is set without saving and restored.
    /// </summary>
    IEnumerator PushToTalkStep()
    {
        var setting = MicSetting();
        var c = Character.localCharacter;
        if (setting == null || VoiceFeature.Settings == null)
        {
            stepSkip = "no PushToTalkSetting or voice not installed";
            yield break;
        }
        var voice = c != null ? c.refs.voice : null;
        if (voice == null)
        {
            stepSkip = "no voice handler";
            yield break;
        }
        var mode = setting.Value;
        bool talk = VoiceFeature.Settings.HandToMouthTalk.Value;
        var notes = new List<string>();
        bool left = !VRInput.LeftHanded;
        try
        {
            VoiceFeature.Settings.HandToMouthTalk.Value = true;
            SetMicMode(setting, PushToTalkSetting.PushToTalkType.PushToTalk);
            Affordance.ResetGate();
            float mark = CueMark();
            yield return HandToMouth(left, palm: false);
            yield return Until(
                () => c.input.pushToTalkPressed,
                1.5f,
                "hand at the mouth did not press push-to-talk"
            );
            if (!stepOk)
                yield break;
            var click = CueLog.Capture.LastSound(CueSound.Transmit);
            if (click.At < mark)
                Fail("no radio click as the mic opened");
            else if (VoiceRuntime.GlyphShown != MicGlyph.Open)
                Fail($"mic icon shows {VoiceRuntime.GlyphShown}, not Open");
            if (!stepOk)
                yield break;
            // The key alone proves nothing: the game's gate (:265) must open the recorder that sends (:270).
            yield return Until(
                () => voice.transmitting && RecorderIs(voice, true),
                0.5f,
                $"push-to-talk pressed but the mic did not send (transmitting {voice.transmitting})"
            );
            if (!stepOk)
                yield break;
            yield return ExpectFeel(left, CueFeel.Contact, mark);
            if (!stepOk)
                yield break;
            notes.Add(
                (VoiceAllowed(voice) ? "open: recorder sends, " : "open: platform blocks voice, ")
                    + "click, icon, "
                    + cueNote
            );
            yield return ShotAt("vr-112-ptt", VRRig.Instance.Hand(left).position);

            float closeMark = CueMark();
            yield return HandAway(left);
            yield return Until(
                () => !c.input.pushToTalkPressed,
                1.5f,
                "push-to-talk stuck after the hand left"
            );
            if (!stepOk)
                yield break;
            click = CueLog.Capture.LastSound(CueSound.Transmit);
            if (click.At < closeMark)
                Fail("no closing click");
            else if (VoiceRuntime.GlyphShown == MicGlyph.Open)
                Fail("mic icon still open");
            if (!stepOk)
                yield break;
            yield return Until(
                () => !voice.transmitting && RecorderIs(voice, false),
                0.5f,
                "the mic kept sending after the hand left"
            );
            if (!stepOk)
                yield break;
            notes.Add("closed: click, icon off, recorder off");

            SetMicMode(setting, PushToTalkSetting.PushToTalkType.VoiceActivation);
            VoiceRuntime.ResetNotice();
            Affordance.ResetGate();
            mark = CueMark();
            yield return HandToMouth(left, palm: false);
            yield return ExpectCue(left, DenyReason.MicAlwaysOn, mark, within: 1.5f);
            if (!stepOk)
                yield break;
            notes.Add("voice activation: " + cueNote);
            yield return HandAway(left);
            stepNote = string.Join("; ", notes);
        }
        finally
        {
            SetMicMode(setting, mode);
            VoiceFeature.Settings.HandToMouthTalk.Value = talk;
        }
    }

    /// <summary>
    /// vr.113: a flat palm over the mouth mutes. In Voice Activation the local recorder is held shut
    /// (<c>CharacterVoiceHandler.transmitting</c> false, :250) without touching the setting; in Push To Mute the palm
    /// presses the game's key. Both show the red mic icon, with a muffled click and a soft tick on that hand.
    /// </summary>
    IEnumerator PalmMuteStep()
    {
        var setting = MicSetting();
        var c = Character.localCharacter;
        var voice = c != null ? c.refs.voice : null;
        if (setting == null || voice == null || VoiceFeature.Settings == null)
        {
            stepSkip = "no PushToTalkSetting, voice handler or voice feature";
            yield break;
        }
        var mode = setting.Value;
        bool palmOn = VoiceFeature.Settings.PalmMute.Value;
        var notes = new List<string>();
        bool left = !VRInput.LeftHanded;
        try
        {
            VoiceFeature.Settings.PalmMute.Value = true;
            SetMicMode(setting, PushToTalkSetting.PushToTalkType.VoiceActivation);
            yield return Wait(0.2f);
            Affordance.ResetGate();
            float mark = CueMark();
            yield return HandToMouth(left, palm: true);
            yield return Until(() => VoiceInput.MuteHeld, 1.5f, "palm over the mouth did not mute");
            if (!stepOk)
                yield break;
            yield return Wait(0.1f);
            if (voice.transmitting || !RecorderIs(voice, false))
                Fail("voice activation still transmitting under the palm");
            else if (VoiceRuntime.GlyphShown != MicGlyph.Muted)
                Fail($"mic icon shows {VoiceRuntime.GlyphShown}, not Muted");
            else if (CueLog.Capture.LastSound(CueSound.Cancel).At < mark)
                Fail("no muffled click");
            if (!stepOk)
                yield break;
            yield return ExpectFeel(left, CueFeel.Cancel, mark);
            if (!stepOk)
                yield break;
            notes.Add("voice activation gated, red icon, " + cueNote);
            yield return ShotAt("vr-113-mute", VRRig.Instance.Hand(left).position);
            yield return HandAway(left);
            yield return Until(
                () => voice.transmitting && RecorderIs(voice, true),
                1.5f,
                "mic did not reopen after the palm left"
            );
            if (!stepOk)
                yield break;

            SetMicMode(setting, PushToTalkSetting.PushToTalkType.PushToMute);
            yield return HandToMouth(left, palm: true);
            yield return Until(
                () => c.input.pushToTalkPressed,
                1.5f,
                "palm did not press the mute key"
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.1f);
            if (voice.transmitting || !RecorderIs(voice, false))
                Fail("push to mute still transmitting under the palm");
            if (!stepOk)
                yield break;
            notes.Add("push to mute key pressed");
            yield return HandAway(left);
            stepNote = string.Join("; ", notes);
        }
        finally
        {
            SetMicMode(setting, mode);
            VoiceFeature.Settings.PalmMute.Value = palmOn;
        }
    }

    /// <summary>How close the ping must land to the aimed spot: the aim pose looks straight at it, so only a bump in
    /// the ground on the way can move it.</summary>
    const float PingLandRadius = 0.3f;

    /// <summary>The ping preview's ground mark is drawn. With the game reticle at the hand
    /// (<see cref="UI.World.HandReticle.Takes"/>) that is the reticle at the preview's end with no PeakXR dot beside
    /// it; else PingPreview's own teal dot. <paramref name="at"/> is where the mark stands, <paramref name="how"/>
    /// names it.</summary>
    static bool PingMarkShown(out Vector3 at, out string how)
    {
        if (UI.World.HandReticle.Takes)
        {
            at = UI.World.HudSplit.ReticlePoint;
            how = "game reticle";
            return UI.World.HudSplit.ReticleShown
                && !PingPreview.DotShown
                && Vector3.Distance(at, PingPreview.EndPoint) <= 0.05f;
        }
        at = PingPreview.DotPosition;
        how = "PeakXR dot";
        return PingPreview.DotShown && !PingPreview.DotRed;
    }

    /// <summary>The marker of the local player's last ping (PointPinger.pingInstance, PointPinger.cs:14, placed at the
    /// hit point by ReceivePoint_Rpc :97), or null once it is gone (destroyed after 2 s, :104).</summary>
    static GameObject PingMarker(PointPinger pinger) =>
        GameMember.Field<PointPinger, GameObject>("pingInstance")(pinger);

    /// <summary>Why the ping just sent did not land where <paramref name="left"/>'s hand aimed (it came from the other
    /// hand, no new marker, or the marker is off the spot), or null; <paramref name="off"/> is the marker's miss.</summary>
    static string PingLanding(
        PointPinger pinger,
        GameObject before,
        Vector3 aim,
        bool left,
        out float off
    )
    {
        off = -1f;
        if (PingInput.PingLeft != left)
            return $"the ping went out from the {(left ? "right" : "left")} hand";
        var marker = PingMarker(pinger);
        if (marker == null || marker == before)
            return "no new ping marker (PointPinger.pingInstance)";
        off = Vector3.Distance(marker.transform.position, aim);
        return off > PingLandRadius
            ? $"the ping marker landed {off:0.00} m from the aimed spot"
            : null;
    }

    /// <summary>The platform lets this player talk (CharacterVoiceHandler.m_allowedToCommunicate, :66, set :149);
    /// without it the game keeps the recorder off whatever the key does (:238-247).</summary>
    static bool VoiceAllowed(CharacterVoiceHandler voice) =>
        GameMember.Field<CharacterVoiceHandler, bool>("m_allowedToCommunicate")(voice);

    /// <summary>The local recorder's send switch (CharacterVoiceHandler.m_Recorder :54, TransmitEnabled set :270 and
    /// :246) is <paramref name="send"/>: what other players hear, not the game's <c>transmitting</c> flag alone.
    /// True when the platform forbids voice, where there is nothing to send.</summary>
    static bool RecorderIs(CharacterVoiceHandler voice, bool send)
    {
        if (!VoiceAllowed(voice))
            return true;
        var recorder = MicGatePatch.Recorder != null ? MicGatePatch.Recorder(voice) : null;
        return recorder != null && recorder.TransmitEnabled == send;
    }

    static PointPinger LocalPinger()
    {
        var c = Character.localCharacter;
        return c != null ? c.GetComponent<PointPinger>() : null;
    }

    /// <summary>Yaw tries for <see cref="PingGround"/>, nearest the facing first.</summary>
    static readonly float[] PingYaws = { 0f, 25f, -25f, 50f, -50f, 75f, -75f };

    /// <summary>
    /// Ground about 4 m ahead, where a ping lands, that both hands can see: nothing on the ping's TerrainMap layer
    /// between either hand (as <see cref="HandBesideHead"/> places it) and the spot. vr54 aimed past a glass
    /// crate beside the right hand; the preview dot and the ping both stopped on the crate, 1.46 m short, which was
    /// right, and the step failed on its own target. Turns up to 75 degrees off the facing to find a clear spot.
    /// </summary>
    static Vector3 PingGround()
    {
        var c = Character.localCharacter;
        var head = VRRig.Instance.Head;
        var forward = Flat(head.forward);
        var right = Vector3.Cross(Vector3.up, forward).normalized;
        var start = head.position + Vector3.down * 0.2f + forward * 0.3f;
        Vector3 first = default;
        for (int i = 0; i < PingYaws.Length; i++)
        {
            var dir = Quaternion.Euler(0f, PingYaws[i], 0f) * forward;
            var aim = c.Center + dir * 4f;
            if (Terrain(aim + Vector3.up * 2f, Vector3.down, 6f, out var ground))
                aim = ground.point;
            if (i == 0)
                first = aim;
            if (Clear(start - right * 0.2f, aim) && Clear(start + right * 0.2f, aim))
                return aim;
        }
        Plugin.Log.LogInfo("[selftest] ping ground: no spot in sight of both hands; aiming ahead");
        return first;

        static bool Clear(Vector3 from, Vector3 to)
        {
            var d = to - from;
            float len = d.magnitude;
            return len < 0.2f
                || !Physics.Raycast(
                    from,
                    d / len,
                    len - 0.15f,
                    HelperFunctions.LayerType.TerrainMap.ToLayerMask(),
                    QueryTriggerInteraction.Ignore
                );
        }
    }

    /// <summary>Waits out what is left of <c>PointPinger.coolDown</c> (game time).</summary>
    static IEnumerator PingCooldownOver(PointPinger pinger)
    {
        float left = pinger.coolDown - (Time.time - PingInput.LastPinged(pinger));
        if (left > 0f)
            yield return Wait(GameTiming.Budget(left) + 0.1f);
    }

    /// <summary>The hand in front of the head on its own side, where a player holds a hand to aim it.</summary>
    void HandBesideHead(bool left)
    {
        HeadFrame(out var head, out var forward, out var right);
        Script(left).Position =
            head + (left ? -right : right) * 0.2f + Vector3.down * 0.2f + forward * 0.3f;
    }

    /// <summary>Grip closed, index straight (no trigger touch), thumb lifted, aimed at <paramref name="world"/>.</summary>
    IEnumerator PointAim(bool left, Vector3 world, float seconds)
    {
        var rig = VRRig.Instance;
        HandBesideHead(left);
        Script(left).TriggerTouch = false;
        Script(left).Trigger = 0f;
        yield return GripTo(left, 1f, 0.1f);
        for (float until = Now + seconds; Now < until; )
        {
            AimHand(rig, left, world);
            yield return null;
        }
    }

    /// <summary>The index curls onto the trigger and squeezes, then lifts back off it to point; the grip stays
    /// closed. An index left resting on the trigger with the thumb lifted is the thumbs-up fist, and held still for
    /// <c>EmoteGestures.ThumbDwell</c> it plays the emote (run 11's vr.461 played it).</summary>
    IEnumerator PointSqueeze(bool left, Vector3 world)
    {
        var rig = VRRig.Instance;
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        for (float until = Now + 0.15f; Now < until; )
        {
            AimHand(rig, left, world);
            yield return null;
        }
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        yield return null;
    }

    /// <summary>The layout's ping button is the upper face button of <paramref name="left"/> (off-hand B/Y tap,
    /// BindingTable.Default); otherwise the step skips.</summary>
    bool PingButtonHand(out bool left)
    {
        if (
            ControllerLabels.ForAction(
                VRAction.Ping,
                VRInput.LeftHanded,
                LocalHold.ItemInLeftHand,
                out left,
                out var control
            )
            && control == VRControl.Secondary
        )
            return true;
        stepSkip = "the layout's ping is not on an upper face button";
        return false;
    }

    /// <summary>A resting thumb shows the ping preview on this hand's controller: never on a Steam Frame (#438).</summary>
    static bool RestShowsPreview(bool left) =>
        !ControllerProfiles.IsSteamFrame(XRInputSampler.ControllerName(left));

    /// <summary>The open hand beside the head with its thumb resting on the ping button (the aim preview's cue),
    /// aimed at <paramref name="world"/>.</summary>
    IEnumerator ButtonAim(bool left, Vector3 world, float seconds)
    {
        var rig = VRRig.Instance;
        HandBesideHead(left);
        yield return GripTo(left, 0f, 0.1f);
        Script(left).SecondaryTouch = true;
        for (float until = Now + seconds; Now < until; )
        {
            AimHand(rig, left, world);
            yield return null;
        }
    }

    /// <summary>A short press of the ping button while aiming, under the long press that opens the emote wheel; the
    /// thumb stays resting on it.</summary>
    IEnumerator ButtonTap(bool left, Vector3 world)
    {
        var rig = VRRig.Instance;
        Script(left).Secondary = true;
        for (float until = Now + 0.15f; Now < until; )
        {
            AimHand(rig, left, world);
            yield return null;
        }
        Script(left).Secondary = false;
        yield return null;
    }

    /// <summary>
    /// vr.444 (issue #82): with HandToMouthTalk on and the mic on Push To Talk, the free hand closes 0.2 m under the mouth like a walkie-talkie and
    /// is held at the mouth 1 s. A grip on empty air falls back to the head-aimed interact; this one must wait and be
    /// dropped once the talk gesture takes the hand: the hand talks (VoiceRuntime.Talking) and the grip's interact
    /// (PhysicalInteraction.GripInteractActive) never presses.
    /// </summary>
    IEnumerator TalkFistNoInteractStep()
    {
        var cfg = VoiceFeature.Settings;
        var setting = MicSetting();
        if (cfg == null || setting == null)
        {
            stepSkip = "voice not installed or no PushToTalkSetting";
            yield break;
        }
        var mode = setting.Value;
        bool talk = cfg.HandToMouthTalk.Value;
        bool left = !VRInput.LeftHanded;
        bool pressed = false,
            talked = false;
        try
        {
            cfg.HandToMouthTalk.Value = true;
            // The talk fist waits only where the gesture talks: the game's mic on Push To Talk.
            SetMicMode(setting, PushToTalkSetting.PushToTalkType.PushToTalk);
            var o = MouthGesture.DefaultOffset;
            var mouth = VRInput.HeadPosition + VRInput.HeadRotation * new Vector3(o.X, o.Y, o.Z);
            Script(left).Grip = 0f;
            yield return MoveTrack(left, mouth + Vector3.down * 0.2f, 0.3f);
            yield return Wait(0.1f);
            yield return HandToMouth(left, palm: false);
            for (float until = Now + 1f; Now < until; )
            {
                pressed |= Interact.PhysicalInteraction.GripInteractActive;
                talked |= VoiceRuntime.Talking(left);
                yield return null;
            }
            yield return HandAway(left);
        }
        finally
        {
            SetMicMode(setting, mode);
            cfg.HandToMouthTalk.Value = talk;
        }
        var note = F($"talked {talked}, grip interact pressed {pressed}");
        if (!talked)
            Fail("the closed hand at the mouth never talked: " + note);
        else if (pressed)
            Fail("the walkie-talkie fist pressed the head-aimed interact: " + note);
        else
            Note(note);
    }

    /// <summary>The hand onto the mouth (MouthGesture.DefaultOffset in head space): a closed fist, or with
    /// <paramref name="palm"/> an open hand whose palm (+X left, -X right, GripFrame.Palm) faces the face.</summary>
    IEnumerator HandToMouth(bool left, bool palm)
    {
        var o = MouthGesture.DefaultOffset;
        var mouth = VRInput.HeadPosition + VRInput.HeadRotation * new Vector3(o.X, o.Y, o.Z);
        var back = -(VRInput.HeadRotation * Vector3.forward);
        Script(left).TriggerTouch = !palm;
        Script(left).Trigger = 0f;
        yield return GripTo(left, palm ? 0f : 1f, 0.1f);
        yield return MoveTrack(left, mouth, 0.3f);
        if (palm)
            Script(left).Rotation = HandLook(
                Vector3.Cross(left ? back : -back, Vector3.up),
                Vector3.up
            );
    }

    IEnumerator HandAway(bool left)
    {
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            left,
            head + (left ? -right : right) * 0.25f + Vector3.down * 0.35f + forward * 0.4f,
            0.3f
        );
        yield return GripTo(left, 0f, 0.1f);
        Script(left).TriggerTouch = true;
    }

    static PushToTalkSetting MicSetting()
    {
        var settings = GameHandler.Instance != null ? GameHandler.Instance.SettingsHandler : null;
        return settings != null ? settings.GetSetting<PushToTalkSetting>() : null;
    }

    /// <summary>The game's microphone mode for this step only: the property, not <c>SetValue</c>, so nothing is saved.</summary>
    static void SetMicMode(PushToTalkSetting setting, PushToTalkSetting.PushToTalkType mode) =>
        Traverse.Create(setting).Property("Value").SetValue(mode);

    // ================================================================ end WP6 slice A
}
