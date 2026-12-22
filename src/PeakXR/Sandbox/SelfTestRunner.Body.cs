using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Comfort;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Look;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Spatial;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using Photon.Pun;
using UnityEngine;
using STATUS = CharacterAfflictions.STATUSTYPE;

namespace PeakXR.Sandbox;

/// <summary>
/// WP3 steps (locomotion, stamina, body, environment): one per mechanic, each asserting the game's outcome and the
/// cue the body feels (<see cref="ExpectCue"/> for limits, <see cref="ExpectFeel"/> for landing, footing and
/// danger). Body cues go to the off hand (<see cref="VRInput.OffHandLeft"/>), both hands only for whole-body impacts.
/// States come from the sandbox (stamina, statuses, pass-out), never from waiting for them.
/// </summary>
internal sealed partial class SelfTestRunner
{
    Vector3 headAt;
    Quaternion headTurn;
    bool headScripted;
    Action headOverride;

    static bool DomLeft => VRInput.LeftHanded;

    /// <summary>The move stick's hand, which is also the wrist with the stamina bar's refusal.</summary>
    static bool OffLeft => !VRInput.LeftHanded;

    /// <summary>A step's timeout covers the shared settle before it (<see cref="SettleSeconds"/>: revive, warp home,
    /// recentre, stand still, once more on a poor spot) as well as the body: run 38 timed out vr.149 inside the
    /// settle and vr.211 in its own 8 s wait. <paramref name="body"/> is the step body's worst case, every wait in
    /// it bounded.</summary>
    static float Budget(float body) => SettleSeconds + body;

    /// <summary>Stance debt per metre of scripted head offset: the debt is measured neck to neck, so a lean reads more
    /// than the head moved (a 0.1 m scripted lean read 0.117-0.123 m of debt and vr.300's
    /// 0.12 m read 0.154 m).</summary>
    internal const float DebtPerHeadMetre = 1.2f;

    /// <summary>The scripted head offset that holds about <paramref name="debt"/> of stance debt, so inside-band holds
    /// are placed by the debt the step warning reads, not by the head.</summary>
    static float HeadForDebt(float debt) => debt / DebtPerHeadMetre;

    /// <summary>
    /// WP3 steps that need the Tropics segment (breakable bridges hang in the jungle). Run once the run has jumped
    /// there, next to the vine steps (SelfTestRunner.cs, the Tropics branch).
    /// </summary>
    IEnumerator TropicsBodySteps()
    {
        yield return Restoring("vr.218-bridge", Budget(25f), BridgeStep());
        yield return WarpBack();
    }

    IEnumerator MovementSteps()
    {
        yield return Restoring("vr.140-roomscale-blocked", Budget(16f), RoomScaleBlockedStep());
        yield return HandStep("vr.141-forced-look-side", Budget(6.5f), ForcedLookSideStep());
        // Four sprint cells of up to 4.5 s each, then the stamina part.
        yield return Restoring("vr.142-sprint-out", Budget(25f), SprintOutStep());
        yield return Restoring("vr.154-jump-out", Budget(4f), JumpOutStep());
        yield return Restoring("vr.259-god-off-clamp", Budget(2f), GodOffClampStep());
        yield return Restoring("vr.143-crouch-walk", Budget(12f), CrouchWalkStep());
        yield return Restoring("vr.241-long-crouch-hint", Budget(12f), LongCrouchHintStep());
        yield return HandStep("vr.144-jump", Budget(4f), JumpStep());
        yield return Restoring("vr.155-hop-jump", Budget(14f), HopStep());
        yield return Restoring("vr.158-arm-swing-still", Budget(6f), SwingStillStep());
        yield return HandStep("vr.145-landing", Budget(18f), LandingStep());
        yield return WarpBack();
        yield return Restoring("vr.146-slope", Budget(10f), SlopeStep());
        yield return WarpBack();
        yield return HandStep("vr.148-ragdoll-getup", Budget(22f), GetUpStep());
        // Restoring: it holds the head and pins two settings; a toss can end it far from the spawn.
        yield return Restoring("vr.148b-toss-own-eyes", Budget(60f), TossStep());
        yield return WarpBack();
        yield return HandStep("vr.149-knockback-side", Budget(16f), KnockbackSideStep());
        // #217: four launches, each warped back home; the WarpBack after covers a launch cut off by the timeout.
        yield return Restoring("vr.563-launches", Budget(90f), LaunchesStep());
        yield return WarpBack();
        yield return Restoring("vr.564-status-flash", Budget(20f), StatusFlashStep());
        yield return Restoring("vr.565-post-effect", Budget(22f), PostEffectStep());
        yield return Restoring("vr.566-shake-rumble", Budget(32f), ShakeRumbleStep());
        yield return HandStep("vr.150-pre-pass-out", Budget(16f), PrePassOutStep());
        yield return HandStep("vr.147-morale-glow", Budget(3f), MoraleGlowStep());
        yield return Restoring("vr.153-spectate-single", Budget(15f), SpectateSingleStep());
        yield return Restoring("vr.157-spectate-point", Budget(15f), SpectatePointStep());
        yield return Restoring("vr.230-stoop-reach", Budget(10f), StoopReachStep());
        yield return Restoring("vr.625-arm-on-post", Budget(30f), ArmOnPostStep());
        yield return Restoring("vr.246-walk-held-weld", Budget(15f), WalkHeldStep());
        yield return Restoring("vr.239-seated-floor-reach", Budget(10f), SeatedReachStep());
        yield return Restoring("vr.616-world-scale-auto", Budget(25f), ScaleAutoStep());
        yield return Restoring("vr.456-start-height", Budget(180f), StartHeightStep());
        yield return Restoring("vr.219-spectate-comfort", Budget(18f), SpectateComfortStep());
        yield return Restoring("vr.156-head-near-wall", Budget(9f), HeadNearWallStep());
        yield return Restoring("vr.211-shiver", Budget(10f), ShiverStep());
        yield return Restoring("vr.151-wind-pressure", Budget(4f), WindPressureStep());
        yield return Restoring("vr.567-wind-vignette", Budget(16f), WindVignetteStep());
        yield return Restoring("vr.212-tornado-brace", Budget(5f), TornadoBraceStep());
        yield return Restoring("vr.152-bounce", Budget(14f), BounceStep());
        yield return WarpBack();
        yield return Restoring("vr.213-lava-sting", Budget(7f), LavaStingStep());
        yield return HandStep("vr.214-balloon", Budget(52f), BalloonTieStep());
        yield return HandStep("vr.215-parachute", Budget(36f), ParachuteStep());
        yield return HandStep("vr.216-sugar-crash", Budget(6f), SugarCrashStep());
        yield return HandStep("vr.217-float-end", Budget(10f), FloatEndStep());
    }

    // ---------------------------------------------------------------- scripted head

    /// <summary>Holds the headset at <paramref name="position"/> and <paramref name="rotation"/> (tracking space) on
    /// top of the scripted hands until <see cref="ReleaseHead"/>.</summary>
    void ScriptHead(Vector3 position, Quaternion rotation)
    {
        headAt = position;
        headTurn = rotation;
        // Re-installed whenever something else took the override (a failed step's teardown): never stale.
        if (headScripted && VRInput.TestOverride == headOverride)
            return;
        headScripted = true;
        var hands = applyHands;
        headOverride = () =>
        {
            hands();
            VRInput.HeadPosition = headAt;
            VRInput.HeadRotation = headTurn;
        };
        VRInput.TestOverride = headOverride;
    }

    /// <summary>Where the scripted neck sits under the eyes looking level (tracking space, m, head-local: up, back):
    /// 0.15 m below and 0.08 m behind them. Against the product's neck that is 1 cm of yaw error, and at
    /// -60 it moves the eyes 0.090 m forward where the model predicts 0.042 m, about a real neck.</summary>
    static readonly Vector3 EyeOnNeck = new(0f, 0.15f, 0.08f);

    /// <summary>The neck form of <see cref="ScriptHead(Vector3, Quaternion)"/>: the head on the neck under eyes at
    /// <paramref name="eye"/> looking <paramref name="level"/>, turned and pitched to <paramref name="rotation"/> about
    /// that neck. Glances, head turns and the look-down pitches use it; other steps pitch about the eye.</summary>
    void ScriptHead(Vector3 eye, Quaternion level, Quaternion rotation) =>
        ScriptHead(eye - level * EyeOnNeck + rotation * EyeOnNeck, rotation);

    /// <summary>The level heading of the scripted head as it is held now.</summary>
    Quaternion HeadLevel() => Quaternion.LookRotation(Flat(headTurn * Vector3.forward));

    /// <summary>
    /// <c>LookDownShot(tag)</c>: the scripted head pitches on its neck to -45 over 0.2 s, holds 0.2 s,
    /// takes <see cref="ShotNow"/>, and comes back over 0.2 s. Its step back sits inside the band and it lasts under the
    /// walk's delay, so nothing follows. Needs a scripted head (<see cref="ScriptHead(Vector3, Quaternion)"/>).
    /// </summary>
    IEnumerator LookDownShot(string tag)
    {
        if (!headScripted)
        {
            stepExtras.Add($"look-down shot {tag}: no scripted head");
            yield break;
        }
        var at = headAt;
        var turn = headTurn;
        var level = HeadLevel();
        var eye = at + level * EyeOnNeck - turn * EyeOnNeck;
        var down = level * Quaternion.Euler(45f, 0f, 0f);
        float t0 = Now;
        while (Now - t0 < 0.2f)
        {
            ScriptHead(eye, level, Quaternion.Slerp(turn, down, (Now - t0) / 0.2f));
            yield return null;
        }
        ScriptHead(eye, level, down);
        yield return Wait(0.2f);
        yield return ShotNow(tag);
        t0 = Now;
        while (Now - t0 < 0.2f)
        {
            ScriptHead(eye, level, Quaternion.Slerp(down, turn, (Now - t0) / 0.2f));
            yield return null;
        }
        ScriptHead(at, turn);
    }

    void ReleaseHead()
    {
        if (!headScripted)
            return;
        headScripted = false;
        if (VRInput.TestOverride == headOverride)
            VRInput.TestOverride = finished ? null : applyHands;
    }

    IEnumerator PressJump()
    {
        Script(DomLeft).Primary = true;
        yield return null;
        yield return null;
        Script(DomLeft).Primary = false;
        yield return null;
    }

    static float Ease(float from, float to, float t) => Mathf.Lerp(from, to, Mathf.Clamp01(t));

    /// <summary><see cref="ExpectFeel"/> on each hand, for the whole-body impacts that go to both
    /// (BodyFeedback.FeelBoth: a landing that hurt, the bridge collapse); every other body cue goes to the off hand
    /// only (<see cref="ExpectFeelOff"/>). Checking one hand passed a cue lost on the other.</summary>
    IEnumerator ExpectFeelBoth(CueFeel feel, float since, float within)
    {
        yield return ExpectFeel(true, feel, since, within);
        if (!stepOk)
            yield break;
        string left = cueNote;
        yield return ExpectFeel(false, feel, since, within);
        if (stepOk)
            cueNote = $"L {left}, R {cueNote}";
    }

    /// <summary><see cref="ExpectFeel"/> on the off hand, the body channel, and none on the other
    /// (<see cref="NoFeel"/>): a body cue that still reached both hands fails.</summary>
    IEnumerator ExpectFeelOff(CueFeel feel, float since, float within)
    {
        bool off = VRInput.OffHandLeft;
        yield return ExpectFeel(off, feel, since, within);
        if (stepOk && !NoFeel(!off, feel, since))
            Fail($"{feel} on the {(off ? "right" : "left")} hand too: {cueNote}");
    }

    /// <summary>True when no <paramref name="feel"/> was recorded on that hand since <paramref name="since"/>; a
    /// recorded but undelivered pulse still counts as played.</summary>
    static bool NoFeel(bool left, CueFeel feel, float since) =>
        !CueLog.Capture.Felt(left, feel, since, out var why)
        && why.StartsWith("no ", StringComparison.Ordinal);

    /// <summary>The hand <paramref name="feel"/> reached since <paramref name="since"/>, or null when neither
    /// (<see cref="NoFeel"/>).</summary>
    static string FeltHand(CueFeel feel, float since) =>
        !NoFeel(true, feel, since) ? "left"
        : !NoFeel(false, feel, since) ? "right"
        : null;

    // ---------------------------------------------------------------- steps

    /// <summary>vr.140: with the body held still (<see cref="HoldBodyStill"/>), the head drifts 0.9 m back: before the 1 m
    /// recenter fade, the dominant hand (BodyFeedback.BodyHand) gets NotNow with a ring at the body's feet
    /// (LocomotionInput.WarnFar).</summary>
    IEnumerator RoomScaleBlockedStep()
    {
        if (LocomotionConfig.LeanRadiusSetting == null)
        {
            stepSkip = "player.locomotion not installed";
            yield break;
        }
        bodyRestore = ReleaseHead;
        HoldBodyStill();
        HeadFrame(out var head, out var forward, out _);
        var rot = VRInput.HeadRotation;
        float since = CueMark();
        float start = Now;
        while (Now - start < 1f)
        {
            ScriptHead(head - forward * Ease(0f, 0.9f, Now - start), rot);
            yield return null;
        }
        ScriptHead(head - forward * 0.9f, rot);
        yield return ExpectCue(DomLeft, DenyReason.NotNow, since, false, 1.5f, seen: false);
        string note = cueNote;
        start = Now;
        while (Now - start < 0.6f)
        {
            ScriptHead(head - forward * Ease(0.9f, 0f, (Now - start) / 0.6f), rot);
            yield return null;
        }
        ReleaseHead();
        LocomotionInput.BodyFollows = true;
        if (!stepOk)
            yield break;
        yield return Wait(1f);
        yield return StalledWalk(wall => bodyRestore += () => UnityEngine.Object.Destroy(wall));
        if (stepOk)
            stepNote = $"head 0.9 m from a body that cannot follow: {note}; {stalledNote}";
    }

    string stalledNote;

    /// <summary>vr.140, the path a player meets: the body follows, the head steps 0.7 m back (past the lean limit,
    /// short of 1 m) toward a hip-high wall just behind the body. The stance walk stalls against it
    /// (StanceWalk.Blocked, after StallSeconds of no progress, with more than the lean limit left), which gives the same NotNow at the feet and the
    /// one recenter fade (LocomotionInput.WarnFar, RecenterFade); the body stays on its side of the wall. The head
    /// passes over the wall, so the eye guard stays out of it. Releasing the head afterwards walks the body forward
    /// onto open ground, which the next settle warps home from.</summary>
    IEnumerator StalledWalk(Action<GameObject> placed)
    {
        var c = Character.localCharacter;
        HeadFrame(out var head, out var forward, out _);
        var rot = VRInput.HeadRotation;
        var back = -Flat(VRRig.Instance.Head.forward);
        var start = c.Center;
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        placed(wall);
        wall.name = "PeakXR_TestWallBehind";
        wall.layer = LayerMask.NameToLayer("Map");
        wall.transform.SetPositionAndRotation(
            // 0.45 m: run 49 put it at 0.6 and the body walked 0.36 m toward it before stalling, leaving the
            // head inside the 0.35 m lean radius, where a stall clears with no fade or NotNow (a lean, by design).
            c.data.groundPos
                + back * 0.45f
                + Vector3.up * 0.45f,
            Quaternion.LookRotation(back)
        );
        wall.transform.localScale = new Vector3(3f, 0.9f, 0.3f);
        Physics.SyncTransforms();
        yield return Wait(0.3f);
        float since = CueMark();
        float t0 = Now;
        float faded = 0f;
        float maxGap = 0f;
        bool everStalled = false;
        bool crouched = false;
        int drops = LocomotionInput.HeadAwayFrames;
        while (Now - t0 < 1f)
        {
            ScriptHead(head - forward * Ease(0f, 0.7f, Now - t0), rot);
            faded = Mathf.Max(faded, VRFade.Target);
            maxGap = Mathf.Max(maxGap, LocomotionInput.HeadOffBody);
            everStalled |= LocomotionInput.StanceBlocked;
            crouched |= c.data.isCrouching;
            yield return null;
        }
        ScriptHead(head - forward * 0.7f, rot);
        float stallBy = Now + 4f;
        while (
            Now < stallBy
            && !(
                faded > 0.5f
                && CueLog.Capture.Fired(DomLeft, DenyReason.NotNow, since, false, out _)
            )
        )
        {
            faded = Mathf.Max(faded, VRFade.Target);
            maxGap = Mathf.Max(maxGap, LocomotionInput.HeadOffBody);
            everStalled |= LocomotionInput.StanceBlocked;
            crouched |= c.data.isCrouching;
            yield return null;
        }
        float back0 = Vector3.Dot(c.Center - start, back);
        yield return ExpectCue(DomLeft, DenyReason.NotNow, since, false, 0.1f, seen: false);
        string cue = cueNote;
        // What the walk did, so a miss names its cause (a run failed with no numbers).
        string trail = F(
            $"head-body gap up to {maxGap:0.00} m, stalled {everStalled}, walk dropouts {LocomotionInput.HeadAwayFrames - drops}, crouched {crouched}, NotNow on the right {CueLog.Capture.Fired(false, DenyReason.NotNow, since, false, out _)}, on the left {CueLog.Capture.Fired(true, DenyReason.NotNow, since, false, out _)}, fade {faded:0.00}"
        );
        if (!stepOk)
            Note(trail);
        // The fade clears again once the recenter is done.
        yield return WaitFor(() => VRFade.Target <= 0f, 2f);
        bool cleared = VRFade.Target <= 0f;
        ReleaseHead();
        yield return Wait(2f);
        stalledNote = F(
            $"stalled walk: body {back0:0.00} m back toward the wall 0.45 m behind, cleared {cleared}, {trail}: {cue}"
        );
        if (!stepOk)
            yield break;
        if (!(faded > 0.5f) || !cleared || back0 > 0.6f)
            Fail(stalledNote);
    }

