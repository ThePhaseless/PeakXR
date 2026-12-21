namespace PeakXR.Core;

/// <summary>
/// Why a VR action did nothing. In VR the hands make actions look possible that the game refuses (it measures from
/// the head, wants a free hand, stamina, an angle); each refusal gets one of these so the player hears and reads why.
/// </summary>
public enum DenyReason : byte
{
    None,
    OutOfReach,
    NoWall,
    Overhang,
    TooFlat,
    NoStamina,
    NeedsTwoHands,
    CantThrow,
    CantUse,
    UsedUp,
    CantHolster,
    WrongAngle,

    /// <summary>Retired (game UI audit 2026-12-02): nothing raises it; the slot keeps later values stable.</summary>
    KeepHolding,
    MovedAway,
    NotWhileClimbing,
    HandsFull,
    TooSoon,
    PackFull,
    CantSwitch,
    NeedsGround,
    AimLower,
    AimHigher,
    FriendsFar,
    PocketsFull,
    StuckToHand,

    /// <summary>Retired (cue audit 2026-11-28): nothing raises it; the slot keeps later values stable.</summary>
    ItemWouldDrop,

    /// <summary>The VR practice was started online or in a run; it runs only from the title or the solo airport.</summary>
    NotHere,

    /// <summary>Retired (cue audit 2026-11-28): nothing raises it; the slot keeps later values stable.</summary>
    Stowed,

    /// <summary>Retired (cue audit 2026-11-28): nothing raises it; the slot keeps later values stable.</summary>
    Dropped,

    /// <summary>A held torch, lantern, candle or flare is not lit, so touching it to a fire or fuse does nothing.</summary>
    NotLit,

    /// <summary>The laser shows a control through an invisible blocker in front (a window fading in) that takes the click.</summary>
    Blocked,

    // Appended only: values above are kept so logs and reports stay comparable.

    /// <summary>Someone else holds or uses it (a handle, a seat, a rope end).</summary>
    Occupied,

    /// <summary>A rope that is not tied off yet: it cannot take weight.</summary>
    Unanchored,

    /// <summary>Being carried (the condor, a friend): the action needs your own footing.</summary>
    Carried,

    /// <summary>A helping action with nobody who needs it: the friend aimed at is fine (not down, not hanging), or
    /// nobody is down at all (an effigy).</summary>
    NotInTrouble,

    /// <summary>Retired (cue audit 2026-11-28): nothing raises it; the slot keeps later values stable.</summary>
    PackWouldDrop,

    /// <summary>A control or door that is locked for now.</summary>
    Locked,

    /// <summary>Refused for the moment by game state (pause, a wheel or a screen is up).</summary>
    NotNow,

    /// <summary>A wall, or ground to build on, too steep: the hand slides off, the build will not stand.</summary>
    TooSteep,

    /// <summary>A snowball rolled past the size a hand can lift (the game blocks its pickup, #211).</summary>
    TooHeavy,

    /// <summary>Food that went bad or was wrecked by cooking.</summary>
    Spoiled,

    /// <summary>Retired (cue audit 2026-11-28): nothing raises it; the slot keeps later values stable.</summary>
    CantCook,

    /// <summary>The use needs a friend in front of the item (feeding, bandaging another).</summary>
    NeedsFriend,

    /// <summary>The shot or line found no way through (a vine with nowhere to grow).</summary>
    NoPath,

    /// <summary>The aimed-at thing cannot be copied.</summary>
    CantClone,

    /// <summary>You are turned to stone: nothing can be used.</summary>
    Petrified,

    /// <summary>Retired (cue audit 2026-11-28): nothing raises it; the slot keeps later values stable.</summary>
    FuseLit,

    /// <summary>A warning, not a refusal: about to burn, explode or hurt (over-cooking, a lethal item). Drawn by
    /// <c>Affordance.Danger</c>.</summary>
    DangerSoon,

