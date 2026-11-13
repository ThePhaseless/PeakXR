using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact;

/// <summary>What the environment rumble is feeling. Each has its own texture so the hands can tell them apart.</summary>
internal enum EnvSource
{
    /// <summary>A hand at or in a lit campfire's flames.</summary>
    Fire,

    /// <summary>Wind, a tornado's pull: the force the game pushes the body with.</summary>
    Wind,
}

/// <summary>
/// The environment as one unbroken rumble per hand. Features feed each source's level every frame
/// (<see cref="Feed"/>: 0 to 1, felt strength at the default slider); here each level eases toward what was fed
/// (a source not fed for <see cref="Hold"/> eases to 0), gets its source's noise texture, and all are mixed with
/// <see cref="EnvironmentFeel.Mix"/> so the sum never passes full. The mix (felt units, capped at
/// <see cref="HapticVocabulary.Ceiling"/>) goes out every <see cref="SteadyRumble.Refresh"/>, or sooner when it moves
/// by more than <see cref="Resend"/>, as an impulse that outlasts the refresh (<see cref="SteadyRumble.Seconds"/>),
/// so there are no gaps, at <see cref="HapticPriority.Environment"/>: any other pulse (a cue, a heartbeat) takes the
/// hand and the rumble carries on after it. <c>Interaction.HapticStrength</c> scales it like every pulse.
/// </summary>
internal sealed class EnvironmentRumble : MonoBehaviour
{
    private const int Sources = 2;

    /// <summary>Seconds a fed level holds; wind is fed from FixedUpdate, which can skip render frames.</summary>
    private const float Hold = 0.15f;

    /// <summary>Time constant (s) of each level's easing: onsets and fades are smooth, never a step.</summary>
    private const float EaseSeconds = 0.2f;

    /// <summary>Below this felt strength nothing is sent (the last impulse runs out unfelt).</summary>
    private const float MinFelt = 0.005f;

    /// <summary>A level change (felt) that is sent at once instead of at the next refresh.</summary>
    private const float Resend = 0.02f;

    // Texture per source (index = EnvSource): noise rate (Hz) and how deep it dips. Fire crackles, wind gusts.
    private static readonly float[] Frequency = { 6f, 0.7f };
    private static readonly float[] Depth = { 0.35f, 0.45f };

    private static readonly float[] Target = new float[Sources * 2];
    private static readonly float[] FedAt = NewFedAt();
    private static readonly int[] FedFrame = new int[Sources * 2];
    private static readonly float[] Levels = new float[Sources * 2];
    private static readonly float[] SentAt = { float.NegativeInfinity, float.NegativeInfinity };
    private static readonly float[] SentLevel = new float[2];

    private static EnvironmentRumble instance;

    private static float[] NewFedAt()
    {
        var t = new float[Sources * 2];
        for (int i = 0; i < t.Length; i++)
            t[i] = float.NegativeInfinity;
        return t;
    }

    /// <summary>This frame's level (0 to 1) of <paramref name="source"/> on one hand; the strongest feed of a frame
    /// wins.</summary>
    public static void Feed(EnvSource source, bool left, float level)
    {
        if (!VRSession.Active)
            return;
        if (instance == null)
        {
            var host = new GameObject("PeakXR.EnvironmentRumble")
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            DontDestroyOnLoad(host);
            instance = host.AddComponent<EnvironmentRumble>();
        }
        int i = Index(source, left);
        float v = Mathf.Clamp01(level);
        if (FedFrame[i] == Time.frameCount)
            v = Mathf.Max(v, Target[i]);
        FedFrame[i] = Time.frameCount;
        Target[i] = v;
        FedAt[i] = Time.unscaledTime;
    }

    /// <summary>The eased level of one source on one hand (self-test).</summary>
    public static float Level(EnvSource source, bool left) => Levels[Index(source, left)];

    private static int Index(EnvSource source, bool left) => (int)source * 2 + (left ? 0 : 1);

    private void LateUpdate()
    {
        float now = Time.unscaledTime;
        float dt = Time.unscaledDeltaTime;
        bool active = VRSession.Active;
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            float mix = 0f;
            for (int s = 0; s < Sources; s++)
            {
                int i = s * 2 + h;
                float target = active && now - FedAt[i] <= Hold ? Target[i] : 0f;
                Levels[i] = EnvironmentFeel.Ease(Levels[i], target, dt, EaseSeconds);
                mix = EnvironmentFeel.Mix(
                    mix,
                    EnvironmentFeel.Textured(
                        Levels[i],
                        now,
                        Frequency[s],
                        Depth[s],
                        (uint)(i * 7919 + 13)
                    )
                );
            }
            // The impulse outlasts the refresh, so re-sending every frame only loads the transport. A send a higher
            // pulse turned away is retried next frame, so the rumble resumes right after it.
            if (
                mix > MinFelt
                && (
                    now - SentAt[h] >= SteadyRumble.Refresh
                    || Mathf.Abs(mix - SentLevel[h]) > Resend
                )
                && Haptics.Play(
                    left,
                    new HapticPulse(0f, mix, SteadyRumble.Seconds),
                    HapticPriority.Environment
                )
            )
            {
                SentAt[h] = now;
                SentLevel[h] = mix;
            }
        }
    }
}
