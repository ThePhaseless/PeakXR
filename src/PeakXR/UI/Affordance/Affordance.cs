using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.Affordances;

/// <summary>
/// What WOULD work, carried with a refusal: a spot where the action succeeds (the far end of the real reach, the
/// item's second grip, a friend's mouth) and how far the player still has to close. Drawn as a soft teal ring with a
/// thin line from the refused spot to it, so the next try goes there; <see cref="Meters"/> also goes into the text.
/// </summary>
internal readonly struct DenyHint
{
    public readonly bool HasSpot;
    public readonly Vector3 Spot;
    public readonly float Meters;

    /// <summary>When set, the spot moves with this transform (a grip on a held item, the wrist status bar).</summary>
    public readonly Transform Follow;

    private DenyHint(bool hasSpot, Vector3 spot, float meters, Transform follow = null)
    {
        HasSpot = hasSpot;
        Spot = spot;
        Meters = meters;
        Follow = follow;
    }

    /// <summary>Where the spot is this frame.</summary>
    public Vector3 SpotNow => Follow != null ? Follow.position : Spot;

    /// <summary>The action works at <paramref name="spot"/>.</summary>
    public static DenyHint At(Vector3 spot) => new(true, spot, 0f);

    /// <summary>The action works at <paramref name="target"/>, which moves; null gives no spot.</summary>
    public static DenyHint On(Transform target) =>
        target != null ? new(true, target.position, 0f, target) : default;

    /// <summary>The stamina bar on the wrist (ui.world <c>HudMode.Wrist</c>), for "rest first" refusals.</summary>
    public static DenyHint Wrist()
    {
        var rig = VRRig.Instance;
        var ui = PeakXR.UI.World.UIWorldFeature.Settings;
        if (rig == null || ui == null || ui.Hud.Value != PeakXR.UI.World.HudMode.Wrist)
            return default;
        return On(rig.Hand(ui.WristLeft));
    }

    /// <summary>The other hand, which moves: "use your other hand" points at it. No rig gives no spot.</summary>
    public static DenyHint OtherHand(bool left)
    {
        var rig = VRRig.Instance;
        return rig != null ? On(rig.Hand(!left)) : default;
    }

    /// <summary>A range ends at <paramref name="limit"/>, <paramref name="meters"/> short of the refused spot.</summary>
    public static DenyHint Closer(Vector3 limit, float meters) => new(true, limit, meters);

    /// <summary>The reach from <paramref name="origin"/> ends at <paramref name="max"/> on the way to
    /// <paramref name="target"/>.</summary>
    public static DenyHint Range(Vector3 origin, Vector3 target, float max)
    {
        var limit = DenyRange.Boundary(origin.N(), target.N(), max).U();
        return new(true, limit, Vector3.Distance(origin, target) - max);
    }
}

/// <summary>
/// The one place a VR refusal or limit is reported. How much of a cue each reason gets is
/// <see cref="CueBudget"/>'s call: most refusals the game already shows get only the denied haptic; the rest get a
/// red plate that says why and what to do instead (<see cref="HintPlates"/>), the refused note and the denied haptic,
/// and an item in the way turns red. The few call sites that need a haptic-only reason seen opt in
/// (<see cref="DenyKept"/>, <c>keep</c>). <see cref="Deny"/> is for an attempt that just failed (a grip, a trigger press, a
/// release); <see cref="Hover"/> is the pre-emptive "can't" state, called every frame while it holds.
/// <see cref="Progress"/>, <see cref="Contact"/>, <see cref="Cancel"/>, <see cref="EndStop"/>, <see cref="Danger"/>,
/// <see cref="Slip"/> and <see cref="Alarm"/> are the non-refusal feels, each a pattern of
/// <see cref="HapticVocabulary"/>. All are cheap no-ops in flat play or if ui.affordance did not install (but
/// <see cref="Slip"/> and <see cref="Alarm"/>, which play in VR regardless), so callers never need to check first.
/// A refusal reported every frame is felt once per attempt (<see cref="DenyGate.NewAttempt"/>).
/// <c>UI.ActionHints</c> off hides the coaching marks (<see cref="Mark"/>) and the teal "would work" parts; refusals and
/// notices still show.
/// <c>Interaction.Haptics</c> off mutes the haptics only. Allocation-free.
/// </summary>
internal static class Affordance
{
    /// <summary>Colour of a "can't" cue (aim line end, hover ring). Muted, never a full-saturation flash.</summary>
    public static readonly Color DenyColor = new(1f, 0.42f, 0.36f, 0.85f);

