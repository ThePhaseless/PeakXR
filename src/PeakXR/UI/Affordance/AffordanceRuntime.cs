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
/// Draws what <see cref="Affordance"/> reports: per-hand denied haptic patterns; per cue a red ring at the refused
/// spot and, when the caller knows what would work, a teal ring at that spot joined to the red one by a thin teal
/// line; one two-line reason label (reason, then next step) sized like the ui.spatial labels in the game's prompt
/// font; and, while a hand points to interact, a faint ray as long as the real interaction reach. The reach matches
/// interact.physical's clamp (InteractPatches.Raycasts: <c>Interaction.distance</c> minus the hand's offset from
/// the camera), and an interactible that the ray finds past it gets a hover cue. Everything fades; nothing flashes.
/// </summary>
[DefaultExecutionOrder(31300)]
internal sealed class AffordanceRuntime : MonoBehaviour
{
    private const int RingPoints = 24;
    private const float LabelPixels = 30f;

    /// <summary>Em height in degrees of a short hint's label at <c>UI.TextScale</c> 1, for the self-test.</summary>
    internal const float HintDegrees = LabelPixels * SpatialRuntime.MinDegreesPerPixel;

    /// <summary>The label of a mark whose text is the message (rig.camera's start height prompt): the game's interact
    /// prompt size, <see cref="ReadableText.PromptDegrees"/> at the floor <see cref="SpatialRuntime.MinDegreesPerPixel"/>,
    /// so its small line (72 %) clears <see cref="ReadableText.MinDegrees"/> as written. <see cref="LabelPixels"/> is a
    /// short hint's 1.35 degrees, which the prompt font's lowercase turns into specks at a glance (#456); its small line
    /// is lifted to the floor (<see cref="ReadableText.LiftSmall"/>, #459).</summary>
    private static readonly float PromptPixels = ReadableText.Pixels(
        ReadableText.PromptDegrees,
        SpatialRuntime.MinDegreesPerPixel
    );

    /// <summary>Degrees kept between a label's text and the ring under it.</summary>
    private const float LabelRingGap = 0.5f;
    private const float LabelWidth = 480f;
    private const float LabelHeight = 100f;
    private const float HoverLabelAfter = 0.4f;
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

    /// <summary>Labels that ride on a hand stay at least this far from the eye, a comfortable focus distance.</summary>
    private const float MinLabelDistance = 0.45f;

    /// <summary>One cue in the world: refused spot (ring plus glyph), valid spot (double ring), the line between with a
    /// chevron travelling toward the valid spot.</summary>
    private sealed class Cue
    {
        public LineRenderer Deny,
            Hint,
            Link;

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

        /// <summary>Ring at a spot only: how much of <see cref="Inner"/> is drawn, 0 to 1.</summary>
        public float Fill = 1f;

        public CueGlyph Glyph;
        public Vector3 Position;
        public DenyReason Reason;
        public DenyHint Spot;
        public bool Notice;

        /// <summary>Angular diameter of its rings (<see cref="CueLayout"/>), less far out
        /// (<see cref="MarkSize.FarShare"/>).</summary>
        public float Degrees;

        /// <summary>The refused spot was the hand itself (a held item): the cue rides above the hand, clear of it.</summary>
        public bool AtHand;

        /// <summary>Label text in place of the reason's own (an item name), or null.</summary>
        public string Text;

        // Hover bookkeeping.
        public int Frame = -10;

        /// <summary>The mark's text is the message itself: it shows with <c>UI.ActionHintText</c> off, at once,
        /// whatever else owns the label.</summary>
        public bool ForceText;
        public float Since,
            SeenAt = -100f;

        // Refusal bookkeeping (one refusal cue per hand). The refused attempt is still held (the trigger, else the
        // grip, that was down when it was refused): the cue stays.
        public bool Left;
        public float At = -100f;
        public bool Holding;
        public bool ByTrigger;
        public float HeldUntil = -100f;
        public float HoldCap;

        /// <summary>This frame's opacity of a refusal cue.</summary>
        public float Alpha;

        /// <summary>A refusal's in-view copy at the edge of the view cone while its real spot is out of sight
        /// (<see cref="CueEdge"/>), and the pointer from it toward the real spot.</summary>
        public Cue Edge;
        public LineRenderer Pointer,
            PointerRim;
        public bool EdgeOn;

        /// <summary>Unit direction on the view from the centre toward the real spot, while the edge copy shows.</summary>
        public Vector3 EdgeOutward;

        /// <summary>Its ring has been drawn at a readable opacity since it started.</summary>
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
    /// enough that a ring is not taken for its reason.</summary>
    private const float FeltSeconds = 0.5f;

    /// <summary>One refusal cue per hand (0 left, 1 right): a refusal on one hand never replaces the other's, so a
    /// cue for both hands at once (a slide, the feet) or a free hand's refusal right after keeps both drawn
    /// (VR run 33).</summary>
    private readonly Cue[] denials =
    {
        new() { Left = true },
        new(),
    };

    /// <summary>The refusal or notice shown last: the label follows it.</summary>
    private Cue denied;

    /// <summary>The refusal whose label shows because its reason fired for the first time
    /// (<c>UI.FirstTimeRefusalLabels</c>); null when none.</summary>
    private Cue firstLabel;

