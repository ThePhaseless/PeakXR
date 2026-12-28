using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Common;
using PeakXR.UI.Spatial;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.UI.Affordances;

/// <summary>
/// Draws what <see cref="Affordance"/> reports: per-hand denied haptic patterns; per refusal a red plate at the refused
/// spot that says why and what to do instead, per notice or coaching mark a navy one (<see cref="HintPlates"/>); where the
/// caller knows what would work, a teal ring at that spot joined to the refused one by a thin teal line; a ring at a spot
/// the hand points at where the game would refuse; and, while a hand points to interact, a faint ray as long as the real
/// interaction reach. The reach matches interact.physical's clamp (InteractPatches.Raycasts: <c>Interaction.distance</c>
/// minus the hand's offset from the camera), and an interactible that the ray finds past it gets a hover cue. Everything
/// fades; nothing flashes.
/// </summary>
[DefaultExecutionOrder(31300)]
internal sealed class AffordanceRuntime : MonoBehaviour
{
    private const int RingPoints = 24;
    private const float HoverFade = 0.15f;
    private const float RayWidth = 0.0025f;

    /// <summary>A rim stroke's width over its coloured stroke's: a thin dark edge each side.</summary>
    private const float RimWidth = 1.9f;

    private static readonly Color RayColor = new(1f, 1f, 1f, 0.35f);

    /// <summary>The thin dark edge on both sides of a "can't" stroke, so the red reads on red rock, snow and sky.</summary>
    private static readonly Color RimColor = new(0.06f, 0.03f, 0.03f, 0.6f);

    /// <summary>The second-grip ring's size, degrees: the 2.5 degree hover ring alone was lost on a patterned sleeve
    /// once its line, chevron and label went (vr.14c run 4), so it is larger, opaque and rimmed.</summary>
    private const float GripRingDegrees = 4f;

    /// <summary>The second-grip ring's dark rims: opaque, and a stroke wide each side, so the ring holds against a
    /// bright sky (vr.14d: the refusal ring's 0.6 rim barely showed there).</summary>
    private static readonly Color GripRimColor = new(RimColor.r, RimColor.g, RimColor.b, 1f);

    private const float GripRimWidth = 3f;

    /// <summary>The second-grip ring's teal at full opacity.</summary>
    private static readonly Color GripColor = new(
        Affordance.HintColor.r,
        Affordance.HintColor.g,
        Affordance.HintColor.b,
        1f
    );
    private static readonly RaycastHit[] RayHits = new RaycastHit[16];

    /// <summary>One cue in the world: the refused spot (a plate, or a hover's ring with its glyph), the valid spot (double
    /// ring), the line between with a chevron travelling toward the valid spot.</summary>
    private sealed class Cue
    {
        public LineRenderer Hint,
            Link;

        /// <summary>A hover's ring at the refused spot; a refusal has a plate there and none of these.</summary>
        public LineRenderer Deny;

        /// <summary>Children of <see cref="Deny"/> (they share its pose): slash, bar or pin, and the wait arc.</summary>
        public LineRenderer Mark,
            Arc;

        /// <summary>Dark rims: a wider dark stroke drawn under the ring, the glyph and the wait arc.</summary>
        public LineRenderer RingRim,
            MarkRim,
            ArcRim;

        /// <summary>Child of <see cref="Hint"/>: the inner ring that makes it a double ring.</summary>
        public LineRenderer Inner;

        /// <summary>Second-grip ring only: dark rims under <see cref="Hint"/> and <see cref="Inner"/>.</summary>
        public LineRenderer HintRim,
            InnerRim;
        public LineRenderer Chevron;

        public bool Left;
        public CueGlyph Glyph;
        public Vector3 Position;
        public DenyReason Reason;
        public DenyHint Spot;
        public bool Notice;

        /// <summary>Angular diameter of its rings (<see cref="CueLayout"/>), less far out
        /// (<see cref="MarkSize.FarShare"/>).</summary>
        public float Degrees;

        /// <summary>The refusal is about the hand itself, with nothing in it: the plate follows the hand.</summary>
        public bool AtHand;

        /// <summary>The refusal is about this item in the hand: the plate follows it, and once the item is destroyed keeps
        /// its last place.</summary>
        public Item Item;

        /// <summary>What the plate keeps clear of, metres.</summary>
        public float Radius = HintPlates.SpotRadius;

        /// <summary>What its plate reads, or null for a ring. <see cref="Text"/> is the caller's part of it: a hover
        /// composes a new line only when that, the reason or the distance (in 10 cm steps) changes.</summary>
        public string Line,
            Text;
        public int Decimeters;

        // Hover bookkeeping.
        public int Frame = -10;

        /// <summary>The mark's text is the message itself: it stands in front of a notice at the same hand.</summary>
        public bool ForceText;
        public float SeenAt = -100f;

        // Refusal bookkeeping (one refusal cue per hand). The refused attempt is still held (the trigger, else the
        // grip, that was down when it was refused): the cue stays.
        public float At = -100f;
        public bool Holding;
        public bool ByTrigger;
        public float HeldUntil = -100f;
        public float HoldCap;

        /// <summary>The slot's plate was this cue's in the last pose.</summary>
        public bool Fed;

        /// <summary>This frame's opacity of a refusal cue.</summary>
        public float Alpha;

        /// <summary>Its plate has been drawn at a readable opacity since it started.</summary>
        public bool Drawn = true;
    }

    private static AffordanceRuntime instance;
    private const int ArcPoints = 9;

    private readonly HapticPatternPlayer leftBuzz = new();
    private readonly HapticPatternPlayer rightBuzz = new();

    /// <summary>Per hand (0 left): the pattern playing is a refusal's, whose pulses go into the refusal record; a feel
    /// pattern (SLIP, ALARM pair) is recorded once by Affordance instead.</summary>
    private readonly bool[] refusalBuzz = new bool[2];

    /// <summary>Per hand (0 left): when its last refusal buzz began (unscaled time).</summary>
    private readonly float[] feltAt = { float.NegativeInfinity, float.NegativeInfinity };