    private const float EndStopRepeat = 0.3f;
    private const float DangerSoundRepeat = 0.8f;

    private static readonly DenyGate Gate = new();
    private static readonly RampTrain[] Ramps = { new(), new() };
    private static readonly AlarmTrain[] Dangers = { new(), new() };
    private static readonly float[] EndStopAt = { float.NegativeInfinity, float.NegativeInfinity };
    private static float dangerSoundAt = float.NegativeInfinity;
    private static float progressAt = float.NegativeInfinity;

    /// <summary>Accepted denials since start, for the self-test.</summary>
    public static int Count { get; private set; }

    public static DenyReason LastReason { get; private set; }
    public static bool LastLeft { get; private set; }
    public static Vector3 LastPosition { get; private set; }

    /// <summary>ui.affordance installed (its runtime exists), whatever the setting.</summary>
    public static bool Installed => AffordanceFeature.ActionHints != null;

    /// <summary>Refusal cues run: in VR with ui.affordance installed. Not tied to <c>UI.ActionHints</c>: a failure
    /// is never silent.</summary>
    public static bool Enabled => VRSession.Active && Installed && !SelfTestOff;

    /// <summary>The self-test plays ui.affordance out, as if it had not installed: every plate goes.</summary>
    internal static bool SelfTestOff { get; set; }

    /// <summary>The coaching marks (<see cref="Mark"/> asks for itself) and the teal "would work" parts show (valid-spot
    /// ring, chevron, rising note, reach ray): <see cref="Enabled"/> and <c>UI.ActionHints</c> on. A notice that coaches
    /// passes its text only while this holds.</summary>
    public static bool Hints => Enabled && AffordanceFeature.ActionHints.Value;

    /// <summary>
    /// An attempt by the <paramref name="left"/> hand at <paramref name="worldPos"/> did nothing because of
    /// <paramref name="reason"/>. Rate-limited per reason and hand. Returns true when it was shown.
    /// </summary>
    public static bool Deny(bool left, Vector3 worldPos, DenyReason reason) =>
        Deny(left, worldPos, reason, default);

    /// <summary>As above, with what would work instead (<see cref="DenyHint"/>).</summary>
    public static bool Deny(bool left, Vector3 worldPos, DenyReason reason, DenyHint hint) =>
        DenyCore(left, worldPos, reason, hint, false, null);

    /// <summary>As above, with the refused thing to turn red while the cue shows (<see cref="DenyTint.Target"/>):
    /// an <see cref="Item"/>, a UI <c>Graphic</c> or any component whose renderers to tint. Only a reason that
    /// <see cref="CueBudget.Tints"/> tints it; a part of a character never is (D10: ring only). Null gives no
    /// tint. A non-null <paramref name="text"/> is what the plate says (<see cref="HintLine"/>) in place of the reason's
    /// own words.</summary>
    public static bool Deny(
        bool left,
        Vector3 worldPos,
        DenyReason reason,
        DenyHint hint,
        Component tint,
        string text = null
    ) => DenyCore(left, worldPos, reason, hint, false, tint, text);

    /// <summary>A stamina refusal at the hand: the denied haptic and the wrist raised (the status alert's pulse),
    /// once per attempt. The game's own bar shows the rest.</summary>
    public static void DenyStamina(bool left) => DenyStamina(left, HandPosition(left));

    /// <summary>As <see cref="DenyStamina(bool)"/>, for an attempt at a spot in the world (a wall grab).</summary>
    public static void DenyStamina(bool left, Vector3 worldPos)
    {
        if (Enabled && BuzzAttempt(left, worldPos, DenyReason.NoStamina))
            PeakXR.UI.Spatial.StatusAlerts.Raise();
    }

    /// <summary>As <see cref="Deny(bool, Vector3, DenyReason, DenyHint)"/>, for one of the few call sites whose
    /// refusal must be seen even though its reason is haptic-only elsewhere (<see cref="CueBudget.HapticOnly"/>).
    /// A non-null <paramref name="text"/> is what the plate says.</summary>
    public static bool DenyKept(
        bool left,
        Vector3 worldPos,
        DenyReason reason,
        DenyHint hint = default,
        string text = null
    ) => DenyCore(left, worldPos, reason, hint, false, null, text, keep: true);