    /// <summary>Longest wait (s) from the last scripted look frame until player.look's override weight is under 0.1:
    /// <see cref="LookOverride.HoldTime"/> 0.2 plus <see cref="LookOverride.BlendTime"/> 0.6 plus 0.3 of slack.</summary>
    const float MaxBlendBack = 1.1f;

    /// <summary>vr.141: a scripted look 40 degrees to the right (what a frog tongue or the scoutmaster writes into
    /// lookValues) takes the heading; the ForcedLook rumble is stronger on the right hand. Once the look stops, the
    /// view blends back to the headset within <see cref="MaxBlendBack"/>.</summary>
    IEnumerator ForcedLookSideStep()
    {
        var c = Character.localCharacter;
        if (!ComfortEventsConfig.Haptics)
        {
            stepSkip = "comfort haptics off";
            yield break;
        }
        yield return ComfortQuiet();
        float at = ComfortEventsRuntime.LastAt;
        float baseYaw = c.data.lookValues.x;
        float weight = 0f;
        float start = Now;
        int i = 0;
        while (Now - start < 0.4f)
        {
            // Changing each frame, so player.look keeps reading it as another writer.
            c.data.lookValues = new Vector2(baseYaw + 40f + (i++ % 2) * 0.5f, c.data.lookValues.y);
            weight = Mathf.Max(weight, LookPatches.ScriptedLookWeight);
            yield return null;
        }
        // Timed from the last forced frame, while the rumble wait (1 s) runs: the view hands back to the headset.
        float released = Now;
        float blended = -1f;
        while (
            (ComfortEventsRuntime.LastAt <= at && Now - released <= 1f)
            || (blended < 0f && Now - released <= MaxBlendBack)
        )
        {
            if (blended < 0f && LookPatches.ScriptedLookWeight < 0.1f)
                blended = Now - released;
            yield return null;
        }
        if (blended < 0f && LookPatches.ScriptedLookWeight < 0.1f)
            blended = Now - released;
        float l = ComfortEventsRuntime.LastLeftAmplitude;
        float r = ComfortEventsRuntime.LastRightAmplitude;
        var back = blended < 0f ? F($"over {MaxBlendBack:0.0}") : F($"{blended:0.00}");
        var note = F(
            $"look weight {weight:0.00}, rumble left {l:0.00} right {r:0.00}, blended back in {back} s"
        );
        // The weight is player.look's verdict that the game's look took the heading: a rumble alone passed without it.
        if (ComfortEventsRuntime.LastAt <= at || !(r > l) || !(weight > 0.5f))
            Fail(note);
        else if (blended < 0f)
            Fail("the scripted look never blended back to the headset: " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.142: stick sprint latches in PeakXR's SprintMode Toggle and stops on release in Hold, under both of
    /// the game's Sprint input settings (3.1.0, CharacterMovement.cs:257-279; one pass on older games). Then, in the
    /// player's own mode, the bar emptied mid-sprint stops it (:263) and the wrist hand feels the NoStamina buzz, with
    /// no ring (the game's bar shows the rest).</summary>
    IEnumerator SprintOutStep()
    {
        var c = Character.localCharacter;
        bool move = OffLeft;
        bodyRestore = () =>
        {
            Script(move).Stick = Vector2.zero;
            Script(move).StickClick = false;
        };
        if (!SandboxActions.SetStamina(1f, 0f))
        {
            stepSkip = "sandbox stamina control unavailable (online?)";
            yield break;
        }
        var mode = LocomotionConfig.SprintModeSetting;
        if (mode == null)
        {
            stepSkip = "no Locomotion.SprintMode setting";
            yield break;
        }
        string savedMode = mode.Value;
        OnRestore(() => mode.Value = savedMode);
        bool gameSetting =
            AccessTools.TypeByName("SprintInputSetting") != null && GameHandler.Instance != null;
        int savedGame = gameSetting ? GameSprintMode() : 0;
        if (gameSetting)
            OnRestore(() => SetGameSprintMode(savedGame));
        foreach (string peak in new[] { "Toggle", "Hold" })
        {
            for (int game = 0; game < (gameSetting ? 2 : 1); game++)
            {
                mode.Value = peak;
                if (gameSetting)
                    SetGameSprintMode(game);
                string cell = gameSetting
                    ? $"PeakXR SprintMode {peak}, game Sprint input {(game == 0 ? "Hold" : "Toggle")}"
                    : $"PeakXR SprintMode {peak}";
                yield return SprintCell(c, move, peak == "Toggle", cell);
                if (!stepOk)
                    yield break;
            }
        }
        mode.Value = savedMode;
        if (gameSetting)
            SetGameSprintMode(savedGame);
        SandboxActions.SetStamina(1f, 0f);
        float started = CueMark();
        Script(move).Stick = new Vector2(0f, 1f);
        Script(move).StickClick = true;
        if (LocomotionConfig.SprintToggle)
        {
            yield return Wait(0.15f);
            Script(move).StickClick = false;
        }
        yield return WaitFor(() => c.data.isSprinting, 2f);
        bool sprinted = c.data.isSprinting;
        var from = c.Center;
        yield return Wait(0.5f);
        float speed = FlatDistance(c.Center, from) / 0.5f;
        // A sprint with stamina left is a success: nothing on the wrist hand.
        yield return ExpectNoCue(move, started, 0f);
        if (!stepOk)
            yield break;
        float since = CueMark();
        SandboxActions.SetStamina(0f, 0f);
        yield return WaitFor(() => !c.data.isSprinting, 1f);
        bool stopped = !c.data.isSprinting;
        if (!sprinted || !stopped)
        {
            Fail($"sprinted {sprinted} at {speed:0.0} m/s, stopped when empty {stopped}");
            yield break;
        }
        yield return ExpectBuzz(move, DenyReason.NoStamina, since, 1.5f);
        Script(move).Stick = Vector2.zero;
        Script(move).StickClick = false;
        if (stepOk)
            stepNote = $"sprint {speed:0.0} m/s, stopped empty: {cueNote}";
    }

    /// <summary>One vr.142 cell: full bar, stick forward and a stick click. Toggle releases the click and must still
    /// sprint 0.5 s after; Hold keeps it held and must stop within 1 s of the release.</summary>
    IEnumerator SprintCell(Character c, bool move, bool toggle, string cell)
    {
        SandboxActions.SetStamina(1f, 0f);
        Script(move).Stick = new Vector2(0f, 1f);
        Script(move).StickClick = true;
        if (toggle)
        {
            yield return Wait(0.15f);
            Script(move).StickClick = false;
        }
        float released = Now;
        yield return WaitFor(() => c.data.isSprinting, 2f);
        if (!c.data.isSprinting)
            Fail($"{cell}: no sprint within 2 s of the click");
        else if (toggle)
        {
            yield return Wait(Mathf.Max(0f, released + 0.5f - Now));
            if (!c.data.isSprinting)
                Fail($"{cell}: stopped within 0.5 s of the release (not latched)");
        }
        else
        {
            Script(move).StickClick = false;
            yield return WaitFor(() => !c.data.isSprinting, 1f);
            if (c.data.isSprinting)
                Fail($"{cell}: still sprinting 1.0 s after release");
        }
        Script(move).StickClick = false;
        Script(move).Stick = Vector2.zero;
        yield return WaitFor(() => !c.data.isSprinting, 1f);
        yield return Wait(0.3f);
    }

    /// <summary>The game's Sprint input setting (3.1.0) as an int. Kept out of line so older games never load the
    /// type.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int GameSprintMode() =>
        (int)GameHandler.Instance.SettingsHandler.GetSetting<SprintInputSetting>().Value;

    /// <summary>Sets the game's Sprint input setting for this step only: the property, not <c>SetValue</c>, so the
    /// player's settings file is never written (as <see cref="SetMicMode"/> does).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void SetGameSprintMode(int mode) =>
        Traverse
            .Create(GameHandler.Instance.SettingsHandler.GetSetting<SprintInputSetting>())
            .Property("Value")
            .SetValue((SprintInputSetting.InputMode)mode);

    /// <summary>vr.259: god mode's overfilled bar (infiniteStam lets regen pass the max, CharacterData.cs:447-451) is
    /// clamped back to the max (Character.cs:1651) the moment god mode goes off, so none of it reaches play without
    /// it. Run with god mode back on after.</summary>
    IEnumerator GodOffClampStep()
    {
        var c = Character.localCharacter;
        bodyRestore = () => SandboxActions.SetGodMode(true);
        if (!SandboxActions.SetGodMode(true))
        {
            stepSkip = "sandbox not active";
            yield break;
        }
        yield return null;
        c.data.currentStamina = c.GetMaxStamina() + 1f;
        float over = c.data.currentStamina;
        SandboxActions.SetGodMode(false);
        float after = c.data.currentStamina;
        float max = c.GetMaxStamina();
        var note = F(
            $"stamina {over:0.00} under god mode, {after:0.00} after it went off (max {max:0.00})"
        );
        if (after > max + 0.001f)
            Fail("overfill kept: " + note);
        else
            stepNote = note;
    }

    /// <summary>vr.154: a jump that spends the last of the stamina (JumpRpc's UseStamina, CharacterMovement.cs:671)
    /// gives the same NoStamina buzz at the wrist hand.</summary>
    IEnumerator JumpOutStep()
    {
        var c = Character.localCharacter;
        if (!SandboxActions.SetStamina(0.006f, 0f))
        {
            stepSkip = "sandbox stamina control unavailable (online?)";
            yield break;
        }
        int before = BodyFeedback.TakeOffs;
        float since = CueMark();
        // Resting regenerates (Character.cs:1329): a fresh spend keeps the bar at the set value until the jump.
        c.data.sinceUseStamina = 0f;
        yield return PressJump();
        float start = Now;
        while (Now - start < 0.5f && c.data.currentStamina >= 0.005f)
        {
            c.data.sinceUseStamina = 0f;
            yield return null;
        }
        if (BodyFeedback.TakeOffs == before)
        {
            Fail("the jump press did not take off");
            yield break;
        }
        yield return ExpectBuzz(OffLeft, DenyReason.NoStamina, since, 1.5f);
        if (stepOk)
            stepNote = $"stamina {c.data.currentStamina:0.000} after the jump: {cueNote}";
    }

    /// <summary>vr.143: a real crouch latches with no tick on either hand (the crouch tick is gone), the crouched
    /// walk covers about half the standing walk (CharacterMovement.cs:402), and standing up stays quiet too.</summary>
    IEnumerator CrouchWalkStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!BodyGestures.CrouchOn || rig.SeatedMode)
        {
            stepSkip = "Locomotion.PhysicalCrouch off or seated mode";
            yield break;
        }
        bool move = OffLeft;
        bodyRestore = () =>
        {
            Script(move).Stick = Vector2.zero;
            ReleaseHead();
        };
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float standing = XRRuntimeInfo.FloorTracking
            ? eye
            : HeightCalibration.DefaultStandingEyeHeight;
        if (!FaceOpen(c, rig, 6f, out string obstacle))
        {
            SetupSkip("no heading with 6 m of open ground: " + obstacle);
            yield break;
        }
        yield return Wait(0.5f);
        var head = VRInput.HeadPosition;
        var rot = VRInput.HeadRotation;

        float walked = 0f;
        yield return Walk(c, move, 1f, d => walked = d);
        yield return Wait(0.6f);

        float since = CueMark();
        ScriptHead(new Vector3(head.x, eye - standing * 0.4f, head.z), rot);
        yield return WaitFor(() => c.data.isCrouching, 2f);
        if (!c.data.isCrouching)
        {
            Fail("the head held low did not crouch");
            yield break;
        }
        yield return Wait(1f);
        if (FeltHand(CueFeel.Contact, since) is string crouchTick)
        {
            Fail($"the crouch ticked the {crouchTick} hand");
            yield break;
        }
        float crouched = 0f;
        yield return Walk(c, move, 1f, d => crouched = d);
        since = CueMark();
        ScriptHead(head, rot);
        yield return WaitFor(() => !c.data.isCrouching, 2f);
        yield return Wait(1f);
        if (FeltHand(CueFeel.Contact, since) is string standTick)
            Fail($"standing up ticked the {standTick} hand");
        ReleaseHead();
        float ratio = walked > 0.01f ? crouched / walked : 0f;
        var note =
            $"walked {walked:0.00} m standing, {crouched:0.00} m crouched (x{ratio:0.00}), ahead: {Ahead(c, rig)}";
        if (!stepOk)
            yield break;
        if (ratio < 0.3f || ratio > 0.75f)
            Fail(note);
        else
            stepNote = note;
    }