    /// <summary>How long after a refusal's buzz began a notice at that hand waits, seconds: the 0.17 s pattern, then time
    /// enough that a plate is not taken for its reason.</summary>
    private const float FeltSeconds = 0.5f;

    /// <summary>One refusal cue per hand (0 left, 1 right): a refusal on one hand never replaces the other's, so a
    /// cue for both hands at once (a slide, the feet) or a free hand's refusal right after keeps both drawn
    /// (VR run 33).</summary>
    private readonly Cue[] denials =
    {
        new() { Left = true },
        new(),
    };

    /// <summary>The refusal or notice shown last.</summary>
    private Cue denied;

    /// <summary>The refusal whose red preview <see cref="DenyTint"/> shows (one at a time).</summary>
    private Cue tintOwner;
    private readonly Cue[] hovers =
    {
        new() { Left = true },
        new(),
    };

    /// <summary>Per hand, the ring at a held item's second grip (<see cref="GripRing"/>): only its <see cref="Cue.Hint"/> double ring is drawn, at <see cref="Cue.Position"/>
    /// and <see cref="Cue.Alpha"/>, and its <see cref="Cue.Line"/> on a plate.</summary>
    private readonly Cue[] grips = { new(), new() };
    private LineRenderer ray;
    private bool built;

    /// <summary>HideAll has run and nothing was shown since: flat play skips the per-frame hide.</summary>
    private bool allHidden;

    /// <summary>Every cue was idle at the last full pose, which hid them all: later idle frames skip posing.</summary>
    private bool idlePosed;

    public static void Create()
    {
        var go = new GameObject("PeakXR_Affordance");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<AffordanceRuntime>();
        instance.denied = instance.denials[1];
    }

    /// <summary>The red preview the caller just set (a placement ghost, a tint target) belongs to the refusal shown
    /// last, and ends with it.</summary>
    public static void ClaimTint()
    {
        if (instance != null)
            instance.tintOwner = instance.denied;
    }

    /// <summary>A refusal (not a notice) is still on show at this hand: what the player just tried and why it failed
    /// outranks a notice, which waits instead of replacing it (vr.47: a MicAlwaysOn notice took the hand's cue). So is
    /// one that is only felt, for <see cref="FeltSeconds"/>: a plate that soon reads as its reason (vr.101: a thorn's
    /// Stuck buzz with the hand near the mouth showed "Mic is always on" 0.07 s in).</summary>
    public static bool RefusalShowing(bool left)
    {
        var self = instance;
        if (self == null)
            return false;
        if (Time.unscaledTime - self.feltAt[left ? 0 : 1] < FeltSeconds)
            return true;
        var d = self.denials[left ? 0 : 1];
        return d.Reason != DenyReason.None
            && !d.Notice
            && !DenyFade.Over(Time.unscaledTime - d.At, d.HeldUntil - d.At);
    }

    /// <param name="line">What the plate reads. A notice with nothing to say is only felt.</param>
    /// <param name="notice">Information, not a refusal: a navy plate and a single TICK.</param>
    /// <param name="buzz">A refusal's DENY or SLIP triple plays: false when the report continues an attempt already
    /// felt (<see cref="DenyGate.NewAttempt"/>), so the plate and sound repeat without it.</param>
    public static void Show(
        bool left,
        Vector3 pos,
        DenyReason reason,
        DenyHint hint,
        string line,
        bool notice = false,
        bool atHand = false,
        bool buzz = true
    )
    {
        var self = instance;
        if (self == null)
            return;
        var now = Time.unscaledTime;
        if (notice)
        {
            var tick = HapticVocabulary.Tick;
            CueLog.Capture.Pulse(
                left,
                tick.Amplitude,
                tick.Seconds,
                Haptics.Play(left, tick),
                now,
                Haptics.Muted
            );
        }
        else if (buzz)
            self.StartBuzz(left, reason, now);
        if (notice && line.Length == 0)
            return;
        var d = self.denials[left ? 0 : 1];
        // The same refusal reported again while its cue is up (even every frame) keeps one live cue: it never
        // restarts from 0, which would blink or never get drawn (DenyFade.Refresh).
        float start = DenyFade.Refresh(
            d.At,
            d.HeldUntil,
            now,
            d.Reason == reason && d.Notice == notice
        );
        // Diagnostic (rare, so the string is fine): this hand's previous cue was replaced before its plate was ever
        // drawn, which a self-test reports as "no plate drawn".
        if (!d.Drawn && d.Reason != DenyReason.None && now - d.At < 1f)
            Plugin.Log.LogInfo(
                $"[ui.affordance] {(left ? "left" : "right")} {d.Reason} replaced by {reason} "
                    + $"{now - d.At:0.000} s after it, before its plate was drawn"
            );
        if (start != d.At)
            d.Drawn = false;
        d.Notice = notice;
        d.Glyph = DenyGlyph.For(reason);
        d.Line = line;
        PlayCue(reason, notice, pos, hint);
        var held =
            Character.localCharacter != null ? Character.localCharacter.data.currentItem : null;
        bool carrying = held != null && LocalHold.ItemInLeftHand == left;
        // The source decides, not distance: a refusal of the hand's own action (Affordance.DenyAtHand) is about the item
        // in it, else about the hand; a world target 30 cm away stays a world cue.
        d.Item = atHand && carrying ? held : null;
        d.AtHand = atHand && !carrying;
        d.Radius =
            d.Item != null ? HintPlates.Radius(d.Item)
            : d.AtHand ? CueLayout.AboveHand
            : HintPlates.SpotRadius;
        // A placement ghost or tint target comes from the caller (ClaimTint). This hand's new refusal ends its own old
        // preview, never the other hand's.
        if (self.tintOwner == d || self.tintOwner == null || !DenyTint.Active)
        {
            DenyTint.Clear();
            self.tintOwner = null;
        }
        d.Position = pos;
        d.Reason = reason;
        d.Spot = hint;
        d.At = start;
        ref var input = ref VRInput.Hand(left);
        d.ByTrigger = input.Trigger > 0.5f;
        d.Holding = !notice && (d.ByTrigger || input.Grip > 0.5f);
        d.HoldCap = DenyFade.HoldCap(d.ByTrigger, carrying);
        d.HeldUntil = now;
        self.denied = d;
    }