    /// <summary>As <see cref="DenyKept"/>, at the hand itself.</summary>
    public static bool DenyKeptAtHand(
        bool left,
        DenyReason reason,
        DenyHint hint = default,
        string text = null
    )
    {
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(left) : null;
        return hand != null
            && DenyCore(left, hand.position, reason, hint, true, null, text, keep: true);
    }

    /// <summary>The reason a refusal at the <paramref name="left"/> hand comes out as there (<see cref="ReasonContext"/>),
    /// which may also move <paramref name="hint"/>; None means it is silenced.</summary>
    public static DenyReason InContext(bool left, DenyReason reason, ref DenyHint hint) =>
        ReasonContext?.Invoke(left, reason, ref hint) ?? reason;

    /// <summary>Set by a feature that knows a hand's context (interact.social's hand-over at a friend's mouth): maps a
    /// refusal at that hand (left, reason) to the one the player needs. Null: reasons pass unchanged.</summary>
    internal static ReasonContextFn ReasonContext;

    /// <summary>Maps a refusal at the <paramref name="left"/> hand to the one its context needs, and may move the
    /// would-work spot (<paramref name="hint"/>) to where that context points. Returning None silences it.</summary>
    internal delegate DenyReason ReasonContextFn(bool left, DenyReason reason, ref DenyHint hint);

    /// <summary>As <see cref="Deny(bool, Vector3, DenyReason)"/>, with <paramref name="text"/> on the plate in place
    /// of the reason's own words.</summary>
    public static bool DenyWithText(bool left, Vector3 worldPos, DenyReason reason, string text) =>
        DenyCore(left, worldPos, reason, default, false, null, text);

    private static bool DenyCore(
        bool left,
        Vector3 worldPos,
        DenyReason reason,
        DenyHint hint,
        bool atHand,
        Component tint,
        string text = null,
        bool keep = false
    )
    {
        if (!Enabled)
            return false;
        // The context a hand is in can name the refusal better than the item's own use (interact.social: a held item
        // at a friend's mouth says CantUse, not its placement's NoWall).
        var mapped = InContext(left, reason, ref hint);
        // The context can also silence a refusal that does not apply there (an own-mouth eat try while feeding a friend).
        if (mapped == DenyReason.None)
            return false;
        // A site keeps, and words, the reason it named, not one the context swapped in.
        if (mapped != reason)
        {
            keep = false;
            text = null;
        }
        reason = mapped;
        if (CueBudget.HapticOnly(reason) && !keep)
        {
            BuzzAttempt(left, worldPos, reason);
            return false;
        }
        // Every report counts toward the attempt, so a refusal reported each frame is felt once at its start.
        bool buzz = Gate.NewAttempt(reason, left, Time.unscaledTime);
        if (!Gate.Allow(reason, left, Time.unscaledTime))
        {
            // A new attempt is still felt; the plate and sound wait out the longer window.
            if (buzz)
                AffordanceRuntime.BuzzOnly(left, reason);
            return false;
        }
        Count++;
        CueLog.Capture.Reason(left, reason, notice: false, Time.unscaledTime);
        Diagnostics.DebugLog.Refusal(left, reason, worldPos);
        LastReason = reason;
        LastLeft = left;
        LastPosition = worldPos;
        Plugin.Log.LogDebug(
            $"[ui.affordance] denied {reason} ({(left ? "left" : "right")} hand) at {worldPos}"
        );
        AffordanceRuntime.Show(
            left,
            worldPos,
            reason,
            hint,
            text ?? DenyText.Compose(reason, hint.Meters),
            atHand: atHand,
            buzz: buzz
        );
        if (tint != null && CueBudget.Tints(reason))
        {
            DenyTint.Target(tint);
            AffordanceRuntime.ClaimTint();
        }
        // Both hands are needed: the free one feels where to go.
        if (reason == DenyReason.NeedsTwoHands)
            Feel(!left, CueFeel.Contact, CueHaptics.Contact);
        return true;
    }