    /// <summary>Push to talk tried while the game's mic mode is Voice Activation: the mic is always open.</summary>
    MicAlwaysOn,

    /// <summary>Retired (cue audit 2026-11-28): nothing raises it; the slot keeps later values stable.</summary>
    UseOtherHand,

    /// <summary>Stuck fast for now (a thorn that will not come out while you are caught).</summary>
    Stuck,

    /// <summary>Retired (cue audit 2026-11-28): nothing raises it; the slot keeps later values stable.</summary>
    Revived,

    /// <summary>A notice: this ascent allows no revives, so the chest only gives items.</summary>
    NoRevive,

    /// <summary>A notice: something happened here on its own, or a system note (an item swapped on pickup). Teal
    /// ring at the spot, the notice bell.</summary>
    HappenedHere,

    /// <summary>The drop button with nothing in hand: on the upper button, where the other hand's pings, so a player
    /// expecting a ping here gets told (#130). The label names the ping button and its side
    /// (<see cref="DenyText.NothingHeld"/>, #448).</summary>
    NothingHeld,

    /// <summary>A drop or throw of an item the game keeps (<c>UIData.canDrop</c> off, CharacterItems.cs:259).</summary>
    CantDrop,

    /// <summary>A use that would take your petrify to 100: you would turn to stone (#223).</summary>
    WouldPetrify,

    /// <summary>A loose item lies on the pointed line in front of what would take the held item (the Strange Gem
    /// before the scout statue's socket, #251): one item in hand at a time, so the grip does nothing there.</summary>
    InTheWay,

    /// <summary>A coaching mark, not a refusal: where the hand should go or the gesture to make.</summary>
    Coach,

    /// <summary>A pack's pocket that already holds an item while another pocket is free: the put goes into an empty
    /// one (the backpack wheel in VR, #257). <see cref="PackFull"/> when none is free.</summary>
    PocketFull,

    /// <summary>An item the pointing hand sees but the eyes do not: the game takes only what it can see (#270).</summary>
    OutOfSight,

    /// <summary>A pack's Wear with one already worn: the back slot is taken, not the pockets (the backpack wheel in VR,
    /// #257).</summary>
    BackTaken,

    /// <summary>A grip nothing took while an open hand pointed at a friend in trouble that the reach-out had not
    /// armed: not held out far enough, not on them, or not open for the dwell (#451).</summary>
    ReachToward,

    /// <summary>Number of reasons; not a reason.</summary>
    Count,
}

