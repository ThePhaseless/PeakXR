using System;

namespace PeakXR.Core
{
    /// <summary>
    /// Classes of game events that move or flash the view without the player doing it (docs/mechanics.md rows
    /// tagged <c>new:comfort-events</c>). Each class gets one VR treatment from <see cref="ComfortPolicy"/>.
    /// </summary>
    public enum ComfortEvent
    {
        /// <summary>An impulse shoves the local body (explosions, mob hits, bonks, falling rocks).</summary>
        Knockback,

        /// <summary>A large ballistic launch (cannon, geyser, bad mushroom, scout cannon, jump pads).</summary>
        Launch,

        /// <summary>The body starts tumbling (Character.Fall). The view itself is rig.camera's takeover.</summary>
        Ragdoll,

        /// <summary>The game writes the look direction (grabs, tongues, forced turns). player.look keeps the
        /// view on the head; this is only the cue that something turned the body.</summary>
        ForcedLook,

        /// <summary>Camera shake (Perlin or spring shake, cinematic rumble). Always zeroed in VR.</summary>
        Shake,

        /// <summary>Full-view colour flashes and status pulses (damage, cold, heat, poison).</summary>
        StatusFlash,

        /// <summary>Post-processing pulses that blur, warp or darken the view (dizzy, blind, drunk).</summary>
        PostEffect,

        /// <summary>Instant position change of the local body (warps, respawns, returns to a checkpoint).</summary>
        Teleport,

        /// <summary>Continuous pushes (wind zones, currents, conveyor-like forces).</summary>
        WindPush,
    }

    /// <summary>What PeakXR does in VR when a <see cref="ComfortEvent"/> happens.</summary>
    public enum ComfortTreatment
    {
        None,

        /// <summary>Close the comfort vignette briefly, scaled by the event's strength.</summary>
        VignettePulse,

        /// <summary>Black at once, hold, fade back in: for jumps the eye should not see.</summary>
        FadeHoldFade,

        /// <summary>Rumble both controllers instead of moving the view.</summary>
        HapticPulse,

        /// <summary>Leave the body for the horizon-locked third-person view while the event lasts.</summary>
        ThirdPerson,
    }

    /// <summary>One event's resolved request. All zero means nothing to do.</summary>
    public struct ComfortResponse
    {
        /// <summary>Vignette intensity 0..1 held for <see cref="VignetteSeconds"/>, then released.</summary>
        public float Vignette;
        public float VignetteSeconds;

        /// <summary>Go black now and stay black for <see cref="FadeHoldSeconds"/>.</summary>
        public bool Fade;
        public float FadeHoldSeconds;

        /// <summary>Controller rumble amplitude 0..1 and length.</summary>
        public float Haptic;
        public float HapticSeconds;

        /// <summary>Seconds of detached third-person view (renew every frame for a lasting event).</summary>
        public float DetachSeconds;

        public bool Any => Vignette > 0f || Fade || Haptic > 0f || DetachSeconds > 0f;
    }

    /// <summary>
    /// The one table mapping comfort events to VR treatments. Defaults favour comfort: nothing the game does may
    /// move the view, so motion becomes a vignette, a fade or a rumble. A detached view is there for who picks it.
    /// </summary>
    public static class ComfortPolicy
    {
        /// <summary>Vignette closing for a full-strength event before the master intensity.</summary>
        public const float MaxVignette = 0.8f;
        public const float VignetteSeconds = 0.6f;
        public const float FadeHoldSeconds = 0.15f;
        public const float HapticSeconds = 0.12f;
        public const float DetachSeconds = 0.5f;

        /// <summary>Most a full-view wash (the game's white BLIND overlay) may cover in VR: in a headset a
        /// white-out glares and hides the world for seconds; at this cap the world still shows through.</summary>
        public const float MaxWashAlpha = 0.4f;

        public static ComfortTreatment Default(ComfortEvent e)
        {
            switch (e)
            {
                case ComfortEvent.Knockback:
                case ComfortEvent.WindPush:
                // A tumble moves the body the player did not move; a rumble alone gave the eye no cue.
                case ComfortEvent.Ragdoll:
                // A launch keeps the player in their own eyes; the pulse is renewed for the whole flight.
                case ComfortEvent.Launch:
                    return ComfortTreatment.VignettePulse;
                case ComfortEvent.ForcedLook:
                case ComfortEvent.Shake:
                    return ComfortTreatment.HapticPulse;
                case ComfortEvent.Teleport:
                    return ComfortTreatment.FadeHoldFade;
                case ComfortEvent.StatusFlash:
                case ComfortEvent.PostEffect:
                    return ComfortTreatment.None;
                default:
                    throw new ArgumentOutOfRangeException(nameof(e));
            }
        }

