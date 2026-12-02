using System;
using System.Globalization;
using System.Text;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.XR;

namespace PeakXR.Interact;

/// <summary>Short controller vibrations through <see cref="InputDevices"/>. Does nothing when the device or runtime
/// has no impulse support, and never throws; returns whether an impulse went out (the cue capture reads it). The device and its impulse support are cached per hand (the stamina
/// beat pulses every frame) and looked up again once the handle goes invalid. <c>Interaction.Haptics</c> off mutes
/// every PeakXR vibration, refusals and UI ticks alike (decision D9); the cues' rings and sounds still play.
/// <para>Every pulse goes out through <see cref="Play"/>: a felt amplitude from <see cref="HapticVocabulary"/>, kept
/// inside its floor and ceiling (<see cref="HapticVocabulary.Bound"/>) and multiplied by the one slider,
/// <c>Interaction.HapticStrength</c> (<see cref="HapticScale.Felt"/>). Each hand is one channel
/// (<see cref="HapticChannel"/>): a pulse of lower <see cref="HapticPriority"/> than the one still playing is dropped,
/// and ambient feel ducks under cues, so a wind gust never cuts a refusal's triple tick. Within one frame only the
/// top pulse per hand reaches the runtime (<see cref="HapticFrame"/>, sent in <see cref="Flush"/>).</para></summary>
internal static class Haptics
{
    private static InputDevice leftDevice;
    private static InputDevice rightDevice;
    private static bool leftImpulse;
    private static bool rightImpulse;
    private static bool loggedFalse;
    private static readonly HapticChannel[] Channels = new HapticChannel[2];
    private static readonly float[] SentAt = NewTimes();
    private static readonly HapticFrame[] Slots = new HapticFrame[2];
    private static bool flushHooked;

    /// <summary>Pulses dropped by priority on that hand, or merged into another pulse in the same frame
    /// (self-test).</summary>
    public static int Dropped { get; private set; }

    private static float[] NewTimes()
    {
        var t = new float[2 * ((int)HapticPriority.Alert + 1)];
        for (int i = 0; i < t.Length; i++)
            t[i] = float.NegativeInfinity;
        return t;
    }

    /// <summary>The player turned controller vibration off (<c>Interaction.Haptics</c>).</summary>
    public static bool Muted => !InteractConfig.Instance.Haptics;

    /// <summary>
    /// Sends <paramref name="felt"/> (a <see cref="HapticVocabulary"/> pulse, felt at the default slider; its
    /// <c>At</c> is ignored) to that hand at <paramref name="priority"/>, after <see cref="HapticVocabulary.Bound"/>.
    /// <paramref name="duckTail"/> false for a tick that repeats faster than <see cref="HapticChannel.DuckTail"/> (a
    /// RAMP), so background feel resumes between ticks.
    /// </summary>
    public static bool Play(
        bool left,
        HapticPulse felt,
        HapticPriority priority = HapticPriority.Cue,
        bool duckTail = true
    )
    {
        var p = HapticVocabulary.Bound(felt, priority);
        return Send(left, p.Amplitude, p.Seconds, priority, duckTail);
    }

    /// <summary>A pattern taken with <see cref="Hold"/> (a refusal triple, a SLIP, an ALARM pair) still runs on that
    /// hand: a repeating pulse of the same priority (an ALARM train) yields instead of cutting it.</summary>
    public static bool Held(bool left) => Channels[left ? 0 : 1].Held(Time.unscaledTime);

    /// <summary><c>Interaction.HapticDetail</c> is Full: the cues folded into it (wind gusts, near wall,
    /// climb catch and vine, grasp and pal-jump thumps, launcher recoil) play.</summary>
    public static bool Detailed => InteractConfig.Instance.HapticDetail == HapticDetail.Full;

    /// <summary>Holds that hand for a pattern's whole length (the refusal triple), gaps included, so nothing lower
    /// slips in between its pulses.</summary>
    public static void Hold(bool left, HapticPriority priority, float seconds) =>
        Channels[left ? 0 : 1].Hold(priority, Time.unscaledTime, seconds);

    /// <summary>When a pulse of <paramref name="priority"/> last went out on that hand (unscaled time).</summary>
    public static float LastSent(bool left, HapticPriority priority) =>
        SentAt[(left ? 0 : 1) * ((int)HapticPriority.Alert + 1) + (int)priority];

    private static bool Send(
        bool left,
        float amplitude,
        float seconds,
        HapticPriority priority,
        bool duckTail
    )
    {
        var cfg = InteractConfig.Instance;
        if (!cfg.Haptics || amplitude <= 0f || !HapticScale.Plays(cfg.HapticDetail, priority))
            return false;
        try
        {
            ref var device = ref left ? ref leftDevice : ref rightDevice;
            ref bool impulse = ref left ? ref leftImpulse : ref rightImpulse;
            // On OpenVR the pulses go through SteamVR Input's haptic action: an app with an action manifest has no
            // legacy pulses (#226).
            bool openVR = VRSession.Running == VRRuntime.OpenVR && PeakXR.XR.OpenVRInput.Loaded;
            if (!openVR && !device.isValid)
            {
                device = InputDevices.GetDeviceAtXRNode(left ? XRNode.LeftHand : XRNode.RightHand);
                impulse =
                    device.isValid
                    && device.TryGetHapticCapabilities(out var caps)
                    && caps.supportsImpulse;
            }
            if (!openVR && !impulse)
                return false;
            float now = Time.unscaledTime;
            bool allowed = Channels[left ? 0 : 1].Allow(priority, now, seconds, duckTail);
            if (PulseTrace.On)
                PulseTrace.Add(now, left, amplitude, seconds, priority, allowed);
            if (!allowed)
            {
                Dropped++;
                return false;
            }
            SentAt[(left ? 0 : 1) * ((int)HapticPriority.Alert + 1) + (int)priority] = now;
            float a = HapticScale.Felt(amplitude, cfg.HapticStrength);
            // shortcut: a pulse superseded within its frame was already reported as delivered to cue capture;
            // upgrade if a self-test counts runtime pulses per cue.
            if (Slots[left ? 0 : 1].Offer(priority, a, seconds, Time.frameCount))
                Dropped++;
            if (!flushHooked)
            {
                flushHooked = true;
                LatePose.Posed += Flush;
            }
            return true;
        }
        catch (Exception)
        {
            // Haptics are a nicety; some runtimes throw from the legacy XR input path.
            return false;
        }
    }

