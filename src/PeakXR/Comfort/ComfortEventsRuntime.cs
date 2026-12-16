using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Look;
using PeakXR.Render;
using PeakXR.Rig;
using PeakXR.UI.Common;
using PeakXR.UI.RunFlow;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PeakXR.Comfort;

/// <summary>
/// Turns reported comfort events into the existing comfort systems once per frame: vignette pulses into the
/// locomotion vignette, fades into <see cref="VRFade"/>, rumble through Interact <see cref="Haptics"/>, and the
/// horizon-locked chase view through rig.camera's takeover. Also polls what no single hook reports: scripted looks
/// (player.look's override weight), teleports (a body jump with no run transition) and launches (a sudden rise).
/// Order 550: before rig.camera (600) reads <see cref="RigDriver.EventDetach"/>.
/// </summary>
[DefaultExecutionOrder(550)]
internal sealed class ComfortEventsRuntime : MonoBehaviour
{
    /// <summary>A body jump this far in one frame, with no run transition, is a teleport.</summary>
    private const float TeleportDistance = 4f;

    /// <summary>Seconds the scene-cut fade may hold before it gives up (a leave that never completes).</summary>
    private const float SceneCutTimeout = 5f;

    /// <summary>Seconds a side push keeps its lateral bias on the rumble.</summary>
    private const float SideSeconds = 0.4f;

    private static ComfortEventsRuntime instance;

    /// <summary>The runtime exists (self-test). Its object is HideAndDontSave, which FindAnyObjectByType cannot see.</summary>
    internal static bool Running => instance != null;

    private Vector3 sideFrom;
    private float sideUntil = -1f;
    private float offHandUntil = -1f;

    private Vector3 pressureFrom;
    private float pressureAmplitude;
    private int pressureFrame = -10;

    /// <summary>The wind rumble's level per hand at its last feed, and when (self-test).</summary>
    internal static float PressureLeft { get; private set; }

    internal static float PressureRight { get; private set; }

    internal static float PressureAt { get; private set; } = -1f;

    /// <summary>Felt amplitudes of the last comfort rumble per hand (self-test: a hit from the right is stronger on
    /// the right). Set only when a rumble really goes out.</summary>
    internal static float LastLeftAmplitude { get; private set; }

    internal static float LastRightAmplitude { get; private set; }

    /// <summary>When the last comfort rumble went out (unscaled time).</summary>
    internal static float LastAt { get; private set; } = -1f;

    /// <summary>When an event last asked <see cref="ComfortPulses"/> for a rumble, played or not (unscaled time):
    /// its episode ends <see cref="ComfortPulses.EpisodeQuiet"/> after this (self-test waits for real quiet).</summary>
    internal static float LastHapticAskAt { get; private set; } = -10f;

    /// <summary>Camera shakes ignored because a per-frame juice method raised them (self-test: the eating buzz).</summary>
    internal static int ShakesIgnored { get; private set; }

    /// <summary>Shake onset rumbles played (self-test).</summary>
    internal static int ShakeRumbles { get; private set; }

    /// <summary>Launches reported through <see cref="RaiseLaunch"/> (self-test; not the speed detection in Poll).</summary>
    internal static int LaunchesReported { get; private set; }

    private readonly ShakeRumbleGate shakeGate = new();
    private readonly WindGate windGate = new();

    /// <summary>Extra vignette closing (0..1) the locomotion vignette shows on top of its own.</summary>
    internal static float VignetteBoost { get; private set; }

    private readonly ComfortPulses pulses = new();
    private readonly LaunchTracker launch = new();
    private readonly object fadeOwner = new FadeOwner("comfort.events pulse");
    private readonly object cutOwner = new FadeOwner("comfort.events scene cut");

    private ComfortResponse launchHold;
    private Character tracked;
    private Vector3 lastCenter;
    private bool scriptedLook;
    private float cutUntil = -1f;

    /// <summary>Radius of the blind haze around the eyes: hands, held items and the wrist display nearer than
    /// this stay clear (they write depth first), like the game's own depth fog.</summary>
    private const float HazeRadius = 0.6f;