    /// <summary>The label shows this frame: <c>UI.ActionHintText</c>, or a first-time refusal still on show.</summary>
    private bool textOn;

    /// <summary>The refusal whose red preview <see cref="DenyTint"/> shows (one at a time).</summary>
    private Cue tintOwner;
    private readonly Cue[] hovers = { new(), new() };

    /// <summary>Per hand, the ring at a held item's second grip, or at the spot a held item is meant for
    /// (<see cref="GripRing"/>): only its <see cref="Cue.Hint"/> double ring is drawn, at <see cref="Cue.Position"/>
    /// and <see cref="Cue.Alpha"/>, and its <see cref="Cue.Text"/> on the label when that is free.</summary>
    private readonly Cue[] grips = { new(), new() };
    private LineRenderer ray;
    private GameObject labelRoot;
    private TextMeshProUGUI label;
    private GUIManager fontFrom;
    private Material fontClone;

    /// <summary><see cref="fontClone"/> with the full halo in place of the tight one, for a prompt label: a dark
    /// backing that holds over sunlit sand and sky.</summary>
    private Material promptClone;
    private bool built;

    /// <summary>HideAll has run and nothing was shown since: flat play skips the per-frame hide.</summary>
    private bool allHidden;

    /// <summary>Every cue was idle at the last full pose, which hid them all: later idle frames skip posing.</summary>
    private bool idlePosed;

    // What the label shows now: the denial (-1), a hover (hand index) or a second-grip ring (2 + hand index), its
    // reason and distance step.
    private int labelOwner = -1;
    private DenyReason labelReason;
    private int labelDecimeters;
    private string labelText;

    /// <summary>The hover or second-grip cue that owns the label; only while <see cref="labelOwner"/> is not negative.</summary>
    private Cue OwnerCue => labelOwner < 2 ? hovers[labelOwner] : grips[labelOwner - 2];

    /// <summary><see cref="OwnerCue"/>'s opacity, under the same condition.</summary>
    private float OwnerAlpha(float now) =>
        labelOwner < 2 ? HoverAlpha(hovers[labelOwner], now) : GripAlpha(grips[labelOwner - 2]);

    public static void Create()
    {
        var go = new GameObject("PeakXR_Affordance");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<AffordanceRuntime>();
        instance.denied = instance.denials[1];
        UnityEngine.SceneManagement.SceneManager.activeSceneChanged += (_, _) => FlushSeen();
    }

    private static ulong seenBits;
    private static bool seenLoaded,
        seenDirty;
    private bool wasPaused;

    /// <summary>Refusal reasons that have shown their first-time label (<see cref="FirstRefusalLabel"/>). Kept in
    /// memory: setting <c>UI.SeenRefusals</c> saves the whole config file and fires its change events, a hitch at the
    /// moment of a refusal, so the entry is written by <see cref="FlushSeen"/> when the pause menu opens or closes, the
    /// scene changes or the game quits.</summary>
    internal static ulong Seen
    {
        get
        {
            if (!seenLoaded)
            {
                seenBits = AffordanceFeature.SeenRefusals.Value;
                seenLoaded = true;
            }
            return seenBits;
        }
        set
        {
            seenBits = value;
            seenLoaded = true;
            seenDirty = true;
        }
    }

    /// <summary>Saves <see cref="Seen"/> to <c>UI.SeenRefusals</c> if it changed since.</summary>
    internal static void FlushSeen()
    {
        if (!seenDirty)
            return;
        seenDirty = false;
        AffordanceFeature.SeenRefusals.Value = seenBits;
    }

    private void OnApplicationQuit() => FlushSeen();

    /// <summary>The red preview the caller just set (a placement ghost, a tint target) belongs to the refusal shown
    /// last, and ends with it.</summary>
    public static void ClaimTint()
    {
        if (instance != null)
            instance.tintOwner = instance.denied;
    }

    /// <summary>A refusal (not a notice) is still on show at this hand: what the player just tried and why it failed
    /// outranks a notice, which waits instead of replacing it (vr.47: a MicAlwaysOn notice took the hand's cue). So is
    /// one that is only felt, for <see cref="FeltSeconds"/>: a ring that soon reads as its reason (vr.101: a thorn's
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