        /// <summary>Events the body feels: they also rumble when haptics are on, whatever the treatment (a shake
        /// set to None stays still).</summary>
        public static bool IsPhysical(ComfortEvent e) =>
            e == ComfortEvent.Knockback
            || e == ComfortEvent.Launch
            || e == ComfortEvent.Ragdoll
            || e == ComfortEvent.Shake;

        /// <param name="magnitude">Event strength 0..1 (NaN counts as full).</param>
        /// <param name="intensity">Master intensity 0..1; 0 turns every treatment off.</param>
        /// <param name="haptics">Physical events also rumble.</param>
        public static ComfortResponse Resolve(
            ComfortEvent e,
            ComfortTreatment treatment,
            float magnitude,
            float intensity,
            bool haptics
        )
        {
            var r = new ComfortResponse();
            float k = Clamp01(intensity);
            // A shake's treatment is its rumble: None turns that off.
            if (k <= 0f || (treatment == ComfortTreatment.None && e == ComfortEvent.Shake))
                return r;
            float m = float.IsNaN(magnitude) ? 1f : Clamp01(magnitude);
            // A weak event still shows a little, so the cue never vanishes entirely.
            float strength = k * (0.3f + 0.7f * m);
            switch (treatment)
            {
                case ComfortTreatment.VignettePulse:
                    r.Vignette = MaxVignette * strength;
                    r.VignetteSeconds = VignetteSeconds;
                    break;
                case ComfortTreatment.FadeHoldFade:
                    r.Fade = true;
                    r.FadeHoldSeconds = FadeHoldSeconds;
                    break;
                case ComfortTreatment.HapticPulse:
                    r.Haptic = strength;
                    r.HapticSeconds = HapticSeconds;
                    break;
                case ComfortTreatment.ThirdPerson:
                    r.DetachSeconds = DetachSeconds;
                    break;
            }
            if (haptics && r.Haptic <= 0f && IsPhysical(e))
            {
                r.Haptic = strength;
                r.HapticSeconds = HapticSeconds;
            }
            return r;
        }

        /// <summary>Opacity of the white haze drawn in place of the game's BLIND white-out, from the game's own
        /// wash strength 0..1: it fades in and out with the game but never passes <see cref="MaxWashAlpha"/>.</summary>
        public static float BlindHaze(float strength) =>
            float.IsNaN(strength) ? MaxWashAlpha : MaxWashAlpha * Clamp01(strength);

        /// <summary>Weight of the white edge glow while blind, so blindness reads clearly with the middle kept clear.</summary>
        public static float BlindRim(float strength) =>
            float.IsNaN(strength) ? 0.7f : 0.7f * Clamp01(strength);

        static float Clamp01(float v) =>
            v < 0f ? 0f
            : v > 1f ? 1f
            : v;
    }

    /// <summary>
    /// A camera shake's rumble: one RUMBLE burst at the onset of a shake episode, for shakes big enough to be news
    /// (<see cref="Threshold"/>, after the game's own reduced-shake halving), never within <see cref="AlertQuiet"/>
    /// of an Alert pulse on either hand so a refusal or alarm rhythm stays readable. An episode ends after
    /// <see cref="EpisodeQuiet"/> without a qualifying shake, and a blocked onset stays blocked for the episode.
    /// </summary>
    public sealed class ShakeRumbleGate
    {
        /// <summary>Smallest AddShake amount that rumbles; per-frame juice and proximity shakes stay under it.</summary>
        public const float Threshold = 3f;

        public const float EpisodeQuiet = 1f;
        public const float MinGap = 1.5f;
        public const float AlertQuiet = 0.5f;

        /// <summary>Felt amplitude per unit of the resolved comfort haptic strength.</summary>
        public const float Felt = 0.5f;

        float _lastShake = float.NegativeInfinity;
        float _lastRumble = float.NegativeInfinity;