    /// <summary>Haze opacity change per second: 0 to the full cap in about 0.4 s.</summary>
    private const float HazeRate = 1f;

    private GameObject haze;
    private Material hazeMaterial;
    private MeshRenderer hazeRenderer;

    /// <summary>Opacity of the blind haze drawn this frame (self-test: never above ComfortPolicy.MaxWashAlpha).</summary>
    internal static float HazeAlpha { get; private set; }

    internal static void Create()
    {
        var go = new GameObject("PeakXR.ComfortEvents") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ComfortEventsRuntime>();
    }

    /// <summary>Reports one event of the local player. Safe to call from any patch, any time.</summary>
    internal static void Raise(ComfortEvent e, float magnitude)
    {
        if (instance == null || !VRSession.Active)
            return;
        var r = Resolve(e, magnitude);
        if (r.Any)
            instance.Add(r);
    }

    private void Add(in ComfortResponse r)
    {
        if (r.Haptic > 0f)
            LastHapticAskAt = Time.unscaledTime;
        pulses.Add(r);
    }

    /// <summary>As <see cref="Raise"/>, felt more on the hand facing <paramref name="towardSource"/> (world): the
    /// side a hit, a pull or the wind came from.</summary>
    internal static void RaiseFrom(ComfortEvent e, float magnitude, Vector3 towardSource)
    {
        if (instance == null || !VRSession.Active)
            return;
        instance.sideFrom = towardSource;
        instance.sideUntil = Time.unscaledTime + SideSeconds;
        Raise(e, magnitude);
    }

    /// <summary>As <see cref="Raise"/>, rumbled on the off hand only: an event that is no impact (the beach
    /// wake-up) is a world rumble, which the haptics vocabulary sends to the off hand.</summary>
    internal static void RaiseOffHand(ComfortEvent e, float magnitude)
    {
        if (instance == null || !VRSession.Active)
            return;
        instance.offHandUntil = Time.unscaledTime + SideSeconds;
        Raise(e, magnitude);
    }

    /// <summary>
    /// A steady push this frame (wind, a tornado's pull) from <paramref name="towardSource"/> (world), at
    /// <paramref name="amplitude"/> (felt, <see cref="BodyCues.PullAmplitude"/>): a continuous wind rumble
    /// (<see cref="EnvironmentRumble"/>) on the hand facing it only, following the push while it is above a zone's
    /// nominal (<see cref="WindGate"/>). The strongest push of the frame wins. Off with
    /// <c>ComfortEvents.WindPressure</c> or <c>Interaction.HapticDetail</c> below Full.
    /// </summary>
    internal static void Pressure(Vector3 towardSource, float amplitude)
    {
        if (
            instance == null
            || !VRSession.Active
            || !ComfortEventsConfig.Pressure
            || !Haptics.Detailed
        )
            return;
        var i = instance;
        if (i.pressureFrame == Time.frameCount && amplitude <= i.pressureAmplitude)
            return;
        i.pressureFrame = Time.frameCount;
        i.pressureAmplitude = amplitude;
        i.pressureFrom = towardSource;
    }