    private static HintSlot SlotOf(bool left, bool notice) =>
        (left, notice) switch
        {
            (true, false) => HintSlot.RefusalLeft,
            (false, false) => HintSlot.RefusalRight,
            (true, true) => HintSlot.CoachLeft,
            _ => HintSlot.CoachRight,
        };

    /// <summary>The live plate of the <paramref name="left"/> hand's refusal or notice, for the self-test: false unless it
    /// is drawn and clearly visible. <paramref name="radius"/> is half its height, metres.</summary>
    public static bool DeniedPlate(bool left, out Vector3 center, out float radius)
    {
        center = default;
        radius = 0f;
        var self = instance;
        if (self == null || !self.built)
            return false;
        var d = self.denials[left ? 0 : 1];
        return d.Alpha > 0f
            && HintPlates.Drawn(
                SlotOf(left, d.Notice),
                out center,
                out radius,
                out float alpha,
                out _
            )
            && alpha > 0.3f;
    }

    /// <summary>Keeps the <paramref name="left"/> hand's refusal plate out of the eyes, all else of the cue and its record
    /// as they are, for the self-test's pixel read (#364).</summary>
    public static void HidePlate(bool left, bool hide) =>
        HintPlates.KeepOut(SlotOf(left, notice: false), hide);

    /// <summary>A teal "would work" part (valid-spot ring, link, chevron) is drawn now, for the self-test.</summary>
    public static bool HintDrawn
    {
        get
        {
            var self = instance;
            if (self == null || !self.built)
                return false;
            foreach (var cue in self.All)
            {
                if (cue.Hint.enabled || cue.Link.enabled || cue.Chevron.enabled)
                    return true;
            }
            return false;
        }
    }

    /// <summary>A plate is up now, for the self-test.</summary>
    public static bool LabelShown => HintPlates.Latest != null;

    /// <summary>What the plate that came up last reads (title, then how rows), for the self-test.</summary>
    public static string LabelText => HintPlates.Latest?.Text;

    /// <summary>That plate's title, for the self-test to measure its angular size.</summary>
    public static TMP_Text Label => HintPlates.Latest?.Title;

    /// <summary>A refusal cue, or a notice shown as one (<see cref="Affordance.Inform"/>), drawn this frame, for the
    /// self-test's eye reads: it fades on real time and reads as a change between two reads (#320). Hover and grip rings are
    /// not counted. <paramref name="reason"/> and <paramref name="text"/> (what it reads) name it.</summary>
    public static bool CueDrawn(out DenyReason reason, out string text)
    {
        reason = default;
        text = null;
        var self = instance;
        if (self == null || !self.built || !Affordance.Enabled)
            return false;
        foreach (var d in self.denials)
            if (d.Alpha > 0.001f)
            {
                reason = d.Reason;
                text = d.Line;
                return true;
            }
        return false;
    }

    /// <summary>The reach ray is drawn now, for the self-test.</summary>
    public static bool RayShown => instance != null && instance.built && instance.ray.enabled;

    private Cue[] All =>
        all ??= new[] { denials[0], denials[1], hovers[0], hovers[1], grips[0], grips[1] };
    private Cue[] all;

    /// <summary>
    /// The free hand's ring at the held item's second grip: the hover's teal double ring at <paramref name="spot"/>
    /// at <paramref name="alpha"/>, which the caller fades (Core <see cref="SecondGripRing"/>), with no line, chevron
    /// or sound. <paramref name="text"/> stands over it on a plate. Call every frame it shows; a frame without a
    /// call hides it.
    /// </summary>
    public static void GripRing(bool left, Vector3 spot, float alpha, string text = null)
    {
        var self = instance;
        if (self == null)
            return;
        var g = self.grips[left ? 0 : 1];
        g.Position = spot;
        g.Alpha = alpha;
        g.Line = text;
        g.Reason = DenyReason.Coach;
        g.Frame = Time.frameCount;
    }

    /// <summary>The <paramref name="left"/> hand's second-grip ring is drawn now, where and how opaque, for the
    /// self-test.</summary>
    public static bool GripRingDrawn(bool left, out Vector3 center, out float alpha)
    {
        center = default;
        alpha = 0f;
        var self = instance;
        if (self == null || !self.built)
            return false;
        var g = self.grips[left ? 0 : 1];
        if (!g.Hint.enabled)
            return false;
        center = g.Hint.transform.position;
        alpha = GripAlpha(g);
        return true;
    }

    /// <summary>Any part of the <paramref name="left"/> hand's hover cue (rings, glyph, line, chevron, plate) is drawn now,
    /// and for which reason, for the self-test.</summary>
    public static bool HoverDrawn(bool left, out DenyReason reason)
    {
        reason = DenyReason.None;
        var self = instance;
        if (self == null || !self.built)
            return false;
        var h = self.hovers[left ? 0 : 1];
        reason = h.Reason;
        return h.Deny.enabled
            || h.Hint.enabled
            || h.Link.enabled
            || h.Chevron.enabled
            || HoverPlateDrawn(h, out _, out _, out _);
    }

    /// <summary>The <paramref name="left"/> hand's hover or mark ring as drawn now, for the self-test: true while its
    /// refused ring (else its teal valid-spot ring) is enabled and clearly visible. <paramref name="reason"/> is the
    /// hover's reason, <paramref name="center"/> that ring's centre, or the spot its plate points at. Hovers
    /// never reach <see cref="CueLog"/>, so this is how a step sees them.</summary>
    public static bool HoverDrawn(bool left, out DenyReason reason, out Vector3 center) =>
        HoverDrawn(left, out reason, out center, out _);