        /// <param name="now">Seconds, the same clock as <paramref name="lastAlert"/>.</param>
        /// <param name="amount">PerlinShake.AddShake's amount.</param>
        /// <param name="strength">The resolved comfort haptic strength 0..1 (<see cref="ComfortResponse.Haptic"/>).</param>
        /// <param name="duration">AddShake's duration, the burst's length (0.05..0.5 s).</param>
        /// <param name="lastAlert">When an Alert pulse last went out on either hand.</param>
        public bool TryRumble(
            float now,
            float amount,
            float strength,
            float duration,
            float lastAlert,
            out HapticPulse pulse
        )
        {
            pulse = default;
            if (!(amount >= Threshold))
                return false;
            bool onset = now - _lastShake >= EpisodeQuiet;
            _lastShake = now;
            if (
                !onset
                || !(strength > 0f)
                || now - _lastRumble < MinGap
                || now - lastAlert < AlertQuiet
            )
                return false;
            _lastRumble = now;
            pulse = new HapticPulse(
                0f,
                Math.Clamp(Felt * strength, HapticVocabulary.Floor, HapticVocabulary.Ceiling),
                Math.Clamp(duration, 0.05f, HapticVocabulary.MaxBurst)
            );
            return true;
        }
    }

    /// <summary>
    /// Mixes the comfort requests of one frame and over time: the strongest vignette pulse wins until it runs
    /// out, fades go black at once (the jump already happened) and fade back in after the longest hold, detach
    /// lasts while renewed, and a rumble plays only at the onset of an episode of haptic asks. Call
    /// <see cref="Add"/> any time, then <see cref="Update"/> once per frame.
    /// </summary>
    public sealed class ComfortPulses
    {
        const int Slots = 8;

        /// <summary>Seconds without a haptic ask that end an episode: a per-frame stream is one rumble.</summary>
        public const float EpisodeQuiet = 1f;

        /// <summary>Fewest seconds between two rumbles, even across episodes.</summary>
        public const float MinGap = 1.5f;

        /// <summary>Felt amplitude of a full-strength event rumble (<see cref="HapticAmplitude"/> 1).</summary>
        public const float Felt = 0.5f;

        /// <summary>Seconds for the vignette to open after a pulse ends.</summary>
        public float VignetteRelease = 0.3f;

        /// <summary>Seconds to fade back in after the hold.</summary>
        public float FadeInSeconds = 0.3f;

        readonly float[] _strength = new float[Slots];
        readonly float[] _left = new float[Slots];
        float _fadeHold;
        bool _fadeRequested;
        float _detachLeft;
        float _hapticAmp,
            _hapticSec;
        bool _onset;
        float _sinceAsk = float.PositiveInfinity;
        float _sinceRumble = float.PositiveInfinity;

        public float Vignette { get; private set; }

        /// <summary>0 = clear, 1 = black.</summary>
        public float Fade { get; private set; }

        /// <summary>The fade went black this frame: draw it without easing.</summary>
        public bool SnapBlack { get; private set; }

        public bool Detached => _detachLeft > 0f;

        /// <summary>Rumble strength 0..1 to play this frame (0 = none; felt is <see cref="Felt"/> times it): the
        /// strongest asked for in the frame an episode started, when the last rumble is at least
        /// <see cref="MinGap"/> old. A harder hit later in the episode plays nothing.</summary>
        public float HapticAmplitude { get; private set; }
        public float HapticSeconds { get; private set; }

        public void Add(in ComfortResponse r)
        {
            if (r.Vignette > 0f && r.VignetteSeconds > 0f)
                AddVignette(r.Vignette, r.VignetteSeconds);
            if (r.Fade)
            {
                _fadeRequested = true;
                _fadeHold = Math.Max(_fadeHold, r.FadeHoldSeconds);
            }
            if (r.DetachSeconds > 0f)
                _detachLeft = Math.Max(_detachLeft, r.DetachSeconds);
            if (r.Haptic > 0f)
                AddHaptic(r.Haptic, r.HapticSeconds);
        }

        void AddHaptic(float amplitude, float seconds)
        {
            if (_sinceAsk >= EpisodeQuiet && _sinceRumble >= MinGap)
                _onset = true;
            _sinceAsk = 0f;
            if (!_onset)
                return;
            _hapticAmp = Math.Max(_hapticAmp, amplitude);
            _hapticSec = Math.Max(_hapticSec, seconds);
        }

