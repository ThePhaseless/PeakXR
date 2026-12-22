using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The own eyes through a toss (#461): a friend's throw, staged offline with the game's own calls, keeps an awake
/// player in first person, level and steady, from the ground and off a wall.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The toss as <c>CharacterGrabbing.Throw</c> sends it (CharacterGrabbing.cs:340-345): an acceleration for
    /// one physics step, scaled per part by 0.7 to 1, so the body tumbles. Tuned in game for
    /// <see cref="TossMinAir"/> in the air.</summary>
    const float TossUp = 700f;

    const float TossAhead = 260f;

    const float TossMinRandom = 0.7f;

    /// <summary>Least time (s) no part of the body has ground close under it; less is a failed staging.</summary>
    const float TossMinAir = 0.6f;

    /// <summary>A part with no terrain this close (m) under it is in the air.</summary>
    const float TossClear = 0.35f;

    /// <summary>Ragdoll control under this is a tumble (CharacterClimbing.cs:152), and over this the body is getting up.
    /// Own copies, not the product's constants: the step also runs on a build from before the fix.</summary>
    const float TossTumbleControl = 0.25f;

    const float TossReturnControl = 0.6f;

    /// <summary>Starting values: most of the view's velocity (m/s) that is not the body's, as the 95th percentile of
    /// 0.1 s averages in the air, and most (m) one frame of getting up may move the view past the body.</summary>
    const float TossShake = 1.5f;

    const float TossShakeWindow = 0.1f;

    const float TossJump = 0.05f;

    /// <summary>rig.camera's fade for an eye behind or inside rock (its FadeOwner text, RigDriver.cs).</summary>
    const string WallFade = "rig.camera wall or eye guard";

    /// <summary>One frame of the view against the body it rides.</summary>
    struct TossFrame
    {
        public float Dt;

        /// <summary>The view's move less the body's (m).</summary>
        public Vector3 Off;
        public bool Aloft;
    }

    /// <summary>Holds <c>Camera.DetachOnRagdoll</c> and <c>ComfortEvents.Launch</c> at their defaults until the step's
    /// restore, so a player's saved choice does not decide the result. Returns the launch entry, null after a skip when
    /// one is missing.</summary>
    ConfigEntry<ComfortTreatment> PinOwnEyes()
    {
        var detach = CameraFeature.DetachOnRagdoll;
        var launch = TreatmentForStep("Launch");
        if (detach == null || launch == null)
        {
            stepSkip = "rig.camera or comfort.events not installed";
            return null;
        }
        bool was = detach.Value;
        OnRestore(() => detach.Value = was);
        detach.Value = (bool)detach.DefaultValue;
        launch.Value = (ComfortTreatment)launch.DefaultValue;
        return launch;
    }

    /// <summary>
    /// vr.148b (#461): a thrown player who is awake stays in their own eyes. Two tosses with the head held level: from a
    /// stand (<c>RPCA_Fall</c>, Character.cs:1792, and <c>Character.AddForce</c>, :1439) and off a wall climb. Until 2 s
    /// after control is back: the view never leaves the body; its root switches never (standing) or once, as control
    /// drops (off the wall); the horizon is level; in the air it moves as the body's mass centre does; it is never in the
    /// ground; getting up neither jumps nor fades; it ends at its height from before; the vignette closes in the air.
    /// </summary>
    IEnumerator TossStep()
    {
        if (PinOwnEyes() == null)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var fails = new List<string>();
        var notes = new List<string>();
        OnRestore(ReleaseHead);
        ScriptHead(
            VRInput.HeadPosition,
            Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward))
        );
        warpedForProp = true;

        yield return TossStand(c);
        if (!stepOk)
            yield break;
        yield return TossCase(c, rig, "standing", "vr-148b", null, fails, notes);
        if (!stepOk)
            yield break;

        yield return WarpBack();
        warpedForProp = true;
        yield return TossStand(c);
        if (!stepOk)
            yield break;
        float height = ViewOverGround(c, rig);
        yield return StartClimb(c);
        if (climbNote == null)
        {
            yield return Wait(1f);
            if (!c.data.isClimbing)
                climbNote = "the climb ended before the toss";
        }
        if (climbNote != null)
        {
            // The standing case's result is worth keeping beside the staging failure.
            SetupFailed($"off a wall: {climbNote} | {string.Join("; ", fails)} | {notes[0]}");
            yield break;
        }
        yield return TossCase(c, rig, "off a wall", "vr-148b-wall", height, fails, notes);
        if (stepOk)
            Conclude(fails, notes);
    }

    /// <summary>A still stand under full control, for a second.</summary>
    IEnumerator TossStand(Character c)
    {
        bool Stands() => c.data.isGrounded && c.data.currentRagdollControll > 0.9f;
        yield return WaitFor(Stands, 4f);
        yield return Wait(1f);
        if (!Stands())
            SetupFailed("no still stand before the toss");
    }

    /// <summary>No terrain within <see cref="TossClear"/> under any part of the body.</summary>
    static bool Aloft(Character c)
    {
        foreach (var part in c.refs.ragdoll.partList)
            if (Terrain(part.Rig.position, Vector3.down, TossClear, out _))
                return false;
        return true;
    }

    /// <summary>One toss of vr.148b, sampled every frame until 2 s after the body is up.
    /// <paramref name="wallHeight"/> is the eye height over the ground from before the climb; null tosses from the stand
    /// and reads it there.</summary>
    IEnumerator TossCase(
        Character c,
        VRRig rig,
        string name,
        string tag,
        float? wallHeight,
        List<string> fails,
        List<string> notes
    )
    {
        bool wall = wallHeight != null;
        float height = wallHeight ?? ViewOverGround(c, rig);
        var ahead = Flat(wall ? c.data.climbNormal : rig.Head.forward);
        int rootBefore = RigDriver.RootSwitchFrame;
        int rootLast = rootBefore;
        int switches = 0;
        int firstSwitch = -1;
        int lowFrame = -1;
        int seen = Time.frameCount;
        int offBody = 0,
            buried = 0,
            fades = 0,
            snaps = 0,
            litFrames = 0,
            airFrames = 0;
        string fadeBy = "";
        float air = 0f,
            roll = 0f,
            jump = 0f,
            upAt = -1f;
        bool shot = false;
        bool aloft = false;
        bool returning = false;
        var velocity = Vector3.zero;
        var before = Vector3.zero;
        var frames = new List<TossFrame>(1024);
        // Private in the game; resolved here because only this step sends it.
        var push = GameMember.Method(
            typeof(Character),
            "AddForce",
            new[] { typeof(Vector3), typeof(float), typeof(float) }
        );
        bool pushed = false;

        c.photonView.RPC("RPCA_Fall", RpcTarget.All, 3f, 0f);
        float start = Now;
        while (Now - start < 14f && (upAt < 0f || Now - upAt < 2f))
        {
            // Off a wall the push waits for the game to end the climb (a frame or two), whose own forces hold the body.
            if (!pushed && (!c.data.isClimbing || Now - start > 0.3f))
            {
                pushed = true;
                push.Invoke(
                    c,
                    new object[] { Vector3.up * TossUp + ahead * TossAhead, TossMinRandom, 1f }
                );
            }
            yield return null;
            var step = RigDriver.LastViewStep;
            float control = c.data.currentRagdollControll;
            if (lowFrame < 0 && control < TossTumbleControl)
                lowFrame = Time.frameCount;

            // The view's last step (the previous frame's LateUpdate) against the body's state read in that frame.
            if (step.Frame != seen && step.Dt > 0f)
            {
                seen = step.Frame;
                // The mean of the body's speed at both ends of the frame: at 15 fps gravity alone changes it by 1 m/s.
                var off = step.Anchor - (velocity + before) * (0.5f * step.Dt);
                frames.Add(
                    new TossFrame
                    {
                        Dt = step.Dt,
                        Off = off,
                        Aloft = aloft && !step.Snap,
                    }
                );
                if (returning)
                {
                    jump = Mathf.Max(jump, off.magnitude);
                    if (step.Snap)
                        snaps++;
                }
            }
            if (RigDriver.RootSwitchFrame != rootLast)
            {
                rootLast = RigDriver.RootSwitchFrame;
                if (switches++ == 0)
                    firstSwitch = rootLast;
            }

            if (!RigDriver.ViewOnBody || RigDriver.ViewDetached || RigDriver.EventDetach)
                offBody++;
            roll = Mathf.Max(roll, Vector3.Angle(rig.Origin.up, Vector3.up));
            string holder = VRFade.Target > 0.05f ? VRFade.Holder : null;
            bool wallFade = holder == WallFade;
            if (returning && holder != null && !wallFade)
            {
                fades++;
                fadeBy = holder;
            }
            var eye = rig.Head.position;
            if (!wallFade && (RigDriver.EyeInside(eye) || Terrain(eye, Vector3.down, 0.2f, out _)))
                buried++;

            aloft = pushed && upAt < 0f && Aloft(c);
            if (aloft)
            {
                air += Time.deltaTime;
                // The ring eases shut over the first moments of the flight.
                if (air > 0.2f)
                {
                    airFrames++;
                    if (LocomotionDriver.Intensity > 0f)
                        litFrames++;
                    if (!shot)
                    {
                        shot = true;
                        EnqueueShot(tag + "-air");
                    }
                }
            }
            before = velocity;
            velocity = RigDriver.ViewVelocity(c);
            returning = lowFrame >= 0 && control > TossReturnControl;
            if (lowFrame < 0 || control <= 0.9f)
                upAt = -1f;
            else if (upAt < 0f)
                upAt = Now;
        }

        bool up = upAt >= 0f;
        float rest = ViewOverGround(c, rig);
        yield return ShotNow(tag + "-up");
        float shake = TossShakeP95(frames, out float worst);
        bool ring = ComfortConfig.Vignette && ComfortConfig.VignetteStrength > 0.01f;
        notes.Add(
            F(
                $"{name}: in the air {air:0.00} s, off the body {offBody} frames, root switches {switches} (first {(firstSwitch < 0 || lowFrame < 0 ? "none" : F($"{firstSwitch - lowFrame:+0;-0;0} frames from the control drop"))}), tilt {roll:0.00} deg, shake {shake:0.00} m/s (worst {worst:0.00}), getting up {jump:0.000} m past the body in a frame, {snaps} snaps, {fades} faded frames{(fades > 0 ? " by " + fadeBy : "")}, eye in the ground {buried} frames, eye height {height:0.00} m before and {rest:0.00} m after, vignette on {litFrames} of {airFrames} air frames{(ring ? "" : " (off)")}"
            )
        );
        if (air < TossMinAir)
        {
            SetupFailed(
                F(
                    $"{name}: in the air {air:0.00} s < {TossMinAir:0.0} s | {string.Join("; ", notes)}"
                )
            );
            yield break;
        }
        void Judge(bool ok, string what)
        {
            if (!ok)
                fails.Add(name + ": " + what);
        }
        Judge(up, "not up again");
        Judge(offBody == 0, "the view left the own eyes");
        if (wall)
            Judge(
                switches == 1 && lowFrame >= 0 && Mathf.Abs(firstSwitch - lowFrame) <= 2,
                "the view root did not leave the torso once, as control dropped"
            );
        else
            Judge(switches == 0, "the view root switched");
        Judge(roll <= 0.1f, "the horizon tilted");
        Judge(shake <= TossShake, "the view shook in the air");
        Judge(buried == 0, "the eye was in the ground");
        Judge(jump <= TossJump && snaps == 0, "the view jumped while getting up");
        Judge(fades == 0, "the view faded while getting up");
        Judge(Mathf.Abs(rest - height) <= 0.1f, "the eyes ended at another height");
        Judge(!ring || litFrames >= airFrames * 0.8f, "no vignette in the air");
    }

    /// <summary>95th percentile and <paramref name="worst"/> of the view's velocity past the body's (m/s), each averaged
    /// over <see cref="TossShakeWindow"/> wholly in the air: a single frame's reads the physics step's jitter.</summary>
    static float TossShakeP95(List<TossFrame> frames, out float worst)
    {
        var speeds = new List<float>(frames.Count);
        for (int end = 0; end < frames.Count; end++)
        {
            var sum = Vector3.zero;
            float span = 0f;
            for (int i = end; i >= 0 && frames[i].Aloft && span < TossShakeWindow; i--)
            {
                sum += frames[i].Off;
                span += frames[i].Dt;
            }
            if (span >= TossShakeWindow)
                speeds.Add(sum.magnitude / span);
        }
        worst = float.NaN;
        if (speeds.Count == 0)
            return float.NaN;
        speeds.Sort();
        worst = speeds[^1];
        return speeds[Mathf.CeilToInt(speeds.Count * 0.95f) - 1];
    }
}