    /// <param name="notice">Information, not a refusal: no red ring, a single TICK, the label in the hint colour.</param>
    /// <param name="forceText">The label shows while this cue does, as a first-time label would.</param>
    /// <param name="buzz">A refusal's DENY or SLIP triple plays: false when the report continues an attempt already
    /// felt (<see cref="DenyGate.NewAttempt"/>), so the ring and sound repeat without it.</param>
    public static void Show(
        bool left,
        Vector3 pos,
        DenyReason reason,
        DenyHint hint,
        bool notice = false,
        string text = null,
        bool atHand = false,
        bool forceText = false,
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
        var d = self.denials[left ? 0 : 1];
        // The same refusal reported again while its cue is up (even every frame) keeps one live cue: it never
        // restarts from 0, which would blink or never get drawn (DenyFade.Refresh).
        float start = DenyFade.Refresh(
            d.At,
            d.HeldUntil,
            now,
            d.Reason == reason && d.Notice == notice
        );
        // Diagnostic (rare, so the string is fine): this hand's previous cue was replaced before its ring was ever
        // drawn, which a self-test reports as "no ring drawn".
        if (!d.Drawn && d.Reason != DenyReason.None && now - d.At < 1f)
            Plugin.Log.LogInfo(
                $"[ui.affordance] {(left ? "left" : "right")} {d.Reason} replaced by {reason} "
                    + $"{now - d.At:0.000} s after it, before its ring was drawn"
            );
        // The same refusal still on show keeps its first-time label; a new firing of a seen reason shows none.
        bool continues = start == d.At && d.Reason == reason && self.firstLabel == d;
        if (start != d.At)
            d.Drawn = false;
        // A cue with nothing to say (a coaching ring with no text) has no label, so it uses up no first-time label.
        bool first = false;
        if (HasText(reason, text))
        {
            ulong seen = Seen;
            first =
                FirstRefusalLabel.Show(
                    false,
                    AffordanceFeature.FirstTimeRefusalLabels.Value,
                    ref seen,
                    reason
                ) || continues;
            // In memory now; the config file is saved later (FlushSeen), never in the middle of a refusal.
            if (seen != Seen)
                Seen = seen;
        }
        self.firstLabel = first || (forceText && text != null) ? d : null;
        d.Notice = notice;
        d.Glyph = DenyGlyph.For(reason);
        d.Text = text;
        PlayCue(reason, notice, pos, hint);
        // The source decides, not distance: a refusal of the hand's own action (Affordance.DenyAtHand) rides the hand
        // and is about the item in it; a world target 30 cm away stays a world cue.
        d.AtHand = atHand;
        var held =
            Character.localCharacter != null ? Character.localCharacter.data.currentItem : null;
        bool carrying = held != null && LocalHold.ItemInLeftHand == left;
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
        self.SetLabel(-1, reason, hint.Meters, text);
    }

    /// <summary>The live refusal ring of the <paramref name="left"/> hand, for the self-test: false unless it is drawn
    /// and clearly visible. Per hand, so a notice on the other hand meanwhile (a free-hand hint) does not hide it.</summary>
    public static bool DeniedRing(bool left, out Vector3 center, out float radius)
    {
        center = default;
        radius = 0f;
        var self = instance;
        if (self == null || !self.built)
            return false;
        var d = self.denials[left ? 0 : 1];
        if (!d.Deny.enabled)
            return false;
        var t = d.Deny.transform;
        center = t.position;
        radius = t.localScale.x;
        return d.Deny.sharedMaterial.color.a > 0.3f;
    }

    /// <summary>Keeps the <paramref name="left"/> hand's refusal ring and its dark rim out of the eyes, all else of the
    /// cue and its record as they are, for the self-test's pixel read (#364).</summary>
    public static void HideRing(bool left, bool hide)
    {
        var self = instance;
        if (self == null || !self.built)
            return;
        var d = self.denials[left ? 0 : 1];
        d.Deny.forceRenderingOff = d.RingRim.forceRenderingOff = hide;
    }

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

    /// <summary>The reason label is up now (<c>UI.ActionHintText</c>, a reason's first firing, or a text that is
    /// forced: a mark's, a second-grip ring's), for the self-test.</summary>
    public static bool LabelShown =>
        instance != null && instance.labelRoot != null && instance.labelRoot.activeSelf;

    /// <summary>The label's text now, for the self-test.</summary>
    public static string LabelText =>
        instance != null && instance.label != null ? instance.label.text : null;

    /// <summary>The label's text component, for the self-test to measure its angular size.</summary>
    public static TMP_Text Label => instance != null ? instance.label : null;