    /// <summary>As above, with that ring's <paramref name="radius"/> in metres (half the height of a plate).</summary>
    public static bool HoverDrawn(
        bool left,
        out DenyReason reason,
        out Vector3 center,
        out float radius
    )
    {
        reason = DenyReason.None;
        center = default;
        radius = 0f;
        var self = instance;
        if (self == null || !self.built)
            return false;
        var h = self.hovers[left ? 0 : 1];
        reason = h.Reason;
        if (HoverPlateDrawn(h, out center, out radius, out float alpha))
            return alpha > 0.3f;
        var ring =
            h.Deny.enabled ? h.Deny
            : h.Hint.enabled ? h.Hint
            : null;
        if (ring == null)
            return false;
        center = ring.transform.position;
        radius = ring.transform.localScale.x;
        return ring.sharedMaterial.color.a > 0.3f;
    }

    /// <summary>The hover's plate is drawn: the spot it points at, half its height in metres and its opacity.</summary>
    private static bool HoverPlateDrawn(Cue h, out Vector3 spot, out float half, out float alpha)
    {
        spot = PlateSpot(h);
        half = alpha = 0f;
        return h.Fed
            && HintPlates.Drawn(SlotOf(h.Left, h.Notice), out _, out half, out alpha, out _);
    }

    /// <summary>Nobody else marks the <paramref name="left"/> hand's hover slot: it was last written over a frame
    /// ago, or by a mark that forces its text. The slot is last-writer-wins and the reach ray writes it after
    /// rig.camera, so a mark that must not be replaced goes up, and stays up, only while this holds.</summary>
    public static bool HoverFree(bool left)
    {
        var self = instance;
        if (self == null)
            return false;
        var h = self.hovers[left ? 0 : 1];
        return h.ForceText || h.Frame < Time.frameCount - 1;
    }

    /// <summary>Per frame while it holds; silent (a refusal that follows sounds once, with its own plate). A
    /// <paramref name="notice"/> is a coaching mark: a navy plate, or nothing without a <paramref name="text"/>.
    /// <paramref name="say"/> draws the refusal's red plate in place of the ring.</summary>
    public static void Hover(
        bool left,
        Vector3 pos,
        DenyReason reason,
        DenyHint hint,
        bool notice = false,
        string text = null,
        bool forceText = false,
        bool say = false
    )
    {
        var self = instance;
        if (self == null)
            return;
        var h = self.hovers[left ? 0 : 1];
        int dm = Mathf.RoundToInt(Mathf.Max(0f, hint.Meters) * 10f);
        if (notice)
            h.Line = text ?? "";
        else if (!say)
            h.Line = null;
        else if (
            h.Notice
            || h.Line == null
            || h.Reason != reason
            || h.Decimeters != dm
            || !ReferenceEquals(h.Text, text)
        )
            h.Line = text ?? DenyText.Compose(reason, dm * 0.1f);
        h.Text = text;
        h.Decimeters = dm;
        h.Glyph = DenyGlyph.For(reason);
        h.Position = pos;
        h.Reason = reason;
        h.Spot = hint;
        h.Notice = notice;
        h.ForceText = forceText && text != null;
        h.Frame = Time.frameCount;
        h.SeenAt = Time.unscaledTime;
    }

    private void OnEnable()
    {
        LatePose.Posed += Pose;
        UnityEngine.SceneManagement.SceneManager.sceneUnloaded += SceneUnloaded;
    }

    private void OnDisable()
    {
        LatePose.Posed -= Pose;
        UnityEngine.SceneManagement.SceneManager.sceneUnloaded -= SceneUnloaded;
    }

    private static void SceneUnloaded(UnityEngine.SceneManagement.Scene _) => DenyTint.Dispose();

    private void Update()
    {
        var now = Time.unscaledTime;
        Buzz(leftBuzz, true, now);
        Buzz(rightBuzz, false, now);
    }

    /// <summary>The one sound a shown cue plays (<see cref="CueBudget.SoundFor"/>): refused at the spot, a notice's
    /// bell at its valid spot when the hints show one, nothing for a coaching mark.</summary>
    private static void PlayCue(DenyReason reason, bool notice, Vector3 pos, DenyHint hint)
    {
        if (!CueBudget.SoundFor(reason, notice, out var sound))
            return;
        bool spot =
            notice && Affordance.Hints && hint.HasSpot && (hint.SpotNow - pos).sqrMagnitude > 1e-4f;
        CueAudio.Play(sound, spot ? hint.SpotNow : pos, 1f);
    }

    /// <summary>Only the denied haptic, for a new attempt at a refusal whose plate and sound are still rate-limited
    /// (<see cref="DenyGate.NewAttempt"/>).</summary>
    public static void BuzzOnly(bool left, DenyReason reason)
    {
        if (instance != null)
            instance.StartBuzz(left, reason, Time.unscaledTime);
    }

    /// <summary>A feel pattern (SLIP, ALARM pair) at Alert: holds the hand for its whole length and plays every pulse
    /// after the first, which the caller sends and records itself. Nothing without the runtime.</summary>
    public static void PlayPattern(bool left, HapticPulse[] pattern)
    {
        if (instance != null)
            instance.StartPattern(left, pattern, Time.unscaledTime, refusal: false, first: 1);
    }

    private void StartBuzz(bool left, DenyReason reason, float now)
    {
        feltAt[left ? 0 : 1] = now;
        StartPattern(left, DenyHaptics.For(reason), now, refusal: true, first: 0);
    }

    private void StartPattern(bool left, HapticPulse[] pattern, float now, bool refusal, int first)
    {
        (left ? leftBuzz : rightBuzz).Start(pattern, now, first);
        refusalBuzz[left ? 0 : 1] = refusal;
        // The whole pattern holds the hand, gaps included: nothing lower cuts or slips into it.
        var last = pattern[pattern.Length - 1];
        Haptics.Hold(left, HapticPriority.Alert, last.At + last.Seconds);
    }