    /// <summary>A haptic-only refusal (<see cref="CueBudget.HapticOnly"/>): recorded every report, felt once per
    /// attempt, nothing seen or heard. True when this report started a new attempt (it was felt).</summary>
    private static bool BuzzAttempt(bool left, Vector3 worldPos, DenyReason reason)
    {
        float now = Time.unscaledTime;
        bool buzz = Gate.NewAttempt(reason, left, now);
        CueLog.Capture.Reason(left, reason, notice: false, now);
        if (!buzz)
            return false;
        Count++;
        LastReason = reason;
        LastLeft = left;
        LastPosition = worldPos;
        Diagnostics.DebugLog.Refusal(left, reason, worldPos);
        Plugin.Log.LogDebug(
            $"[ui.affordance] buzzed {reason} ({(left ? "left" : "right")} hand) at {worldPos}"
        );
        AffordanceRuntime.BuzzOnly(left, reason);
        // Both hands are needed: the free one feels it.
        if (reason == DenyReason.NeedsTwoHands)
            Feel(!left, CueFeel.Contact, CueHaptics.Contact);
        return true;
    }

    private static Vector3 HandPosition(bool left)
    {
        var hand = VRRig.Instance != null ? VRRig.Instance.Hand(left) : null;
        return hand != null ? hand.position : Vector3.zero;
    }

    /// <summary>Per frame while an action fills (a hold, a pull, a charge): a RAMP tick at its own pace, faster and
    /// stronger toward done (<paramref name="fraction"/> 0..1). Not a refusal. <paramref name="hold"/> false for a ramp
    /// that is not a hold's fill (stamina refilling on a grip, a countdown), so it never silences the progress ring's
    /// quarter ticks (<see cref="ProgressActive"/>).</summary>
    public static void Progress(bool left, float fraction, bool hold = true)
    {
        if (!Enabled)
            return;
        if (hold)
            progressAt = Time.unscaledTime;
        if (Ramps[left ? 0 : 1].TryTick(Time.unscaledTime, fraction, out var p))
            Feel(left, CueFeel.Progress, p);
    }

    /// <summary>A hold's <see cref="Progress"/> ramp ran on either hand in the last 0.2 s: it owns this hold's progress
    /// feel, so the progress ring keeps only its completion tick (one hold, one progress haptic).</summary>
    public static bool ProgressActive => Time.unscaledTime - progressAt < 0.2f;

    /// <summary>One TICK as the hand meets something (a hold, a handle, a friend's hand). Not a refusal.</summary>
    public static void Contact(bool left)
    {
        if (Enabled)
            Feel(left, CueFeel.Contact, CueHaptics.Contact);
    }

    /// <summary>An attempt was called off (released early, pulled away): the soft falling note at the hand, no pulse
    /// (it sat under what a hand can feel). Recorded as <see cref="CueFeel.Cancel"/>, which counts once the note played. Not a
    /// refusal; pair it with a <see cref="Deny"/> when the game gave a reason.</summary>
    public static void Cancel(bool left)
    {
        if (!Enabled)
            return;
        CueLog.Capture.Feel(left, CueFeel.Cancel, 0f, true, Haptics.Muted, Time.unscaledTime);
        CueAudio.Play(CueSound.Cancel, HandPosition(left), 1f);
    }

    /// <summary>
    /// Torn off a wall, rope, vine or handle: the fading SLIP triple at Alert, recorded once as
    /// <see cref="CueFeel.Slip"/>, so losing a hold never feels like taking one. Works without ui.affordance: it
    /// checks only that VR is on.
    /// </summary>
    public static void Slip(bool left) => PlayFeel(left, CueFeel.Slip, HapticVocabulary.Slip);

    /// <summary>
    /// One ALARM lub-dub (a lava sting, a hazard grab) at Alert, louder with <paramref name="urgency"/> (0..1),
    /// recorded once as <see cref="CueFeel.Danger"/>. Works without ui.affordance: it checks only that VR is on.
    /// </summary>
    public static void Alarm(bool left, float urgency = 1f) =>
        PlayFeel(left, CueFeel.Danger, HapticVocabulary.AlarmPair(urgency));

    private static void PlayFeel(bool left, CueFeel feel, HapticPulse[] pattern)
    {
        // Not Enabled: the cues these replace never needed ui.affordance, and must not go quiet without it.
        if (!VRSession.Active)
            return;
        // The runtime holds the hand for the whole pattern and plays the pulses after the first; without it
        // (ui.affordance not installed or not started) only this first pulse plays.
        AffordanceRuntime.PlayPattern(left, pattern);
        Feel(left, feel, pattern[0]);
    }