    /// <summary>vr.241: crouch-walking past the long-crouch wait (shortened to 1 s here, 10 s in play) shows one
    /// coaching ring (Coach) with the recenter hint on the off hand; walking on in the same crouch shows no second.</summary>
    IEnumerator LongCrouchHintStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!BodyGestures.CrouchOn || rig.SeatedMode)
        {
            stepSkip = "Locomotion.PhysicalCrouch off or seated mode";
            yield break;
        }
        bool move = OffLeft;
        var rule = BodyGestures.LongCrouchRule;
        float wasSeconds = rule.Seconds;
        bodyRestore = () =>
        {
            rule.Seconds = wasSeconds;
            Script(move).Stick = Vector2.zero;
            ReleaseHead();
        };
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float standing = XRRuntimeInfo.FloorTracking
            ? eye
            : HeightCalibration.DefaultStandingEyeHeight;
        if (!FaceOpen(c, rig, 6f, out string obstacle))
        {
            SetupSkip("no heading with 6 m of open ground: " + obstacle);
            yield break;
        }
        yield return Wait(0.5f);
        var head = VRInput.HeadPosition;
        var rot = VRInput.HeadRotation;
        rule.Seconds = 1f;
        ScriptHead(new Vector3(head.x, eye - standing * 0.4f, head.z), rot);
        yield return WaitFor(() => c.data.isCrouching, 2f);
        if (!c.data.isCrouching)
        {
            Fail("the head held low did not crouch");
            yield break;
        }
        int before = BodyGestures.LongCrouchHints;
        float since = CueMark();
        float walked = 0f;
        yield return Walk(c, move, 2f, d => walked = d);
        if (BodyGestures.LongCrouchHints != before + 1)
        {
            Fail(
                $"{BodyGestures.LongCrouchHints - before} hints after a 2 s crouched walk ({walked:0.00} m)"
            );
            yield break;
        }
        yield return ExpectCue(VRInput.OffHandLeft, DenyReason.Coach, since, 3f, seen: false);
        if (!stepOk)
            yield break;
        var note = cueNote;
        yield return Walk(c, move, 1.5f, _ => { });
        if (BodyGestures.LongCrouchHints != before + 1)
            Fail("a second hint in the same crouch");
        else
            stepNote = $"one hint after {walked:0.00} m crouched: {note}";
    }

    /// <summary>Turns the rig toward the nearest heading with <paramref name="meters"/> of open ground at hip and
    /// knee height (the move stick walks where the head looks).</summary>
    static bool FaceOpen(Character c, VRRig rig, float meters, out string blocked)
    {
        var facing = Flat(rig.Head.forward);
        blocked = null;
        for (int i = 0; i < 16; i++)
        {
            float turn = (i + 1) / 2 * 22.5f * (i % 2 == 0 ? 1f : -1f);
            var dir = Quaternion.Euler(0f, turn, 0f) * facing;
            if (
                Physics.SphereCast(
                    c.Center,
                    0.3f,
                    dir,
                    out var hit,
                    meters,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                || Physics.SphereCast(
                    c.Center + Vector3.down * 0.6f,
                    0.25f,
                    dir,
                    out hit,
                    meters,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                blocked ??= hit.collider.name;
                continue;
            }
            rig.RotateYaw(turn);
            return true;
        }
        return false;
    }

    /// <summary>What stands within 0.8 m ahead of the body, for a step's note.</summary>
    static string Ahead(Character c, VRRig rig) =>
        Physics.SphereCast(
            c.Center + Vector3.down * 0.3f,
            0.3f,
            Flat(rig.Head.forward),
            out var hit,
            0.8f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        )
            ? $"{hit.collider.name} at {hit.distance:0.00} m"
            : "open";

    /// <summary>The move stick forward for <paramref name="seconds"/>; reports the flat distance walked.</summary>
    IEnumerator Walk(Character c, bool move, float seconds, Action<float> walked)
    {
        var from = c.Center;
        Script(move).Stick = new Vector2(0f, 1f);
        yield return Wait(seconds);
        Script(move).Stick = Vector2.zero;
        walked(FlatDistance(c.Center, from));
        yield return Wait(0.4f);
    }

    /// <summary>vr.144: the jump button takes off within 0.3 s with no take-off tick; pressed again before the game
    /// allows another (sinceJump under 0.3 s, CharacterMovement.cs:412), it refuses with the TooSoon buzz, no ring.</summary>
    IEnumerator JumpStep()
    {
        var c = Character.localCharacter;
        int before = BodyFeedback.TakeOffs;
        float since = CueMark();
        float pressed = Now;
        yield return PressJump();
        yield return WaitFor(() => BodyFeedback.TakeOffs > before, 0.5f);
        float took = Now - pressed;
        if (BodyFeedback.TakeOffs == before || took > 0.3f)
        {
            Fail($"took off {BodyFeedback.TakeOffs > before} after {took:0.00} s");
            yield break;
        }
        // Ends at most 0.45 s after the press; a landing feel needs 0.5 s airborne (BodyFeedback.Landing): none in it.
        yield return Wait(0.15f);
        if (FeltHand(CueFeel.Contact, since) is string ticked)
        {
            Fail($"take-off tick on the {ticked} hand");
            yield break;
        }
        string takeOff = "no take-off tick";
        yield return WaitFor(() => !c.data.chargingJump, 0.5f);
        int airborne = BodyFeedback.TakeOffs;
        since = CueMark();
        yield return PressJump();
        yield return ExpectBuzz(DomLeft, DenyReason.TooSoon, since, 1f);
        if (stepOk && BodyFeedback.TakeOffs != airborne)
            Fail("the second press jumped again");
        else if (stepOk)
            stepNote = $"took off in {took:0.00} s ({takeOff}); second press: {cueNote}";
    }

    /// <summary>
    /// vr.155: with <c>Locomotion.HopToJump</c> on, standing up fast out of a crouch and looking down then back up
    /// (both with the arms lifting) do not jump; arms swung up while the head rises above standing do, with no
    /// take-off tick.
    /// </summary>
    IEnumerator HopStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var setting = BodyGestures.HopSetting;
        if (setting == null || rig.SeatedMode)
        {
            stepSkip = "player.locomotion not installed or seated mode";
            yield break;
        }
        bool was = setting.Value;
        bodyRestore = () =>
        {
            setting.Value = was;
            ReleaseHead();
        };
        setting.Value = true;
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float standing = XRRuntimeInfo.FloorTracking
            ? eye
            : HeightCalibration.DefaultStandingEyeHeight;
        HeadFrame(out var head0, out _, out var right);
        var head = new Vector3(head0.x, eye, head0.z);
        var rot = VRInput.HeadRotation;
        HeadFrame(out var h, out var forward, out _);
        var restLeft = Rest(h, forward, -right).Position;
        var restRight = Rest(h, forward, right).Position;
        int before = BodyFeedback.TakeOffs;

        // Up out of a deep crouch, arms swinging up, ending 2 cm above standing.
        ScriptHead(head + Vector3.down * standing * 0.4f, rot);
        yield return WaitFor(() => c.data.isCrouching, 2f);
        yield return Wait(0.5f);
        float start = Now;
        while (Now - start < 0.6f)
        {
            float t = (Now - start) / 0.35f;
            ScriptHead(head + Vector3.up * Ease(-standing * 0.4f, 0.02f, t), rot);
            SetHand(true, restLeft + Vector3.up * Ease(0f, 0.5f, t));
            SetHand(false, restRight + Vector3.up * Ease(0f, 0.5f, t));
            yield return null;
        }
        yield return RestHands(head, rot, restLeft, restRight);
        bool standUpJumped = BodyFeedback.TakeOffs != before;

        // Look 60 degrees down, then back up quickly, overshooting 5 cm, hands lifting.
        start = Now;
        while (Now - start < 1.3f)
        {
            float s = Now - start;
            float down = Ease(0f, 1f, s / 0.3f) - Ease(0f, 1f, (s - 0.8f) / 0.15f);
            ScriptHead(
                head + Vector3.up * (-0.06f * down + 0.05f * Ease(0f, 1f, (s - 0.9f) / 0.1f)),
                Quaternion.AngleAxis(60f * down, right) * rot
            );
            float lift = Ease(0f, 0.4f, (s - 0.8f) / 0.15f);
            SetHand(true, restLeft + Vector3.up * lift);
            SetHand(false, restRight + Vector3.up * lift);
            yield return null;
        }
        yield return RestHands(head, rot, restLeft, restRight);
        bool lookJumped = BodyFeedback.TakeOffs != before;

        // The hop: arms up 0.45 m in 0.2 s, the head 0.1 m above standing 0.05 s later.
        int hopBefore = BodyFeedback.TakeOffs;
        int landed = BodyFeedback.Landings;
        float since = CueMark();
        start = Now;
        while (Now - start < 0.6f)
        {
            float s = Now - start;
            ScriptHead(head + Vector3.up * Ease(0f, 0.1f, (s - 0.05f) / 0.2f), rot);
            SetHand(true, restLeft + Vector3.up * Ease(0f, 0.45f, s / 0.2f));
            SetHand(false, restRight + Vector3.up * Ease(0f, 0.45f, s / 0.2f));
            yield return null;
        }
        yield return WaitFor(() => BodyFeedback.TakeOffs > hopBefore, 0.5f);
        bool hopped = BodyFeedback.TakeOffs > hopBefore;
        // Checked before the rest, ahead of any landing; a landing counted already leaves it inconclusive.
        bool landedFirst = BodyFeedback.Landings != landed;
        string ticked = landedFirst ? null : FeltHand(CueFeel.Contact, since);
        yield return RestHands(head, rot, restLeft, restRight);
        ReleaseHead();
        setting.Value = was;
        var note =
            $"stand-up jumped {standUpJumped}, look-down jumped {lookJumped}, hop jumped {hopped}";
        if (landedFirst)
            note += "; take-off tick unchecked (landed before the check)";
        if (standUpJumped || lookJumped || !hopped)
            Fail(note);
        else if (ticked != null)
            Fail($"{note}; take-off tick on the {ticked} hand");
        else
            stepNote = note;
    }

    IEnumerator RestHands(Vector3 head, Quaternion rot, Vector3 restLeft, Vector3 restRight)
    {
        ScriptHead(head, rot);
        SetHand(true, restLeft);
        SetHand(false, restRight);
        yield return Wait(1f);
    }

    /// <summary>
    /// vr.158 (D1): arm-swing sprint ignores gestures. Running swings with the stick idle do not sprint, and
    /// clapping-like sideways swings with the stick forward do not either; a running swing while walking does.
    /// </summary>
    IEnumerator SwingStillStep()
    {
        var c = Character.localCharacter;
        var setting = BodyGestures.ArmSwingSetting;
        if (setting == null)
        {
            stepSkip = "player.locomotion not installed";
            yield break;
        }
        bool was = setting.Value;
        bool move = OffLeft;
        bodyRestore = () =>
        {
            setting.Value = was;
            Script(move).Stick = Vector2.zero;
        };
        setting.Value = true;
        HeadFrame(out var head, out var forward, out var right);
        var restLeft = Rest(head, forward, -right).Position;
        var restRight = Rest(head, forward, right).Position;
        bool still = false,
            clap = false,
            run = false;
        // The negatives read the gesture's own verdict: with the stick idle the game never sprints anyway
        // (CharacterMovement.cs:263 needs movementInput.y), so isSprinting passed a detector that fired standing still.
        yield return SwingFor(restLeft, restRight, forward, 1.5f, (_, s) => still |= s);
        Script(move).Stick = new Vector2(0f, 1f);
        yield return SwingFor(restLeft, restRight, right, 1.5f, (_, s) => clap |= s);
        // A player starts a sprint with stamina to spend: vr.154 just before leaves the bar at 0, and god mode's
        // refill is not this step's to rely on (run 50 walked at 1.9 m/s with no sprint at all).
        float staminaBefore = c.data.currentStamina;
        if (staminaBefore < 0.5f)
            SandboxActions.SetStamina(1f, 0f);
        bool swungRun = false,
            sprinted = false;
        yield return SwingFor(
            restLeft,
            restRight,
            forward,
            1.5f,
            (p, s) =>
            {
                run |= p && s;
                swungRun |= s;
                sprinted |= p;
            }
        );
        float speed = c.data.avarageVelocity.magnitude;
        Script(move).Stick = Vector2.zero;
        SetHand(true, restLeft);
        SetHand(false, restRight);
        setting.Value = was;
        yield return Wait(0.5f);
        var note =
            $"swing gesture standing still {still}, swinging sideways {clap}, sprinting on a running swing {run} (speed {speed:0.0} m/s; gesture seen {swungRun}, sprint seen {sprinted}, stamina {staminaBefore:0.00} before)";
        if (still || clap || !run)
            Fail(note);
        else
            stepNote = note;
    }

    /// <summary>Alternating swings of 0.25 m at 1.6 Hz along <paramref name="axis"/>; reports sprinting and
    /// <see cref="BodyGestures.Swinging"/> every frame.</summary>
    IEnumerator SwingFor(
        Vector3 restLeft,
        Vector3 restRight,
        Vector3 axis,
        float seconds,
        Action<bool, bool> sprint
    )
    {
        var c = Character.localCharacter;
        float start = Now;
        while (Now - start < seconds)
        {
            float z = 0.25f * Mathf.Sin(2f * Mathf.PI * 1.6f * (Now - start));
            SetHand(true, restLeft + axis * z);
            SetHand(false, restRight - axis * z);
            sprint(c.data.isSprinting, BodyGestures.Swinging);
            yield return null;
        }
    }

    /// <summary>vr.145: a 12 m drop (god mode off): fall danger pulses build on the off hand before the game's fall
    /// damage time, and the landing thump is strong (0.35 felt or more): on both hands when the landing hurt, else on
    /// the off hand.</summary>
    IEnumerator LandingStep()
    {
        var c = Character.localCharacter;
        if (Physics.Raycast(c.Center, Vector3.up, 13f, HelperFunctions.terrainMapMask))
        {
            SetupSkip("no open sky above the spawn");
            yield break;
        }
        SandboxActions.SetGodMode(false);
        int landings = BodyFeedback.Landings;
        float since = CueMark();
        warpedForProp = true;
        SandboxActions.Warp(c, c.Center + Vector3.up * 12f);
        yield return WaitFor(() => !c.warping && !c.data.isGrounded, 2f);
        yield return WaitFor(() => BodyFeedback.Landings > landings, 8f);
        if (BodyFeedback.Landings == landings)
        {
            Fail("never landed");
            yield break;
        }
        float thump = BodyFeedback.LastLanding;
        var hands = BodyFeedback.LastLandingHands;
        yield return ExpectFeelOff(CueFeel.Danger, since, 0.1f);
        if (!stepOk)
            yield break;
        string danger = cueNote;
        if (hands == BodyHands.Both)
            yield return ExpectFeelBoth(CueFeel.Contact, since, 0.5f);
        else if (hands == BodyHands.Off)
            yield return ExpectFeelOff(CueFeel.Contact, since, 0.5f);
        else
            Fail($"the landing went to no hand (thump {thump:0.00})");
        if (!stepOk)
            yield break;
        float injury = c.refs.afflictions.GetCurrentStatus(STATUS.Injury);
        SandboxActions.ClearStatus(STATUS.Injury);
        var note = $"thump {thump:0.00} on {hands} hands, injury {injury:0.00}, danger: {danger}";
        if (thump < 0.35f)
            Fail(note);
        else
            stepNote = note;
        yield return WaitFor(() => c.data.currentRagdollControll > 0.9f, 5f);
    }

    /// <summary>
    /// vr.146: a body on ground steeper than the game's max angle (CharacterMovement.maxAngle, :130) slides: the
    /// game resets sinceFallSlide from its hip ray (:900-919), the body leaves the ground and moves down, and the
    /// dominant hand feels the TooSteep buzz once, no ring (BodyFeedback, <see cref="SlideCue"/>). The slope is a placed slab on the Map
    /// layer 6 degrees past the limit, so the slide is the game's own and nothing lodges the body (run 35: the plane
    /// hull's 52 degree face registered the flag but held the body still). The note says what the body did.
    /// </summary>
    IEnumerator SlopeStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        float limit = Framework.GameMember.Field<CharacterMovement, float>("maxAngle")(
            c.refs.movement
        );
        float angle = limit + 6f;
        var forward = Flat(rig.Head.forward);
        var right = Vector3.Cross(Vector3.up, forward);
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bodyRestore = () =>
        {
            if (slab != null)
                UnityEngine.Object.Destroy(slab);
        };
        slab.name = "PeakXR_TestSlope";
        slab.layer = LayerMask.NameToLayer("Map");
        // 8 m long, falling away from the player: its high end 4 m up, clear of the beach.
        var centre = c.Center + forward * 6f + Vector3.up * 2.5f;
        slab.transform.SetPositionAndRotation(
            centre,
            Quaternion.AngleAxis(angle, right) * Quaternion.LookRotation(forward)
        );
        slab.transform.localScale = new Vector3(3f, 0.4f, 8f);
        Physics.SyncTransforms();
        if (
            !Terrain(centre + Vector3.up * 6f, Vector3.down, 8f, out var top)
            || top.collider.gameObject != slab
        )
        {
            Fail("the test slope is not the first thing under its centre");
            yield break;
        }
        float tilt = Vector3.Angle(Vector3.up, top.normal);
        float since = CueMark();
        warpedForProp = true;
        // The warp moves Character.Center (about the hip) there (Character.cs:1954-2007): lifted by the standing hip
        // height so the feet, not the hip, meet the slope and the hip ray finds it (run 34).
        float stand = Mathf.Clamp(c.Center.y - c.data.groundPos.y, 0.7f, 1.5f);
        SandboxActions.Warp(c, top.point + Vector3.up * stand);
        float minSlide = float.PositiveInfinity;
        float maxDown = 0f;
        int frames = 0,
            airborne = 0;
        float start = Now;
        while (
            Now - start < 4f && !CueLog.Capture.Buzzed(DomLeft, DenyReason.TooSteep, since, out _)
        )
        {
            // Warping frames count too: the warp's settling wait (Character.cs:2008) lets physics run, and run 36's
            // slide and cue both came then, while a gate on c.warping saw "0 slide frames" and failed a cue that fired.
            minSlide = Mathf.Min(minSlide, c.data.sinceFallSlide);
            if (c.data.sinceFallSlide < 0.1f)
            {
                frames++;
                if (!c.data.isGrounded)
                    airborne++;
                maxDown = Mathf.Max(maxDown, -c.data.avarageVelocity.y);
            }
            yield return null;
        }
        string where =
            $"slope {tilt:0} degrees (limit {limit:0}), slide started {minSlide < 0.1f}, "
            + $"off the ground {airborne} of {frames} slide frames, down up to {maxDown:0.0} m/s";
        yield return ExpectBuzz(DomLeft, DenyReason.TooSteep, since, 0.5f);
        if (stepOk)
            stepNote = $"{where}: {cueNote}";
        else
            Note(minSlide < 0.1f ? where : where + ": the game never registered a slide");
        UnityEngine.Object.Destroy(slab);
        yield return WaitFor(() => c.data.isGrounded, 4f);
    }

    /// <summary>vr.148: a 2 s ragdoll (RPCA_Fall, Character.cs:1792): when control returns past 0.9 the off hand gets
    /// the footing tick, and the stick walks again. Its stance clause <c>vr.148-return</c>: no stance walk within 2 s of
    /// the return and the drawn eyes on the view (I3) within 6 s. The view stays in the own eyes through the tumble
    /// (Camera.DetachOnRagdoll off), so the return is no placement behind black and the whole-step I2 judges it like any
    /// other motion. The I4 baseline is taken standing before the fall; lying is never a rest.</summary>
    IEnumerator GetUpStep()
    {
        var c = Character.localCharacter;
        yield return StanceJudges.Baseline();
        float since = CueMark();
        c.photonView.RPC("RPCA_Fall", RpcTarget.All, 2f, 0f);
        yield return WaitFor(() => c.data.currentRagdollControll < 0.5f, 1f);
        yield return WaitFor(() => c.data.currentRagdollControll > 0.9f, 6f);
        var back = StanceSampler.Open();
        float returned = Now;
        yield return ExpectFeelOff(CueFeel.Contact, since, 1f);
        if (!stepOk)
            yield break;
        string tick = cueNote;
        yield return WaitFor(() => Now - returned >= 2f, 2f);
        int walks = back.Pushes;
        yield return WaitFor(() => StanceSampler.AtRest, Mathf.Max(0f, 6f - (Now - returned)));
        StanceSampler.Close(back);
        float eyes = StanceJudges.EyesOff(c, out float facing);
        float most = StanceJudges.EyesLimit(false);
        var fails = new List<string>();
        var notes = new List<string>();
        StanceJudges.Judge(
            "vr.148-return",
            walks == 0 && eyes <= most,
            F(
                $"{walks} pushes in 2 s, drawn eyes {eyes:0.000} m off the view {Now - returned:0.0} s after the return ({(StanceSampler.AtRest ? "at rest" : "not at rest")}, facing {facing:0} deg off)"
            ),
            F($"0 pushes, {most:0.00} m"),
            fails,
            notes,
            back
        );
        float walked = 0f;
        yield return Walk(c, OffLeft, 0.8f, d => walked = d);
        notes.Insert(0, $"walked {walked:0.00} m after getting up; {tick}");
        if (walked < 0.3f)
            fails.Insert(0, $"walked {walked:0.00} m after getting up");
        Conclude(fails, notes);
    }

    /// <summary>vr.149: knockbacks from the right (RPCA_AddForceAtPosition, Character.cs:460, applied locally) rumble
    /// the right hand harder than the left, and a harder push rumbles harder: a light 150 then a heavy 450 (vanilla
    /// hits run 200 to 500+). shortcut: the game's knockback RPC is called as a mob or bonk sends it; no attacker
    /// offline.</summary>
    IEnumerator KnockbackSideStep()
    {
        var c = Character.localCharacter;
        if (!ComfortEventsConfig.Haptics)
        {
            stepSkip = "comfort haptics off";
            yield break;
        }
        float lightL = 0f,
            lightR = 0f,
            heavyL = 0f,
            heavyR = 0f;
        bool felt = true;
        yield return Knock(c, 150f, (ok, l, r) => (felt, lightL, lightR) = (felt && ok, l, r));
        yield return Knock(c, 450f, (ok, l, r) => (felt, heavyL, heavyR) = (felt && ok, l, r));
        var note = F(
            $"push 150: rumble left {lightL:0.00} right {lightR:0.00}; push 450: left {heavyL:0.00} right {heavyR:0.00}"
        );
        if (!felt || !(lightR > lightL) || !(heavyR > heavyL) || !(heavyR > lightR))
            Fail(note);
        else
            stepNote = note;
    }

    /// <summary>One knockback of <paramref name="force"/> from the head's right, once the comfort rumble is quiet
    /// (<see cref="ComfortQuiet"/>); reports the first rumble after it (false when none came within 1 s), then waits
    /// for the body to get back up and the rumble to end.</summary>
    static IEnumerator Knock(Character c, float force, Action<bool, float, float> result)
    {
        yield return ComfortQuiet();
        float at = ComfortEventsRuntime.LastAt;
        var right = Flat(VRRig.Instance.Head.right);
        c.RPCA_AddForceAtPosition(-right * force, c.Center + right, 2f);
        yield return WaitFor(() => ComfortEventsRuntime.LastAt > at, 1f);
        result(
            ComfortEventsRuntime.LastAt > at,
            ComfortEventsRuntime.LastLeftAmplitude,
            ComfortEventsRuntime.LastRightAmplitude
        );
        yield return WaitFor(() => c.data.currentRagdollControll > 0.9f, 4f);
        yield return Wait(0.5f);
    }

    /// <summary>Waits out the comfort rumble's minimum gap (1.5 s since the last one) and its episode quiet (1 s since
    /// the last ask), so the next event can rumble; bounded, so a scene that keeps asking runs on and fails.</summary>
    static IEnumerator ComfortQuiet() =>
        WaitFor(
            () =>
                CueMark() - ComfortEventsRuntime.LastAt >= 1.6f
                && CueMark() - ComfortEventsRuntime.LastHapticAskAt >= 1.1f,
            2.5f
        );

    /// <summary>vr.150: statuses over the top (Injury 1) start passOutValue rising (Character.cs:1091): danger
    /// pulses on the off hand before the pass-out. Cleared again before it completes.</summary>
    IEnumerator PrePassOutStep()
    {
        var c = Character.localCharacter;
        float since = CueMark();
        if (!SandboxActions.AddStatus(STATUS.Injury, 1f))
        {
            SetupSkip("the game refused the status (airport?)");
            yield break;
        }
        yield return ExpectFeelOff(CueFeel.Danger, since, 3f);
        float value = c.data.passOutValue;
        SandboxActions.ClearStatus(STATUS.Injury);
        yield return WaitFor(() => c.data.passOutValue < 0.01f || c.data.passedOut, 6f);
        if (c.data.passedOut)
        {
            SandboxActions.Revive();
            yield return WaitFor(() => !c.data.passedOut, 6f);
        }
        if (stepOk)
            stepNote = $"passOutValue {value:0.00}: {cueNote}";
    }

    /// <summary>vr.147: the campfire morale boost (the game's MoraleBoost.SpawnMoraleBoost, MoraleBoost.cs:7, which
    /// Campfire.cs:191 and the Scoutmaster's bugle call; it reaches StaminaBar.PlayMoraleBoost, StaminaBar.cs:223,
    /// through Character.MoraleBoost, Character.cs:1635) shows the game's own MORALEBOOST word in VR, as in flat play,
    /// and the bar gains the boost's extra stamina. shortcut: the boost is spawned at the body instead of lighting a
    /// campfire (the run reaches one only at a segment's end); upgrade once a step lights one.</summary>
    IEnumerator MoraleGlowStep()
    {
        var c = Character.localCharacter;
        var gui = GUIManager.instance;
        var bar = gui != null ? gui.bar : null;
        if (bar == null)
        {
            stepSkip = "no stamina bar";
            yield break;
        }
        float extra = c.data.extraStamina;
        bool boosted = MoraleBoost.SpawnMoraleBoost(c.Center, 5f, 0.1f, 0f);
        // The word stays up about 2.5 s (StaminaBar.cs:230-251).
        yield return Wait(0.5f);
        bool word = bar.moraleBoostText != null && bar.moraleBoostText.enabled;
        yield return ShotAt(
            "vr-147-morale",
            (bar.moraleBoostText != null ? bar.moraleBoostText.transform : bar.transform).position
        );
        // At the cap (1, Character.cs:1675) there is nothing left to add.
        bool gained = c.data.extraStamina > extra + 0.05f || extra > 0.9f;
        var note =
            $"boost spawned {boosted}, word shown {word}, extra stamina {extra:0.00} to {c.data.extraStamina:0.00}";
        if (!boosted || !word || !gained)
            Fail(note);
        else
            stepNote = note;
        // The word types in a letter at a time (StaminaBar.cs:237-245); whole by about 0.6 s, gone at 2.5 s.
        yield return Wait(0.6f);
        yield return ShotAt(
            "vr-147-morale-full",
            (bar.moraleBoostText != null ? bar.moraleBoostText.transform : bar.transform).position
        );
    }

    /// <summary>vr.153: passed out solo, the only body to watch is your own: its nameplate shows, without the hotbar
    /// row (that goes on a friend's plate only, SpectateView.MoveRow), and a spectate flick refuses with CantSwitch
    /// at the flicking hand (MainCameraMovement.HandleSpecSelection, :189).</summary>
    IEnumerator SpectateSingleStep()
    {
        var c = Character.localCharacter;
        if (PhotonNetwork.PlayerList.Length > 1)
        {
            stepSkip = "not solo";
            yield break;
        }
        bool dom = DomLeft;
        bodyRestore = () =>
        {
            Script(dom).Stick = Vector2.zero;
            if (c != null && c.data.fullyPassedOut)
                SandboxActions.Revive();
        };
        if (!SandboxActions.PassOut())
        {
            stepSkip = "sandbox pass-out unavailable";
            yield break;
        }
        yield return WaitFor(() => c.data.fullyPassedOut, 6f);
        if (!c.data.fullyPassedOut)
        {
            Fail("did not pass out");
            yield break;
        }
        yield return Wait(0.5f);
        bool plateOn =
            SpatialFeature.Settings != null && SpatialFeature.Settings.SpectateOnPlayer.Value;
        if (plateOn)
            yield return WaitFor(() => SpectateView.PlateRect != null, 2f);
        var plateRect = SpectateView.PlateRect;
        if (plateOn && plateRect == null)
        {
            Fail("no spectate nameplate");
            yield break;
        }
        // The row moves onto a friend's plate unless ui.world put it on the wrist; watching yourself it stays off.
        var gui = GUIManager.instance;
        var cell = gui != null && gui.items != null && gui.items.Length > 0 ? gui.items[0] : null;
        var wrist = HudSplit.WristRoot;
        bool friend = MainCameraMovement.specCharacter != c;
        if (
            plateRect != null
            && cell != null
            && !(wrist != null && cell.transform.IsChildOf(wrist))
            && cell.transform.IsChildOf(plateRect) != friend
        )
        {
            Fail(
                friend
                    ? "hotbar row not on the friend's nameplate"
                    : "own hotbar row on the nameplate"
            );
            yield break;
        }
        bool handLeft = dom;
        if (
            ControllerLabels.ForAction(
                VRAction.SpectateNext,
                dom,
                LocalHold.ItemInLeftHand,
                out var actionLeft,
                out _
            )
        )
            handLeft = actionLeft;
        float since = CueMark();
        Script(dom).Stick = new Vector2(0f, 1f);
        yield return Wait(0.3f);
        Script(dom).Stick = Vector2.zero;
        yield return ExpectCue(handLeft, DenyReason.CantSwitch, since, false, 1.5f, seen: false);
        string note = cueNote;
        // After the flick, so aiming the view cannot disturb it.
        if (plateRect != null)
            yield return ShotAt("vr-153-spectate-plate", plateRect.position);
        SandboxActions.Revive();
        yield return WaitFor(() => !c.data.passedOut && !c.data.fullyPassedOut, 6f);
        if (stepOk)
            stepNote = note;
    }

    // ---------------------------------------------------------------- WP3 gaps

    /// <summary>vr.157: passed out solo, pointing at nobody and pulling the trigger refuses with CantSwitch at the
    /// pointing hand (LocomotionInput.PointToWatch). Picking a teammate needs company: the MP run covers it.</summary>
    IEnumerator SpectatePointStep()
    {
        var c = Character.localCharacter;
        if (PhotonNetwork.PlayerList.Length > 1)
        {
            stepSkip = "not solo";
            yield break;
        }
        bool dom = DomLeft;
        bodyRestore = () =>
        {
            Script(dom).Trigger = 0f;
            if (c != null && c.data.fullyPassedOut)
                SandboxActions.Revive();
        };
        if (!SandboxActions.PassOut())
        {
            stepSkip = "sandbox pass-out unavailable";
            yield break;
        }
        yield return WaitFor(() => c.data.fullyPassedOut, 6f);
        if (!c.data.fullyPassedOut)
        {
            Fail("did not pass out");
            yield break;
        }
        yield return Wait(0.5f);
        HeadFrame(out var head, out _, out var right);
        // Straight up: no teammate there.
        SetHand(dom, head + (dom ? -right : right) * 0.2f + Vector3.up * 0.3f);
        Script(dom).Rotation = HandLook(Vector3.up, Vector3.forward);
        yield return Wait(0.2f);
        float since = CueMark();
        Script(dom).Trigger = 1f;
        yield return Wait(0.2f);
        Script(dom).Trigger = 0f;
        yield return ExpectCue(dom, DenyReason.CantSwitch, since, false, 1.5f, seen: false);
        string note = cueNote;
        SandboxActions.Revive();
        yield return WaitFor(() => !c.data.passedOut && !c.data.fullyPassedOut, 6f);
        if (stepOk)
            stepNote = "pointing at nobody: " + note;
    }

    /// <summary>
    /// vr.156: the head leaning toward rock (the body held, <see cref="HoldBodyStill"/>) gets one contact tick within 0.3 m of
    /// it, before any fade: on the off hand for rock ahead, none on the other, once per approach. The wall is placed
    /// 0.95 m ahead of the head itself (run 37: walking up to the sandbox wall timed out and the lean ended out of
    /// range), so the lean alone closes the gap.
    /// </summary>
    IEnumerator HeadNearWallStep()
    {
        var rig = VRRig.Instance;
        if (LocomotionConfig.LeanRadiusSetting == null)
        {
            stepSkip = "player.locomotion not installed";
            yield break;
        }
        if (!BodyGestures.WallTouchOn)
        {
            stepSkip = "Interaction.HapticDetail not Full or Locomotion.WallTouch off";
            yield break;
        }
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bodyRestore = () =>
        {
            ReleaseHead();
            if (wall != null)
                UnityEngine.Object.Destroy(wall);
        };
        HoldBodyStill();
        var eye = rig.Head.position;
        var ahead = Flat(rig.Head.forward);
        wall.name = "PeakXR_TestWallNear";
        wall.layer = LayerMask.NameToLayer("Map");
        wall.transform.SetPositionAndRotation(
            eye + ahead * (0.95f + 0.15f),
            Quaternion.LookRotation(ahead)
        );
        wall.transform.localScale = new Vector3(3f, 3f, 0.3f);
        Physics.SyncTransforms();
        float WallAhead() =>
            Terrain(rig.Head.position, Flat(rig.Head.forward), 3f, out var hit)
                ? hit.distance
                : float.PositiveInfinity;
        yield return Wait(0.3f);
        float gap = WallAhead();
        if (gap > 1.5f)
        {
            Fail($"the test wall is not ahead of the head ({gap:0.00} m)");
            yield break;
        }
        HeadFrame(out var head, out var forward, out _);
        var rot = VRInput.HeadRotation;
        // Under 0.8 m of drift: room-scale's NotNow warning stays out of it.
        float lean = Mathf.Min(gap - 0.15f, 0.78f);
        int ticks = BodyFeedback.WallTicks;
        float since = CueMark();
        float start = Now;
        bool black = false;
        float near = gap;
        while (Now - start < 1.5f)
        {
            ScriptHead(head + forward * Ease(0f, lean, (Now - start) / 1.2f), rot);
            black |= RigDriver.EyeGuardBlack;
            near = Mathf.Min(near, WallAhead());
            yield return null;
        }
        // Straight ahead: BodyFeedback.NearWall ticks the off hand, once per approach.
        yield return ExpectFeelOff(CueFeel.Contact, since, 0.5f);
        int tickCount = BodyFeedback.WallTicks - ticks;
        if (stepOk && tickCount != 1)
            Fail($"{tickCount} near-wall ticks in one lean: {cueNote}");
        string cueAssets = null;
        yield return WallCueKeepsAssets(wall, text => cueAssets = text);
        string note =
            $"head {near:0.00} m from the wall (from {gap:0.00}), black {black}; {cueAssets}";
        ScriptHead(head, rot);
        yield return Wait(0.5f);
        ReleaseHead();
        LocomotionInput.BodyFollows = true;
        if (stepOk)
            stepNote = note + ": " + cueNote;
        else
            Note(note);
    }

    /// <summary>
    /// vr.156, #404 F44: a scene load destroys the wall cue's ring with its camera, and the next cue builds a new ring
    /// on the material and meshes it kept (WallCue.Build), not on new ones each load. The wall is slid 0.25 m back
    /// over the leaned head, so the line from the body to the head crosses it and the view goes black under the cue;
    /// the ring is then destroyed as a load does (simulated: no scene loads here) and the rebuilt one must use the
    /// same material and meshes, by instance ID.
    /// </summary>
    IEnumerator WallCueKeepsAssets(GameObject wall, Action<string> note)
    {
        // Queries still see the wall (CheckHeadInWall's Linecast); the body must not be shoved by it.
        var wallCollider = wall.GetComponent<Collider>();
        foreach (var part in Character.localCharacter.GetComponentsInChildren<Collider>())
            Physics.IgnoreCollision(wallCollider, part);
        wall.transform.position -= wall.transform.forward * 0.25f;
        Physics.SyncTransforms();
        var rig = VRRig.Instance;
        // Where WallCue.Show parents the ring: the camera the view renders from, else the head.
        GameObject Ring()
        {
            var parent = rig.HeadCamera != null ? rig.HeadCamera.transform : rig.Head;
            var ring = parent != null ? parent.Find("PeakXR.WallCue") : null;
            return ring != null ? ring.gameObject : null;
        }
        yield return WaitFor(() => WallCue.Showing && Ring() != null, 2f);
        var first = Ring();
        if (!WallCue.Showing || first == null)
        {
            Fail("the wall cue never showed with the head in the wall");
            note("wall cue never shown");
            yield break;
        }
        string before = CueAssetIds(first);
        UnityEngine.Object.Destroy(first);
        GameObject again = null;
        yield return WaitFor(
            () =>
            {
                again = Ring();
                return again != null && again != first && WallCue.Showing;
            },
            1f
        );
        if (again == null || again == first)
        {
            Fail("the wall cue did not come back after its ring was destroyed");
            note($"wall cue {before}, not rebuilt");
            yield break;
        }
        string after = CueAssetIds(again);
        note($"wall cue {before}, rebuilt {after}");
        if (after != before)
            Fail($"the rebuilt wall cue made new assets: {before}, then {after}");
    }

    /// <summary>The ring's material and mesh and its arrow's mesh, by instance ID (shared: <c>.material</c> would
    /// clone).</summary>
    static string CueAssetIds(GameObject ring)
    {
        var arrow = ring.transform.Find("PeakXR.WallCueArrow");
        var ringMesh = ring.GetComponent<MeshFilter>().sharedMesh;
        var material = ring.GetComponent<MeshRenderer>().sharedMaterial;
        var arrowMesh = arrow != null ? arrow.GetComponent<MeshFilter>().sharedMesh : null;
        return $"material {(material != null ? material.GetInstanceID() : 0)}, ring mesh {(ringMesh != null ? ringMesh.GetInstanceID() : 0)}, arrow mesh {(arrowMesh != null ? arrowMesh.GetInstanceID() : 0)}";
    }

    /// <summary>vr.211: cold no longer rumbles (R1): Cold on the bar sends no Environment pulse to either hand
    /// within 1 s.</summary>
    IEnumerator ShiverStep()
    {
        var a = Character.localCharacter.refs.afflictions;
        bodyRestore = () => SandboxActions.ClearStatus(STATUS.Cold);
        float mark = CueMark();
        if (!SandboxActions.AddStatus(STATUS.Cold, 0.2f))
        {
            SetupSkip("the game refused Cold (airport?)");
            yield break;
        }
        yield return Wait(1f);
        bool left = Interact.Haptics.LastSent(true, HapticPriority.Environment) >= mark;
        bool right = Interact.Haptics.LastSent(false, HapticPriority.Environment) >= mark;
        var note = F(
            $"Cold {a.GetCurrentStatus(STATUS.Cold):0.00}, environment rumble left {left} right {right}"
        );
        SandboxActions.ClearStatus(STATUS.Cold);
        if (left || right)
            Fail(note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.151: wind above a zone's nominal presses faintly on the windward hand only. Deterministic on any level: the
    /// game's own wind push, <c>WindChillZone.AddWindForceToCharacter</c> (WindChillZone.cs:215), run on a zone object
    /// that is never activated (so its Awake, timers and RPCs never run), blowing from the player's right unsheltered,
    /// 1 s at the nominal force 15 (under the wind gate: no tap), then 1 s at the full 30. The force goes through the
    /// game's RPCA_AddForceAtPosition, where comfort.events feels it.
    /// </summary>
    IEnumerator WindPressureStep()
    {
        if (
            !ComfortEventsConfig.Pressure
            || !ComfortEventsConfig.Haptics
            || !Interact.Haptics.Detailed
        )
        {
            stepSkip =
                "ComfortEvents.WindPressure or Haptics off, or Interaction.HapticDetail not Full";
            yield break;
        }
        var zone = TestWindZone();
        try
        {
            float at = ComfortEventsRuntime.PressureAt;
            yield return BlowWind(zone, 15f, 1f);
            if (ComfortEventsRuntime.PressureAt > at)
            {
                Fail(
                    $"nominal wind tapped: pressure left {ComfortEventsRuntime.PressureLeft:0.000} right {ComfortEventsRuntime.PressureRight:0.000}"
                );
                yield break;
            }
            yield return BlowWind(zone, 30f, 1f);
            float l = ComfortEventsRuntime.PressureLeft;
            float r = ComfortEventsRuntime.PressureRight;
            var note = $"pressure left {l:0.000} right {r:0.000}";
            if (ComfortEventsRuntime.PressureAt <= at)
                Fail("no pressure tap at full wind: " + note);
            // Float noise in the side dot leaves the lee hand near 1e-7, never exactly 0.
            else if (!(r > l) || l > 0.02f * r)
                Fail("not on the windward (right) hand only: " + note);
            else if (Mathf.Max(l, r) > BodyCues.PressureMax + 1e-3f)
                Fail("too strong: " + note);
            else
                stepNote = note;
        }
        finally
        {
            UnityEngine.Object.Destroy(zone.gameObject);
        }
    }

    /// <summary>
    /// The test zone of vr.151 and vr.567: a <c>WindChillZone</c> on an object that is never activated (so its Awake,
    /// timers and RPCs never run), blowing from the head's right, unsheltered and at full intensity. The step's restore
    /// destroys it too (<see cref="OnRestore"/>), so a timed-out step leaves no zone behind.
    /// </summary>
    WindChillZone TestWindZone()
    {
        var host = new GameObject("PeakXR_TestWind");
        host.SetActive(false);
        OnRestore(() =>
        {
            if (host != null)
                UnityEngine.Object.Destroy(host);
        });
        var zone = host.AddComponent<WindChillZone>();
        // Blowing from the right: the wind travels toward the left.
        Framework.GameMember.Field<WindChillZone, Vector3>("currentWindDirection")(zone) = -Flat(
            VRRig.Instance.Head.right
        );
        zone.windPlayerFactor = 1f;
        zone.useIntensityCurve = false;
        zone.useRaycast = false;
        return zone;
    }

    /// <summary>Blows <paramref name="zone"/> at <paramref name="force"/> on the local body every frame for
    /// <paramref name="seconds"/> through the game's own push (WindChillZone.cs:215), calling <paramref name="frame"/>
    /// after each push.</summary>
    static IEnumerator BlowWind(WindChillZone zone, float force, float seconds, Action frame = null)
    {
        var push = Framework.GameMember.Method(
            typeof(WindChillZone),
            "AddWindForceToCharacter",
            new[] { typeof(Character), typeof(float) }
        );
        var args = new object[] { Character.localCharacter, 1f };
        zone.windForce = force;
        float start = Now;
        while (Now - start < seconds)
        {
            push.Invoke(zone, args);
            frame?.Invoke();
            yield return null;
        }
    }

    /// <summary>
    /// vr.212: a tornado's pull presses on the hand facing it only, and crouching (the game pulls a quarter as hard,
    /// Tornado.cs:296-300) eases it, down to no tap at all under the wind gate. Deterministic: the game's own <c>Tornado.AttractCharacters</c> (:279) run on a
    /// tornado object that is never activated (no Start, lifetime, movement or RPCs), 10 m to the player's right,
    /// with a gentle force and a capture distance too small to grab.
    /// </summary>
    IEnumerator TornadoBraceStep()
    {
        if (
            !ComfortEventsConfig.Pressure
            || !ComfortEventsConfig.Haptics
            || !Interact.Haptics.Detailed
        )
        {
            stepSkip =
                "ComfortEvents.WindPressure or Haptics off, or Interaction.HapticDetail not Full";
            yield break;
        }
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var host = new GameObject("PeakXR_TestTornado");
        host.SetActive(false);
        bodyRestore = () =>
        {
            ReleaseHead();
            if (host != null)
                UnityEngine.Object.Destroy(host);
        };
        try
        {
            var right = Flat(rig.Head.right);
            host.transform.position = c.Center + right * 10f;
            host.transform.localScale = Vector3.one;
            var tornado = host.AddComponent<Tornado>();
            tornado.force = 1f;
            tornado.range = 25f;
            tornado.captureDistance = 0.1f;
            tornado.inStrC = AnimationCurve.Linear(0f, 0f, 1f, 1f);
            tornado.upStrC = AnimationCurve.Constant(0f, 1f, 0f);
            var attract = Framework.GameMember.Method(typeof(Tornado), "AttractCharacters");
            float standing = 0f,
                crouched = 0f,
                standLeft = 0f;
            yield return Pull(attract, tornado, 1f, (l, r) => (standLeft, standing) = (l, r));
            float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
            var head = VRInput.HeadPosition;
            ScriptHead(new Vector3(head.x, eye - 0.7f, head.z), VRInput.HeadRotation);
            yield return WaitFor(() => c.data.isCrouching, 1.5f);
            bool crouching = c.data.isCrouching;
            yield return Pull(attract, tornado, 1f, (_, r) => crouched = r);
            ReleaseHead();
            var note =
                $"pull standing left {standLeft:0.000} right {standing:0.000}, crouched right {crouched:0.000} (crouching {crouching})";
            if (!(standing > standLeft) || standLeft > 0.02f * standing)
                Fail("not on the tornado's (right) side only: " + note);
            else if (!crouching || !(crouched < standing * 0.5f))
                Fail("crouching did not ease the pull: " + note);
            else
                stepNote = note;
        }
        finally
        {
            ReleaseHead();
            UnityEngine.Object.Destroy(host);
        }
    }

    /// <summary>Runs the tornado's pull every frame for <paramref name="seconds"/>; reports the last pressure tap
    /// per hand, or zeros when none went out.</summary>
    static IEnumerator Pull(
        System.Reflection.MethodInfo attract,
        Tornado tornado,
        float seconds,
        Action<float, float> taps
    )
    {
        float at = ComfortEventsRuntime.PressureAt;
        float start = Now;
        while (Now - start < seconds)
        {
            attract.Invoke(tornado, null);
            yield return null;
        }
        bool tapped = ComfortEventsRuntime.PressureAt > at;
        taps(
            tapped ? ComfortEventsRuntime.PressureLeft : 0f,
            tapped ? ComfortEventsRuntime.PressureRight : 0f
        );
    }

    /// <summary>
    /// vr.152: dropping onto a bounce pad springs: a thump on the off hand only. Deterministic: a 2 m pad on the Map
    /// layer carrying the game's own <c>CollisionModifier</c> (bounce knockback 20, as the shrooms ship), 2.5 m
    /// under the warped body. The game's collision path (CharacterMovement.OnCollision, :944) runs the bounce
    /// (CollisionModifier.cs:92-135). Removed after.
    /// </summary>
    /// <summary>
    /// The pad's spot: on the ground 3 m out, under a fall column clear of everything but that ground. Run 43 faced
    /// uphill and the pad sat inside the slope; run 45's column had something 1.5 m above the pad that caught the
    /// falling body. Headings from the view's forward round in 45 degree steps; none clear: straight ahead.
    /// </summary>
    static Vector3 BounceSpot(Character c, Vector3 forward, float stand)
    {
        Vector3 first = default;
        for (int i = 0; i < 8; i++)
        {
            float turn = (i + 1) / 2 * 45f * (i % 2 == 0 ? 1f : -1f);
            var spot = c.data.groundPos + Quaternion.Euler(0f, turn, 0f) * forward * 3f;
            float ground = GroundY(spot + Vector3.up * 2f);
            if (float.IsNaN(ground))
                continue;
            spot.y = ground;
            if (first == default)
                first = spot;
            float top = 0.4f + stand + 3f;
            if (
                !Physics.SphereCast(
                    spot + Vector3.up * top,
                    0.5f,
                    Vector3.down,
                    out var hit,
                    top,
                    HelperFunctions.AllPhysicalExceptCharacter,
                    QueryTriggerInteraction.Ignore
                )
                || hit.point.y < ground + 0.3f
            )
                return spot;
        }
        return first != default ? first : c.data.groundPos + forward * 3f;
    }

    /// <summary>The nearest collider under the body that is not the body itself, for a failure note (run 45: the
    /// body hung 2.4 m over the pad on something outside the terrain mask).</summary>
    static string Beneath(Character c)
    {
        string best = "nothing within 4 m";
        float near = float.MaxValue;
        foreach (
            var hit in Physics.RaycastAll(
                c.Center,
                Vector3.down,
                4f,
                HelperFunctions.AllPhysicalExceptCharacter,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            if (hit.distance >= near || hit.collider.transform.root == c.transform.root)
                continue;
            near = hit.distance;
            best =
                $"{hit.collider.name} (layer {LayerMask.LayerToName(hit.collider.gameObject.layer)}) {hit.distance:0.00} m down";
        }
        return best;
    }

    IEnumerator BounceStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        float stand = Mathf.Clamp(c.Center.y - c.data.groundPos.y, 0.7f, 1.5f);
        var spot = BounceSpot(c, Flat(rig.Head.forward), stand);
        var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bodyRestore = () =>
        {
            if (pad != null)
                UnityEngine.Object.Destroy(pad);
        };
        pad.name = "PeakXR_TestBouncePad";
        pad.layer = LayerMask.NameToLayer("Map");
        pad.transform.SetPositionAndRotation(spot + Vector3.up * 0.2f, Quaternion.identity);
        pad.transform.localScale = new Vector3(2f, 0.4f, 2f);
        var mod = pad.AddComponent<CollisionModifier>();
        mod.knockback = 20f;
        int touches = 0;
        mod.onCollide += (who, _, _, _) =>
        {
            if (who == c)
                touches++;
        };
        Physics.SyncTransforms();
        int bounces = EnvironmentCues.Bounces;
        float since = CueMark();
        warpedForProp = true;
        SandboxActions.Warp(c, spot + Vector3.up * (0.4f + stand + 2.5f));
        yield return WaitFor(() => EnvironmentCues.Bounces > bounces, 6f);
        if (EnvironmentCues.Bounces == bounces)
        {
            Fail(
                F(
                    $"no bounce off the test pad: {touches} pad contacts, pad top {spot.y + 0.4f:0.00}, body at {c.Center.y:0.00}, ground under it {GroundY(c.Center):0.00}, under the body: {Beneath(c)}"
                )
            );
            yield break;
        }
        yield return ExpectFeelOff(CueFeel.Contact, since, 0.5f);
        if (stepOk)
            stepNote = $"spring {EnvironmentCues.LastBounce:0.00}: {cueNote}";
        UnityEngine.Object.Destroy(pad);
        yield return WaitFor(() => c.data.isGrounded, 4f);
    }

    /// <summary>
    /// vr.213: touching lava stings the off hand (one ALARM pair, one Danger record). Deterministic: a thin slab carrying the game's own <c>Lava</c>
    /// component (no collider; Lava's touch is its renderer's bounds, Lava.cs:29-33, :68-92) at the body's height,
    /// so its FixedUpdate runs the real touch: the lift, then HitPlayer once a second (:89-110). Removed at the
    /// first sting. God mode keeps the statuses off.
    /// </summary>
    IEnumerator LavaStingStep()
    {
        var c = Character.localCharacter;
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bodyRestore = () =>
        {
            if (slab != null)
                UnityEngine.Object.Destroy(slab);
        };
        UnityEngine.Object.Destroy(slab.GetComponent<Collider>());
        slab.name = "PeakXR_TestLava";
        slab.transform.SetPositionAndRotation(c.Center, Quaternion.identity);
        slab.transform.localScale = new Vector3(3f, 0.02f, 3f);
        int stings = EnvironmentCues.Stings;
        float since = CueMark();
        slab.AddComponent<Lava>();
        yield return WaitFor(() => EnvironmentCues.Stings > stings, 2f);
        UnityEngine.Object.Destroy(slab);
        if (EnvironmentCues.Stings == stings)
        {
            Fail("the lava's touch never burned");
            yield break;
        }
        yield return ExpectFeelOff(CueFeel.Danger, since, 0.5f);
        if (stepOk)
            stepNote = cueNote;
        yield return WaitFor(() => c.data.isGrounded, 4f);
    }

    /// <summary>vr.214: a held Balloon used with the trigger (its Action_Balloon ties it, CharacterBalloons.TieNewBalloon,
    /// CharacterBalloons.cs:99) gives a lift tick on the hand holding it and none on the other; the tied balloon then
    /// pops on its own timer (TiedBalloon.popTime, TiedBalloon.cs:83), a tick on the off hand only. In the right hand,
    /// then the left.</summary>
    IEnumerator BalloonTieStep()
    {
        var notes = new List<string>();
        for (int h = 0; h < 2; h++)
        {
            if (h > 0)
            {
                yield return ReleaseHeld();
                BeginHands();
                // The right pass's balloon must be gone, or the left pass would find it as its own tie.
                yield return WaitFor(
                    () => UnityEngine.Object.FindFirstObjectByType<TiedBalloon>() == null,
                    2f
                );
                if (UnityEngine.Object.FindFirstObjectByType<TiedBalloon>() != null)
                {
                    Fail("the right pass's tied balloon is still there: " + notes[0]);
                    yield break;
                }
                yield return Wait(0.3f);
            }
            yield return BalloonTiePass(h == 1, notes);
            if (!stepOk)
            {
                if (notes.Count > 0)
                    failNote += "; passed before: " + notes[0];
                yield break;
            }
        }
        stepNote = string.Join("; ", notes);
    }

    /// <summary>Longest vr.214 waits for the tied balloon's own pop timer (s).</summary>
    const float PopWait = 12f;

    /// <summary>One <see cref="BalloonTieStep"/> pass, the balloon given and moved to the asked hand.</summary>
    IEnumerator BalloonTiePass(bool hand, List<string> notes)
    {
        var c = Character.localCharacter;
        var balloon = FindItem(SandboxActions.Items, "Balloon");
        yield return GiveAndHold(balloon);
        if (!stepOk)
            yield break;
        if (LocalHold.ItemInLeftHand != hand)
        {
            // The hand change moves no hand, as vr.504's does: an arrival there, like the give.
            LocalHold.ItemInLeftHand = hand;
            Interact.PhysicalInteraction.ItemArrived(hand);
            yield return Wait(0.8f);
        }
        var item = HeldItem();
        yield return GripForUse(hand);
        float since = CueMark();
        Script(hand).TriggerTouch = true;
        Script(hand).Trigger = 1f;
        TiedBalloon tied = null;
        float end = Now + GameTiming.Budget(GameTiming.UseSeconds(item), 0.5f);
        while (
            Now < end && (tied = UnityEngine.Object.FindFirstObjectByType<TiedBalloon>()) == null
        )
            yield return null;
        Script(hand).Trigger = 0f;
        if (tied == null)
        {
            Fail($"using the held balloon tied nothing (in the {(hand ? "left" : "right")} hand)");
            yield break;
        }
        yield return ExpectFeel(hand, CueFeel.Contact, since, 1f);
        if (!stepOk)
            yield break;
        string tie = cueNote;
        // The tick belongs to the holding hand only (with the default right hand, a tick that ignores the hold
        // still lands here; the note names the hand).
        if (CueLog.Capture.Felt(!hand, CueFeel.Contact, since, out _))
        {
            Fail($"the tie ticked the empty hand too: {tie}");
            yield break;
        }
        int pops = EnvironmentCues.Pops;
        since = CueMark();
        // Its own timer when that is short; the prefab's can outlast the step (run 48 timed out at 65 s), so past
        // PopWait the game's own Pop() (what the timer calls, TiedBalloon.cs:83-85) stands in for it.
        float wait = Mathf.Min(GameTiming.Budget(tied.popTime), PopWait);
        yield return WaitFor(() => tied == null || EnvironmentCues.Pops > pops, wait);
        string popWay = "on its own timer";
        if (EnvironmentCues.Pops == pops && tied != null)
        {
            popWay = F($"shortcut: Pop() after {wait:0} s, its timer is {tied.popTime:0} s");
            since = CueMark();
            tied.Pop();
            yield return WaitFor(() => EnvironmentCues.Pops > pops, 1f);
        }
        if (EnvironmentCues.Pops == pops)
        {
            Fail($"the tied balloon popped with no pop cue ({popWay})");
            yield break;
        }
        yield return ExpectFeelOff(CueFeel.Contact, since, 0.5f);
        if (stepOk)
            notes.Add(
                $"tie on the {(hand ? "left" : "right")} hand: {tie}; pop {popWay}: {cueNote}"
            );
        yield return WaitFor(() => c.data.isGrounded, 3f);
    }

    /// <summary>vr.215: holding the AUTOPARACHUTE item (tag Parachute, CharacterData.UpdateHasParachute, :736), a drop
    /// from 40 m opens it the game's way after 1.5 s of falling (Character.cs:1165-1171, SetParachute): the opening
    /// tugs the off hand, and the body lands under it (the note gives the fall speed; the game closes it on landing,
    /// :1155). shortcut: the game's warp lifts the
    /// body instead of a climb to a ledge (as vr.145).</summary>
    IEnumerator ParachuteStep()
    {
        var c = Character.localCharacter;
        if (Physics.Raycast(c.Center, Vector3.up, 41f, HelperFunctions.terrainMapMask))
        {
            SetupSkip("no open sky above the spawn");
            yield break;
        }
        var chute = FindItem(SandboxActions.Items, "Parachute");
        yield return GiveAndHold(chute);
        if (!stepOk)
            yield break;
        yield return WaitFor(() => c.data.hasParachute, 1f);
        if (!c.data.hasParachute)
        {
            Fail($"holding {Name(HeldItem())} does not count as a parachute");
            yield break;
        }
        int tugs = EnvironmentCues.Tugs;
        float since = CueMark();
        yield return Wait(EquipWeldSettle);
        warpedForProp = true;
        SandboxActions.Warp(c, c.Center + Vector3.up * 40f);
        yield return WaitFor(() => !c.warping && !c.data.isGrounded, 2f);
        float dropAt = Now;
        yield return WaitFor(() => EnvironmentCues.Tugs > tugs || c.data.isGrounded, 4f);
        float openedAfter = Now - dropAt;
        if (EnvironmentCues.Tugs == tugs)
        {
            Fail(
                F(
                    $"the parachute never opened (grounded {c.data.isGrounded}, fell {openedAfter:0.0} s, sinceGrounded {c.data.sinceGrounded:0.0})"
                )
            );
            yield break;
        }
        yield return ExpectFeelOff(CueFeel.Contact, since, CueMark() - since + 1f);
        if (!stepOk)
            yield break;
        string felt = cueNote;
        float fallSpeed = 0f;
        float end = Now + 20f;
        while (Now < end && !c.data.isGrounded)
        {
            fallSpeed = Mathf.Max(fallSpeed, -c.data.avarageVelocity.y);
            yield return null;
        }
        var note = F(
            $"opened {openedAfter:0.0} s into the fall, then fell at most {fallSpeed:0.0} m/s, landed {c.data.isGrounded}: {felt}"
        );
        if (!c.data.isGrounded)
            Fail(note);
        else
            stepNote = note;
        yield return WaitFor(() => c.data.currentRagdollControll > 0.9f, 5f);
    }

    /// <summary>vr.216: a sugar rush that runs out is a crash: Affliction_InfiniteStamina ends on its own timer and its
    /// OnRemoved calls GUIManager.EndSugarRush (Affliction_InfiniteStamina.cs:55-59), the soft falling cancel cue on
    /// the off hand only, and none while the rush lasts. shortcut: the affliction is added as Action_ApplyInfiniteStamina
    /// (:11) adds it when a Follypop is eaten, not by eating one (vr.12 covers the eat), and for 1.5 s instead of
    /// the item's 16 s.</summary>
    IEnumerator SugarCrashStep()
    {
        var c = Character.localCharacter;
        if (GUIManager.instance == null)
        {
            stepSkip = "no GUIManager";
            yield break;
        }
        // God mode's tick clears every affliction and holds infinite stamina (SandboxActions.GodTick): off for the
        // step, the runner restores it.
        SandboxActions.SetGodMode(false);
        yield return null;
        float since = CueMark();
        c.refs.afflictions.AddAffliction(new Peak.Afflictions.Affliction_InfiniteStamina(1.5f));
        yield return WaitFor(() => c.infiniteStam, 0.5f);
        bool rush = c.infiniteStam;
        yield return Wait(0.8f);
        bool early =
            CueLog.Capture.Hand(true).FeelAt[(int)CueFeel.Cancel] >= since
            || CueLog.Capture.Hand(false).FeelAt[(int)CueFeel.Cancel] >= since;
        float before = CueMark();
        yield return WaitFor(() => !c.infiniteStam, GameTiming.Budget(1.5f));
        bool ended = !c.infiniteStam;
        var state = $"rush started {rush}, cancel during it {early}, rush ended {ended}";
        if (!rush || early || !ended)
        {
            Fail(state);
            yield break;
        }
        yield return ExpectFeelOff(CueFeel.Cancel, before, CueMark() - before + 0.5f);
        if (stepOk)
            stepNote = $"{state}: {cueNote}";
    }

    /// <summary>vr.217: low gravity (Affliction_LowGravity, as a super jump adds it) warns 1.5 s before it ends;
    /// progress ticks on the off hand fill toward the moment gravity returns.</summary>
    IEnumerator FloatEndStep()
    {
        var c = Character.localCharacter;
        // God mode's tick clears every affliction (SandboxActions.GodTick): off for the step, the runner restores it.
        SandboxActions.SetGodMode(false);
        float since = CueMark();
        c.refs.afflictions.AddAffliction(new Peak.Afflictions.Affliction_LowGravity(1, 2.5f));
        yield return ExpectFeelOff(CueFeel.Progress, since, 4f);
        if (stepOk)
            stepNote = cueNote;
        yield return Wait(1.5f);
        yield return WaitFor(() => c.data.isGrounded, 4f);
    }

    /// <summary>
    /// vr.218: standing on a breakable bridge whose countdown started (BreakableBridge.isBreaking, as its owner sets
    /// it when too many stand on it, :186-189), danger pulses build at the feet and on the off hand. Offline the local player owns it.
    /// A bridge of the level when one is active; else (run 40: none in this Tropics) one built the game's way: a
    /// vine from the vine shooter's prefab (VineShooter.cs:61, ForceBuildVine_RPC) carrying BreakableBridge, whose
    /// AddCollisionModifiers (:160) and Awake (:80, hooks its planks) run once the vine has colliders. The body lands
    /// on it; the countdown stops again before the bridge shakes. Removed after.
    /// </summary>
    IEnumerator BridgeStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        BreakableBridge bridge = null;
        GameObject built = null;
        bodyRestore = () =>
        {
            if (built != null)
                PhotonNetwork.Destroy(built);
        };
        float best = float.MaxValue;
        foreach (
            var b in UnityEngine.Object.FindObjectsByType<BreakableBridge>(FindObjectsSortMode.None)
        )
        {
            float d = Vector3.Distance(b.transform.position, c.Center);
            if (b.isActiveAndEnabled && !b.isShaking && b.photonView.IsMine && d < best)
            {
                best = d;
                bridge = b;
            }
        }
        string what = bridge != null ? $"{bridge.name} {best:0} m away" : null;
        if (bridge == null)
        {
            var shooter = FindItemComponent<VineShooter>();
            if (shooter == null || shooter.vinePrefab == null)
            {
                Fail("no breakable bridge here and no vine shooter prefab to build one");
                yield break;
            }
            var forward = Flat(rig.Head.forward);
            var right = Vector3.Cross(Vector3.up, forward);
            var centre = c.data.groundPos + forward * 3f + Vector3.up * 1f;
            var from = centre - right * 4f;
            var to = centre + right * 4f;
            const float hang = 0.3f;
            JungleVine.CheckVinePath(from, to, hang, out var mid);
            built = PhotonNetwork.Instantiate(
                shooter.vinePrefab.name,
                from,
                Quaternion.identity,
                0
            );
            var vine = built.GetComponent<JungleVine>();
            // The shooter's vine is a climbing vine: trigger capsules (JungleVine.cs:284-290). A bridge is the same
            // vine built with solid boxes (:293, sized boxShape.x x length/meshLength wide, boxShape.y deep),
            // which run 41's search found missing ("no plank"). About 1.2 m by 1.2 m here, walkable.
            vine.colliderType = JungleVine.ColliderType.Box;
            vine.boxShape = new Vector2(1.2f * vine.meshLength / Vector3.Distance(from, to), 1.2f);
            vine.photonView.RPC("ForceBuildVine_RPC", RpcTarget.All, from, to, hang, mid);
            yield return Wait(0.2f);
            bridge = built.AddComponent<BreakableBridge>();
            bridge.AddCollisionModifiers();
            Framework.GameMember.Method(typeof(BreakableBridge), "Awake").Invoke(bridge, null);
            Physics.SyncTransforms();
            what = "a vine bridge built for the step";
        }
        if (!Plank(bridge, out var plank))
        {
            Fail($"no plank to stand on found on {what}");
            yield break;
        }
        float stand = Mathf.Clamp(c.Center.y - c.data.groundPos.y, 0.7f, 1.5f);
        warpedForProp = true;
        SandboxActions.Warp(c, plank + Vector3.up * stand);
        yield return WaitFor(() => EnvironmentCues.Bridge == bridge, 5f);
        if (EnvironmentCues.Bridge != bridge)
        {
            Fail($"the body never touched {what} after landing at {plank}");
            yield break;
        }
        float since = CueMark();
        EnvironmentCues.BridgeTimer(bridge) = 1000f;
        EnvironmentCues.BridgeBreaking(bridge) = true;
        yield return ExpectFeelOff(CueFeel.Danger, since, 1.5f);
        EnvironmentCues.BridgeBreaking(bridge) = false;
        if (stepOk)
            stepNote = $"{what}: {cueNote}";
        // The pulse comes while the view is still black from the warp onto the planks.
        yield return FadeClears("the warp onto the bridge");
        yield return ShotAt("vr-218-bridge", plank, 2.5f);
        if (built != null)
            PhotonNetwork.Destroy(built);
        built = null;
        yield return WaitFor(() => c.data.isGrounded, 4f);
    }

    /// <summary>The top of the bridge collider nearest its middle: a raycast down onto that collider.</summary>
    static bool Plank(BreakableBridge bridge, out Vector3 top)
    {
        top = default;
        float best = float.MaxValue;
        var middle = Vector3.zero;
        int n = 0;
        var colliders = bridge.GetComponentsInChildren<Collider>();
        foreach (var col in colliders)
        {
            if (col.isTrigger)
                continue;
            middle += col.bounds.center;
            n++;
        }
        if (n == 0)
            return false;
        middle /= n;
        foreach (var col in colliders)
        {
            if (col.isTrigger)
                continue;
            var b = col.bounds;
            var ray = new Ray(b.center + Vector3.up * (b.extents.y + 2f), Vector3.down);
            if (!col.Raycast(ray, out var hit, b.size.y + 4f))
                continue;
            float d = Vector3.Distance(b.center, middle);
            if (d < best)
            {
                best = d;
                top = hit.point;
            }
        }
        return best < float.MaxValue;
    }

    /// <summary>
    /// vr.219: passed out, the detached view follows the body without the player. The body is moved 3 m (the game's
    /// warp, as a fall or a throw would move it) and the view must ease after it: the comfort vignette closes while
    /// the view moves (LocomotionDriver reads the view's artificial step, RigDriver.ArtificialViewStep), its
    /// acceleration stays under the chase limit (<see cref="ViewMotionLimit"/>) and its speed under the cap; jumps over
    /// 1.5 m in a frame (a re-place behind a fade) are left out. With Camera.ThirdPersonFollow 0 the view stays still, which passes.
    /// </summary>
    IEnumerator SpectateComfortStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (!ComfortConfig.Vignette || ComfortConfig.VignetteStrength <= 0.01f)
        {
            stepSkip = "Comfort.Vignette off or at strength 0";
            yield break;
        }
        bodyRestore = () =>
        {
            if (c != null && c.data.fullyPassedOut)
                SandboxActions.Revive();
        };
        if (!SandboxActions.PassOut())
        {
            stepSkip = "sandbox pass-out unavailable";
            yield break;
        }
        yield return WaitFor(() => c.data.fullyPassedOut, 6f);
        if (!c.data.fullyPassedOut)
        {
            Fail("did not pass out");
            yield break;
        }
        yield return Wait(1.5f);
        bool chase = RigDriver.ViewDetached;
        var limit = new ViewMotionLimit();
        warpedForProp = true;
        SandboxActions.Warp(c, c.Center + Vector3.up * 3f + Flat(rig.Head.right) * 2f);
        var last = rig.Origin.position;
        var first = last;
        var path = new System.Collections.Generic.List<Vector3>();
        var lastV = Vector3.zero;
        bool haveV = false;
        float maxAccel = 0f,
            maxSpeed = 0f,
            moving = 0f,
            vignetted = 0f,
            peak = 0f;
        float start = Now;
        int seen = Time.frameCount;
        int traced = 0;
        while (Now - start < 4f)
        {
            yield return null;
            // Awake again, the view rides the body as it gets up: no chase to judge.
            if (chase && !RigDriver.ViewDetached)
                break;
            // The view step RigDriver made last LateUpdate, with its own frame time (sampling the origin here would
            // pair a move with the next frame's dt: run 49's 12.5 m/s^2 with the limiter right).
            var step = RigDriver.LastViewStep;
            if (step.Frame == seen)
                continue;
            seen = step.Frame;
            float dt = step.Dt;
            var d = step.Origin;
            last += d;
            path.Add(last);
            if (step.Snap || dt <= 0f || d.magnitude > ViewMotionLimit.JumpDistance)
            {
                haveV = false;
                continue;
            }
            var v = d / dt;
            if (haveV)
            {
                float a = (v - lastV).magnitude / dt;
                maxAccel = Mathf.Max(maxAccel, a);
                // Trace the frames that jolt: the follow's own move against the origin's, so another writer shows.
                if (a > limit.MaxAcceleration * 1.5f && traced++ < 8)
                    Plugin.Log.LogInfo(
                        F(
                            $"[selftest] vr.219 jolt frame {step.Frame} dt {dt * 1000f:0.0} ms accel {a:0.0} m/s^2 origin v {v.magnitude:0.00} chase v {step.ChaseVelocity.magnitude:0.00} anchor step {step.Anchor.magnitude:0.000} origin step {d.magnitude:0.000} other writers {(d - step.Anchor).magnitude:0.000} m chasing {step.Chasing}"
                        )
                    );
            }
            lastV = v;
            haveV = true;
            maxSpeed = Mathf.Max(maxSpeed, v.magnitude);
            peak = Mathf.Max(peak, LocomotionDriver.Intensity);
            if (v.magnitude > 0.5f)
            {
                moving += dt;
                // Half what the speed curve asks at this speed (vr.17's rule): a weak strength closes little.
                float want =
                    0.5f
                    * ComfortConfig.VignetteStrength
                    * ComfortVignette.Drive(
                        LocomotionDriver.ViewSpeed,
                        ComfortConfig.VignetteStartSpeed,
                        ComfortConfig.VignetteFullSpeed
                    );
                if (LocomotionDriver.Intensity > want)
                    vignetted += dt;
            }
        }
        // Overshoot: how far the view went past where it ended, along its travel (the chase brakes for its goal).
        var travel = last - first;
        float overshoot = 0f;
        if (travel.magnitude > 0.1f)
        {
            var dir = travel.normalized;
            foreach (var at in path)
                overshoot = Mathf.Max(overshoot, Vector3.Dot(at - first, dir) - travel.magnitude);
        }
        SandboxActions.Revive();
        yield return WaitFor(() => !c.data.passedOut && !c.data.fullyPassedOut, 6f);
        var note =
            $"chase view {chase}, moving {moving:0.00} s (vignette on {vignetted:0.00} s, peak {peak:0.00}), "
            + $"top speed {maxSpeed:0.0} m/s, top acceleration {maxAccel:0.0} m/s^2, overshoot {overshoot:0.00} m";
        // Frame-time jitter roughens a finite difference: half again over the limit is the bar.
        if (moving > 0.2f && vignetted < moving * 0.8f)
            Fail("the view moved without the vignette: " + note);
        else if (chase && maxAccel > limit.MaxAcceleration * 1.5f)
            Fail("the view accelerated past the chase limit: " + note);
        else if (chase && maxSpeed > limit.MaxSpeed + 0.5f)
            Fail("the view moved faster than the chase cap: " + note);
        else if (chase && overshoot > 0.15f)
            Fail("the view overshot the body it follows: " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.230: stooping 0.47 m with an apple in the right hand, its controller 0.35 m above the floor ahead (a fuse,
    /// a fire, a pick-up): the avatar crouches (<see cref="PhysicalCrouch"/> at a fifth of standing height), its ragdoll
    /// hand stays within 0.15 m of the controller and the apple stays welded to it (vr.87/vr.88 had a torch 1.2 m off
    /// and the weld let go). The view stays at the real head (CrouchLift).
    /// </summary>
    IEnumerator StoopReachStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = AvatarPoseDriver.Of(c);
        if (!BodyGestures.CrouchOn || rig.SeatedMode || driver == null)
        {
            stepSkip = "Locomotion.PhysicalCrouch off, seated mode or no pose driver";
            yield break;
        }
        Item apple = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it != null && it.name.Contains(AppleFragment))
                apple = it;
        }
        if (apple == null || !SandboxActions.GiveItem(apple, false))
        {
            Fail("no apple to hold");
            yield break;
        }
        bodyRestore = () => ReleaseHead();
        yield return WaitFor(() => c.data.currentItem != null, 3f);
        if (c.data.currentItem == null)
        {
            Fail("the apple never reached the hand");
            yield break;
        }
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        HeadFrame(out var head, out var forward, out var right);
        var rot = VRInput.HeadRotation;
        // The stoop is the player's own (real metres: the crouch reads a share of the real standing height). The
        // controller goes where the crouched scout's hand can go: 0.35 above the game floor, 0.45 ahead and 0.2 to the
        // right in the world. WorldScaleMode Auto puts the real floor on the game floor, but a Manual scale can leave
        // it below (run 6, rig x1.15: a target 0.35 m above the real floor sat on the game floor, 0.25 m out of the
        // avatar's reach), so the target is placed on the game floor at any scale.
        var low = new Vector3(head.x, eye - 0.47f, head.z) + forward * 0.15f;
        var handFrom = Script(false).Position;
        var headWorld = rig.Origin.TransformPoint(head);
        float ground = Terrain(headWorld, Vector3.down, 4f, out var under)
            ? under.point.y
            : c.data.groundPos.y;
        var reachWorld =
            new Vector3(headWorld.x, ground + 0.35f, headWorld.z)
            + rig.Origin.rotation * (forward * 0.45f + right * 0.2f);
        var handTo = rig.Origin.InverseTransformPoint(reachWorld);
        float start = Now;
        while (Now - start < 0.8f)
        {
            float t = (Now - start) / 0.8f;
            ScriptHead(Vector3.Lerp(head, low, t), rot);
            SetHand(false, Vector3.Lerp(handFrom, handTo, t));
            yield return null;
        }
        yield return Wait(1.2f);
        float worst = 0f,
            worstPast = 0f,
            itemGap = 0f;
        bool released = false,
            crouched = true;
        // At the worst frame: the shoulder to the controller against the reach, and how far the body lags the head
        // (#118: run 18 missed by 0.13 m more than run 17, with the eye model 0.11 m further ahead).
        string at = "";
        start = Now;
        var hand = c.refs.ragdoll.partDict[BodypartType.Hand_R].Rig;
        while (Now - start < 0.6f)
        {
            if (driver.HandTarget(false, out var target))
            {
                float off = Vector3.Distance(hand.position, target);
                // Judged past what the arm cannot reach from its shoulder, as the weld is (WeldGate): there the item
                // sits on the controller and the drawn arm stretches to it (ArmReach.HeldShift, #23).
                worstPast = Mathf.Max(worstPast, off - driver.ArmShortfall(false, target));
                itemGap = Mathf.Max(itemGap, driver.HeldItemGap);
                if (off >= worst)
                {
                    worst = off;
                    var lag = driver.BodyToHead();
                    at = driver.ReachGap(
                        false,
                        out float gap,
                        out var shoulder,
                        out var bone,
                        out float arm
                    )
                        ? F(
                            $"; shoulder {Vector3.Distance(shoulder, bone):0.00} m from the controller (reach {arm:0.00}, ghost gap {gap:0.00}), body to head {FlatDistance(lag, Vector3.zero):0.00} m level {lag.y:0.00} up, eye model f{RigDriver.EyeModel.X:0.00} u{RigDriver.EyeModel.Y:0.00}"
                        )
                        : "";
                }
            }
            released |= driver.HeldReleased;
            crouched &= c.data.isCrouching;
            yield return null;
        }
        start = Now;
        while (Now - start < 0.6f)
        {
            float t = (Now - start) / 0.6f;
            ScriptHead(Vector3.Lerp(low, head, t), rot);
            SetHand(false, Vector3.Lerp(handTo, handFrom, t));
            yield return null;
        }
        ReleaseHead();
        var note = F(
            $"stooped 0.47 m, crouched {crouched}, hand {worst:0.00} m from the controller, {worstPast:0.00} past the arm's reach, the apple {itemGap:0.00} m off its place (0.35 above the game floor, {ScaleNote()}), weld released {released}{at}"
        );
        if (!crouched)
            Fail("the avatar did not crouch for the stoop: " + note);
        else if (worstPast > 0.15f)
            Fail("the avatar hand did not reach the low controller: " + note);
        else if (itemGap > 0.15f)
            Fail("the apple stayed off the low controller: " + note);
        else if (released)
            Fail("the apple left its hand weld: " + note);
        else
            stepNote = note;
    }

    /// <summary>
    /// vr.625 (#277): the arm without the item rests on a waist-high static post, and the body stays down.
    /// CharacterMovement.OnCollision (CharacterMovement.cs:942-976) makes any body part's contact a ground sample;
    /// EvaluateGroundChecks (:722-760) stands on the highest, else on IsLodged's (:763-793), and Stand (:711-720)
    /// lifts the body there (run d1: feet up 0.313 m, ground at the post top 1.566 over a 0.555 floor).
    /// <see cref="AvatarPatches.ArmGround"/> drops those arm samples; the jump after checks the lodged path, which
    /// grounds on them while no walkable sample is left. The hand hovers before the post exists (a straight move from
    /// the idle pose would cross its side face) and is re-targeted from the world point every frame: the rig origin
    /// follows the body (RigDriver.cs:1441-1449), so a fixed tracking target would rise with it.
    /// </summary>
    IEnumerator ArmOnPostStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (rig.SeatedMode)
        {
            stepSkip = "seated mode";
            yield break;
        }
        bool left = !(HeldItem() != null && LocalHold.ItemInLeftHand);
        yield return GripTo(left, 0f, 0.1f);
        bool InControl() =>
            c.data.isGrounded
            && c.data.sinceClimb >= MantleWalk.Deadline
            && c.data.fullyConscious
            && c.data.currentRagdollControll >= 0.9f;
        yield return WaitFor(InControl, 3f);
        if (!InControl())
        {
            stepSkip = "not standing in control (grounded, 1.5 s off any climb, conscious)";
            yield break;
        }
        float floor = c.data.groundPos.y;
        float feet0 = LowerFoot(c);
        if (float.IsNaN(feet0))
        {
            Fail("no foot parts");
            yield break;
        }
        float top = floor + 0.85f * c.data.targetHeadHeight;
        if (top - feet0 < AvatarPatches.ArmGround.AboveFeet + 0.2f)
        {
            stepSkip = F($"post top under 0.7 m over the feet ({top - feet0:0.00} m)");
            yield break;
        }
        HeadFrame(out var head, out var forward, out var right);
        var headW = rig.Origin.TransformPoint(head);
        var fwdW = Flat(rig.Origin.rotation * forward);
        var sideW = Flat(rig.Origin.rotation * (left ? -right : right));
        var spot = new Vector3(headW.x, top, headW.z) + fwdW * 0.45f + sideW * 0.15f;
        var from = Script(left).Position;
        yield return MoveTrack(
            left,
            rig.Origin.InverseTransformPoint(spot + Vector3.up * 0.15f),
            0.6f
        );

        // At full stretch the hand can stop short of the spot (0.2 m in the first runs), so the post goes under the
        // hand itself, its top still at the spot's height.
        if (
            !c.refs.ragdoll.partDict.TryGetValue(
                left ? BodypartType.Hand_L : BodypartType.Hand_R,
                out var hand
            )
            || hand == null
        )
        {
            Fail("no hand part");
            yield break;
        }
        var top3 = new Vector3(hand.Rig.position.x, top, hand.Rig.position.z);
        var post = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bodyRestore = () =>
        {
            if (post != null)
                UnityEngine.Object.Destroy(post);
        };
        post.name = "PeakXR_TestPost";
        post.layer = LayerMask.NameToLayer("Map");
        post.transform.SetPositionAndRotation(
            top3 - Vector3.up * 0.5f,
            Quaternion.LookRotation(fwdW)
        );
        post.transform.localScale = new Vector3(0.25f, 1f, 0.25f);
        Physics.SyncTransforms();

        // The aim goes 0.15 m under the top: the stretched arm lands short of the aim's depth too (3 cm above a
        // 3 cm press in the first runs), and the top stops the forearm (the elbow in the runs), which keeps pressing.
        var press = spot - Vector3.up * 0.15f;
        int dropped0 = AvatarPatches.ArmGround.Dropped;
        yield return MoveTrack(left, rig.Origin.InverseTransformPoint(press), 0.4f);
        float lift = 0f,
            rise = 0f;
        int airborne = 0;
        for (float until = Now + 3f; Now < until; )
        {
            SetHand(left, rig.Origin.InverseTransformPoint(press));
            yield return null;
            float feet = LowerFoot(c);
            if (!float.IsNaN(feet))
                lift = Mathf.Max(lift, feet - feet0);
            if (c.data.isGrounded)
                rise = Mathf.Max(rise, c.data.groundPos.y - floor);
            else
                airborne++;
        }
        int dropped = AvatarPatches.ArmGround.Dropped - dropped0;
        string why =
            dropped == 0
                ? "no arm ground sample dropped: the hand never rested on the post top, or the OnCollision patch did not run"
            : lift > 0.15f || rise > 0.2f ? "the body rose onto the post"
            : null;

        // The lodged path (#277): the jump leaves no walkable sample, so the game grounds on IsLodged's points. The
        // jump raises the feet, so the gate holds only while the top stays AboveFeet over the lower foot; below that,
        // vanilla grounding applies by design, and only grounded points over the gate count.
        string jumpNote = "not run";
        if (why == null)
        {
            int takeOffs0 = BodyFeedback.TakeOffs;
            int airDrops = 0;
            float lodged = 0f;
            yield return PressJump();
            // Counted from here, frame by frame: drops while still grounded are not the lodged path's.
            int last = AvatarPatches.ArmGround.Dropped;
            for (float t0 = Now; Now - t0 < 2f; )
            {
                SetHand(left, rig.Origin.InverseTransformPoint(press));
                yield return null;
                int now = AvatarPatches.ArmGround.Dropped;
                bool tookOff = BodyFeedback.TakeOffs != takeOffs0;
                if (tookOff && !c.data.isGrounded && now > last)
                    airDrops += now - last;
                last = now;
                if (!tookOff)
                {
                    if (Now - t0 > 0.5f)
                        break;
                    continue;
                }
                // CanStand's window (CharacterMovement.cs:795-797): before it the game does not ground at all.
                if (c.data.isGrounded && c.data.sinceJump > 0.3f)
                {
                    if (c.data.groundPos.y > LowerFoot(c) + AvatarPatches.ArmGround.AboveFeet)
                        lodged = Mathf.Max(lodged, c.data.groundPos.y - floor);
                    if (c.data.sinceJump > 0.6f)
                        break;
                }
            }
            jumpNote = F(
                $"took off {BodyFeedback.TakeOffs != takeOffs0}, {airDrops} arm samples dropped in the air, grounded at most {lodged:0.00} m over the floor above the gate"
            );
            if (BodyFeedback.TakeOffs == takeOffs0)
                jumpNote += " (jump did not take off: lodged path not checked)";
            else if (lodged > 0.2f)
                why = "after the jump the body grounded on the post (lodged, #277)";
            else if (airDrops == 0)
                jumpNote += " (lodged path not exercised: no arm sample dropped in the air)";
        }

        // The post goes before the hand leaves: a straight move back would drag the arm through its side face.
        UnityEngine.Object.Destroy(post);
        yield return MoveTrack(left, from, 0.4f);
        string note = F(
            $"{(left ? "left" : "right")} hand on a post {top - floor:0.00} m over the floor ({Vector3.Distance(top3, spot):0.00} m from the spot), {dropped} arm samples dropped, feet rose {lift:0.00} m, ground rose {rise:0.00} m, {airborne} frames off the ground; jump: {jumpNote}"
        );
        if (why != null)
            Fail(why + ": " + note);
        else
            stepNote = note;
        yield return WaitFor(() => c.data.isGrounded, 4f);
        if (stepOk)
            yield return ArmsOnWall(c, rig, left, HeldItem() == null);
    }

    /// <summary>vr.625's wall: the near face this far ahead of the body's eyes (world m), not the head's: the arms press
    /// from the body, and with the head 0.023 m ahead of it a wall 0.2 m off the head was out of their reach. At 0.20 m
    /// an unfixed build's arms pushed nothing (no case) and its body held; 0.165 m gave 8.8 m/s^2, inside the kiosk's
    /// 8-23 that threw the body (#378).</summary>
    const float ArmWallAhead = 0.165f;

    /// <summary>vr.625's wall: the least arms' push (m/s^2) that makes a case. Under it the arms barely reach the wall
    /// and an unfixed build's body held too (0.031 m), so the clause told no build apart (#378).</summary>
    const float ArmWallPushMin = 5f;

    /// <summary>vr.625's wall: the most the mass centre goes off in <see cref="ArmWallSeconds"/> (m, level): a held body went
    /// 0.01 to 0.03 m (0.029 m at a 10.4 m/s^2 push), a pushed one 0.14 to 0.27 m (#378).</summary>
    const float ArmWallMost = 0.05f;

    /// <summary>vr.625's wall: longer than the lean's budget lasts against an arm (5 s).</summary>
    const float ArmWallSeconds = 8f;

    /// <summary>vr.625's wall in the hold's cooldown after a shut gate: the cooldown (1 s) and as long again after it.</summary>
    const float ArmWallShutSeconds = 2f;

    /// <summary>
    /// vr.625's second part (#378): a static wall <see cref="ArmWallAhead"/> m ahead of the body's eyes, and the empty hands go from
    /// hanging to 0.45 m ahead, past its face, in one frame, as a turn swings them into a counter. The arms press on it, and
    /// the body must stay: the bump read as an outside kick, and the arms pushed the slippery body off with the hold away.
    /// Fails with no case when the hold was told of no push.
    /// </summary>
    IEnumerator ArmsOnWall(Character c, VRRig rig, bool left, bool both)
    {
        // The post's jump can land the body ahead of the head and leave it there (0.04 m in a full run, 0.084 m at 15 fps),
        // and from that stance the arms pressed the wall at 1.8 to 3 m/s^2 against 6 to 7 (#378).
        yield return SettleRecenter(rig);
        if (!stepOk)
            yield break;
        HeadFrame(out var head, out var forward, out var right);
        Vector3 At(bool l, float ahead, float down) =>
            head + forward * ahead + Vector3.down * down + (l ? -right : right) * 0.25f;
        yield return MoveTrack(left, At(left, 0f, 0.85f), 0.4f);
        if (both)
            yield return MoveTrack(!left, At(!left, 0f, 0.85f), 0.4f);
        // The recentre turns the body to the view, and the hold holds through that turn (BodyHold.MaxAfterLean): the
        // hands met the wall inside it and the body went 0.036 m off against 0.013 to 0.021 without the recentre.
        var driver = AvatarPoseDriver.Of(c);
        yield return WaitFor(() => !driver.BodyHeld, 4f);
        var ahead = Flat(rig.Origin.rotation * forward);
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bodyRestore += () =>
        {
            if (wall != null)
                UnityEngine.Object.Destroy(wall);
        };
        wall.name = "PeakXR_TestWallAhead";
        wall.layer = LayerMask.NameToLayer("Map");
        var bodyEyes = rig.Head.position - Vector3.Project(RigDriver.StanceDebt, ahead);
        var face = bodyEyes + ahead * ArmWallAhead;
        wall.transform.SetPositionAndRotation(face + ahead * 0.15f, Quaternion.LookRotation(ahead));
        wall.transform.localScale = new Vector3(3f, 3f, 0.3f);
        Physics.SyncTransforms();
        yield return Wait(1f);
        float most = 0f,
            push = 0f,
            end = 0f;
        int shut = 0;
        IEnumerator Press(float seconds)
        {
            var start = RigDriver.ViewRoot(c);
            most = push = 0f;
            for (float until = Now + seconds; Now < until; )
            {
                SetHand(left, At(left, 0.45f, 0.35f));
                if (both)
                    SetHand(!left, At(!left, 0.45f, 0.35f));
                yield return null;
                most = Mathf.Max(most, LevelOf(RigDriver.ViewRoot(c) - start));
                push = Mathf.Max(push, driver.ArmsPush.magnitude);
                if (driver.BodyHoldWhy == "cooldown")
                    shut++;
            }
            end = LevelOf(RigDriver.ViewRoot(c) - start);
        }
        yield return Press(ArmWallSeconds);
        float wallMost = most,
            wallEnd = end,
            wallPush = push;

        // Again in the window a hard landing leaves (#378): its shove marks an outside impulse, which shuts the hold's
        // gate for OutsideShare.ImpulseSeconds, and the hold's 1 s cooldown follows. In the full run's red the stance was
        // just recentred and the hands met the wall in that cooldown: the arms pushed the body back, the lean bent it to
        // the head that stayed (14.7 deg), the arms kept pressing, and the body went 0.06 to 0.11 m off.
        yield return MoveTrack(left, At(left, 0f, 0.85f), 0.4f);
        if (both)
            yield return MoveTrack(!left, At(!left, 0f, 0.85f), 0.4f);
        yield return SettleRecenter(rig);
        if (!stepOk)
            yield break;
        Locomotion.LocomotionInput.MarkOutside(contact: false);
        yield return WaitFor(() => Locomotion.LocomotionInput.OutsideNow, 1f);
        yield return WaitFor(() => !Locomotion.LocomotionInput.OutsideNow, 5f);
        shut = 0;
        yield return Press(ArmWallShutSeconds);
        UnityEngine.Object.Destroy(wall);
        yield return MoveTrack(left, At(left, 0f, 0.85f), 0.4f);
        if (both)
            yield return MoveTrack(!left, At(!left, 0f, 0.85f), 0.4f);
        string note = F(
            $"{(both ? "both hands" : "one hand")} into a wall {ArmWallAhead:0.00} m ahead of the body's eyes for {ArmWallSeconds:0} s: the mass centre went {wallMost:0.000} m off at most, {wallEnd:0.000} m at the end, the arms' push up to {wallPush:0.0} m/s^2; in the hold's cooldown after an outside mark ({shut} frames cooling) for {ArmWallShutSeconds:0} s: {most:0.000} m at most, {end:0.000} m at the end, push up to {push:0.0} m/s^2"
        );
        if (wallPush < ArmWallPushMin)
            Fail(
                F($"no case, the arms pushed under {ArmWallPushMin:0} m/s^2 on the wall: ") + note
            );
        else if (wallMost > ArmWallMost)
            Fail(F($"the arms pushed the standing body off (limit {ArmWallMost:0.00} m): ") + note);
        else if (shut == 0 || push < ArmWallPushMin)
            Fail(
                "no case for the shut gate, no cooldown after the outside mark or the arms pushed too little: "
                    + note
            );
        else if (most > ArmWallMost)
            Fail(
                F(
                    $"the arms pushed the body off with the hold's gate shut (limit {ArmWallMost:0.00} m): "
                ) + note
            );
        else
            stepNote += "; " + note;
    }

    /// <summary>The lower foot's rig height (as AvatarPatches reads the feet), NaN when a foot part is missing.</summary>
    static float LowerFoot(Character c)
    {
        var parts = c.refs.ragdoll.partDict;
        return
            parts.TryGetValue(BodypartType.Foot_L, out var fl)
            && fl != null
            && parts.TryGetValue(BodypartType.Foot_R, out var fr)
            && fr != null
            ? Mathf.Min(fl.Rig.position.y, fr.Rig.position.y)
            : float.NaN;
    }

    /// <summary>
    /// vr.239: seated mode with the head 0.45 m below standing (the seated height recalibrates), the right controller
    /// 0.1 m above the real floor, 0.4 m ahead: <see cref="SeatedReach"/> puts the rig hand within
    /// <c>Interaction.GrabRadius</c> of an Apple on the ground under it, and never below the virtual floor.
    /// </summary>
    IEnumerator SeatedReachStep()
    {
        var rig = VRRig.Instance;
        var setting = ComfortConfig.SeatedSetting;
        if (setting == null || rig.SeatedMode || rig.SeatedReachGain <= 1f)
        {
            stepSkip =
                "player.locomotion not installed, run already seated, or Comfort.SeatedReachGain 1";
            yield break;
        }
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float realFloor = XRRuntimeInfo.FloorTracking
            ? 0f
            : eye - HeightCalibration.DefaultStandingEyeHeight;
        HeadFrame(out var head, out var forward, out _);
        var rot = VRInput.HeadRotation;
        bodyRestore = () =>
        {
            setting.Value = false;
            ReleaseHead();
            Despawn();
        };
        ScriptHead(new Vector3(head.x, eye - 0.45f, head.z), rot);
        yield return null;
        float before = rig.HeightOffset;
        setting.Value = true;
        yield return WaitFor(() => rig.HeightOffset > before + 0.3f, 3f);
        float seatedEye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float virtualFloor = seatedEye - HeightCalibration.DefaultStandingEyeHeight;
        var controller = new Vector3(head.x, realFloor + 0.1f, head.z) + forward * 0.4f;
        SetHand(false, controller);
        yield return Wait(0.3f);
        var top = rig.Origin.TransformPoint(new Vector3(controller.x, seatedEye, controller.z));
        if (!Terrain(top, Vector3.down, 6f, out var ground))
        {
            Fail("no ground under the hand");
            yield break;
        }
        // Held still from the frame it spawns: this low it starts inside the terrain and falls through it (run 53,
        // PropDrop), and by the time two frames had passed at 13 fps it lay 0.18 m under the ground (run 19, #118).
        var item = SpawnTestItem(AppleFragment, ground.point + Vector3.up * 0.05f);
        if (!stepOk)
            yield break;
        // Rested on the ground: its pivot is at its top (collider y -0.376 to -0.022,
        // docs/research/item-grab-shapes.csv), so a pivot 0.05 m up left 0.028 m of it showing and the ground's slope
        // decided the step (#118). A thin item is #128.
        Physics.SyncTransforms();
        item.transform.position += Vector3.up * (ground.point.y - SolidBottom(item));
        if (item.rig != null)
            item.rig.position = item.transform.position;
        yield return Wait(0.3f);
        var hand = rig.RightHand.position;
        float reach = float.MaxValue;
        var nearest = hand;
        foreach (var col in item.GetComponentsInChildren<Collider>())
        {
            if (col.enabled && !col.isTrigger)
            {
                var p = col.ClosestPoint(hand);
                if (Vector3.Distance(hand, p) < reach)
                {
                    reach = Vector3.Distance(hand, p);
                    nearest = p;
                }
            }
        }
        float local = rig.RightHand.localPosition.y;
        float grab = Interact.InteractConfig.Instance.GrabRadius;
        // Which way the miss lies, and whether the hand moved off the spot the apple was put under (#118).
        var floorWorld = rig.Origin.TransformPoint(
            new Vector3(controller.x, virtualFloor, controller.z)
        );
        var note = F(
            $"seated eye {seatedEye:0.00} m, controller {controller.y - realFloor:0.00} m over the real floor, hand {local - virtualFloor:0.00} m over the virtual floor, {reach:0.00} m from the apple (grab radius {grab:0.00}; {FlatDistance(nearest, hand):0.00} level, {hand.y - nearest.y:0.00} above), the ground there {ground.point.y - floorWorld.y:0.00} m over the virtual floor, the apple's bottom {SolidBottom(item) - ground.point.y:0.00} m over that ground, the hand {hand.y - ground.point.y:0.00} m over the ground, {FlatDistance(hand, top):0.00} m level off where the apple was put under it, eye model f{RigDriver.EyeModel.X:0.00} u{RigDriver.EyeModel.Y:0.00}"
        );
        // A rested apple is tall enough to pass a hand the gain never lowered, on ground high under the body (#118).
        float want = SeatedReach.Y(
            controller.y,
            seatedEye,
            virtualFloor,
            rig.SeatedReachGain,
            true
        );
        if (local < virtualFloor - 0.01f)
            Fail("the hand went below the virtual floor: " + note);
        else if (Mathf.Abs(local - want) > 0.05f)
            Fail("the seated gain did not reach the hand: " + note);
        else if (reach > grab)
            Fail("a hand at the real floor cannot reach a ground item: " + note);
        else
            stepNote = note;
    }

    /// <summary>The lowest point of <paramref name="item"/>'s enabled solid colliders.</summary>
    static float SolidBottom(Item item)
    {
        float bottom = float.PositiveInfinity;
        foreach (var col in item.GetComponentsInChildren<Collider>())
            if (col.enabled && !col.isTrigger)
                bottom = Mathf.Min(bottom, col.bounds.min.y);
        return bottom;
    }
}