/// <summary>Short English labels (20 characters at most) shown by the hand or target.</summary>
public static class DenyText
{
    // shortcut: English only; the game has no matching LocalizedText keys. Upgrade when a translation table exists.
    public static string Label(DenyReason reason) =>
        reason switch
        {
            DenyReason.OutOfReach => "Too far",
            DenyReason.NoWall => "No wall in reach",
            DenyReason.Overhang => "Overhang",
            DenyReason.TooFlat => "Too flat to climb",
            DenyReason.NoStamina => "No stamina",
            DenyReason.NeedsTwoHands => "Needs both hands",
            DenyReason.CantThrow => "Can't throw this",
            DenyReason.CantUse => "Can't use this now",
            DenyReason.UsedUp => "Used up",
            DenyReason.CantHolster => "Can't holster this",
            DenyReason.WrongAngle => "Wrong angle",
            DenyReason.KeepHolding => "Keep holding",
            DenyReason.MovedAway => "Moved too far",
            DenyReason.NotWhileClimbing => "Not while climbing",
            DenyReason.HandsFull => "This hand is busy",
            DenyReason.TooSoon => "Too soon",
            DenyReason.PackFull => "Backpack full",
            DenyReason.CantSwitch => "Can't switch now",
            DenyReason.NeedsGround => "Feet on the ground",
            DenyReason.AimLower => "Aimed too high",
            DenyReason.AimHigher => "Aimed too low",
            DenyReason.FriendsFar => "Friends too far",
            DenyReason.PocketsFull => "Pockets full",
            DenyReason.StuckToHand => "Stuck to your hand",
            DenyReason.NotHere => "Not here",
            DenyReason.NotLit => "Not lit",
            DenyReason.Blocked => "Blocked",
            DenyReason.Occupied => "In use",
            DenyReason.Unanchored => "Not tied off",
            DenyReason.Carried => "Being carried",
            DenyReason.NotInTrouble => "Nobody needs help",
            DenyReason.Locked => "Locked",
            DenyReason.NotNow => "Not now",
            DenyReason.TooSteep => "Too steep",
            DenyReason.TooHeavy => "Too heavy",
            DenyReason.Spoiled => "Spoiled",
            DenyReason.NeedsFriend => "Needs a friend",
            DenyReason.NoPath => "No way through",
            DenyReason.CantClone => "Can't copy that",
            DenyReason.Petrified => "Turned to stone",
            DenyReason.DangerSoon => "Careful",
            DenyReason.MicAlwaysOn => "Mic is always on",
            DenyReason.Stuck => "Stuck fast",
            DenyReason.NoRevive => "No revive this climb",
            DenyReason.HappenedHere => "Here",
            DenyReason.NothingHeld => "Nothing to drop",
            DenyReason.CantDrop => "Can't drop this",
            DenyReason.WouldPetrify => "Would petrify you",
            DenyReason.InTheWay => "Something in the way",
            DenyReason.PocketFull => "Pocket taken",
            DenyReason.OutOfSight => "Can't see it",
            DenyReason.BackTaken => "Wearing a pack",
            DenyReason.ReachToward => "Reach toward them",
            _ => "",
        };

    /// <summary>What would work instead, for a kept refusal whose next step the game does not show (24 characters at
    /// most). Empty for the rest: the player knows PEAK, so a cue never teaches its rules.</summary>
    public static string Hint(DenyReason reason) =>
        reason switch
        {
            DenyReason.OutOfReach => "Move closer",
            DenyReason.NoWall => "Aim at a closer wall",
            DenyReason.Overhang => "Grip the side instead",
            DenyReason.TooFlat => "Walk up it",
            DenyReason.CantThrow => "Open slowly to drop it",
            DenyReason.AimLower => "Point the shooter lower",
            DenyReason.AimHigher => "Point the shooter higher",
            DenyReason.StuckToHand => "Swing hard to throw it",
            DenyReason.NotHere => "Start it from the title",
            DenyReason.WrongAngle => "Face them from the ring",
            DenyReason.MovedAway => "Stay by the piton",
            DenyReason.HandsFull => "Use your other hand",
            DenyReason.TooSoon => "Wait a moment",
            DenyReason.NotLit => "Pull trigger to light it",
            DenyReason.Blocked => "Use the window in front",
            DenyReason.DangerSoon => "Pull it away now",
            DenyReason.MicAlwaysOn => "Just talk",
            DenyReason.NothingHeld => "Ping on the other hand",
            DenyReason.CantDrop => "It stays in your hand",
            DenyReason.InTheWay => "Aim past it",
            DenyReason.PocketFull => "Pick an empty pocket",
            DenyReason.OutOfSight => "Step where you see it",
            DenyReason.ReachToward => "Open hand at the ring",
            _ => "",
        };

    /// <summary>
    /// The label's two lines: the reason, then the next step in smaller, softer text. A distance the player can close
    /// (<paramref name="meters"/> over 5 cm) replaces a generic "Move closer" with how far. Allocates; call on change.
    /// </summary>
    public static string Compose(DenyReason reason, float meters)
    {
        var label = Label(reason);
        var hint =
            meters > 0.05f
            && reason is DenyReason.OutOfReach or DenyReason.NoWall or DenyReason.MovedAway
                ? "Move "
                    + meters.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                    + " m closer"
                : Hint(reason);
        return Lines(label, hint);
    }