    private void TickPressure()
    {
        // FixedUpdate may skip a render frame: a push from the last two frames still counts. Only past that hold
        // does the gate see 0, so it closes when the wind really stops.
        bool held = Time.frameCount - pressureFrame <= 2 && pressureAmplitude > 0f;
        if (
            !windGate.Update(held ? pressureAmplitude / BodyCues.PressureMax : 0f)
            || !ComfortEventsConfig.Haptics
            || !Haptics.Detailed
        )
            return;
        float now = Time.unscaledTime;
        float left = 1f,
            right = 1f;
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        if (head != null)
        {
            var r = head.right;
            BodyCues.SideGains(
                new System.Numerics.Vector2(pressureFrom.x, pressureFrom.z),
                System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(r.x, r.z)),
                out left,
                out right,
                farSide: 0f
            );
        }
        float a = pressureAmplitude * ComfortEventsConfig.Intensity;
        PressureLeft = a * left;
        PressureRight = a * right;
        PressureAt = now;
        EnvironmentRumble.Feed(EnvSource.Wind, true, PressureLeft);
        EnvironmentRumble.Feed(EnvSource.Wind, false, PressureRight);
    }

    /// <summary>
    /// A camera shake. It never joins the shared event rumble: <see cref="ShakeRumbleGate"/> plays one RUMBLE burst on
    /// the off hand at the onset of a big shake episode, held off by an Alert pulse on either hand (the climb
    /// stamina alarm under the out-of-stamina shake, CharacterClimbing.cs:133-136; a refusal). Shakes raised inside a
    /// per-frame juice method (<see cref="ComfortEventsPatches.PerFrameShake"/>) are ignored outright, and one that
    /// ui.runflow rumbles itself plays no comfort rumble.
    /// </summary>
    internal static void RaiseShake(float amount, float duration)
    {
        if (instance == null || !VRSession.Active)
            return;
        bool owned = RunFlowFeature.TakeShake();
        if (ComfortEventsPatches.PerFrameShake.Inside)
        {
            ShakesIgnored++;
            return;
        }
        if (amount <= 0.01f)
            return;
        var r = Resolve(ComfortEvent.Shake, amount / 10f);
        float strength = r.Haptic;
        r.Haptic = 0f;
        if (r.Any)
            instance.Add(r);
        if (owned)
            return;
        float lastAlert = Mathf.Max(
            Haptics.LastSent(true, HapticPriority.Alert),
            Haptics.LastSent(false, HapticPriority.Alert)
        );
        if (
            instance.shakeGate.TryRumble(
                Time.unscaledTime,
                amount,
                strength,
                duration,
                lastAlert,
                out var pulse
            )
        )
        {
            ShakeRumbles++;
            Haptics.Play(VRInput.OffHandLeft, pulse);
        }
    }

    /// <summary>The local body was launched: its treatment lasts until it lands.</summary>
    internal static void RaiseLaunch(float magnitude)
    {
        if (instance == null || !VRSession.Active)
            return;
        LaunchesReported++;
        instance.StartLaunch(magnitude);
    }

    /// <summary>MF-19: black before a direct scene load to Title. Cleared when the next scene loads.</summary>
    internal static void FadeForSceneCut(bool snap)
    {
        if (instance == null)
            return;
        VRFade.Set(instance.cutOwner, 1f);
        if (snap)
            FadeView.Snap(1f);
        instance.cutUntil = Time.unscaledTime + SceneCutTimeout;
    }

    private static ComfortResponse Resolve(ComfortEvent e, float magnitude) =>
        ComfortPolicy.Resolve(
            e,
            ComfortEventsConfig.Treatment(e),
            magnitude,
            ComfortEventsConfig.Intensity,
            ComfortEventsConfig.Haptics
        );

    private void StartLaunch(float magnitude)
    {
        var r = Resolve(ComfortEvent.Launch, magnitude);
        Add(r);
        // While airborne only the lasting parts renew: no repeated fades or rumble.
        launchHold = new ComfortResponse
        {
            Vignette = r.Vignette,
            VignetteSeconds = r.Vignette > 0f ? 0.2f : 0f,
            DetachSeconds = r.DetachSeconds > 0f ? 0.2f : 0f,
        };
        launch.Start();
    }

    private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        ClearOutputs();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        VRFade.Clear(cutOwner);
        cutUntil = -1f;
        pulses.Reset();
        launch.Cancel();
        tracked = null;
    }

    private void LateUpdate()
    {
        if (!VRSession.Active)
        {
            ClearOutputs();
            return;
        }
        float dt = Time.unscaledDeltaTime;
        var mode = ComfortEventsConfig.Cutscene;
        RigDriver.FollowCutscene = mode == CutsceneView.FollowCamera;
        RunFlowFeature.CutsceneViewHandled =
            mode != CutsceneView.Screen && !RunFlowRuntime.CreditsWaiting;
        if (cutUntil > 0f && Time.unscaledTime > cutUntil)
        {
            VRFade.Clear(cutOwner);
            cutUntil = -1f;
        }

        var c = Character.localCharacter;
        Poll(c, dt);

        pulses.Update(dt);
        TickPressure();
        VignetteBoost = pulses.Vignette;
        if (pulses.SnapBlack)
            FadeView.Snap(1f);
        if (pulses.Fade > 0f)
            VRFade.Set(fadeOwner, pulses.Fade);
        else
            VRFade.Clear(fadeOwner);
        RigDriver.EventDetach = pulses.Detached;
        // The game's quad draws the capped wash itself on its path; a haze already showing eases out.
        ShowHaze(
            ComfortEventsPatches.BlindWash.GameQuad
                ? 0f
                : ComfortPolicy.BlindHaze(ComfortEventsPatches.BlindWash.Strength)
        );
        // ComfortPulses lets one rumble out at the onset of an episode of events.
        if (pulses.HapticAmplitude > 0f)
        {
            float seconds = pulses.HapticSeconds;
            float left = 1f,
                right = 1f;
            var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
            if (Time.unscaledTime < offHandUntil)
            {
                left = VRInput.OffHandLeft ? 1f : 0f;
                right = 1f - left;
            }
            else if (Time.unscaledTime < sideUntil && head != null)
            {
                var r = head.right;
                BodyCues.SideGains(
                    new System.Numerics.Vector2(sideFrom.x, sideFrom.z),
                    System.Numerics.Vector2.Normalize(new System.Numerics.Vector2(r.x, r.z)),
                    out left,
                    out right
                );
            }
            float felt = ComfortPulses.Felt * pulses.HapticAmplitude;
            var leftPulse = HapticVocabulary.Rumble(felt * left, seconds);
            var rightPulse = HapticVocabulary.Rumble(felt * right, seconds);
            // Rumble clamps up to its Floor, so a 0 gain (the off-hand route) must skip the send, not rely on a 0
            // amplitude. SideGains never returns 0, so side-weighted and both-hands rumbles send as before.
            LastLeftAmplitude = left > 0f ? leftPulse.Amplitude : 0f;
            LastRightAmplitude = right > 0f ? rightPulse.Amplitude : 0f;
            LastAt = Time.unscaledTime;
            if (left > 0f)
                Haptics.Play(true, leftPulse);
            if (right > 0f)
                Haptics.Play(false, rightPulse);
        }
    }

    private void Poll(Character c, float dt)
    {
        if (c == null)
        {
            tracked = null;
            launch.Cancel();
            scriptedLook = false;
            return;
        }
        var d = c.data;
        var center = c.Center;
        if (c != tracked)
        {
            tracked = c;
            lastCenter = center;
            launch.Cancel();
        }

        var hip = c.refs.hip != null ? c.refs.hip.Rig : null;
        var v = hip != null ? hip.linearVelocity : Vector3.zero;

        // Teleports without a run transition (ui.runflow fades Character.WarpPlayer itself): reconnect spawns,
        // scripted returns. The jump already happened, so the fade starts black. A long frame of a fast fall or
        // flight also moves the body far: allow twice what its speed covers.
        float jump = Mathf.Max(TeleportDistance, v.magnitude * dt * 2f);
        if ((center - lastCenter).sqrMagnitude > jump * jump && !c.warping)
        {
            // LAB ONLY (#404 F4): remove with RestartCentreProbe.
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[lab] teleport raise: centre {center:F2} last {lastCenter:F2} jump {jump:0.00} frame {Time.frameCount}"
                )
            );
            Raise(ComfortEvent.Teleport, 1f);
        }
        lastCenter = center;

        // A scripted look (frog tongue, rescue hook, scoutmaster, grabs) took the body's heading.
        bool look = LookPatches.ScriptedLookWeight > 0.5f;
        if (look && !scriptedLook)
        {
            // The pull side: the scripted heading relative to the headset's (LookPatches.ScriptedPullYaw).
            var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
            float pull = LookPatches.ScriptedPullYaw;
            if (head != null && Mathf.Abs(pull) > 5f)
                RaiseFrom(ComfortEvent.ForcedLook, 1f, head.right * Mathf.Sign(pull));
            else
                Raise(ComfortEvent.ForcedLook, 1f);
        }
        scriptedLook = look;

        // A launched body often tumbles too (cannon, mushroom); the chase view stays through it. Climbing ends
        // a flight; spectating hands the view to rig.camera. A warp halts the body's velocity (HaltBodyVelocity,
        // A/Character.cs:1958-2010, warping set :1918-2013), which must not read as a launch. The own rescue-hook
        // pull's lift (RescueHook.cs:174-194) is an aimed move, not a launch: the chase view kept the hands off the
        // wall it pulls to until the body landed (the body-speed vignette still rings it).
        bool over =
            d.dead
            || d.fullyPassedOut
            || d.isClimbing
            || d.isRopeClimbing
            || d.isVineClimbing
            || c.warping
            || Interact.Aim.OwnGrapple.Covers(c);
        // A tumbling body rarely reports grounded: lying still counts as landed.
        bool landed = d.isGrounded || (d.fallSeconds > 0f && v.sqrMagnitude < 1.5f * 1.5f);
        if (over)
            launch.Cancel();
        bool wasActive = launch.Active;
        bool active = !over && launch.Update(landed, v.y, dt);
        if (active && !wasActive)
            StartLaunch(0.6f); // detected by speed, not reported by a hook
        else if (active)
            pulses.Add(launchHold);
    }

    /// <summary>The BLIND white-out as a capped white haze around the head (see ComfortEventsPatches.BlindWash).</summary>
    private void ShowHaze(float target)
    {
        // Eased, so a wash that starts at full strength fades in instead of flashing white in one frame.
        float alpha = Mathf.MoveTowards(HazeAlpha, target, Time.unscaledDeltaTime * HazeRate);
        HazeAlpha = alpha;
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        if (alpha <= 0.002f || head == null)
        {
            if (hazeRenderer != null && hazeRenderer.enabled)
                hazeRenderer.enabled = false;
            HazeAlpha = head == null ? 0f : alpha;
            return;
        }
        if (haze == null)
        {
            if (hazeMaterial == null)
                hazeMaterial = UIMaterials.Create(Color.clear, drawOnTop: false, renderQueue: 3100);
            haze = UIMaterials.MeshObject(
                "PeakXR_BlindHaze",
                UIMaterials.SphereMesh(),
                hazeMaterial,
                head
            );
            haze.transform.localScale = Vector3.one * (HazeRadius * 2f);
            hazeRenderer = haze.GetComponent<MeshRenderer>();
            // Eye only, but the binocular lens raised inside it stays blind too, as the game's wash on the zoom was.
            EyeOnly.Add(haze, lens: true);
        }
        else if (haze.transform.parent != head)
            haze.transform.SetParent(head, false);
        hazeMaterial.color = new Color(1f, 1f, 1f, alpha);
        if (!hazeRenderer.enabled)
            hazeRenderer.enabled = true;
    }

    private void ClearOutputs()
    {
        HazeAlpha = 0f;
        if (haze != null)
            Destroy(haze);
        if (hazeMaterial != null)
            Destroy(hazeMaterial);
        haze = null;
        hazeMaterial = null;
        hazeRenderer = null;
        VignetteBoost = 0f;
        RigDriver.EventDetach = false;
        RigDriver.FollowCutscene = false;
        RunFlowFeature.CutsceneViewHandled = false;
        pulses.Reset();
        launch.Cancel();
        // The body moves on in flat play: the first VR frame after a runtime drop re-seeds its centre, no teleport.
        tracked = null;
        VRFade.Clear(fadeOwner);
        VRFade.Clear(cutOwner);
    }
}