    private void Buzz(HapticPatternPlayer player, bool left, float now)
    {
        bool stepped = false;
        while (player.TryNext(now, out var pulse))
        {
            stepped = true;
            bool sent = Haptics.Play(left, pulse, HapticPriority.Alert);
            if (refusalBuzz[left ? 0 : 1])
                CueLog.Capture.Pulse(
                    left,
                    pulse.Amplitude,
                    pulse.Seconds,
                    sent,
                    now,
                    Haptics.Muted
                );
        }
        // Late steps push the rest back, so the hold set in StartPattern is extended to the new last pulse.
        if (stepped && player.Playing)
            Haptics.Hold(left, HapticPriority.Alert, player.Remaining(now));
    }

    private void LateUpdate()
    {
        var rig = VRRig.Instance;
        if (!Affordance.Enabled || rig == null || rig.Head == null)
        {
            HideAll();
            return;
        }
        allHidden = false;
        if (!built)
            Build();
        UpdateRay(rig);
        Pose();
    }

    /// <summary>
    /// The pointing hand's interact reach. The game's own pick from the hand (Interaction.DoInteractableRaycasts,
    /// Interaction.cs:196, run by interact.physical), its sphere fallback (:239-262) included, has already said what this
    /// hand's grip gets (<see cref="PhysicalInteraction.GripGets"/>); only when that is nothing does an interactible straight ahead past the reach get the "Too far" cue. The ray skips
    /// what vanilla skips (:224): your own ragdoll, the held item and arrows stuck in you.
    /// </summary>
    private void UpdateRay(VRRig rig)
    {
        int hand = PhysicalInteraction.AimHand;
        var c = Character.localCharacter;
        var interaction = Interaction.instance;
        var cam = MainCamera.instance;
        var gui = GUIManager.instance;
        var aim = hand >= 0 ? rig.Aim(hand == 0) : null;
        if (
            aim == null
            || !AffordanceFeature.ReachRay.Value
            || !Affordance.Hints
            || LaserPointer.Showing
            || c == null
            || interaction == null
            || cam == null
            || !c.data.fullyConscious
            || (gui != null && (gui.windowBlockingInput || gui.wheelActive))
            || UsingItemIn(c, hand == 0)
        )
        {
            ray.enabled = false;
            return;
        }
        float full = interaction.distance;
        float reach = Mathf.Max(0f, full - Vector3.Distance(cam.transform.position, aim.position));
        var origin = aim.position;
        var dir = aim.forward;
        float length = reach;
        int n = Physics.RaycastNonAlloc(
            origin,
            dir,
            RayHits,
            full,
            HelperFunctions.GetMask(HelperFunctions.LayerType.AllPhysical),
            QueryTriggerInteraction.Collide
        );
        int best = -1;
        for (int i = 0; i < n; i++)
        {
            if (
                (best < 0 || RayHits[i].distance < RayHits[best].distance)
                && HandAim.Counts(c, RayHits[i])
            )
                best = i;
        }
        if (best >= 0)
        {
            var hit = RayHits[best];
            if (hit.distance <= reach)
                length = hit.distance;
            else if (PhysicalInteraction.GripGets(hand == 0) == null)
            {
                var target = hit.collider.GetComponentInParent<IInteractible>();
                if (target != null && target.IsInteractible(c))
                    Affordance.Hover(
                        hand == 0,
                        hit.point,
                        DenyReason.OutOfReach,
                        DenyHint.Range(origin, hit.point, reach)
                    );
            }
        }
        for (int i = 0; i < n; i++)
            RayHits[i] = default;
        ray.SetPosition(0, origin);
        ray.SetPosition(1, origin + dir * length);
        // A hand at the face (a bugle at the mouth) would draw the ray across the view.
        ray.enabled =
            length > 0.02f
            && (
                rig.Head == null
                || !LaserLook.CrossesFace(
                    origin.N(),
                    (origin + dir * length).N(),
                    rig.Head.position.N()
                )
            );
    }

    /// <summary>The hand holds the current item and is using it (a toot, a cast, eating): its index is off the
    /// trigger by grip, not to point, so no reach ray.</summary>
    private static bool UsingItemIn(Character c, bool left)
    {
        var item = c.data.currentItem;
        return item != null
            && LocalHold.ItemInLeftHand == left
            && (item.isUsingPrimary || item.isUsingSecondary || item.progress > 0f);
    }

    /// <summary>Poses rings and plates; runs late and again right before rendering for the ones that follow a hand.</summary>
    private void Pose()
    {
        var rig = VRRig.Instance;
        if (!built || rig == null || rig.Head == null || !Affordance.Enabled)
            return;
        var now = Time.unscaledTime;
        // Nothing showing (no refusal, hover or tint): one full pose hides it all, later idle frames skip.
        bool idle =
            !DenyTint.Active
            && Idle(denials[0], now)
            && Idle(denials[1], now)
            && HoverAlpha(hovers[0], now) <= 0f
            && HoverAlpha(hovers[1], now) <= 0f
            && GripAlpha(grips[0]) <= 0f
            && GripAlpha(grips[1]) <= 0f;
        if (!idle || !idlePosed)
            PoseCues(rig, now);
        idlePosed = idle;
        // Always: other features ask for plates too.
        HintPlates.Pose(rig, transform);
        if (idle)
            return;
        var eye = rig.Head.position;
        CapturePlate(denials[0], eye, now);
        CapturePlate(denials[1], eye, now);
    }