        public void Update(float dt)
        {
            float peak = 0f;
            for (int i = 0; i < Slots; i++)
            {
                if (_left[i] <= 0f)
                    continue;
                if (_strength[i] > peak)
                    peak = _strength[i];
                _left[i] -= dt;
                if (_left[i] <= 0f)
                    _strength[i] = 0f;
            }
            if (peak >= Vignette)
                Vignette = peak;
            else
                Vignette = Math.Max(
                    peak,
                    Vignette - (VignetteRelease > 0f ? dt / VignetteRelease : 1f)
                );

            SnapBlack = false;
            if (_fadeRequested)
            {
                _fadeRequested = false;
                SnapBlack = Fade < 1f;
                Fade = 1f;
            }
            else if (_fadeHold > 0f)
            {
                _fadeHold = Math.Max(0f, _fadeHold - dt);
            }
            else if (Fade > 0f)
            {
                Fade = FadeInSeconds > 0f ? Math.Max(0f, Fade - dt / FadeInSeconds) : 0f;
            }

            if (_detachLeft > 0f)
                _detachLeft -= dt;

            _sinceAsk += dt;
            _sinceRumble += dt;
            HapticAmplitude = HapticSeconds = 0f;
            if (_onset)
            {
                HapticAmplitude = _hapticAmp;
                HapticSeconds = _hapticSec;
                _hapticAmp = _hapticSec = 0f;
                _onset = false;
                _sinceRumble = 0f;
            }
        }

        public void Reset()
        {
            Array.Clear(_strength, 0, Slots);
            Array.Clear(_left, 0, Slots);
            Vignette = Fade = 0f;
            _fadeHold = _detachLeft = 0f;
            _fadeRequested = SnapBlack = false;
            _hapticAmp = _hapticSec = 0f;
            _onset = false;
            _sinceAsk = _sinceRumble = float.PositiveInfinity;
            HapticAmplitude = HapticSeconds = 0f;
        }

        void AddVignette(float strength, float seconds)
        {
            // A pulse renewed every frame (a launch, a push zone) extends its own slot.
            for (int i = 0; i < Slots; i++)
            {
                if (_left[i] > 0f && Math.Abs(_strength[i] - strength) < 1e-4f)
                {
                    _left[i] = Math.Max(_left[i], seconds);
                    return;
                }
            }
            // Otherwise an empty slot, or the weakest; a full table drops the weakest pulse.
            int pick = 0;
            for (int i = 0; i < Slots; i++)
            {
                if (_left[i] <= 0f)
                {
                    pick = i;
                    break;
                }
                if (_strength[i] < _strength[pick])
                    pick = i;
            }
            if (_left[pick] > 0f && _strength[pick] > strength)
                return;
            _strength[pick] = strength;
            _left[pick] = seconds;
        }
    }
}

namespace PeakXR.Core
{
    /// <summary>
    /// Tracks one launch of the local body: active from the launch until it has landed and settled (or a cap),
    /// so its treatment lasts the whole flight. Also detects launches no hook reports: a sudden jump in
    /// upward speed (bounce pads, geysers built in prefabs) counts as a launch; a jump or a slow rise does not.
    /// </summary>
    public sealed class LaunchTracker
    {
        /// <summary>Shortest time a launch is shown, even if the body lands at once.</summary>
        public float MinSeconds = 0.4f;

        /// <summary>Longest flight before the treatment ends anyway.</summary>
        public float MaxSeconds = 8f;

        /// <summary>Seconds on the ground before the launch ends.</summary>
        public float SettleSeconds = 0.25f;

        /// <summary>Upward speed gain within one update (m/s) that counts as a launch; the body must also rise at
        /// least this fast, so a hard landing or a bounce (fall speed stopped in one step) is not one.</summary>
        public float DetectSpeed = 8f;

        float _elapsed;
        float _grounded;
        float _lastUp;
        bool _haveLast;

        public bool Active { get; private set; }

        public void Start()
        {
            Active = true;
            _elapsed = 0f;
            _grounded = 0f;
        }

        public void Cancel()
        {
            Active = false;
            _haveLast = false;
        }

        /// <summary>Returns <see cref="Active"/> after this frame.</summary>
        public bool Update(bool grounded, float upSpeed, float dt)
        {
            if (_haveLast && !Active && upSpeed >= DetectSpeed && upSpeed - _lastUp >= DetectSpeed)
                Start();
            _lastUp = upSpeed;
            _haveLast = true;
            if (!Active)
                return false;
            _elapsed += dt;
            _grounded = grounded ? _grounded + dt : 0f;
            if (_elapsed >= MaxSeconds || (_elapsed >= MinSeconds && _grounded >= SettleSeconds))
                Active = false;
            return Active;
        }
    }
}