    /// <summary>A gesture hit its limit (spool length, zoom, cannon angle, a slider's end): one hard thunk and a
    /// dull knock at the hand. Call it on reaching the limit; repeats within 0.3 s are dropped.</summary>
    public static void EndStop(bool left)
    {
        if (!Enabled)
            return;
        float now = Time.unscaledTime;
        ref float at = ref EndStopAt[left ? 0 : 1];
        if (now - at < EndStopRepeat)
            return;
        at = now;
        Feel(left, CueFeel.EndStop, CueHaptics.EndStop);
        CueAudio.Play(CueSound.EndStop, HandPosition(left), 1f);
    }

    /// <summary>
    /// Per frame while harm nears (food about to burn, a lit fuse, a lethal item): ALARM pairs that come closer and
    /// stronger with <paramref name="urgency"/> (0..1), a trembling note now and then, and a red ring with the "!" glyph
    /// at <paramref name="worldPos"/>. A warning, not a refusal. Its pulses yield while a held pattern (a refusal, a
    /// SLIP) plays on that hand. <paramref name="hapticOnly"/>: the ALARM train alone, for harm the game already
    /// shows (passing out, a fall).
    /// </summary>
    public static void Danger(bool left, Vector3 worldPos, float urgency, bool hapticOnly = false)
    {
        if (!Enabled)
            return;
        float now = Time.unscaledTime;
        if (Dangers[left ? 0 : 1].TryTick(now, urgency, out var p))
        {
            if (!Haptics.Held(left))
                Feel(left, CueFeel.Danger, p);
            if (!hapticOnly && now - dangerSoundAt >= DangerSoundRepeat)
            {
                dangerSoundAt = now;
                CueAudio.Play(CueSound.Danger, worldPos, 1f);
            }
        }
        if (!hapticOnly)
            AffordanceRuntime.Hover(left, worldPos, DenyReason.DangerSoon, default);
    }

    /// <summary>Plays a cue sound at <paramref name="worldPos"/> (<see cref="CueSound.Transmit"/> for a ping or
    /// call that went out). False in flat play or when this request played nothing (<see cref="CueAudio.Play"/>).</summary>
    public static bool Play(CueSound sound, Vector3 worldPos, float volume = 1f) =>
        Enabled && CueAudio.Play(sound, worldPos, volume);

    private static void Feel(bool left, CueFeel feel, HapticPulse p)
    {
        // Danger and Slip warn like a refusal; the other feels answer what the hand did.
        bool delivered = Haptics.Play(
            left,
            p,
            feel is CueFeel.Danger or CueFeel.Slip ? HapticPriority.Alert : HapticPriority.Cue,
            // RAMP ticks every 0.1-0.2 s: a duck tail after each would all but silence the fire rumble.
            duckTail: feel != CueFeel.Progress
        );
        CueLog.Capture.Feel(left, feel, p.Amplitude, delivered, Haptics.Muted, Time.unscaledTime);
    }

    /// <summary>
    /// Not a refusal but something the game did on its own that the hands did not show (the held item stowed when a
    /// climb started): a single TICK, a navy plate at <paramref name="worldPos"/> and a teal ring at a separate
    /// <paramref name="hint"/> spot. Same rate limit. The plate says <paramref name="text"/>, else the reason's own words;
    /// with neither the hand only feels the TICK. <see cref="DenyReason.Coach"/> is a one-shot coaching notice: no bell,
    /// and its caller passes no text while <see cref="Hints"/> is off. A haptic-only reason (<see cref="CueBudget.HapticOnly"/>) shows nothing unless
    /// <paramref name="keep"/>.
    /// </summary>
    public static bool Inform(
        bool left,
        Vector3 worldPos,
        DenyReason reason,
        DenyHint hint,
        string text = null,
        bool keep = false
    )
    {
        // A refusal on show at this hand, or one just felt there, keeps it. False: not shown, so a caller whose notice
        // must not be lost tells again.
        if (
            !Enabled
            || (CueBudget.HapticOnly(reason) && !keep)
            || AffordanceRuntime.RefusalShowing(left)
            || !Gate.Allow(reason, left, Time.unscaledTime)
        )
            return false;
        string line = text ?? DenyText.Compose(reason, hint.Meters);
        if (line.Length > 0)
            CueLog.Capture.Reason(left, reason, notice: true, Time.unscaledTime);
        AffordanceRuntime.Show(left, worldPos, reason, hint, line, notice: true);
        return true;
    }