    /// <summary>The empty-hand drop's label, naming the ping button and its side (#448). Allocates; call on a
    /// refusal only.</summary>
    public static string NothingHeld(bool pingLeft, string pingGlyph) =>
        Lines(
            Label(DenyReason.NothingHeld),
            (pingLeft ? "Ping: left " : "Ping: right ") + pingGlyph
        );

    /// <summary>The closed passport under the free hand (#432): only the holding hand's trigger opens it
    /// (Action_Passport.cs:5), so the label names that button and its side. Allocates; call on a change.</summary>
    public static string PassportClosed(bool triggerLeft, string glyph) =>
        Lines("Passport is closed", (triggerLeft ? "Open: left " : "Open: right ") + glyph);

    /// <summary>A fingertip that is not pointing pushed through a passport cell (#432): the pose that presses.</summary>
    public static readonly string PointToPress = Lines("Point to press", "Grip closed, index out");

    /// <summary>As <see cref="PointToPress"/>, for a hand that cannot make the pose (no trigger touch sensor, no finger
    /// tracking): the laser presses there.</summary>
    public static readonly string AimToPress = Lines("Aim to press", "Then pull the trigger");

    /// <summary>A gripping or pointing hand stroked across the open passport (#432).</summary>
    public static readonly string OpenHandToTurn = Lines(
        "Open hand to turn",
        "Swipe across the page"
    );

    static string Lines(string label, string hint) =>
        hint.Length == 0 ? label : label + "\n<size=72%><color=#d8f4ee>" + hint + "</color></size>";
}

/// <summary>
/// How much of a cue each reason gets (cue audit 2026-11-28). A player who knows PEAK reads most refusals from the
/// game itself, so those get only the press haptic; the rest keep the ring, sound and label. One table for every
/// entry point and the self-test, so they never disagree.
/// </summary>
public static class CueBudget
{
    /// <summary>
    /// Only the press haptic by default: no ring, sound, label, tint or hint. The partial reasons (CantUse, TooSoon,
    /// PackFull, CantSwitch, Blocked, Locked, NotNow, NeedsFriend) are kept by the few call sites that opt in, so a
    /// missed site falls back to fewer cues. NeedsTwoHands is here because its caller draws the second-grip ring.
    /// </summary>
    public static bool HapticOnly(DenyReason reason) =>
        reason
            is DenyReason.NoStamina
                or DenyReason.NeedsTwoHands
                or DenyReason.UsedUp
                or DenyReason.NotWhileClimbing
                or DenyReason.NeedsGround
                or DenyReason.FriendsFar
                or DenyReason.PocketsFull
                or DenyReason.Occupied
                or DenyReason.Unanchored
                or DenyReason.Carried
                or DenyReason.NotInTrouble
                or DenyReason.TooSteep
                or DenyReason.Spoiled
                or DenyReason.NoPath
                or DenyReason.CantClone
                or DenyReason.Petrified
                or DenyReason.Stuck
                or DenyReason.NoRevive
                or DenyReason.TooHeavy
                // Partial: kept where a call site opts in.
                or DenyReason.CantUse
                or DenyReason.TooSoon
                or DenyReason.PackFull
                or DenyReason.CantSwitch
                or DenyReason.Blocked
                or DenyReason.Locked
                or DenyReason.NotNow
                or DenyReason.NeedsFriend
                // Retired: nothing raises them.
                or DenyReason.ItemWouldDrop
                or DenyReason.Stowed
                or DenyReason.Dropped
                or DenyReason.PackWouldDrop
                or DenyReason.CantCook
                or DenyReason.FuseLit
                or DenyReason.UseOtherHand
                or DenyReason.Revived;

    /// <summary>The refused thing turns red only for an item in the way, the one case the ring alone cannot point
    /// at. Placement ghosts keep their own red preview.</summary>
    public static bool Tints(DenyReason reason) => reason == DenyReason.InTheWay;