    private void PoseCues(VRRig rig, float now)
    {
        var eye = rig.Head.position;
        for (int i = 0; i < 2; i++)
        {
            var d = denials[i];
            if (d.Holding)
            {
                ref var input = ref VRInput.Hand(d.Left);
                if (
                    (d.ByTrigger ? input.Trigger > 0.5f : input.Grip > 0.5f)
                    && now - d.At < d.HoldCap
                )
                    d.HeldUntil = now;
                else
                    d.Holding = false;
            }
            d.Alpha = DenyFade.Alpha(now - d.At, d.HeldUntil - d.At);
            var hand = rig.Hand(d.Left);
            if (d.Item != null)
                d.Position = d.Item.Center();
            else if (d.AtHand && hand != null)
                d.Position = hand.position;
            PoseHint(d, eye, d.Alpha, now);
            // A mark whose text is the message (the start height prompt, which has the triggers) stands in front of a
            // notice at its hand; the notice comes back when it ends.
            d.Fed = d.Alpha > 0f && !(d.Notice && hovers[i].ForceText && Written(hovers[i]));
            if (d.Fed)
                HintPlates.Show(
                    SlotOf(d.Left, d.Notice),
                    d.Line,
                    d.Position,
                    d.Radius,
                    alpha: d.Alpha,
                    keepInView: true
                );
        }
        var owner = tintOwner;
        if (DenyTint.Active && owner != null)
        {
            // Shown this frame (age 0, alpha 0): applied from the next pose on, never cleared here.
            if (DenyFade.Over(now - owner.At, owner.HeldUntil - owner.At))
            {
                DenyTint.Clear();
                tintOwner = null;
            }
            else if (owner.Alpha > 0.001f)
                DenyTint.Apply(owner.Alpha);
        }

        for (int i = 0; i < 2; i++)
        {
            var h = hovers[i];
            var d = denials[i];
            float alpha = HoverAlpha(h, now);
            // The live refusal of this hand already says it, bigger: no second cue inside it.
            if (!h.Notice && d.Alpha > 0f && h.Reason == d.Reason)
                alpha = 0f;
            bool ring = h.Line == null;
            PoseRefused(h, eye, ring ? alpha : 0f, now);
            PoseHint(h, eye, h.Notice ? 0f : alpha, now);
            // One plate a slot: this hand's own refusal or notice has it first.
            h.Fed = !ring && alpha > 0f && Written(h) && !(d.Fed && d.Notice == h.Notice);
            if (h.Fed)
                HintPlates.Show(
                    SlotOf(h.Left, h.Notice),
                    h.Line,
                    PlateSpot(h),
                    HintPlates.SpotRadius
                );
        }
        for (int i = 0; i < 2; i++)
        {
            var g = grips[i];
            float alpha = GripAlpha(g);
            PoseRing(g.Hint, g.Position, eye, alpha, GripColor, g.Degrees * CueMotion.Breathe(now));
            bool on = alpha > 0.001f;
            g.Inner.widthMultiplier = g.Hint.widthMultiplier;
            SetLine(g.Inner, on, alpha, GripColor);
            g.HintRim.widthMultiplier = g.InnerRim.widthMultiplier =
                g.Hint.widthMultiplier * GripRimWidth;
            SetLine(g.HintRim, on, alpha, GripRimColor);
            SetLine(g.InnerRim, on, alpha, GripRimColor);
            if (on)
                HintPlates.Show(
                    HintSlot.SecondGrip,
                    g.Line,
                    g.Position,
                    HintPlates.SpotRadius,
                    alpha: alpha
                );
        }
    }

    /// <summary>What a hover's plate is about: a mark says where the hand should go.</summary>
    private static Vector3 PlateSpot(Cue h) =>
        h.Notice && h.Spot.HasSpot ? h.Spot.SpotNow : h.Position;

    /// <summary>The refusal's or notice's plate as the eye sees it, while clearly visible: for <see cref="CueLog"/>.</summary>
    private void CapturePlate(Cue d, Vector3 eye, float now)
    {
        if (
            !d.Fed
            || !HintPlates.Drawn(
                SlotOf(d.Left, d.Notice),
                out var center,
                out float half,
                out float alpha,
                out bool atEdge
            )
            || alpha < 0.3f
        )
            return;
        d.Drawn = true;
        float distance = Vector3.Distance(center, eye);
        float degrees = CueLayout.AngularDegrees(half, distance);
        CueLog.Capture.Ring(
            d.Left,
            d.Reason,
            d.Glyph,
            center.N(),
            degrees,
            DenyTint.Active && tintOwner == d,
            now,
            distance
        );
        if (atEdge)
            CueLog.Capture.Edge(d.Left, center.N(), degrees, now);
    }

    /// <summary>A refusal draws nothing now: not held, faded out (the same alpha <see cref="Pose"/> computes).</summary>
    private static bool Idle(Cue d, float now) =>
        !d.Holding && DenyFade.Alpha(now - d.At, d.HeldUntil - d.At) <= 0f;

    /// <summary>A second-grip ring's opacity: what its caller set this frame or the last, else 0.</summary>
    private static float GripAlpha(Cue g) => Written(g) ? g.Alpha : 0f;

    /// <summary>Its caller wrote it this frame or the last.</summary>
    private static bool Written(Cue h) => h.Frame >= Time.frameCount - 1;

    private static float HoverAlpha(Cue h, float now)
    {
        float age = now - h.SeenAt;
        return h.Reason != DenyReason.None && age < HoverFade ? 1f - age / HoverFade : 0f;
    }

    /// <summary>A hover's ring at the spot the game would refuse, with its glyph.</summary>
    private static void PoseRefused(Cue cue, Vector3 eye, float alpha, float now)
    {
        PoseRing(cue.Deny, cue.Position, eye, alpha, Affordance.DenyColor, cue.Degrees);
        cue.RingRim.widthMultiplier = cue.Deny.widthMultiplier * RimWidth;
        SetLine(cue.RingRim, cue.Deny.enabled, alpha, RimColor);
        PoseGlyph(cue, cue.Deny.enabled, alpha, Affordance.DenyColor, now);
    }