    /// <summary>Sends each hand's pulse for this frame, once per rendered frame, to the device Send looked up.</summary>
    private static void Flush()
    {
        int frame = Time.frameCount;
        for (int i = 0; i < Slots.Length; i++)
        {
            if (!Slots[i].Take(frame, out float a, out float seconds))
                continue;
            bool left = i == 0;
            try
            {
                bool openVR = VRSession.Running == VRRuntime.OpenVR && PeakXR.XR.OpenVRInput.Loaded;
                // Under Unity OpenXR SendHapticImpulse returns false even when the runtime plays the impulse (VR run 30:
                // the runtime's own haptic events had the pulses), so a valid impulse-capable device that took the call counts
                // as delivered. The quirk is logged once.
                if (openVR)
                    PeakXR.XR.OpenVRInput.Pulse(left, a, seconds);
                else if (
                    !(left ? leftDevice : rightDevice).SendHapticImpulse(0, a, seconds)
                    && !loggedFalse
                )
                {
                    loggedFalse = true;
                    Plugin.Log.LogInfo(
                        "[interact] SendHapticImpulse returned false on an impulse-capable device; counted as sent"
                    );
                }
            }
#pragma warning disable S2486, S108, RCS1075 // haptics are a nicety; some runtimes throw from the legacy XR input path
            catch (Exception) { }
#pragma warning restore S2486, S108, RCS1075
        }
    }
}

/// <summary>Self-test only: the last pulses sent and the method that asked for each, so a pulse nobody expected
/// (a step-start tick) names its source in the log. Dropped pulses are kept too. Off in play; allocates only while
/// on.</summary>
internal static class PulseTrace
{
    private struct Entry
    {
        public float At;
        public bool Left;
        public float Amplitude;
        public float Seconds;
        public HapticPriority Priority;
        public bool Sent;
        public string From;
    }

    private static readonly Entry[] Ring = new Entry[64];
    private static int count;

    /// <summary>The self-test run turns it on while it runs in VR.</summary>
    internal static bool On { get; set; }

    internal static void Add(
        float at,
        bool left,
        float amplitude,
        float seconds,
        HapticPriority priority,
        bool sent
    )
    {
        Ring[count++ % Ring.Length] = new Entry
        {
            At = at,
            Left = left,
            Amplitude = amplitude,
            Seconds = seconds,
            Priority = priority,
            Sent = sent,
            From = Callers(),
        };
    }

    /// <summary>The number of pulses recorded so far; a step takes it at its start and passes it to
    /// <see cref="Since"/>.</summary>
    internal static int Mark => count;

    /// <summary>Up to <paramref name="max"/> pulses recorded after <paramref name="mark"/>, oldest first, as
    /// <c>+0.12 s L 0.20x0.03 Cue sent Affordance.Contact &lt; PhysicalInteraction.UpdateHover</c>, timed from
    /// <paramref name="from"/>; empty when none. Starts with <c>(first N lost)</c> when the ring has overwritten the
    /// first pulses after the mark.</summary>
    internal static string Since(int mark, float from, int max = 8)
    {
        var sb = new StringBuilder();
        int first = Math.Max(mark, count - Ring.Length);
        if (first > mark)
            sb.Append(
                string.Format(CultureInfo.InvariantCulture, "(first {0} lost) ", first - mark)
            );
        int shown = 0;
        for (int i = first; i < count && shown < max; i++)
        {
            var e = Ring[i % Ring.Length];
            if (shown++ > 0)
                sb.Append("; ");
            sb.Append(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "+{0:0.00} s {1} {2:0.00}x{3:0.00} {4} {5} {6}",
                    e.At - from,
                    e.Left ? 'L' : 'R',
                    e.Amplitude,
                    e.Seconds,
                    e.Priority,
                    e.Sent ? "sent" : "dropped",
                    e.From
                )
            );
        }
        return sb.ToString();
    }

    /// <summary>The first three callers outside the haptics facades, as <c>Type.Method</c> joined with " &lt; ".</summary>
    private static string Callers()
    {
        var frames = new System.Diagnostics.StackTrace(2, false).GetFrames();
        var sb = new StringBuilder();
        int names = 0;
        for (int i = 0; frames != null && i < frames.Length && names < 3; i++)
        {
            var m = frames[i].GetMethod();
            var type = m?.DeclaringType;
            if (type == null)
                continue;
            string method = m.Name;
            // A coroutine or lambda runs in a compiler-made type such as <Run>d__5: name the method that wrote it.
            if (type.Name.StartsWith('<') && type.DeclaringType != null)
            {
                int close = type.Name.IndexOf('>', StringComparison.Ordinal);
                method = close > 1 ? type.Name.Substring(1, close - 1) : m.Name;
                type = type.DeclaringType;
            }
            if (type == typeof(Haptics) || type.Name is "UIHaptics" or "StatusHaptics")
                continue;
            if (names++ > 0)
                sb.Append(" < ");
            sb.Append(type.Name).Append('.').Append(method);
        }
        return sb.ToString();
    }
}