    /// <summary>The sound a shown cue plays: none for a coaching mark or the retired hold reason, the bell for a notice,
    /// refused otherwise.</summary>
    public static bool SoundFor(DenyReason reason, bool notice, out CueSound sound)
    {
        sound = notice ? CueSound.Notice : CueSound.Refused;
        return reason is not (DenyReason.Coach or DenyReason.KeepHolding);
    }
}

/// <summary>
/// Rate limit for denials: the whole cue (ring, sound) once per reason and hand per <see cref="SameSeconds"/>, so a
/// refusal checked every frame never spams. Another reason or hand is never held back, so a one-shot denial is never
/// lost. The haptic is felt once per attempt (<see cref="NewAttempt"/>): a refusal reported every frame is one attempt,
/// and a new one starts after <see cref="AttemptGap"/> without a report.
/// </summary>
public sealed class DenyGate
{
    public const float SameSeconds = 0.9f;

    /// <summary>The deny triple (0.17 s) plus a clear gap: buzzes never come closer than this.</summary>
    public const float HapticSeconds = 0.4f;

    /// <summary>Seconds without a report of a reason on a hand after which the next report is a new attempt.</summary>
    public const float AttemptGap = 0.25f;

    private readonly float[] last = new float[(int)DenyReason.Count * 2];
    private readonly float[] seen = new float[(int)DenyReason.Count * 2];
    private readonly float[] buzzed = new float[(int)DenyReason.Count * 2];

    public DenyGate() => Reset();

    /// <summary>The ring and sound may show.</summary>
    public bool Allow(DenyReason reason, bool left, float now)
    {
        if (reason <= DenyReason.None || reason >= DenyReason.Count)
            return false;
        int i = (int)reason * 2 + (left ? 0 : 1);
        if (now - last[i] < SameSeconds)
            return false;
        last[i] = now;
        return true;
    }

    /// <summary>
    /// Call on every report: true when it starts a new attempt (nothing for this reason and hand in the last
    /// <see cref="AttemptGap"/>) and the last buzz was at least <see cref="HapticSeconds"/> ago, so the haptic plays.
    /// </summary>
    public bool NewAttempt(DenyReason reason, bool left, float now)
    {
        if (reason <= DenyReason.None || reason >= DenyReason.Count)
            return false;
        int i = (int)reason * 2 + (left ? 0 : 1);
        bool fresh = now - seen[i] >= AttemptGap;
        seen[i] = now;
        if (!fresh || now - buzzed[i] < HapticSeconds)
            return false;
        buzzed[i] = now;
        return true;
    }

    public void Reset()
    {
        for (int i = 0; i < last.Length; i++)
        {
            last[i] = float.NegativeInfinity;
            seen[i] = float.NegativeInfinity;
            buzzed[i] = float.NegativeInfinity;
        }
    }
}

/// <summary>One impulse of a haptic pattern, <see cref="At"/> seconds after it starts.</summary>
public readonly struct HapticPulse
{
    public readonly float At;
    public readonly float Amplitude;
    public readonly float Seconds;

    public HapticPulse(float at, float amplitude, float seconds)
    {
        At = at;
        Amplitude = amplitude;
        Seconds = seconds;
    }
}

/// <summary>
/// The "denied" feel: three firm, quick ticks (<see cref="HapticVocabulary.Deny"/>). Success cues are single pulses
/// and the hazard hold an ALARM pair, so a triple never reads as either. <see cref="Slip"/> is one long fading buzz,
/// for a hand sliding off a surface it cannot hold. A refusal is Alert priority and, at 0.5 felt, the strongest thing the hand
/// feels (<see cref="HapticVocabulary.Ceiling"/>).
/// </summary>
public static class DenyHaptics
{
    public static readonly HapticPulse[] Deny = HapticVocabulary.Deny;