    /// <summary>
    /// The red preview of a refused placement: right after a <see cref="Deny"/> that returned true, a red ghost of
    /// <paramref name="prefab"/> (the game's placement preview) at the refused spot, for as long as the refusal shows.
    /// </summary>
    public static void Preview(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        if (Enabled)
        {
            DenyTint.Ghost(prefab, position, rotation);
            AffordanceRuntime.ClaimTint();
        }
    }

    /// <summary>A refusal at the hand felt only, whatever <see cref="CueBudget.HapticOnly"/> says of its reason: for a
    /// site whose missing cue already tells the player (a book's join with no second-grip ring). Recorded as any
    /// haptic-only refusal. True when this report was felt.</summary>
    public static bool BuzzAtHand(bool left, DenyReason reason) =>
        Enabled && BuzzAttempt(left, HandPosition(left), reason);

    /// <summary>Deny at the hand itself, for refusals with no spot in the world (two-handed use, a throw).</summary>
    public static bool DenyAtHand(bool left, DenyReason reason, DenyHint hint = default) =>
        DenyAtHand(left, reason, hint, null);

    /// <summary>As above, with the refused thing to turn red (see the tint <see cref="Deny"/> overload), for a reason
    /// that <see cref="CueBudget.Tints"/>. A non-null <paramref name="text"/> is what the plate says.</summary>
    public static bool DenyAtHand(
        bool left,
        DenyReason reason,
        DenyHint hint,
        Component tint,
        string text = null
    )
    {
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(left) : null;
        return hand != null && DenyCore(left, hand.position, reason, hint, true, tint, text);
    }

    /// <summary>
    /// This frame the <paramref name="left"/> hand points or aims at <paramref name="worldPos"/>, where the game would
    /// refuse. Shows a red ring there while called: the player has not tried anything yet. With <paramref name="say"/> a
    /// red plate instead, which says <paramref name="text"/> or the reason's own words. No haptic, no sound. A
    /// haptic-only reason (<see cref="CueBudget.HapticOnly"/>) shows nothing unless <paramref name="keep"/>.
    /// </summary>
    public static void Hover(
        bool left,
        Vector3 worldPos,
        DenyReason reason,
        DenyHint hint = default,
        string text = null,
        bool keep = false,
        bool say = false
    )
    {
        if (Enabled && (keep || !CueBudget.HapticOnly(reason)))
            AffordanceRuntime.Hover(left, worldPos, reason, hint, notice: false, text, say: say);
    }

    /// <summary>A coaching mark while called every frame (<see cref="DenyReason.Coach"/>): a navy plate over where the hand
    /// should go (<paramref name="hint"/>'s spot, else <paramref name="worldPos"/>), no haptic, no sound; without a
    /// <paramref name="text"/> it draws nothing. <c>UI.ActionHints</c> off hides it, and it takes no slot from others then:
    /// this is the one place that asks. <paramref name="forceText"/> is for a mark whose text is the message: it shows
    /// whatever that setting says and keeps the plate from a notice at that hand; call it only while
    /// <see cref="MarkFree"/>.</summary>
    public static void Mark(
        bool left,
        Vector3 worldPos,
        DenyHint hint,
        string text = null,
        bool forceText = false
    )
    {
        if (forceText ? Enabled : Hints)
            AffordanceRuntime.Hover(
                left,
                worldPos,
                DenyReason.Coach,
                hint,
                notice: true,
                text,
                forceText
            );
    }

    /// <summary>ui.affordance can draw, and no other feature marks the <paramref name="left"/> hand this frame or
    /// the last: a forced-text <see cref="Mark"/> goes up, and stays up, only while this holds.</summary>
    public static bool MarkFree(bool left) => Enabled && AffordanceRuntime.HoverFree(left);

    /// <summary>Colour of the "this would work" part of a cue (the valid spot, the end of the real range).</summary>
    public static readonly Color HintColor = new(0.45f, 0.9f, 0.82f, 0.75f);

    /// <summary>The self-test starts from a clean rate limit so its denials are not swallowed.</summary>
    public static void ResetGate() => Gate.Reset();
}
