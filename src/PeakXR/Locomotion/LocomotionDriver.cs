using PeakXR.Avatar;
using PeakXR.Comfort;
using PeakXR.Core;
using PeakXR.Look;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Locomotion;

/// <summary>
/// Per-frame comfort work that must run even when the game skips input sampling: the vignette, the seated flag on
/// the rig and the room-scale watchdog. Lives on its own DontDestroyOnLoad object. The vignette reads one speed for
/// every view, the view's artificial step (<see cref="Rig.RigDriver.ArtificialViewStep"/>): what the eyes see move that
/// the head did not, so stance walks and pivots read 0, and a stick walk, an outside force and a detached view (dead,
/// passed out, carried) read their speed.
/// </summary>
internal sealed class LocomotionDriver : MonoBehaviour
{
    private readonly ComfortVignette vignette = new();
    private readonly VignetteMesh mesh = new();
    private float lastDt;

    /// <summary>The vignette's closing this frame, 0..1 (self-test).</summary>
    internal static float Intensity { get; private set; }

    /// <summary>The artificial view speed it read this frame, m/s (self-test).</summary>
    internal static float ViewSpeed { get; private set; }

    /// <summary>Self-test vr.247 forces the vignette's closing, 0..1; null leaves motion in charge.</summary>
    internal static float? TestIntensity { get; set; }

    private void Update()
    {
        LocomotionInput.Watchdog();
        var rig = VRRig.Instance;
        if (rig != null)
        {
            rig.SeatedMode = ComfortConfig.Seated;
            rig.SeatedReachGain = ComfortConfig.SeatedReachGain;
        }

        var c = Character.localCharacter;
        if (VRSession.Active)
        {
            BodyFeedback.Tick(c);
            EnvironmentCues.Tick(c);
        }
        bool on =
            VRSession.Active
            && ComfortConfig.Vignette
            && rig != null
            && rig.Origin != null
            && c != null;
        vignette.Enabled = on;
        vignette.Strength = ComfortConfig.VignetteStrength;
        vignette.LinearMin = ComfortConfig.VignetteStartSpeed;
        vignette.LinearMax = Mathf.Max(ComfortConfig.VignetteFullSpeed, vignette.LinearMin + 0.1f);
        // A solo pause stops scaled time (PauseMenuHandler.cs:23): nothing moves, so the ring opens on real time.
        bool stopped = !(Time.deltaTime > 0f);
        // The ring answers motion as the eyes see it, per real second, at any timeScale (Speedy Mode, GameUtils.cs:84).
        float dt = Time.unscaledDeltaTime;
        // The step is last frame's (RigDriver places the view in LateUpdate), so it divides by last frame's time.
        float speed =
            !on || stopped
                ? 0f
                : ViewMotionLimit.ArtificialSpeed(Rig.RigDriver.ArtificialViewStep.N(), lastDt);
        lastDt = dt;
        ViewSpeed = speed;
        float intensity = vignette.Update(speed, stopped ? 0f : LookPatches.SmoothTurnRate, dt);
        // comfort.events pulses (knockbacks, wind, launches) close the same ring, whatever the speed.
        if (VRSession.Active && rig != null)
            intensity = Mathf.Max(intensity, ComfortEventsRuntime.VignetteBoost);
        if (TestIntensity is float forced)
            intensity = forced;
        Intensity = intensity;
        mesh.Show(rig != null ? rig.Head : null, intensity);
    }

    private void OnDestroy() => mesh.Destroy();
}