    /// <summary>The teal "would work" part, a hint (<c>UI.ActionHints</c>): the valid spot when it is apart from the
    /// refused one, and the line to it.</summary>
    private static void PoseHint(Cue cue, Vector3 eye, float alpha, float now)
    {
        var spot = cue.Spot.SpotNow;
        bool hint =
            Affordance.Hints && cue.Spot.HasSpot && (spot - cue.Position).sqrMagnitude > 1e-4f;
        bool shown = alpha > 0.001f;
        PoseRing(
            cue.Hint,
            spot,
            eye,
            hint ? alpha : 0f,
            Affordance.HintColor,
            cue.Degrees * CueMotion.Breathe(now)
        );
        cue.Inner.widthMultiplier = cue.Hint.widthMultiplier;
        SetLine(cue.Inner, hint && shown, alpha, Affordance.HintColor);
        var link = cue.Link;
        if (!hint || !shown)
        {
            link.enabled = false;
            cue.Chevron.enabled = false;
            return;
        }
        link.SetPosition(0, cue.Position);
        link.SetPosition(1, spot);
        float far = Vector3.Distance(spot, eye);
        link.widthMultiplier =
            SpatialMath.SpanMeters(far, cue.Degrees * MarkSize.FarShare(far)) * 0.06f;
        // A cue at the hand whose hint spot is on the body, with the hand at the face: no bar across the view.
        SetLine(
            link,
            !LaserLook.CrossesFace(cue.Position.N(), spot.N(), eye.N()),
            alpha * 0.6f,
            Affordance.HintColor
        );
        PoseChevron(cue, spot, eye, alpha, now);
    }

    /// <summary>The refused ring's inner shape (<see cref="GlyphShape"/>): a slash (no), a bar (full), a sweeping arc
    /// (wait), a pin above it (a notice: here it is), or a picture of the cause (a bolt, an arrow, a padlock...). Two
    /// strokes at most: <see cref="Cue.Mark"/> draws the first, <see cref="Cue.Arc"/> the second or the wait arc.
    /// Shape carries the meaning, so colour is never needed.</summary>
    private static void PoseGlyph(Cue cue, bool shown, float alpha, Color color, float now)
    {
        var glyph = cue.Glyph;
        bool wait = glyph == CueGlyph.Wait;
        var first = GlyphShape.Stroke(glyph, 0);
        var second = GlyphShape.Stroke(glyph, 1);
        bool mark = shown && first.Length > 1;
        bool arc = shown && (wait || second.Length > 1);
        if (mark)
        {
            SetStroke(cue.Mark, first);
            cue.Mark.widthMultiplier = cue.Deny.widthMultiplier;
        }
        if (arc)
        {
            if (wait)
            {
                // A quarter turn of arc sweeping round inside the ring.
                if (cue.Arc.positionCount != ArcPoints)
                    cue.Arc.positionCount = ArcPoints;
                float start = CueMotion.Sweep(now) * Mathf.Deg2Rad;
                for (int i = 0; i < ArcPoints; i++)
                {
                    float a = start + i * (Mathf.PI * 0.5f) / (ArcPoints - 1);
                    cue.Arc.SetPosition(
                        i,
                        new Vector3(Mathf.Cos(a) * 0.6f, Mathf.Sin(a) * 0.6f, 0f)
                    );
                }
            }
            else
                SetStroke(cue.Arc, second);
            cue.Arc.widthMultiplier = cue.Deny.widthMultiplier;
        }
        SetLine(cue.Mark, mark, alpha, color);
        SetLine(cue.Arc, arc, alpha, color);
        if (mark)
            Rim(cue.Mark, cue.MarkRim);
        if (arc)
            Rim(cue.Arc, cue.ArcRim);
        SetLine(cue.MarkRim, mark, alpha, RimColor);
        SetLine(cue.ArcRim, arc, alpha, RimColor);
    }

    private static void SetStroke(LineRenderer line, System.Numerics.Vector2[] points)
    {
        if (line.positionCount != points.Length)
            line.positionCount = points.Length;
        for (int i = 0; i < points.Length; i++)
            line.SetPosition(i, new Vector3(points[i].X, points[i].Y, 0f));
    }

    /// <summary>The dark rim under a stroke: the same points, an open stroke a touch longer at both ends so they
    /// get an edge too.</summary>
    private static void Rim(LineRenderer stroke, LineRenderer rim)
    {
        int n = stroke.positionCount;
        if (rim.positionCount != n)
            rim.positionCount = n;
        for (int i = 0; i < n; i++)
            rim.SetPosition(i, stroke.GetPosition(i));
        var a = stroke.GetPosition(0);
        var b = stroke.GetPosition(n - 1);
        if (n >= 2 && (a - b).sqrMagnitude > 1e-4f)
        {
            rim.SetPosition(0, a + (a - stroke.GetPosition(1)).normalized * 0.06f);
            rim.SetPosition(n - 1, b + (b - stroke.GetPosition(n - 2)).normalized * 0.06f);
        }
        rim.widthMultiplier = stroke.widthMultiplier * RimWidth;
    }

    /// <summary>A small chevron moving from the refused spot to the valid one: which way, at a glance.</summary>
    private static void PoseChevron(Cue cue, Vector3 spot, Vector3 eye, float alpha, float now)
    {
        var from = cue.Position;
        var along = spot - from;
        float length = along.magnitude;
        if (length < 0.05f)
        {
            cue.Chevron.enabled = false;
            return;
        }
        var dir = along / length;
        var at = from + along * CueMotion.Travel(now);
        float far = Vector3.Distance(at, eye);
        float size = SpatialMath.SpanMeters(far, cue.Degrees * MarkSize.FarShare(far)) * 0.4f;
        var side = Vector3.Cross(dir, eye - at);
        side = side.sqrMagnitude > 1e-8f ? side.normalized : Vector3.up;
        cue.Chevron.SetPosition(0, at - dir * size + side * size * 0.8f);
        cue.Chevron.SetPosition(1, at);
        cue.Chevron.SetPosition(2, at - dir * size - side * size * 0.8f);
        cue.Chevron.widthMultiplier = size * 0.18f;
        SetLine(cue.Chevron, true, alpha, Affordance.HintColor);
    }

    private static void SetLine(LineRenderer line, bool on, float alpha, Color color)
    {
        if (on)
        {
            color.a *= alpha;
            line.sharedMaterial.color = color;
        }
        if (line.enabled != on)
            line.enabled = on;
    }