    public static readonly HapticPulse[] Slip = HapticVocabulary.Slip;

    public static HapticPulse[] For(DenyReason reason) =>
        reason is DenyReason.Overhang or DenyReason.TooFlat or DenyReason.TooSteep ? Slip : Deny;
}

/// <summary>
/// A cue that is not a refusal, felt in the hand: <see cref="Progress"/> ramps up while something fills (RAMP),
/// <see cref="Contact"/> is one TICK as the hand meets a thing, <see cref="Cancel"/> marks an attempt called off
/// (sound only, no pulse), <see cref="EndStop"/> one hard thunk at a gesture's limit, <see cref="Danger"/> an ALARM as
/// harm nears, <see cref="StepWarn"/> faint RAMP ticks on the off hand as a lean nears the point where the body steps
/// after the head and <see cref="Slip"/> the long fading buzz of a hand torn off what it held. Appended only.
/// </summary>
public enum CueFeel : byte
{
    Progress,
    Contact,
    Cancel,
    EndStop,
    Danger,
    StepWarn,
    Slip,
}

/// <summary>The single-pulse feels (<see cref="CueFeel"/>); the trains are <see cref="RampTrain"/> and
/// <see cref="AlarmTrain"/>.</summary>
public static class CueHaptics
{
    public static readonly HapticPulse Contact = HapticVocabulary.Tick;

    /// <summary>Hard and short, like a knob hitting its stop.</summary>
    public static readonly HapticPulse EndStop = HapticVocabulary.EndStop;
}

/// <summary>Plays a <see cref="HapticPulse"/> pattern over frames. Allocation-free.</summary>
public sealed class HapticPatternPlayer
{
    private HapticPulse[] pattern;
    private int next;
    private float start;
    private float lastAt = float.NegativeInfinity;

    public bool Playing => pattern != null && next < pattern.Length;

    /// <summary>Plays <paramref name="pulses"/> from <paramref name="now"/>, starting at index
    /// <paramref name="first"/> (1 when the caller already sent the first pulse).</summary>
    public void Start(HapticPulse[] pulses, float now, int first = 0)
    {
        pattern = pulses;
        next = first;
        start = now;
        lastAt = float.NegativeInfinity;
    }

    /// <summary>The next pulse that is due by <paramref name="now"/>, once each and at most one per frame, so a slow
    /// frame never merges two steps into one impulse. A late step pushes the rest back to keep their gaps.</summary>
    public bool TryNext(float now, out HapticPulse pulse)
    {
        pulse = default;
        if (!Playing || now <= lastAt || now - start < pattern[next].At)
            return false;
        start = System.MathF.Max(start, now - pattern[next].At);
        lastAt = now;
        pulse = pattern[next++];
        return true;
    }

    /// <summary>How long the hand must stay held for the rest of the pattern; grows when steps play late.</summary>
    public float Remaining(float now)
    {
        if (!Playing)
            return 0f;
        var last = pattern[pattern.Length - 1];
        return System.MathF.Max(0f, start + last.At + last.Seconds - now);
    }
}

/// <summary>Opacity of a reason label over its life: a short ramp in, a hold, a slow fade. Never a flash.</summary>
public static class DenyFade
{
    public const float In = 0.12f;
    public const float Hold = 1.1f;
    public const float Out = 0.4f;
    public const float Duration = In + Hold + Out;

    /// <summary>A refusal held by a grip that is also carrying an item would stay up for the whole carry: cap it.</summary>
    public const float CarryCap = 1.5f;

    /// <summary>
    /// Longest an attempt's hold keeps its cue up: unlimited while the refused trigger, or a grip on nothing, is held;
    /// <see cref="CarryCap"/> for a grip that also carries an item.
    /// </summary>
    public static float HoldCap(bool byTrigger, bool carrying) =>
        byTrigger || !carrying ? float.PositiveInfinity : CarryCap;

