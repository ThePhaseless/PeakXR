using System;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using PeakXR.Comfort;
using PeakXR.Core;
using PeakXR.Rig;
using PeakXR.UI.RunFlow;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;
using Zorro.Settings;
using STATUS = CharacterAfflictions.STATUSTYPE;

namespace PeakXR.Sandbox;

/// <summary>
/// Comfort events (#217) no other step drives: launches, status flashes, post-effect pulses, camera shakes and the
/// wind, each judged on what comfort.events turns them into (the own eyes or the launch view,
/// the vignette pulse, the shake rumble).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary><c>Item.castProgress</c>'s backing field (Item.cs:344, a private setter), resolved in
    /// <see cref="SelfTestFeature"/>'s Install; null when the game renamed it.</summary>
    internal static AccessTools.FieldRef<Item, float> CastProgressRef;

    /// <summary>The super jump of vr.563: force and seconds for <c>CharacterMovement.DoSuperJump</c>
    /// (CharacterMovement.cs:487). Tuned in game until the body is off the ground for at least 0.5 s.</summary>
    const float SuperJumpForce = 150f;

    const float SuperJumpSeconds = 0.5f;

    /// <summary>The stand-in launch item's <c>Action_LaunchPlayer.force</c>: an acceleration for one physics step
    /// (Character.AddForce), about 8 m/s; the scout cannon uses 500.</summary>
    const float StandInLaunchForce = 400f;

    /// <summary>Sets the step skip when comfort.events is not running: every step here judges its outputs.</summary>
    bool ComfortEventsMissing()
    {
        if (ComfortEventsRuntime.Running)
            return false;
        stepSkip = "comfort.events not running";
        return true;
    }

    /// <summary>The <c>ComfortEvents.<paramref name="key"/></c> treatment entry, put back to the value found by the
    /// step's restore (once, however many passes set it). Null when the entry does not exist.</summary>
    ConfigEntry<ComfortTreatment> TreatmentForStep(string key)
    {
        if (!Plugin.Settings.TryGetEntry<ComfortTreatment>("ComfortEvents", key, out var entry))
            return null;
        var was = entry.Value;
        OnRestore(() => entry.Value = was);
        return entry;
    }

    /// <summary>When an Alert pulse last went out on either hand (unscaled time): it holds back the shake rumble for
    /// <see cref="ShakeRumbleGate.AlertQuiet"/>.</summary>
    static float LastAlertAt() =>
        Mathf.Max(
            Interact.Haptics.LastSent(true, HapticPriority.Alert),
            Interact.Haptics.LastSent(false, HapticPriority.Alert)
        );

    static float SinceAlert() => CueMark() - LastAlertAt();

    /// <summary>A shake amount as <c>GamefeelHandler.AddPerlinShake</c> passes it on (GamefeelHandler.cs:46-52): halved
    /// and capped at 3 under the game's reduced-shake (photosensitive) setting.</summary>
    static float GameShake(float amount, bool reduced) =>
        reduced ? Mathf.Min(amount * 0.5f, 3f) : amount;

    /// <summary>The component of exact type <c>ItemVFX</c>: only its own <c>Shake</c> (ItemVFX.cs:33-43) scales
    /// with <c>castProgress</c>; <c>WarpCompassVFX.Shake</c> scales with its post weight (WarpCompassVFX.cs:61-64).
    /// Null when there is none.</summary>
    static ItemVFX ExactItemVfx(Component on)
    {
        foreach (var vfx in on.GetComponents<ItemVFX>())
        {
            if (vfx.GetType() == typeof(ItemVFX))
                return vfx;
        }
        return null;
    }

    /// <summary>
    /// vr.563: launches each report the launch (<c>ComfortEventsRuntime.LaunchesReported</c> +1 within 0.2 s) and rumble.
    /// With <c>ComfortEvents.Launch</c> at its default the view stays in the own eyes and the vignette pulse is closed
    /// until the landing; the super jump runs again on ThirdPerson, which detaches the view within 0.3 s and hands it back
    /// within 2 s of landing (10 s at most). (a) A super jump (<c>CharacterMovement.DoSuperJump</c>, CharacterMovement.cs:487).
    /// (b) A scout cannon's <c>RPCA_LaunchTarget</c> (ScoutCannon.cs:268) for the local character. shortcut: the RPC is
    /// sent through the cannon's own view the way its fire sends it (ScoutCannon.cs:220), with no fuse lit or body in
    /// the barrel; vr.88 covers firing. (c) <c>Action_LaunchPlayer.RunAction</c> (Action_LaunchPlayer.cs:5) on a held
    /// item. shortcut: the action is run directly, not through a use; no item of game 3.1.0 carries it, so the step
    /// adds it to a held Compass (#330), which still runs PeakXR's hook on it. Each case ends with a warp home.
    /// </summary>
    IEnumerator LaunchesStep()
    {
        if (ComfortEventsMissing())
            yield break;
        var treatment = PinOwnEyes();
        if (treatment == null)
            yield break;
        var c = Character.localCharacter;
        var fails = new List<string>();
        var notes = new List<string>();
        void SuperJump() => c.refs.movement.DoSuperJump(SuperJumpForce, SuperJumpSeconds, 0, 0f);
        yield return LaunchCase("super jump", "superjump", SuperJump, fails, notes);
        treatment.Value = ComfortTreatment.ThirdPerson;
        yield return LaunchCase(
            "super jump (ThirdPerson)",
            "superjump-third",
            SuperJump,
            fails,
            notes
        );
        treatment.Value = (ComfortTreatment)treatment.DefaultValue;

        var cannon = FindAnyObjectByType<ScoutCannon>();
        GameObject placed = null;
        if (cannon == null)
            cannon = SpawnCannon(out placed);
        var view = cannon != null ? cannon.GetComponent<PhotonView>() : null;
        if (view == null)
        {
            DestroySpawned(placed);
            SetupFailed("no scout cannon loaded or placeable");
            yield break;
        }
        try
        {
            yield return LaunchCase(
                placed != null ? "cannon (placed)" : "cannon (found)",
                "cannon",
                () => view.RPC("RPCA_LaunchTarget", RpcTarget.All, c.refs.view.ViewID),
                fails,
                notes
            );
        }
        finally
        {
            DestroySpawned(placed);
        }

        var launcher = FindItemComponent<Action_LaunchPlayer>();
        yield return GiveAndHold(
            launcher != null
                ? launcher.GetComponent<Item>()
                : FindItem(SandboxActions.Items, "Compass")
        );
        if (!stepOk)
            yield break;
        var held = HeldItem();
        var action = held.GetComponent<Action_LaunchPlayer>();
        if (launcher == null)
        {
            // No trigger flag set, so it runs only when the step runs it.
            action = held.gameObject.AddComponent<Action_LaunchPlayer>();
            action.force = StandInLaunchForce;
        }
        if (action == null)
        {
            SetupFailed("the held launch item has no Action_LaunchPlayer");
            yield break;
        }
        // It flings along the view (Action_LaunchPlayer.cs:7): up and ahead, so the body leaves the ground and lands.
        var head = VRRig.Instance.Head;
        LookAtPoint(head.position + Flat(head.forward) + Vector3.up * 1.7f, exact: true);
        yield return LaunchCase(
            launcher != null
                ? "item " + held.name
                : F(
                    $"item (shortcut: no item has the action, added to {held.name} with force {action.force:0})"
                ),
            "item",
            () =>
            {
                action.RunAction();
                EndGlance();
            },
            fails,
            notes
        );
        Conclude(fails, notes);
    }

    /// <summary>One launch of vr.563 from a standing, quiet start: samples every frame until the body has
    /// landed or the launch view is back (10 s at most), then warps home.</summary>
    IEnumerator LaunchCase(
        string name,
        string tag,
        Action launch,
        List<string> fails,
        List<string> notes
    )
    {
        var c = Character.localCharacter;
        yield return WaitFor(() => c.data.isGrounded, 3f);
        // The rumble plays only at the onset of an episode of asks.
        yield return ComfortQuiet();
        int reported = ComfortEventsRuntime.LaunchesReported;
        float rumbleMark = ComfortEventsRuntime.LastAt;
        bool third =
            ComfortEventsConfig.Treatment(ComfortEvent.Launch) == ComfortTreatment.ThirdPerson
            && ComfortEventsConfig.Intensity > 0f;
        bool pulse =
            ComfortEventsConfig.Treatment(ComfortEvent.Launch) == ComfortTreatment.VignettePulse
            && ComfortEventsConfig.Intensity > 0f;
        // The pulse is renewed until the launch tracker's cap.
        float pulseEnds = new LaunchTracker().MaxSeconds;
        var hip = c.refs.hip.Rig;
        int offBody = 0,
            openFrames = 0,
            airFrames = 0;
        bool shot = false;
        bool haptics = ComfortEventsConfig.Haptics && ComfortEventsConfig.Intensity > 0f;
        warpedForProp = true;
        float t0 = Now;
        launch();
        float reportedAt = -1f,
            detachAt = -1f,
            airAt = -1f,
            landAt = -1f,
            backAt = -1f;
        bool rumbled = false;
        while (Now - t0 <= 10f)
        {
            float t = Now - t0;
            if (reportedAt < 0f && ComfortEventsRuntime.LaunchesReported > reported)
                reportedAt = t;
            rumbled |= ComfortEventsRuntime.LastAt > rumbleMark;
            // A tumbling body rarely reports grounded: lying still counts as landed, as ComfortEventsRuntime.Poll has it.
            bool grounded =
                c.data.isGrounded
                || !third
                    && c.data.fallSeconds > 0f
                    && hip.linearVelocity.sqrMagnitude < 1.5f * 1.5f;
            if (airAt < 0f && !grounded)
                airAt = t;
            else if (airAt >= 0f && landAt < 0f && grounded)
                landAt = t;
            if (detachAt < 0f && RigDriver.EventDetach)
            {
                detachAt = t;
                EnqueueShot("vr-563-" + tag);
            }
            else if (detachAt >= 0f && !RigDriver.EventDetach)
            {
                backAt = t;
                break;
            }
            if (!third)
            {
                if (!RigDriver.ViewOnBody || RigDriver.ViewDetached || RigDriver.EventDetach)
                    offBody++;
                // From 0.1 s: the runtime raises the pulse in the frame's LateUpdate.
                if (airAt >= 0f && landAt < 0f && t > 0.1f && t < pulseEnds)
                {
                    airFrames++;
                    if (ComfortEventsRuntime.VignetteBoost <= 0f)
                        openFrames++;
                    if (!shot && t - airAt > 0.2f)
                    {
                        shot = true;
                        EnqueueShot("vr-563-" + tag);
                    }
                }
                if (landAt >= 0f ? t - landAt > 0.5f : airAt < 0f && t >= 1f)
                    break;
            }
            yield return null;
        }
        // A body that never left the ground counts as landed at the launch.
        float landed =
            landAt >= 0f ? landAt
            : airAt < 0f ? 0f
            : -1f;
        string air =
            airAt < 0f ? "never airborne"
            : landAt >= 0f ? F($"airborne {landAt - airAt:0.00} s")
            : "still airborne";
        var bad = new List<string>();
        if (reportedAt < 0f || reportedAt > 0.2f)
            bad.Add(reportedAt < 0f ? "no launch hook" : F($"hook after {reportedAt:0.00} s"));
        if (haptics && !rumbled)
            bad.Add("no rumble");
        string view;
        if (!third)
        {
            view = F(
                $"off the own eyes {offBody} frames, vignette open {openFrames} of {airFrames} air frames{(pulse ? "" : " (not checked)")}"
            );
            if (offBody > 0)
                bad.Add(F($"the view left the own eyes for {offBody} frames"));
            // The item pushes along the level look, which may slide the body without lifting it.
            bool noAir = airFrames == 0 && tag != "item";
            if (pulse && (noAir || openFrames > 0))
                bad.Add(
                    noAir
                        ? "never airborne, so no vignette judged"
                        : F($"vignette open on {openFrames} of {airFrames} air frames")
                );
        }
        else if (detachAt < 0f)
        {
            view = "never detached";
            bad.Add(view);
        }
        else
        {
            view = F($"detached in {detachAt:0.00} s");
            if (detachAt > 0.3f)
                bad.Add(view);
            if (backAt < 0f)
                bad.Add("still detached after 10 s");
            else if (landed >= 0f && backAt - landed > 2f)
                bad.Add(F($"back {backAt - landed:0.00} s after landing"));
        }
        string back =
            backAt < 0f ? ""
            : landed >= 0f ? F($", back {backAt - landed:0.00} s after landing")
            : F($", back after {backAt:0.00} s in the air");
        var note =
            $"{name}: hook +{ComfortEventsRuntime.LaunchesReported - reported}, {view}, "
            + $"{(haptics ? (rumbled ? "rumble" : "no rumble") : "rumble not checked: haptics off")}{back}, {air}";
        notes.Add(note);
        if (bad.Count > 0)
            fails.Add($"{name}: {string.Join(", ", bad)}");
        yield return WarpBack();
    }

    /// <summary>
    /// vr.564: a status flash (<c>GUIManager.AddStatusFX</c>, GUIManager.cs:862, from
    /// <c>CharacterAfflictions.AddStatus</c>, CharacterAfflictions.cs:712, :843) pulses the vignette only with
    /// <c>ComfortEvents.StatusFlash</c> VignettePulse, and it opens within 2 s; with None (the default) it stays open.
    /// </summary>
    IEnumerator StatusFlashStep()
    {
        if (ComfortEventsMissing())
            yield break;
        var entry = TreatmentForStep("StatusFlash");
        if (entry == null)
        {
            SetupFailed("no ComfortEvents.StatusFlash setting");
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        foreach (var treatment in new[] { ComfortTreatment.None, ComfortTreatment.VignettePulse })
        {
            entry.Value = treatment;
            yield return TreatmentPass(
                treatment,
                () => SandboxActions.AddStatus(STATUS.Injury, 0.1f),
                "status refused",
                "vr-564-flash",
                fails,
                notes
            );
            SandboxActions.ClearStatus(STATUS.Injury);
            if (!stepOk)
                yield break;
        }
        Conclude(fails, notes);
    }

    /// <summary>
    /// vr.565: a post-effect pulse (<c>GUIManager.StartSugarRush</c>, GUIManager.cs:988, run by
    /// <c>Affliction_InfiniteStamina</c>, Affliction_InfiniteStamina.cs:50, as vr.216 adds it) pulses the vignette
    /// only with <c>ComfortEvents.PostEffect</c> VignettePulse, and it opens within 2 s; with None (the default) it
    /// stays open.
    /// </summary>
    IEnumerator PostEffectStep()
    {
        if (ComfortEventsMissing())
            yield break;
        var entry = TreatmentForStep("PostEffect");
        if (entry == null)
        {
            SetupFailed("no ComfortEvents.PostEffect setting");
            yield break;
        }
        var c = Character.localCharacter;
        // God mode's tick clears every affliction (SandboxActions.GodTick).
        OnRestore(() => SandboxActions.SetGodMode(true));
        SandboxActions.SetGodMode(false);
        yield return null;
        var fails = new List<string>();
        var notes = new List<string>();
        foreach (var treatment in new[] { ComfortTreatment.None, ComfortTreatment.VignettePulse })
        {
            entry.Value = treatment;
            yield return TreatmentPass(
                treatment,
                () =>
                {
                    c.refs.afflictions.AddAffliction(
                        new Peak.Afflictions.Affliction_InfiniteStamina(1.5f)
                    );
                    return true;
                },
                null,
                "vr-565-post",
                fails,
                notes
            );
            if (!stepOk)
                yield break;
            yield return WaitFor(() => !c.infiniteStam, 2f);
            if (c.infiniteStam)
            {
                SetupFailed("the 1.5 s sugar rush did not end");
                yield break;
            }
        }
        SandboxActions.SetGodMode(true);
        Conclude(fails, notes);
    }

    /// <summary>One treatment pass of vr.564/565: a quiet start with the vignette open (else a failure, the item 11
    /// pattern), <paramref name="trigger"/>, then 2 s of <c>VignetteBoost</c>. None needs no rise; VignettePulse needs a
    /// rise that opens again inside the 2 s. A false trigger is <see cref="SetupFailed"/> with
    /// <paramref name="refused"/>.</summary>
    IEnumerator TreatmentPass(
        ComfortTreatment treatment,
        Func<bool> trigger,
        string refused,
        string shot,
        List<string> fails,
        List<string> notes
    )
    {
        yield return ComfortQuiet();
        yield return WaitFor(() => ComfortEventsRuntime.VignetteBoost <= 0f, 3f);
        if (ComfortEventsRuntime.VignetteBoost > 0f)
        {
            fails.Add(
                F(
                    $"{treatment}: vignette never relaxed before the trigger: boost {ComfortEventsRuntime.VignetteBoost:0.00}"
                )
            );
            yield break;
        }
        if (!trigger())
        {
            SetupFailed(refused);
            yield break;
        }
        var pulse = new PulseWatch();
        float start = Now;
        bool shotTaken = false;
        while (Now - start < 2f)
        {
            pulse.Sample(ComfortEventsRuntime.VignetteBoost, Now - start);
            // Inside the 0.6 s hold of a pulse.
            if (!shotTaken && Now - start >= 0.3f)
            {
                shotTaken = true;
                EnqueueShot($"{shot}-{treatment}");
            }
            yield return null;
        }
        if (treatment == ComfortTreatment.None)
        {
            if (pulse.Rose)
                fails.Add(F($"None: the vignette pulsed to {pulse.Peak:0.00}"));
            else
                notes.Add("None: no pulse");
            yield break;
        }
        var note = F(
            $"{treatment}: peak {pulse.Peak:0.00}, open after {pulse.SettleSeconds:0.00} s"
        );
        if (!pulse.Rose)
            fails.Add($"{treatment}: no vignette pulse");
        else if (!pulse.Settled)
            fails.Add($"{treatment}: vignette not open within 2 s ({note})");
        else
            notes.Add(note);
    }

    /// <summary>
    /// vr.566: a big camera shake (<c>GamefeelHandler.AddPerlinShake</c>, GamefeelHandler.cs:46) rumbles once, a second
    /// one inside its episode and a small one do not, and the rising lava's shake (<c>GUIManager.TheLavaRises</c>,
    /// GUIManager.cs:1232, with its shake in the same frame as LavaRising sends it) is ui.runflow's world rumble, not a
    /// comfort one, and none with <c>UI.RunFlow.ShakeHaptics</c> 0. Then the per-frame juice: a held item whose VFX is
    /// exactly <c>ItemVFX</c>, its cast forced so each per-frame shake (ItemVFX.cs:33-43) is at least the big shake's
    /// size, must not rumble (<c>ComfortEventsPatches.PerFrameShake</c>).
    /// </summary>
    IEnumerator ShakeRumbleStep()
    {
        if (ComfortEventsMissing())
            yield break;
        var feel = GamefeelHandler.instance;
        var gui = GUIManager.instance;
        if (feel == null || gui == null)
        {
            SetupFailed("no GamefeelHandler or GUIManager");
            yield break;
        }
        var gate = ComfortPolicy.Resolve(
            ComfortEvent.Shake,
            ComfortEventsConfig.Treatment(ComfortEvent.Shake),
            1f,
            ComfortEventsConfig.Intensity,
            ComfortEventsConfig.Haptics
        );
        if (gate.Haptic <= 0f)
        {
            stepSkip = "camera shakes do not rumble (ComfortEvents.Shake, Haptics or Intensity)";
            yield break;
        }
        bool reduced = feel.setting != null && feel.setting.Value == OffOnMode.ON;
        var fails = new List<string>();
        var notes = new List<string>();
        if (reduced)
            notes.Add("the game's reduced shake halves every shake, capped at 3");

        yield return ComfortQuiet();
        yield return WaitFor(() => SinceAlert() >= ShakeRumbleGate.AlertQuiet, 3f);
        int n = ComfortEventsRuntime.ShakeRumbles;
        float shakeAt = Now;
        feel.AddPerlinShake(6f, 0.3f);
        float bigAmount = GameShake(6f, reduced);
        yield return WaitFor(() => ComfortEventsRuntime.ShakeRumbles > n, 0.2f);
        int big = ComfortEventsRuntime.ShakeRumbles - n;

        yield return WaitFor(() => Now - shakeAt >= 0.3f, 0.3f);
        n = ComfortEventsRuntime.ShakeRumbles;
        feel.AddPerlinShake(6f, 0.3f);
        yield return Wait(0.2f);
        int same = ComfortEventsRuntime.ShakeRumbles - n;

        yield return Wait(1.6f);
        n = ComfortEventsRuntime.ShakeRumbles;
        feel.AddPerlinShake(1f);
        yield return Wait(0.2f);
        int small = ComfortEventsRuntime.ShakeRumbles - n;
        notes.Add($"big shake {big} rumble, same episode {same}, small {small}");
        if (big != 1)
            fails.Add(F($"big shake ({bigAmount:0.0}): {big} rumbles, want 1"));
        if (same != 0)
            fails.Add($"a second shake in the same episode rumbled {same}");
        if (small != 0)
            fails.Add($"a small shake rumbled {small}");

        var runFlow = RunFlowFeature.Settings;
        if (runFlow == null)
            notes.Add("lava: not checked: ui.runflow not installed");
        else
        {
            bool worldOn = runFlow.ShakeHaptics.Value > 0f;
            yield return Wait(1.6f);
            var (comfort, world) = (0, 0);
            yield return LavaShake(r => (comfort, world) = r);
            notes.Add($"lava owned: comfort {comfort} / world {world}");
            if (comfort != 0)
                fails.Add($"the lava's shake rumbled comfort {comfort} (ui.runflow owns it)");
            if (world != (worldOn ? 1 : 0))
                fails.Add(
                    $"the lava's world rumble played {world}, want {(worldOn ? 1 : 0)} (ShakeHaptics {runFlow.ShakeHaptics.Value:0.00})"
                );
            if (worldOn)
            {
                var back = SetForStep("UI.RunFlow", "ShakeHaptics", 0f);
                // The world rumble re-arms 1 s after its 3 s envelope ends (RunFlowRuntime.RumbleRearm).
                yield return Wait(4.5f);
                yield return LavaShake(r => (comfort, world) = r);
                back?.Invoke();
                notes.Add($"ShakeHaptics 0: world {world}");
                if (world != 0)
                    fails.Add($"the lava's world rumble played {world} with ShakeHaptics 0");
            }
        }

        Item prefab = null;
        var names = new List<string>();
        foreach (var it in SandboxActions.Items)
        {
            if (it == null || ExactItemVfx(it) == null)
                continue;
            names.Add(it.name);
            if (prefab == null)
                prefab = it;
        }
        Plugin.Log.LogInfo(
            "[selftest] vr.566 items with an exact ItemVFX: "
                + (names.Count > 0 ? string.Join(", ", names) : "none")
        );
        if (prefab == null)
            notes.Add("per-frame: not tested: no item with ItemVFX loaded");
        else
        {
            yield return PerFrameShakeCase(prefab, bigAmount, reduced, fails, notes);
            if (!stepOk)
                yield break;
        }
        Conclude(fails, notes);
    }

    /// <summary>The rising lava as the game raises it: the banner and its shake in one frame (LavaRising.cs:185-191).
    /// Reports the comfort shake rumbles and the world rumbles of the next 0.3 s.</summary>
    IEnumerator LavaShake(Action<(int Comfort, int World)> result)
    {
        int n = ComfortEventsRuntime.ShakeRumbles;
        int w = RunFlowRuntime.WorldRumbles;
        GUIManager.instance.TheLavaRises();
        GamefeelHandler.instance.AddPerlinShake(5f, 3f);
        EnqueueShot("vr-566-lava");
        yield return Wait(0.3f);
        result((ComfortEventsRuntime.ShakeRumbles - n, RunFlowRuntime.WorldRumbles - w));
    }

    /// <summary>
    /// vr.566's per-frame case. <c>castProgress</c> is written once to 0.5 through <see cref="CastProgressRef"/> and the
    /// VFX's <c>shakeAmount</c> raised to 40, so <c>ItemVFX.Shake</c> adds castProgress x 40 x dt x 60 every frame
    /// while the cast is not finished: about 13 at 90 Hz and 8 at 144 Hz, over the big shake's 6. For 0.5 s the step
    /// reads <c>castProgress</c> and <c>finishedCast</c> (Item.cs:269) every frame and computes that amount itself, as
    /// the game passes it on. The item resets <c>castProgress</c> only on a use (Item.cs:856, :911, :925, :982, :1038,
    /// :1066); a reset shows in the reading and fails the setup. <c>ShakesIgnored</c> rises for every per-frame
    /// shake, even of 0 (ComfortEventsRuntime.RaiseShake), so it is only a sanity check: the proof is no rumble from
    /// shakes the step measured at the big shake's size.
    /// </summary>
    IEnumerator PerFrameShakeCase(
        Item prefab,
        float bigAmount,
        bool reduced,
        List<string> fails,
        List<string> notes
    )
    {
        if (CastProgressRef == null)
        {
            SetupFailed("Item.castProgress not writable (see the log)");
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        yield return null;
        var item = HeldItem();
        var vfx = item != null ? ExactItemVfx(item) : null;
        if (vfx == null)
        {
            SetupFailed("held item has no ItemVFX");
            yield break;
        }
        if (item.holderCharacter != Character.localCharacter)
        {
            SetupFailed("held item has no holder");
            yield break;
        }
        bool enabledByStep = false;
        if (!vfx.enabled)
        {
            // shortcut: ItemVFX.Start (ItemVFX.cs:17-24) disables itself when the given item had no holder on its first
            // frame; enabled here as Start would have left it with the holder set. Upgrade if GiveAndHold ever sets the
            // holder before Start runs.
            vfx.enabled = true;
            enabledByStep = true;
            yield return null;
            if (!vfx.enabled)
            {
                SetupFailed("held item's ItemVFX is disabled");
                yield break;
            }
        }
        string itemName = item.name;
        // Quiet: no step shake for 1.6 s and no Alert pulse holding the shake gate shut.
        yield return Wait(1.6f);
        yield return WaitFor(() => SinceAlert() >= ShakeRumbleGate.AlertQuiet, 2f);
        int n = ComfortEventsRuntime.ShakeRumbles;
        int ign = ComfortEventsRuntime.ShakesIgnored;
        float alertBefore = LastAlertAt();
        float castWas = item.castProgress;
        float shakeWas = vfx.shakeAmount;
        int frames = 0,
            held = 0,
            doneFrames = 0;
        float lowest = float.MaxValue,
            sum = 0f;
        try
        {
            CastProgressRef(item) = 0.5f;
            vfx.shakeAmount = 40f;
            EnqueueShot("vr-566-perframe");
            float start = Now;
            while (Now - start < 0.5f)
            {
                yield return null;
                if (item == null || vfx == null)
                    break;
                // Read after this frame's ItemVFX.Update, with its own deltaTime.
                float cast = item.castProgress;
                bool done = item.finishedCast;
                frames++;
                lowest = Mathf.Min(lowest, cast);
                if (done)
                    doneFrames++;
                else
                {
                    sum += GameShake(cast * vfx.shakeAmount * Time.deltaTime * 60f, reduced);
                    if (cast >= 0.45f)
                        held++;
                }
            }
        }
        finally
        {
            if (item != null)
                CastProgressRef(item) = castWas;
            if (vfx != null)
                vfx.shakeAmount = shakeWas;
            // Left on, it would shake every frame after the drop, with no holder (ItemVFX.cs:26-45).
            if (enabledByStep && vfx != null)
                vfx.enabled = false;
        }
        int rumbles = ComfortEventsRuntime.ShakeRumbles - n;
        int ignored = ComfortEventsRuntime.ShakesIgnored - ign;
        float share = frames > 0 ? (float)held / frames : 0f;
        float mean = frames > 0 ? sum / frames : 0f;
        bool alerted = LastAlertAt() > alertBefore;
        yield return DropHeld();
        if (share < 0.9f)
        {
            SetupFailed(
                F(
                    $"castProgress did not hold (read {(frames > 0 ? lowest : 0f):0.00}, finished on {doneFrames} frames)"
                )
            );
            yield break;
        }
        if (mean < bigAmount)
        {
            SetupFailed(
                F($"forced per-frame shake {mean:0.00} below the big shake {bigAmount:0.00}")
            );
            yield break;
        }
        // An Alert would hold the shake gate shut, so no rumble would prove nothing.
        if (alerted)
        {
            SetupFailed("an Alert pulse went out during the per-frame hold");
            yield break;
        }
        notes.Add(
            F(
                $"per-frame {itemName}: mean {mean:0.00} per frame (>= big {bigAmount:0.00}), held on {share * 100f:0} % of {frames} frames, ignored +{ignored}, rumbles {rumbles}{(enabledByStep ? ", ItemVFX enabled by the step" : "")}"
            )
        );
        if (rumbles != 0)
            fails.Add($"per-frame shakes of {itemName} rumbled {rumbles}");
        else if (ignored < 10)
            fails.Add(
                $"per-frame shakes of {itemName} not seen by the per-frame patch: ignored +{ignored}"
            );
    }

    /// <summary>
    /// vr.567: the wind's push (the vr.151 test zone, <c>WindChillZone.AddWindForceToCharacter</c>,
    /// WindChillZone.cs:215, 1 s at force 30 from the right) pulses the vignette with <c>ComfortEvents.WindPush</c>
    /// VignettePulse (the default), which opens within 2 s after the wind stops; with None it stays open.
    /// </summary>
    IEnumerator WindVignetteStep()
    {
        if (ComfortEventsMissing())
            yield break;
        if (ComfortEventsConfig.Intensity <= 0f)
        {
            stepSkip = "ComfortEvents.Intensity 0";
            yield break;
        }
        var entry = TreatmentForStep("WindPush");
        if (entry == null)
        {
            SetupFailed("no ComfortEvents.WindPush setting");
            yield break;
        }
        var fails = new List<string>();
        var notes = new List<string>();
        var zone = TestWindZone();
        try
        {
            foreach (
                var treatment in new[] { ComfortTreatment.VignettePulse, ComfortTreatment.None }
            )
            {
                entry.Value = treatment;
                yield return WaitFor(() => ComfortEventsRuntime.VignetteBoost <= 0f, 3f);
                if (ComfortEventsRuntime.VignetteBoost > 0f)
                {
                    fails.Add(
                        F(
                            $"{treatment}: vignette never relaxed before the wind: boost {ComfortEventsRuntime.VignetteBoost:0.00}"
                        )
                    );
                    break;
                }
                var during = new PulseWatch();
                float start = Now;
                yield return BlowWind(
                    zone,
                    30f,
                    1f,
                    () => during.Sample(ComfortEventsRuntime.VignetteBoost, Now - start)
                );
                EnqueueShot($"vr-567-{treatment}");
                // Timed from the wind's end: a pulse renewed through the blow opens after it.
                var after = new PulseWatch();
                float stop = Now;
                while (Now - stop < 2.5f)
                {
                    after.Sample(ComfortEventsRuntime.VignetteBoost, Now - stop);
                    yield return null;
                }
                float open = after.Rose ? after.SettleSeconds : 0f;
                if (treatment == ComfortTreatment.None)
                {
                    if (during.Rose || after.Rose)
                        fails.Add(
                            F(
                                $"None: the vignette pulsed to {Mathf.Max(during.Peak, after.Peak):0.00}"
                            )
                        );
                    else
                        notes.Add("None: no pulse");
                    continue;
                }
                var note = F($"pulse peak {during.Peak:0.00}, open {open:0.00} s after the wind");
                if (!during.Rose)
                    fails.Add("no vignette pulse in the wind");
                else if (after.Rose && (!after.Settled || open > 2f))
                    fails.Add("vignette not open within 2 s after the wind: " + note);
                else
                    notes.Add(note);
            }
        }
        finally
        {
            UnityEngine.Object.Destroy(zone.gameObject);
        }
        Conclude(fails, notes);
    }
}