    private static void PoseRing(
        LineRenderer ring,
        Vector3 pos,
        Vector3 eye,
        float alpha,
        Color color,
        float degrees
    )
    {
        if (alpha <= 0.001f)
        {
            if (ring.enabled)
                ring.enabled = false;
            return;
        }
        float d = Vector3.Distance(pos, eye);
        float r = SpatialMath.SpanMeters(d, degrees * MarkSize.FarShare(d)) * 0.5f;
        // Depth-tested, so a ring behind a rock stays hidden (stereo-correct); lifted toward the eye off the surface it
        // marks so the surface does not cut it.
        if (d > 1e-3f)
            pos += (eye - pos) / d * Mathf.Min(Mathf.Max(0.03f, r), d * 0.5f);
        var t = ring.transform;
        t.SetPositionAndRotation(pos, SpatialRuntime.FaceEye(pos, eye));
        t.localScale = new Vector3(r, r, r);
        ring.widthMultiplier = r * 0.18f;
        color.a *= alpha;
        ring.sharedMaterial.color = color;
        if (!ring.enabled)
            ring.enabled = true;
    }

    private void HideAll()
    {
        // A tint or ghost made while hidden (rig briefly gone in VR) still needs disposing.
        if (!built || (allHidden && !DenyTint.Active))
            return;
        allHidden = true;
        // VR stopped or hints off: the tint goes and the ghost is destroyed, not just hidden.
        DenyTint.Dispose();
        Hide(denials[0]);
        Hide(denials[1]);
        Hide(hovers[0]);
        Hide(hovers[1]);
        Hide(grips[0]);
        Hide(grips[1]);
        ray.enabled = false;
        HintPlates.Hide();
    }

    private static void Hide(Cue cue)
    {
        cue.Fed = false;
        cue.Hint.enabled = cue.Link.enabled = cue.Inner.enabled = cue.Chevron.enabled = false;
        if (cue.Deny != null)
            cue.Deny.enabled =
                cue.Mark.enabled =
                cue.Arc.enabled =
                cue.RingRim.enabled =
                cue.MarkRim.enabled =
                cue.ArcRim.enabled =
                    false;
        if (cue.HintRim != null)
            cue.HintRim.enabled = cue.InnerRim.enabled = false;
    }

    private void Build()
    {
        built = true;
        foreach (var cue in All)
        {
            // A refused attempt draws over the world: the hand that tried, the item it holds or a rock would hide it.
            // Hovers stay depth-tested, so a "can't" ring behind a rock stays behind it.
            bool top = cue == denials[0] || cue == denials[1];
            // The second-grip ring sits on the held item, right behind the free hand reaching for it, which hid it
            // depth-tested (run 3, the torch): drawn on top like a refusal, with its dark rims.
            bool grip = cue == grips[0] || cue == grips[1];
            BuildCue(cue, top || grip, ring: !top && !grip);
            if (grip)
            {
                cue.Degrees = GripRingDegrees;
                cue.HintRim = Line(
                    "GripRim",
                    RingPoints,
                    true,
                    RimColor,
                    true,
                    cue.Hint.transform,
                    3190
                );
                cue.InnerRim = Line(
                    "GripInnerRim",
                    RingPoints,
                    true,
                    RimColor,
                    true,
                    cue.Inner.transform,
                    3190
                );
            }
        }
        ray = Line("PointRay", 2, false, RayColor, drawOnTop: false);
        ray.useWorldSpace = true;
        ray.widthMultiplier = RayWidth;
        // The clips and SFX instances are made now, not on the first refusal mid-climb.
        CueAudio.Warm();
    }

    /// <summary>One cue's lines: for a hover (<paramref name="ring"/>) the refused ring with its glyph and rims, and the
    /// would-work double ring, link and chevron.</summary>
    private void BuildCue(Cue cue, bool top, bool ring)
    {
        cue.Degrees = top ? CueLayout.DenyDegrees : CueLayout.HoverDegrees;
        if (ring)
        {
            var red = Affordance.DenyColor;
            cue.Deny = Line("DenyRing", RingPoints, true, red, top);
            var at = cue.Deny.transform;
            // Rims render first (lower queue), so the coloured stroke lies on a dark edge, not on a plate.
            cue.RingRim = Line("RingRim", RingPoints, true, RimColor, top, at, 3190);
            cue.Mark = Line("Glyph", 2, false, red, top, at);
            cue.MarkRim = Line("GlyphRim", 2, false, RimColor, top, at, 3190);
            cue.ArcRim = Line("WaitArcRim", ArcPoints, false, RimColor, top, at, 3190);
            cue.Arc = Line("WaitArc", ArcPoints, false, red, top, at);
        }
        cue.Hint = Line("HintRing", RingPoints, true, Affordance.HintColor, top);
        cue.Inner = Line(
            "HintInner",
            RingPoints,
            true,
            Affordance.HintColor,
            top,
            cue.Hint.transform
        );
        cue.Inner.transform.localScale = new Vector3(0.55f, 0.55f, 0.55f);
        cue.Link = Line("HintLink", 2, false, Affordance.HintColor, top);
        cue.Link.useWorldSpace = true;
        cue.Chevron = Line("Chevron", 3, false, Affordance.HintColor, top);
        cue.Chevron.useWorldSpace = true;
    }

    private LineRenderer Line(
        string name,
        int points,
        bool ring,
        Color color,
        bool drawOnTop,
        Transform parent = null,
        int renderQueue = 3200
    )
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent != null ? parent : transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.loop = ring;
        line.positionCount = points;
        if (ring)
        {
            for (int i = 0; i < points; i++)
            {
                float a = i * Mathf.PI * 2f / points;
                line.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f));
            }
        }
        line.numCapVertices = 0;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = UIMaterials.Create(color, drawOnTop, renderQueue);
        // A refusal drawn on top: after smoke, over a page in the hand, under the comfort overlays.
        if (drawOnTop)
            line.sortingOrder = DrawOrder.Refusal;
        line.startColor = line.endColor = Color.white;
        line.enabled = false;
        return line;
    }
}