    /// <summary>
    /// Opacity at <paramref name="age"/>: ramps in over <see cref="In"/>, holds at least <see cref="Hold"/>, or while
    /// the attempt stays held (<paramref name="heldFor"/>, equal to <paramref name="age"/> while still held), then fades
    /// over <see cref="Out"/>; <paramref name="heldFor"/> 0 is the plain one-shot fade. So a player holding the trigger
    /// never watches the reason vanish mid-attempt.
    /// </summary>
    public static float Alpha(float age, float heldFor)
    {
        if (age <= 0f)
            return 0f;
        if (age < In)
            return age / In;
        float fadeAt = System.MathF.Max(In + Hold, heldFor);
        if (age < fadeAt)
            return 1f;
        float a = 1f - (age - fadeAt) / Out;
        return a > 0f ? a : 0f;
    }

    /// <summary>The refusal has run and faded out. Not at age 0: alpha is 0 in the frame the refusal is shown,
    /// which must not end it (its red preview would be cleared before it was ever drawn).</summary>
    public static bool Over(float age, float heldFor) => age > 0f && Alpha(age, heldFor) <= 0.001f;

    /// <summary>
    /// The start time of a refusal shown at <paramref name="at"/> when it is reported again at <paramref name="now"/>.
    /// The <paramref name="same"/> refusal (reason and hand) still up keeps one live cue: while it ramps in its start
    /// stays, so a report every frame never sends it back to 0 (VR run 34); once full it holds at full. Another
    /// refusal, or one already faded out, starts fresh.
    /// </summary>
    public static float Refresh(float at, float heldUntil, float now, bool same)
    {
        float age = now - at;
        if (!same || age < 0f || Over(age, heldUntil - at))
            return now;
        // Past the ramp: a little into the hold, so float rounding never lands it back on the ramp.
        return age < In ? at : now - 2f * In;
    }
}

/// <summary>Range check for a pre-emptive "can't" cue with hysteresis on the "can" side only: it never shows
/// "can't" inside the game's limit, and once in range it turns out only past the margin (<see cref="Within"/>), so the cue
/// does not flicker. A refused press is checked against the exact limit, not this.</summary>
public static class DenyRange
{
    /// <summary>The point <paramref name="max"/> along the line from <paramref name="origin"/> toward
    /// <paramref name="target"/>: where a range that starts at the origin ends. The target itself when in range.</summary>
    public static System.Numerics.Vector3 Boundary(
        System.Numerics.Vector3 origin,
        System.Numerics.Vector3 target,
        float max
    )
    {
        var to = target - origin;
        float d = to.Length();
        return d <= max || d < 1e-6f ? target : origin + to * (System.MathF.Max(max, 0f) / d);
    }

    /// <summary>
    /// <paramref name="dir"/> (unit) tilted the least so its upward component lies in
    /// [<paramref name="minUp"/>, <paramref name="maxUp"/>], keeping its heading: where an aim limited by elevation
    /// (the vine shooter's <c>Dot(up, aim)</c> window) would be accepted. Straight up or down keeps <paramref name="dir"/>'s
    /// fallback heading +Z.
    /// </summary>
    public static System.Numerics.Vector3 ClampElevation(
        System.Numerics.Vector3 dir,
        float minUp,
        float maxUp
    )
    {
        float up = System.Math.Clamp(dir.Y, minUp, maxUp);
        if (up == dir.Y)
            return dir;
        var flat = new System.Numerics.Vector3(dir.X, 0f, dir.Z);
        float len = flat.Length();
        flat = len > 1e-5f ? flat / len : System.Numerics.Vector3.UnitZ;
        float side = System.MathF.Sqrt(System.MathF.Max(0f, 1f - up * up));
        return flat * side + System.Numerics.Vector3.UnitY * up;
    }

    public static bool Within(float distance, float max, bool wasWithin, float margin) =>
        wasWithin ? distance <= max + margin : distance <= max;
}