    /// <summary>A refusal cue, or a notice shown as one (<see cref="Affordance.Inform"/>: its ring, glyph, edge copy and
    /// label), drawn this frame, for the self-test's eye reads: it fades on real time and reads as a change between two
    /// reads (#320). Hover and grip rings are not counted. <paramref name="reason"/> and <paramref name="text"/> (its
    /// label text in place of the reason's, or null) name it.</summary>
    public static bool CueDrawn(out DenyReason reason, out string text)
    {
        reason = default;
        text = null;
        var self = instance;
        if (self == null || !self.built || !Affordance.Enabled)
            return false;
        foreach (var d in self.denials)
            if (d.Alpha > 0.001f) // PoseCue's own threshold
            {
                reason = d.Reason;
                text = d.Text;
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
    /// or sound. <paramref name="text"/> shows on the label while nothing else does, whatever
    /// <c>UI.ActionHintText</c> says. <paramref name="fill"/> is how much of the inner ring is drawn, for a hold that
    /// fills it (<see cref="Affordance.Goal"/>). Call every frame it shows; a frame without a call hides it.
    /// </summary>
    public static void GripRing(
        bool left,
        Vector3 spot,
        float alpha,
        string text = null,
        float fill = 1f
    )
    {
        var self = instance;
        if (self == null)
            return;
        var g = self.grips[left ? 0 : 1];
        g.Position = spot;
        g.Alpha = alpha;
        g.Text = text;
        g.Fill = fill;
        g.Reason = DenyReason.Coach;
        g.Notice = true;
        g.ForceText = text != null;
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

    /// <summary>As above, with how much of the inner ring is drawn (0 to 1, in steps of one ring segment).</summary>
    public static bool GripRingDrawn(bool left, out Vector3 center, out float alpha, out float fill)
    {
        fill = 0f;
        if (!GripRingDrawn(left, out center, out alpha))
            return false;
        var inner = instance.grips[left ? 0 : 1].Inner;
        if (inner.enabled)
            fill = inner.loop ? 1f : (inner.positionCount - 1f) / RingPoints;
        return true;
    }

    /// <summary>Any part of the <paramref name="left"/> hand's hover cue (rings, glyph, line, chevron) is drawn now,
    /// and for which reason, for the self-test.</summary>
    public static bool HoverDrawn(bool left, out DenyReason reason)
    {
        reason = DenyReason.None;
        var self = instance;
        if (self == null || !self.built)
            return false;
        var h = self.hovers[left ? 0 : 1];
        reason = h.Reason;
        return h.Deny.enabled || h.Hint.enabled || h.Link.enabled || h.Chevron.enabled;
    }

    /// <summary>The <paramref name="left"/> hand's hover or mark ring as drawn now, for the self-test: true while its
    /// refused ring (else its teal valid-spot ring) is enabled and clearly visible. <paramref name="reason"/> is the
    /// hover's reason, <paramref name="center"/> that ring's centre. Hovers never reach <see cref="CueLog"/>, so this
    /// is how a step sees them.</summary>
    public static bool HoverDrawn(bool left, out DenyReason reason, out Vector3 center) =>
        HoverDrawn(left, out reason, out center, out _);

    /// <summary>As above, with that ring's <paramref name="radius"/> in metres.</summary>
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

    /// <summary>Per frame while it holds; silent (a refusal that follows sounds once, with its own ring).</summary>
    public static void Hover(
        bool left,
        Vector3 pos,
        DenyReason reason,
        DenyHint hint,
        bool notice = false,
        string text = null,
        bool forceText = false
    )
    {
        var self = instance;
        if (self == null)
            return;
        var h = self.hovers[left ? 0 : 1];
        var now = Time.unscaledTime;
        if (h.Reason != reason || h.Frame < Time.frameCount - 1)
            h.Since = now;
        h.Glyph = DenyGlyph.For(reason);
        h.Position = pos;
        h.Reason = reason;
        h.Spot = hint;
        h.Notice = notice;
        h.Text = text;
        h.ForceText = forceText && text != null;
        h.Frame = Time.frameCount;
        h.SeenAt = now;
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
    /// bell at its valid spot when the hints show one, nothing for a coaching ring.</summary>
    private static void PlayCue(DenyReason reason, bool notice, Vector3 pos, DenyHint hint)
    {
        if (!CueBudget.SoundFor(reason, notice, out var sound))
            return;
        bool spot =
            notice && Affordance.Hints && hint.HasSpot && (hint.SpotNow - pos).sqrMagnitude > 1e-4f;
        CueAudio.Play(sound, spot ? hint.SpotNow : pos, 1f);
    }

    /// <summary>The cue has a label to show: its own text, else the reason's label or hint. Allocation-free.</summary>
    private static bool HasText(DenyReason reason, string text) =>
        text != null
            ? text.Length > 0
            : DenyText.Label(reason).Length > 0 || DenyText.Hint(reason).Length > 0;

    /// <summary>A cue's stroke colour: teal for a notice, red for a refusal.</summary>
    private static Color ColorOf(bool notice) =>
        notice ? Affordance.HintColor : Affordance.DenyColor;

    /// <summary>Only the denied haptic, for a new attempt at a refusal whose ring and sound are still rate-limited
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
        // A menu opening or closing is a still moment to save the seen set.
        // GUIManager.InPauseMenu (GUIManager.cs:304) uses ?. on a static that outlives its destroyed object during
        // scene loads, so check the instance with Unity's null first (run 59: 337 NREs on the way to the airport).
        bool paused = GUIManager.instance != null && GUIManager.InPauseMenu;
        if (paused != wasPaused)
        {
            wasPaused = paused;
            FlushSeen();
        }
        var rig = VRRig.Instance;
        if (!Affordance.Enabled || rig == null || rig.Head == null)
        {
            HideAll();
            return;
        }
        allHidden = false;
        if (!built)
            Build();
        // Text is optional (UI.ActionHintText, or a reason's first firing): the label is built only when asked for.
        bool hintText = AffordanceFeature.ActionHintText.Value;
        // The clock Hover stamps SeenAt with.
        float now = Time.unscaledTime;
        textOn =
            hintText
            || (firstLabel != null && labelOwner < 0 && denied == firstLabel)
            // A mark whose text is the message (rig.camera's start height prompt). Written this frame, it takes the
            // label in Pose below, so the gate cannot wait for labelOwner; after its last frame the label fades with
            // it, and only while it fades: ForceText stays set on a slot nobody writes any more.
            || Forced(hovers[0])
            || Forced(hovers[1])
            || (labelOwner >= 0 && OwnerCue.ForceText && OwnerAlpha(now) > 0f);
        if (
            (hintText || AffordanceFeature.FirstTimeRefusalLabels.Value || textOn)
            && labelRoot == null
        )
            BuildLabel();
        else if (!textOn && labelRoot != null && labelRoot.activeSelf)
            labelRoot.SetActive(false);
        if (labelRoot != null)
            EnsureFont();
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

    /// <summary>Poses cues and the label; runs late and again right before rendering for the hand-following label.</summary>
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
        if (idle)
        {
            if (idlePosed)
                return;
            idlePosed = true;
        }
        else
            idlePosed = false;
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
            if (d.AtHand && hand != null)
                d.Position = CueLayout.HandAnchor(hand.position.N(), eye.N()).U();
            PoseCue(d, eye, d.Alpha);
            CaptureRing(d, eye, now);
            PoseEdge(d, rig, eye, now);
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
        float denyAlpha = denied.Alpha;
        // A refusal or notice whose text is still to come or still up keeps the label. Its alpha is 0 in the frame it is
        // shown, so alpha alone let a steady hover (a refused aim) or the second-grip ring take the label there: the
        // reason was never read and its first-time label was used up (#447).
        bool refusal =
            labelOwner < 0
            && textOn
            && HasText(denied.Reason, denied.Text)
            && !DenyFade.Over(now - denied.At, denied.HeldUntil - denied.At);

        for (int i = 0; i < 2; i++)
        {
            var h = hovers[i];
            float alpha = HoverAlpha(h, now);
            // The live refusal of this hand already says it, bigger: no second ring inside it. A mark whose text is the
            // message says something else than a coaching notice at the same hand, and stays.
            if (!h.ForceText && denials[i].Alpha > 0f && h.Reason == denials[i].Reason)
                alpha = 0f;
            PoseCue(h, eye, alpha);
            // A steady hover earns the label, but only once the current owner's label is gone (or it is the owner):
            // one label at a time, no swapping between hands. A second-grip ring gives way, but only while hover text
            // can show (UI.ActionHintText): with it off the two would swap the label every other frame.
            bool ownerLive =
                labelOwner >= 0
                    ? labelOwner != i
                        && OwnerAlpha(now) > 0f
                        && (labelOwner < 2 || !AffordanceFeature.ActionHintText.Value)
                    : refusal || denyAlpha > 0f;
            // A mark whose text is the message takes the label at once on every frame it is written, whatever owns it
            // (the triggers are taken while it shows). Once it stops it only fades: the notice that follows it keeps
            // the label, which a fading hover would otherwise take back on the frame the notice is shown.
            bool takes = h.ForceText ? Forced(h) : now - h.Since >= HoverLabelAfter && !ownerLive;
            if (alpha > 0f && takes && HasText(h.Reason, h.Text))
                SetLabel(i, h.Reason, h.Spot.Meters, h.Text);
        }
        // One label, and a second-grip ring is last in line for it (#447): it takes the label only when none is on show,
        // and never from a refusal.
        bool none = labelRoot == null || !labelRoot.activeSelf;
        for (int i = 0; i < 2; i++)
        {
            var g = grips[i];
            float alpha = GripAlpha(g);
            PoseRing(g.Hint, g.Position, eye, alpha, GripColor, g.Degrees * CueMotion.Breathe(now));
            bool on = alpha > 0.001f;
            g.Inner.widthMultiplier = g.Hint.widthMultiplier;
            bool filled = on && g.Fill > 0f;
            if (filled)
            {
                SetFill(g.Inner, g.Fill);
                SetFill(g.InnerRim, g.Fill);
            }
            SetLine(g.Inner, filled, alpha, GripColor);
            g.HintRim.widthMultiplier = g.InnerRim.widthMultiplier =
                g.Hint.widthMultiplier * GripRimWidth;
            SetLine(g.HintRim, on, alpha, GripRimColor);
            SetLine(g.InnerRim, filled, alpha, GripRimColor);
            // A ring without text that follows one with text at the same hand clears its label.
            if (on && (labelOwner == 2 + i || (g.Text != null && none && !refusal)))
            {
                SetLabel(2 + i, DenyReason.Coach, 0f, g.Text);
                // Taken in this pose, shown in this pose: a refusal with no text to show leaves no blank frame.
                textOn = true;
            }
        }

        PoseLabel(rig, eye, now, denyAlpha);
    }

    /// <summary>
    /// The refusal's in-view copy (<see cref="CueEdge"/>): while its real spot lies outside the comfortable cone
    /// (the head camera's field when known, at most 45 degrees half-angle), the same ring and glyph at the cone's
    /// edge toward the spot, 1 m from the eye, with a small pointer toward it. The real ring stays drawn.
    /// </summary>
    private static void PoseEdge(Cue d, VRRig rig, Vector3 eye, float now)
    {
        var e = d.Edge;
        var forward = rig.Head.forward;
        float half = CueEdge.ConeHalf(rig.HeadCamera != null ? rig.HeadCamera.fieldOfView : 0f);
        float off = Vector3.Angle(forward, d.Position - eye);
        d.EdgeOn = d.Alpha > 0.001f && CueEdge.Needed(off, half, d.EdgeOn);
        float alpha = d.EdgeOn ? d.Alpha : 0f;
        e.Glyph = d.Glyph;
        e.Notice = d.Notice;
        e.Reason = d.Reason;
        e.Degrees = d.Degrees;
        e.Spot = default;
        e.Position = CueEdge
            .Spot(
                eye.N(),
                forward.N(),
                d.Position.N(),
                CueEdge.EdgeDegrees(half, d.Degrees),
                CueEdge.Depth,
                out var outward
            )
            .U();
        d.EdgeOutward = outward.U();
        PoseCue(e, eye, alpha);
        bool shown = alpha > 0.001f && e.Deny.enabled;
        if (shown)
        {
            var t = e.Deny.transform;
            var c = t.position;
            float r = t.localScale.x;
            var o = outward.U();
            var across = Vector3.Cross(o, eye - c);
            across = across.sqrMagnitude > 1e-8f ? across.normalized : Vector3.up;
            // A chevron just outside the ring, pointing toward the real spot.
            var tip = c + o * (r * 1.9f);
            var root = c + o * (r * 1.4f);
            d.Pointer.SetPosition(0, root + across * (r * 0.45f));
            d.Pointer.SetPosition(1, tip);
            d.Pointer.SetPosition(2, root - across * (r * 0.45f));
            d.Pointer.widthMultiplier = r * 0.18f;
            for (int i = 0; i < 3; i++)
                d.PointerRim.SetPosition(i, d.Pointer.GetPosition(i));
            d.PointerRim.widthMultiplier = d.Pointer.widthMultiplier * RimWidth;
            if (alpha >= 0.3f)
                CueLog.Capture.Edge(
                    d.Left,
                    c.N(),
                    CueLayout.AngularDegrees(r, Vector3.Distance(c, eye)),
                    now
                );
        }
        var color = ColorOf(d.Notice);
        SetLine(d.Pointer, shown, alpha, color);
        SetLine(d.PointerRim, shown, alpha, RimColor);
    }

    /// <summary>The refusal's ring (a notice's teal one when it has no red one) as the eye sees it, while clearly
    /// visible: for <see cref="CueLog"/>.</summary>
    private void CaptureRing(Cue d, Vector3 eye, float now)
    {
        var ring =
            d.Deny.enabled ? d.Deny
            : d.Hint.enabled ? d.Hint
            : null;
        if (ring == null || d.Alpha < 0.3f)
            return;
        d.Drawn = true;
        var t = ring.transform;
        var center = t.position;
        float distance = Vector3.Distance(center, eye);
        CueLog.Capture.Ring(
            d.Left,
            d.Reason,
            d.Glyph,
            center.N(),
            CueLayout.AngularDegrees(t.localScale.x, distance),
            DenyTint.Active && tintOwner == d,
            now,
            distance
        );
    }

    /// <summary>A refusal draws nothing now: not held, faded out (the same alpha <see cref="Pose"/> computes).</summary>
    private static bool Idle(Cue d, float now) =>
        !d.Holding && DenyFade.Alpha(now - d.At, d.HeldUntil - d.At) <= 0f;

    /// <summary>A second-grip ring's opacity: what its caller set this frame or the last, else 0.</summary>
    private static float GripAlpha(Cue g) => g.Frame >= Time.frameCount - 1 ? g.Alpha : 0f;

    /// <summary>A mark whose text is the message, written this frame: it takes the label at once. Frame order: the
    /// writer (rig.camera, order 600) marks in frame N; this LateUpdate (31300) of N opens the text gate and builds the
    /// label, and Pose sets and shows it, so frame N renders ring and text.</summary>
    private static bool Forced(Cue h) => h.ForceText && h.Frame == Time.frameCount;

    private static float HoverAlpha(Cue h, float now)
    {
        float age = now - h.SeenAt;
        return h.Reason != DenyReason.None && age < HoverFade ? 1f - age / HoverFade : 0f;
    }

    private void PoseLabel(VRRig rig, Vector3 eye, float now, float denyAlpha)
    {
        if (labelRoot == null || !textOn)
            return;
        float alpha;
        Vector3 anchor;
        bool atHand = false;
        bool atEdge = false;
        if (labelOwner >= 0)
        {
            var h = OwnerCue;
            alpha = h.Reason == labelReason ? (h.ForceText ? 1f : 0.85f) * OwnerAlpha(now) : 0f;
            anchor = h.Position;
        }
        else
        {
            alpha = denyAlpha;
            var hand = rig.Hand(denied.Left);
            // A refusal of the hand's own action: ride above the hand. A world target or wall: sit above the spot.
            atHand = hand != null && denied.AtHand;
            anchor = atHand ? hand.position : denied.Position;
            // The real spot is out of view: the label goes with the edge copy, or it would say nothing in view.
            atEdge = denied.EdgeOn && denied.Edge != null;
        }
        // Nothing to say (a coaching ring with no text): no label at all.
        if (alpha <= 0.001f || string.IsNullOrEmpty(label.text))
        {
            if (labelRoot.activeSelf)
                labelRoot.SetActive(false);
            return;
        }
        if (!labelRoot.activeSelf)
            labelRoot.SetActive(true);
        // An overhang refusal is on a ceiling: its label hangs below it, not inside the rock.
        var cue = labelOwner >= 0 ? OwnerCue : denied;
        // At a spot it rises along the text's own up: world up shrinks in view on a steep aim, back onto the ring.
        var p =
            anchor
            + (
                cue.Reason == DenyReason.Overhang ? Vector3.up * -0.12f
                : atHand ? Vector3.up * (CueLayout.AboveHand + 0.07f)
                : SpatialRuntime.FaceEye(anchor, eye, rig.Head.up)
                    * Vector3.up
                    * LabelRise(cue, anchor, eye)
            );
        // Toward the eye, off the surface it is about (more for far spots), and never closer than a comfortable focus.
        var toEye = eye - p;
        float d = toEye.magnitude;
        if (atEdge)
        {
            // Beside the edge copy on the view-centre side, clear of its ring, so the whole label stays in view.
            float dpp = SpatialRuntime.DegreesPerPixel;
            var o = denied.EdgeOutward;
            float clear = CueEdge.LabelClear(
                denied.Degrees,
                Mathf.Min(label.preferredWidth, LabelWidth) * dpp,
                Mathf.Min(label.preferredHeight, LabelHeight) * dpp,
                Vector3.Dot(o, rig.Head.right),
                Vector3.Dot(o, rig.Head.up)
            );
            p = CueEdge.LabelSpot(eye.N(), denied.Edge.Position.N(), o.N(), clear).U();
        }
        else if (d > 1e-3f)
        {
            p += toEye / d * Mathf.Min(d * 0.5f, atHand ? 0.04f : Mathf.Max(0.06f, d * 0.05f));
            var fromEye = p - eye;
            if (fromEye.magnitude < MinLabelDistance)
                p = eye + fromEye.normalized * MinLabelDistance;
        }
        float mpp = SpatialMath.MetersPerPixel(
            Vector3.Distance(p, eye),
            SpatialRuntime.DegreesPerPixel
        );
        labelRoot.transform.SetPositionAndRotation(p, SpatialRuntime.FaceEye(p, eye, rig.Head.up));
        labelRoot.transform.localScale = new Vector3(mpp, mpp, mpp);
        var tc = ColorOf(cue.Notice);
        tc.a = alpha;
        label.color = tc;
    }

    /// <summary>Metres a label stands over the ring it is about: the usual 0.1, or more when its text would reach
    /// down into the ring (a far spot, where 0.1 m is next to nothing in view; more <c>UI.TextScale</c>).</summary>
    private float LabelRise(Cue cue, Vector3 ring, Vector3 eye)
    {
        float distance = Vector3.Distance(ring, eye);
        return Mathf.Max(
            0.1f,
            0.5f
                * SpatialMath.SpanMeters(
                    distance,
                    label.preferredHeight * SpatialRuntime.DegreesPerPixel
                        + cue.Degrees * MarkSize.FarShare(distance)
                        + 2f * LabelRingGap
                )
        );
    }

    private static void PoseCue(Cue cue, Vector3 eye, float alpha)
    {
        float now = Time.unscaledTime;
        var spot = cue.Spot.SpotNow;
        // The teal valid spot is a hint (UI.ActionHints); without it a notice marks its own spot with the pin.
        bool hint =
            Affordance.Hints && cue.Spot.HasSpot && (spot - cue.Position).sqrMagnitude > 1e-4f;
        bool shown = alpha > 0.001f;
        // A notice has no refused spot: with no separate hint, its own spot is the teal one (with a pin).
        bool refusedRing = shown && !(cue.Notice && hint);
        var color = ColorOf(cue.Notice);
        PoseRing(cue.Deny, cue.Position, eye, refusedRing ? alpha : 0f, color, cue.Degrees);
        cue.RingRim.widthMultiplier = cue.Deny.widthMultiplier * RimWidth;
        SetLine(cue.RingRim, refusedRing && cue.Deny.enabled, alpha, RimColor);
        PoseGlyph(cue, refusedRing, alpha, color, now);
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

    /// <summary>The ring's first <paramref name="fill"/> as an arc from the top, clockwise as the eye sees it; the whole
    /// closed ring from 1. Points are written only when their number changes.</summary>
    private static void SetFill(LineRenderer ring, float fill)
    {
        bool full = fill >= 1f;
        int n = full ? RingPoints : Mathf.Max(2, 1 + Mathf.RoundToInt(fill * RingPoints));
        if (ring.loop == full && ring.positionCount == n)
            return;
        ring.loop = full;
        ring.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / RingPoints;
            ring.SetPosition(i, new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f));
        }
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

    /// <summary>Sets the label text when its owner, reason or distance (in 10 cm steps) changes: a TMP text change
    /// re-meshes and the string allocates, so never per frame. Every label text passes here, so this is where a small
    /// line is held to the readable floor.</summary>
    private void SetLabel(int owner, DenyReason reason, float meters, string text)
    {
        int dm = Mathf.RoundToInt(Mathf.Max(0f, meters) * 10f);
        if (
            owner == labelOwner
            && reason == labelReason
            && dm == labelDecimeters
            && ReferenceEquals(text, labelText)
            && owner >= 0
        )
            return;
        labelOwner = owner;
        labelReason = reason;
        labelDecimeters = dm;
        labelText = text;
        if (label == null)
            return;
        // A mark whose text is the message reads as a prompt: the game's prompt size on the full dark halo.
        bool prompt = owner >= 0 && OwnerCue.ForceText;
        label.fontSize = prompt ? PromptPixels : LabelPixels;
        if (fontClone != null)
            label.fontSharedMaterial = prompt && promptClone != null ? promptClone : fontClone;
        label.text = ReadableText.LiftSmall(
            text ?? DenyText.Compose(reason, dm * 0.1f),
            label.fontSize * SpatialRuntime.MinDegreesPerPixel
        );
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
        if (labelRoot != null && labelRoot.activeSelf)
            labelRoot.SetActive(false);
    }

    private static void Hide(Cue cue)
    {
        cue.Deny.enabled =
            cue.Hint.enabled =
            cue.Link.enabled =
            cue.Mark.enabled =
            cue.Arc.enabled =
            cue.RingRim.enabled =
            cue.MarkRim.enabled =
            cue.ArcRim.enabled =
            cue.Inner.enabled =
            cue.Chevron.enabled =
                false;
        if (cue.HintRim != null)
            cue.HintRim.enabled = cue.InnerRim.enabled = false;
        if (cue.Edge != null)
        {
            Hide(cue.Edge);
            cue.Pointer.enabled = cue.PointerRim.enabled = false;
            cue.EdgeOn = false;
        }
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
            BuildCue(cue, top || grip);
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
            if (top)
            {
                cue.Edge = new Cue();
                BuildCue(cue.Edge, true);
                cue.PointerRim = Line("EdgePointerRim", 3, false, RimColor, true, null, 3190);
                cue.PointerRim.useWorldSpace = true;
                cue.Pointer = Line("EdgePointer", 3, false, Affordance.DenyColor, true);
                cue.Pointer.useWorldSpace = true;
            }
        }
        ray = Line("PointRay", 2, false, RayColor, drawOnTop: false);
        ray.useWorldSpace = true;
        ray.widthMultiplier = RayWidth;
        // The clips and SFX instances are made now, not on the first refusal mid-climb.
        CueAudio.Warm();
    }

    /// <summary>One cue's lines: the refused ring with its glyph and rims, the would-work double ring, link and
    /// chevron.</summary>
    private void BuildCue(Cue cue, bool top)
    {
        cue.Degrees = top ? CueLayout.DenyDegrees : CueLayout.HoverDegrees;
        cue.Deny = Line("DenyRing", RingPoints, true, Affordance.DenyColor, top);
        // Rims render first (lower queue), so the coloured stroke lies on a dark edge, not on a plate.
        cue.RingRim = Line("RingRim", RingPoints, true, RimColor, top, cue.Deny.transform, 3190);
        cue.Mark = Line("Glyph", 2, false, Affordance.DenyColor, top, cue.Deny.transform);
        cue.MarkRim = Line("GlyphRim", 2, false, RimColor, top, cue.Deny.transform, 3190);
        cue.ArcRim = Line("WaitArcRim", ArcPoints, false, RimColor, top, cue.Deny.transform, 3190);
        cue.Arc = Line("WaitArc", ArcPoints, false, Affordance.DenyColor, top, cue.Deny.transform);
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

    private void BuildLabel()
    {
        labelRoot = new GameObject("PeakXR_DenyLabel", typeof(RectTransform), typeof(Canvas));
        labelRoot.transform.SetParent(transform, false);
        var labelCanvas = labelRoot.GetComponent<Canvas>();
        labelCanvas.renderMode = RenderMode.WorldSpace;
        labelCanvas.sortingOrder = DrawOrder.Refusal;
        ((RectTransform)labelRoot.transform).sizeDelta = new Vector2(LabelWidth, LabelHeight);

        var textGo = new GameObject("Text", typeof(RectTransform));
        textGo.transform.SetParent(labelRoot.transform, false);
        ((RectTransform)textGo.transform).sizeDelta = new Vector2(LabelWidth, LabelHeight);
        label = textGo.AddComponent<TextMeshProUGUI>();
        label.fontSize = LabelPixels;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        labelRoot.SetActive(false);
    }

    /// <summary>The game's prompt font, drawn over the world so a label never sinks into the wall it is about.</summary>
    private void EnsureFont()
    {
        var gui = GUIManager.instance;
        if (gui == null || gui == fontFrom || label == null)
            return;
        var source =
            gui.interactName != null
                ? gui.interactName.GetComponentInChildren<TMP_Text>(true)
                : null;
        // No prompt font yet: try again next frame.
        if (source == null || source.font == null)
            return;
        fontFrom = gui;
        label.font = source.font;
        var mat = label.fontSharedMaterial;
        if (fontClone != null)
            Destroy(fontClone);
        if (promptClone != null)
            Destroy(promptClone);
        fontClone = promptClone = null;
        if (mat != null)
        {
            fontClone = new Material(mat) { name = "PeakXR_DenyLabel (on top)" };
            fontClone.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            // No plate behind the reason: a dark rim keeps the red and teal text readable on snow and sky.
            TextHalo.Halo(fontClone, light: false, tight: true);
            promptClone = new Material(mat) { name = "PeakXR_PromptLabel (on top)" };
            promptClone.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            TextHalo.Halo(promptClone, light: false);
            label.fontSharedMaterial = fontClone;
        }
        // Re-render the current text in the new font.
        int owner = labelOwner;
        labelOwner = -2;
        SetLabel(owner, labelReason, labelDecimeters * 0.1f, labelText);
    }
}
