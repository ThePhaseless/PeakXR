using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using BepInEx.Logging;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Ping;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.265b (#430): a tester saw the hand reticle "jump and glitch". No step watched it from frame to frame, so this one
/// records it every frame (at the frame's end, after its last pose) and fails on the jumps the issue names: (b) a
/// sweep over a wall's edge taking the depth between near ground and the 40 m miss in one frame (Core
/// <see cref="ReticleDepth"/> holds and eases it), (c) the reticle or its variant flickering while the hand is still,
/// (a) the reticle leaving the use hand's ray with no ping preview feeding it, (d) the laser near a pulled-in pause
/// menu after a focus loss, and drawn while the runtime has focus away. The use hand holds a dart launcher: an empty
/// hand has no reticle over ground or sky (#431), and the launcher's sight stays on over a miss. Each red names its rule
/// and the cause it supports; a "setup did not hold" red means the scene never posed the question.
/// </summary>
internal sealed partial class SelfTestRunner
{
    const string SteadyId = "vr.265b";

    /// <summary>Rule (b)'s near side and far side, metres from the eye: under 10 m, and the 40 m miss
    /// (<c>HandReticle.Range</c>, measured from the hand, so about 39 m from the eye).</summary>
    const float SteadyNear = 10f,
        SteadyFar = 39f;

    /// <summary>Phase A's sweep: 0.5 deg a frame up to 15 deg, over a wall whose top edge stands 8 deg up 4 m out.</summary>
    const float SweepStep = 0.5f,
        SweepTop = 15f,
        SweepEdge = 8f,
        SweepWall = 4f;

    /// <summary>The pause menu at about 0.83 m: the wall's face 0.93 m ahead, less <c>UiFollow.WallGap</c>.</summary>
    const float MenuWallFace = 0.93f;

    IEnumerator ReticleSteadyStep()
    {
        var cfg = UIWorldFeature.Settings;
        var rig = VRRig.Instance;
        var c = Character.localCharacter;
        if (cfg == null || rig == null || c == null)
        {
            Fail("setup did not hold: no ui.world settings, rig or character");
            yield break;
        }
        ClearStrayItems();
        var launcher = SteadyLauncher();
        if (launcher == null)
        {
            SetupSkip("no shootable item with an Action_RaycastDart");
            yield break;
        }
        // The hand the empty-handed use has, so the layout's ping stays on the other one (phase B).
        bool useLeft = PhysicalInteraction.UseHandLeft(c, secondary: false);
        HeadFrame(out var head, out var forward, out var right);
        SetHand(
            useLeft,
            head + forward * 0.3f + Vector3.down * 0.25f + right * (useLeft ? -0.15f : 0.15f)
        );
        yield return Wait(0.3f);
        yield return GiveAndHold(launcher, useLeft);
        if (!stepOk)
            yield break;
        if (LocalHold.ItemInLeftHand != useLeft || !HeldItem().CanUsePrimary())
        {
            Fail(
                $"setup did not hold: {HeldItem().name} in the {(LocalHold.ItemInLeftHand ? "left" : "right")} hand, usable {HeldItem().CanUsePrimary()}"
            );
            yield break;
        }
        var was = cfg.Reticle.Value;
        int savedState = XRSessionState.OpenXRState;
        bool savedLost = XRSessionState.OpenVRFocusLost;
        bool savedIdle = XRSessionState.OpenVRIdle;
        using var tap = new NoControlTap();
        var watch = new ReticleWatch();
        var fails = new List<string>();
        var notes = new List<string>();
        try
        {
            cfg.Reticle.Value = ReticleMode.Hand;
            BepInEx.Logging.Logger.Listeners.Add(tap);
            // A resting thumb: an open hand with the thumb lifted is the ping-aim point and would take the ping's aim
            // (PingRules.ButtonHandLeft), so phase B's preview would leave from the use hand and never move the reticle.
            Script(useLeft).ThumbrestTouch = true;
            // A finger on the trigger draws the launcher's aim line, which feeds the reticle its end: no ray to watch.
            Script(useLeft).TriggerTouch = false;
            yield return Wait(0.3f);
            yield return SweepPhase(watch, useLeft, fails, notes);
            yield return OffHandPhase(watch, useLeft, fails, notes);
            yield return FocusResumePhase(watch, tap, useLeft, fails, notes);
        }
        finally
        {
            cfg.Reticle.Value = was;
            BepInEx.Logging.Logger.Listeners.Remove(tap);
            XRSessionState.OpenXRState = savedState;
            XRSessionState.OpenVRFocusLost = savedLost;
            XRSessionState.OpenVRIdle = savedIdle;
            Script(useLeft).ThumbrestTouch = false;
            Script(useLeft).TriggerTouch = true;
            if (reticleWall != null)
                Destroy(reticleWall);
            ClosePause();
        }
        if (!stepOk)
            yield break;
        fails.AddRange(watch.Reds());
        notes.Insert(0, watch.Counts());
        Plugin.Log.LogInfo($"[selftest] {SteadyId} summary: {string.Join("; ", notes)}");
        Conclude(fails, notes);
    }

    /// <summary>A launcher the game shows its shoot reticle for and lets fire at nothing: a dart needs no hit, so its
    /// picture does not change between hit and miss. The rope launcher, unusable on a miss (RopeShooter.cs:69), is
    /// vr.265's.</summary>
    static Item SteadyLauncher()
    {
        foreach (var item in SandboxActions.Items)
            if (
                item != null
                && item.UIData.isShootable
                && item.TryGetComponent<Action_RaycastDart>(out _)
            )
                return item;
        return null;
    }

    GameObject reticleWall;

    static readonly WaitForEndOfFrame SteadyFrameEnd = new();

    /// <summary>A Map-layer box (as vr.208's test wall), moved for each phase that needs one.</summary>
    void PlaceReticleWall(Vector3 centre, Vector3 facing, Vector3 size)
    {
        if (reticleWall == null)
        {
            reticleWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            reticleWall.name = "PeakXR_TestReticleWall";
            reticleWall.layer = LayerMask.NameToLayer("Map");
        }
        reticleWall.SetActive(true);
        reticleWall.transform.SetPositionAndRotation(centre, Quaternion.LookRotation(facing));
        reticleWall.transform.localScale = size;
        Physics.SyncTransforms();
    }

    static Vector3 Pitched(Vector3 heading, float deg) =>
        (heading * Mathf.Cos(deg * Mathf.Deg2Rad)) + (Vector3.up * Mathf.Sin(deg * Mathf.Deg2Rad));

    /// <summary>Phase A: the use hand from the ground 3 m ahead up over a wall's top edge into empty sky and back, 0.5
    /// deg a frame, still for 1 s at each end. Rules (b) and (c).</summary>
    IEnumerator SweepPhase(ReticleWatch w, bool useLeft, List<string> fails, List<string> notes)
    {
        var rig = VRRig.Instance;
        HeldRay(rig, useLeft, out var origin, out _);
        var facing = Flat(rig.Head.forward);
        // A heading whose sky past the edge is empty within 45 m in everything the reticle's ray hits, so the miss
        // there is the 40 m Range and not a far cliff; vr.265's refused aim searches the sky the same way.
        Vector3 heading = facing;
        RaycastHit groundAt = default,
            groundNear = default;
        float yawUsed = float.NaN;
        foreach (float yaw in PingYaws)
        {
            heading = Quaternion.Euler(0f, yaw, 0f) * facing;
            bool sky = true;
            for (float p = SweepEdge + 1f; p <= SweepTop && sky; p += 3f)
                // From past the held launcher's muzzle.
                sky = !Physics.Raycast(
                    origin + (Pitched(heading, p) * 1.2f),
                    Pitched(heading, p),
                    45f,
                    HelperFunctions.AllPhysical,
                    QueryTriggerInteraction.Ignore
                );
            if (
                sky
                && Terrain(
                    origin + (heading * SweepWall) + (Vector3.up * 3f),
                    Vector3.down,
                    8f,
                    out groundAt
                )
                && Terrain(
                    origin + (heading * 3f) + (Vector3.up * 3f),
                    Vector3.down,
                    8f,
                    out groundNear
                )
            )
            {
                yawUsed = yaw;
                break;
            }
        }
        if (float.IsNaN(yawUsed))
        {
            fails.Add(
                "setup did not hold: A: no heading with ground 3-4 m out and sky empty within 45 m past the wall's edge"
            );
            yield break;
        }
        float top = origin.y + (SweepWall * Mathf.Tan(SweepEdge * Mathf.Deg2Rad));
        float bottom = groundAt.point.y - 0.5f;
        var flatOrigin = new Vector3(origin.x, 0f, origin.z);
        PlaceReticleWall(
            flatOrigin + (heading * (SweepWall + 0.05f)) + (Vector3.up * ((top + bottom) * 0.5f)),
            heading,
            new Vector3(2.5f, top - bottom, 0.1f)
        );
        w.Wall = reticleWall.GetComponent<Collider>();
        float start = -Mathf.Atan2(origin.y - groundNear.point.y, 3f) * Mathf.Rad2Deg;
        w.Begin('A');
        float pitch = start;
        yield return ReticleHold(w, useLeft, heading, pitch);
        for (; pitch < SweepTop; pitch += SweepStep)
            yield return ReticleSweepFrame(w, useLeft, heading, pitch, still: false);
        yield return ReticleHold(w, useLeft, heading, SweepTop);
        for (pitch = SweepTop; pitch > start; pitch -= SweepStep)
            yield return ReticleSweepFrame(w, useLeft, heading, pitch, still: false);
        yield return ReticleHold(w, useLeft, heading, start);
        notes.Add(
            F(
                $"A: yaw {yawUsed:0} deg, pitch {start:0.0} to {SweepTop:0} deg over the wall's edge at {SweepEdge:0} deg {SweepWall:0} m out; {w.SweepNote()}"
            )
        );
        if (w.WallFrames == 0 || w.SkyFrames == 0)
            fails.Add(
                $"setup did not hold: A: the sweep never crossed the wall's edge ({w.WallFrames} frames on the wall, {w.SkyFrames} at the 40 m miss)"
            );
        w.LogBreaks();
        // The shot at the largest jump: the hand back on the aim just before it.
        if (w.MaxAim.sqrMagnitude > 0f)
        {
            for (float until = Now + 0.4f; Now < until; )
            {
                HeldRay(rig, useLeft, out var from, out _);
                AimHeldAt(rig, useLeft, from + (w.MaxAim * 10f));
                yield return null;
            }
        }
        yield return ShotAt("vr-265b-reticle-steady", HudSplit.ReticlePoint);
        reticleWall.SetActive(false);
        Physics.SyncTransforms();
    }

    IEnumerator ReticleHold(ReticleWatch w, bool useLeft, Vector3 heading, float pitch)
    {
        w.StillFrom();
        for (float until = Now + 1f; Now < until; )
            yield return ReticleSweepFrame(w, useLeft, heading, pitch, still: true);
    }

    IEnumerator ReticleSweepFrame(
        ReticleWatch w,
        bool useLeft,
        Vector3 heading,
        float pitch,
        bool still
    )
    {
        var rig = VRRig.Instance;
        HeldRay(rig, useLeft, out var from, out _);
        AimHeldAt(rig, useLeft, from + (Pitched(heading, pitch) * 10f));
        yield return SteadyFrameEnd;
        w.Record(useLeft, still, aimHeld: false);
    }

    /// <summary>Phase B: the use hand still on the ground, the off hand's ping preview cued: the thumb on and off its
    /// button at 4 Hz for 2 s, resting 2 s, then a short press while that hand sweeps from the ground into empty
    /// sky, after both hands have rested 1 s on B's aims, so the reticle's ease-in from phase A's last aim has ended.
    /// Rule (a); the jumps between the two hands are record-only.</summary>
    IEnumerator OffHandPhase(ReticleWatch w, bool useLeft, List<string> fails, List<string> notes)
    {
        if (
            !ControllerLabels.ForAction(
                VRAction.Ping,
                VRInput.LeftHanded,
                LocalHold.ItemInLeftHand,
                out bool pingLeft,
                out var control
            )
            || control != VRControl.Secondary
        )
        {
            fails.Add("setup did not hold: B: the layout's ping is not on an upper face button");
            yield break;
        }
        if (pingLeft == useLeft)
        {
            fails.Add(
                "setup did not hold: B: the ping button is on the use hand, so no other hand can feed the reticle"
            );
            yield break;
        }
        var rig = VRRig.Instance;
        var c = Character.localCharacter;
        HeadFrame(out _, out var forward, out _);
        var ground =
            rig.Head.position
            + (rig.Origin.TransformDirection(forward) * 3f)
            + (Vector3.down * 1.6f);
        var flat = Flat(rig.Head.forward);
        var side = Vector3.Cross(Vector3.up, flat) * (pingLeft ? -1f : 1f);
        var offGround = c.Center + (flat * 4f) + (side * 2f);
        if (Terrain(offGround + (Vector3.up * 2f), Vector3.down, 6f, out var hit))
            offGround = hit.point;
        HandBesideHead(pingLeft);
        yield return GripTo(pingLeft, 0f, 0.1f);
        // Sky for the ping ray: TerrainMap with no range limit (PingPreview).
        var from = rig.Aim(pingLeft).position;
        var offFlat = Flat(offGround - from);
        var sky = offGround;
        bool skyFound = false;
        for (float p = 30f; p <= 80f && !skyFound; p += 25f)
        {
            skyFound = !Physics.Raycast(
                from,
                Pitched(offFlat, p),
                float.PositiveInfinity,
                HelperFunctions.terrainMapMask
            );
            if (skyFound)
                sky = from + (Pitched(offFlat, p) * 10f);
        }
        if (!skyFound)
            fails.Add("setup did not hold: B: no sky free of terrain above the off hand's aim");
        // Phase A leaves the use hand on the aim before its largest jump, the last miss before the wall's edge, where the
        // reticle rests at the range. The first hit after that eases in (Core ReticleDepth), which rule (a) would count
        // as a jump with the hand still. So both hands take B's aims for 1 s first, as vr.265 settles before it judges.
        Vector3 before = HudSplit.ReticlePoint,
            settled = before;
        for (float until = Now + 1f; Now < until; )
        {
            AimHeldAt(rig, useLeft, ground);
            AimHand(rig, pingLeft, offGround);
            yield return SteadyFrameEnd;
            before = settled;
            settled = HudSplit.ReticlePoint;
        }
        // An ease-in's steps only shrink and its landing is under 5 cm, so a step this small cannot be followed by one
        // over rule (a)'s 0.5 m; 0.1 m is clear of hand noise on a ground hit at about 27 deg.
        float last = Vector3.Distance(before, settled);
        if (last > 0.1f)
        {
            fails.Add(
                F(
                    $"setup did not hold: B: the reticle had not settled on the ground after 1 s on the aim (last step {last:0.00} m)"
                )
            );
            yield break;
        }
        w.Begin('B');
        float start = Now;
        while (Now - start < 6.4f)
        {
            float t = Now - start;
            ref var off = ref Script(pingLeft);
            // 0.5 s calm, 2 s of a 4 Hz touch, 2 s resting, 0.4 s press sweeping into the sky, 1.5 s after.
            off.SecondaryTouch =
                t >= 0.5f && t < 4.9f && (t >= 2.5f || (t - 0.5f) % 0.25f < 0.125f);
            off.Secondary = t >= 4.5f && t < 4.9f;
            var offAim = off.Secondary
                ? Vector3.Lerp(offGround, sky, (t - 4.5f) / 0.4f)
                : offGround;
            AimHeldAt(rig, useLeft, ground);
            AimHand(rig, pingLeft, offAim);
            yield return SteadyFrameEnd;
            w.Record(useLeft, still: true, aimHeld: false, pingLeft);
        }
        Script(pingLeft).SecondaryTouch = false;
        Script(pingLeft).Secondary = false;
        notes.Add(
            F($"B: the off hand's ping {(pingLeft ? "left" : "right")}, {w.PingNote(Now - start)}")
        );
        if (w.PingFrames == 0)
            fails.Add(
                "setup did not hold: B: the off hand's ping preview never showed, not even on the press"
            );
        if (w.WrongHandFrames > 0)
            fails.Add(
                $"setup did not hold: B: the ping preview left from the use hand on {w.WrongHandFrames} frames"
            );
        w.LogBreaks();
    }

    /// <summary>Phase C: facing a wall that pulls the menu in to about 0.83 m, a 0.2 s focus loss (OpenXR VISIBLE, as
    /// vr.260 writes it) opens the pause menu; the use hand holds its laser on Resume for 1 s, pulls the trigger, and
    /// the hand reticle is watched for 1 s after the menu closes. Rule (d).</summary>
    IEnumerator FocusResumePhase(
        ReticleWatch w,
        NoControlTap tap,
        bool useLeft,
        List<string> fails,
        List<string> notes
    )
    {
        var rig = VRRig.Instance;
        var eye = rig.Head.position;
        var ahead = Flat(rig.Head.forward);
        HeadFrame(out var head, out var forward, out var right);
        bool other = !useLeft;
        // Close in, and before the wall comes: the launcher reaches 0.8 m past the hand and must not be shoved by it.
        Script(useLeft).Position =
            head + ((useLeft ? -right : right) * 0.15f) + (Vector3.down * 0.2f) + (forward * 0.05f);
        Script(other).Position =
            head + ((other ? -right : right) * 0.15f) + (Vector3.down * 0.2f) + (forward * 0.2f);
        Script(other).Rotation = HandLook(Vector3.down + (forward * 0.2f), forward);
        yield return Wait(0.3f);
        PlaceReticleWall(
            eye + (ahead * (MenuWallFace + 0.05f)),
            ahead,
            new Vector3(3f, 2.5f, 0.1f)
        );
        yield return Wait(0.3f);
        w.Begin('C');
        Play(4);
        for (float until = Now + 0.2f; Now < until; )
            yield return SteadyRecord(w, useLeft, aimHeld: false);
        Play(5);
        for (float until = Now + 2f; Now < until && !GUIManager.InPauseMenu; )
            yield return SteadyRecord(w, useLeft, aimHeld: false);
        if (!GUIManager.InPauseMenu)
        {
            fails.Add(
                "setup did not hold: C: the 0.2 s focus loss opened no pause menu (UI.PauseOnDashboard)"
            );
            yield break;
        }
        // Placed, scaled in (SettleSeconds 0.6) and wall-tested, as vr.208 waits.
        for (float until = Now + 1f; Now < until; )
            yield return SteadyRecord(w, useLeft, aimHeld: false);
        var page = FindAnyObjectByType<PauseMenuMainPage>();
        var button = page != null ? page.resumeButton : null;
        if (button == null)
        {
            fails.Add("setup did not hold: C: no PauseMenuMainPage.resumeButton");
            yield break;
        }
        var rect = (RectTransform)button.transform;
        var target = rect.TransformPoint(rect.rect.center);
        float menu = Vector3.Distance(rig.Head.position, target);
        if (menu > 1f)
            fails.Add(
                F(
                    $"setup did not hold: C: Resume {menu:0.00} m from the eye, the wall did not pull the menu in"
                )
            );
        // Both hands on Resume, so the laser holds there whichever hand drives it (UI.Pointer.PointerHand, LastUsed
        // keeps the last pull's hand: PointerHands.ActiveLeft, reported as LaserPointer.OverLeft); that hand pulls.
        for (float until = Now + 1f; Now < until; )
        {
            AimHand(rig, true, target);
            AimHand(rig, false, target);
            yield return SteadyRecord(w, LaserPointer.OverLeft, aimHeld: true);
        }
        bool laserLeft = LaserPointer.OverLeft;
        var over = LaserPointer.Over;
        w.OverAtPress = over != null ? over.name : "nothing";
        if (over == null || !LaserPointer.DotShown || !LaserPointer.Showing)
        {
            fails.Add(
                $"setup did not hold: C: the laser is not on the menu after 1 s aimed at Resume (over '{w.OverAtPress}', dot {LaserPointer.DotShown})"
            );
            yield break;
        }
        int before = tap.Count;
        Script(laserLeft).Trigger = 1f;
        for (float until = Now + 0.15f; Now < until; )
        {
            AimHand(rig, true, target);
            AimHand(rig, false, target);
            yield return SteadyRecord(w, laserLeft, aimHeld: true);
        }
        Script(laserLeft).Trigger = 0f;
        for (float until = Now + 2f; Now < until && GUIManager.InPauseMenu; )
        {
            AimHand(rig, true, target);
            AimHand(rig, false, target);
            yield return SteadyRecord(w, laserLeft, aimHeld: true);
        }
        w.NoControl = tap.Count - before;
        w.MenuStayed = GUIManager.InPauseMenu;
        w.AfterMenu();
        for (float until = Now + 1f; Now < until; )
        {
            AimHand(rig, true, target);
            AimHand(rig, false, target);
            yield return SteadyRecord(w, useLeft, aimHeld: false);
        }
        notes.Add(
            F(
                $"C: Resume {menu:0.00} m from the eye, the {(laserLeft ? "left" : "right")} hand's laser over '{w.OverAtPress}' at the press; {w.FocusNote()}"
            )
        );
        w.LogBreaks();
    }

    static IEnumerator SteadyRecord(ReticleWatch w, bool useLeft, bool aimHeld)
    {
        yield return SteadyFrameEnd;
        w.Record(useLeft, still: false, aimHeld);
    }

    /// <summary>Counts the laser's "press on ... found no control" lines (LaserPointer.cs:543), Info lines that
    /// <see cref="ModLogTap"/> leaves out.</summary>
    sealed class NoControlTap : ILogListener
    {
        int count;

        public int Count => Volatile.Read(ref count);

        public void LogEvent(object sender, LogEventArgs eventArgs)
        {
            if (
                eventArgs.Data?.ToString() is { } text
                && text.StartsWith("[ui.world] laser press", StringComparison.Ordinal)
                && text.Contains("found no control", StringComparison.Ordinal)
            )
                Interlocked.Increment(ref count);
        }

        public void Dispose() { }
    }

    /// <summary>One frame of the hand reticle and the laser, read at the frame's end.</summary>
    struct ReticleFrame
    {
        public float T;
        public bool Shown;
        public Vector3 Point;
        public float Depth;
        public float JumpM;
        public float JumpDeg;
        public float Off;
        public float Turn;
        public Vector3 Aim;
        public bool Ping;
        public float FromPing;
        public int Variant;
        public Collider Hit;
        public float HitDepth;
        public bool Focus;
        public bool Laser;
        public bool Dot;
        public Vector3 BeamEnd;
        public float CursorDeg;
        public bool Over;
        public int Broke;
    }

    /// <summary>
    /// The per-frame record (a preallocated ring, so <see cref="Record"/> allocates nothing) and the rules judged on
    /// it: A judges (b) and, while the hand is still, (c); B judges (a); C judges (d). Breaking frames are logged
    /// after each phase, so the log writes never stall the frames measured.
    /// </summary>
    sealed class ReticleWatch
    {
        const int RuleA = 1,
            RuleB = 2,
            RuleC = 4,
            RuleDCursor = 8,
            RuleDFocus = 16;

        static readonly string[] RuleNames =
        {
            "a",
            "b",
            "c",
            "d cursor jump",
            "d laser without focus",
        };

        readonly ReticleFrame[] ring = new ReticleFrame[2048];
        readonly RaycastHit[] hits = new RaycastHit[16];
        readonly int[] breaks = new int[5];
        readonly float[] changes = new float[3];
        int count,
            phaseStart,
            changeCount;
        char phase;
        ReticleFrame prev;

        public Collider Wall;
        public int WallFrames,
            SkyFrames,
            PingFrames,
            WrongHandFrames,
            NoControl;
        public bool MenuStayed;
        public string OverAtPress = "nothing";
        public Vector3 MaxAim;

        float maxJumpM,
            maxJumpDeg,
            maxTurn,
            maxDepthBefore,
            maxDepthAfter;
        Collider maxHitBefore,
            maxHitAfter;
        float maxHitDepthBefore,
            maxHitDepthAfter;
        int sincePing = 99;

        string MaxHits() =>
            F(
                $"'{Name(maxHitBefore)}' {maxHitDepthBefore:0.00} m -> '{Name(maxHitAfter)}' {maxHitDepthAfter:0.00} m"
            );

        float worstOff,
            worstStillJump,
            worstCursor;
        int onPing,
            onRay,
            elsewhere,
            hidden,
            switches,
            lastSide,
            focusFrames,
            overChanges;
        Vector3 lastDot;
        bool dotSeen,
            afterMenu,
            reticleBack;
        float dotToReticle = -1f,
            dotToReticleDeg;

        public void Begin(char name)
        {
            phase = name;
            phaseStart = count;
            prev = default;
            changeCount = 0;
        }

        /// <summary>The hand holds still from here: rule (c) counts changes in this window only.</summary>
        public void StillFrom() => changeCount = 0;

        public void AfterMenu() => afterMenu = true;

        public void Record(bool useLeft, bool still, bool aimHeld, bool pingLeft = false)
        {
            var rig = VRRig.Instance;
            var eye = rig.Head.position;
            var aim = rig.Aim(useLeft);
            Vector3 from = aim.position,
                dir = aim.forward;
            if (useLeft == LocalHold.ItemInLeftHand)
                HeldRay(rig, useLeft, out from, out dir);
            bool ping = PingInput.ButtonAiming(out bool fromLeft);
            var f = new ReticleFrame
            {
                T = Time.realtimeSinceStartup,
                Shown = HudSplit.ReticleShown,
                Point = HudSplit.ReticlePoint,
                Aim = dir,
                Ping = ping,
                FromPing = Vector3.Distance(HudSplit.ReticlePoint, PingPreview.EndPoint),
                Variant = ActiveVariant(),
                Focus = VRSession.HasFocus,
                Laser = LaserPointer.Showing,
                Dot = LaserPointer.DotShown,
                BeamEnd = LaserPointer.BeamEnd,
                Over = LaserPointer.Over != null,
            };
            f.Depth = Vector3.Distance(eye, f.Point);
            f.Off = Vector3.Cross(dir, f.Point - from).magnitude;
            f.Turn = count > phaseStart ? Vector3.Angle(prev.Aim, f.Aim) : 0f;
            if (count > phaseStart && prev.Shown && f.Shown)
            {
                f.JumpM = Vector3.Distance(prev.Point, f.Point);
                f.JumpDeg = Vector3.Angle(prev.Point - eye, f.Point - eye);
            }
            if (count > phaseStart && prev.Dot && f.Dot)
                f.CursorDeg = Vector3.Angle(prev.BeamEnd - eye, f.BeamEnd - eye);
            CastUseRay(from, dir, ref f);
            Judge(ref f, still, aimHeld, pingLeft, fromLeft);
            ring[count % ring.Length] = f;
            count++;
            prev = f;
        }

        /// <summary>What the use hand's ray meets, as HandReticle casts it, before the depth is eased.</summary>
        void CastUseRay(Vector3 from, Vector3 dir, ref ReticleFrame f)
        {
            int n = Physics.RaycastNonAlloc(
                from,
                dir,
                hits,
                40f,
                HelperFunctions.AllPhysical,
                QueryTriggerInteraction.Ignore
            );
            var c = Character.localCharacter;
            f.HitDepth = 40f;
            if (c == null)
                return;
            var body = c.transform;
            var held = c.data.currentItem;
            for (int i = 0; i < n; i++)
            {
                var t = hits[i].collider.transform;
                if (
                    hits[i].distance < f.HitDepth
                    && !t.IsChildOf(body)
                    && (held == null || !t.IsChildOf(held.transform))
                )
                {
                    f.HitDepth = hits[i].distance;
                    f.Hit = hits[i].collider;
                }
            }
        }

        void Judge(ref ReticleFrame f, bool still, bool aimHeld, bool pingLeft, bool fromLeft)
        {
            bool first = count == phaseStart;
            if (phase == 'A')
            {
                if (f.Shown && f.Hit != null && f.Hit == Wall)
                    WallFrames++;
                if (f.Shown && f.Depth >= SteadyFar)
                    SkyFrames++;
                bool edge =
                    (prev.Depth < SteadyNear && f.Depth >= SteadyFar)
                    || (prev.Depth >= SteadyFar && f.Depth < SteadyNear);
                if (!first && prev.Shown && f.Shown && edge && f.Turn <= 1f)
                    Break(ref f, RuleB);
                if (!first && still && (f.Shown != prev.Shown || f.Variant != prev.Variant))
                {
                    changes[changeCount % 3] = f.T;
                    changeCount++;
                    if (changeCount >= 3 && f.T - changes[(changeCount - 3) % 3] <= 1f)
                        Break(ref f, RuleC);
                }
                if (f.JumpM > maxJumpM)
                {
                    maxJumpM = f.JumpM;
                    maxJumpDeg = f.JumpDeg;
                    maxTurn = f.Turn;
                    maxDepthBefore = prev.Depth;
                    maxDepthAfter = f.Depth;
                    maxHitBefore = prev.Hit;
                    maxHitAfter = f.Hit;
                    maxHitDepthBefore = prev.HitDepth;
                    maxHitDepthAfter = f.HitDepth;
                    MaxAim = prev.Aim;
                }
            }
            else if (phase == 'B')
            {
                if (f.Ping)
                {
                    PingFrames++;
                    if (fromLeft != pingLeft)
                        WrongHandFrames++;
                }
                // A point fed last frame still counts (HandReticle.Feed), so "no feed" is no preview on either.
                // ...and the hop back to the use ray the frame after the linger is the preview ending, not a jump: rule
                // (a) waits two frames after the last preview frame.
                sincePing = f.Ping ? 0 : sincePing + 1;
                bool fed = sincePing <= 2;
                if (f.Shown && !fed && f.Off > 0.02f)
                {
                    worstOff = Mathf.Max(worstOff, f.Off);
                    Break(ref f, RuleA);
                }
                else if (!first && !fed && f.JumpM > 0.5f && f.Turn < 1f)
                {
                    worstStillJump = Mathf.Max(worstStillJump, f.JumpM);
                    Break(ref f, RuleA);
                }
                // 0 hidden, 1 on the ping end, 2 on the use ray, 3 elsewhere.
                int side = 3;
                if (!f.Shown)
                    side = 0;
                else if (f.Ping && f.FromPing <= 0.05f)
                    side = 1;
                else if (f.Off <= 0.02f)
                    side = 2;
                if (side == 0)
                    hidden++;
                else if (side == 1)
                    onPing++;
                else if (side == 2)
                    onRay++;
                else
                    elsewhere++;
                if (side is 1 or 2)
                {
                    if (lastSide != 0 && side != lastSide)
                        switches++;
                    lastSide = side;
                }
            }
            else
            {
                if (f.Laser && !f.Focus)
                {
                    focusFrames++;
                    Break(ref f, RuleDFocus);
                }
                if (aimHeld && !first && f.CursorDeg > 3f && f.Turn < 0.5f)
                {
                    worstCursor = Mathf.Max(worstCursor, f.CursorDeg);
                    Break(ref f, RuleDCursor);
                }
                if (aimHeld && !first && f.Over != prev.Over)
                    overChanges++;
                if (f.Dot)
                {
                    lastDot = f.BeamEnd;
                    dotSeen = true;
                }
                if (afterMenu && !reticleBack && f.Shown && dotSeen)
                {
                    reticleBack = true;
                    var eye = VRRig.Instance.Head.position;
                    dotToReticle = Vector3.Distance(lastDot, f.Point);
                    dotToReticleDeg = Vector3.Angle(lastDot - eye, f.Point - eye);
                }
            }
        }

        void Break(ref ReticleFrame f, int rule)
        {
            f.Broke |= rule;
            for (int i = 0; i < breaks.Length; i++)
                if (rule == 1 << i)
                    breaks[i]++;
        }

        static int ActiveVariant()
        {
            var root = HudSplit.ReticleRoot;
            if (root == null)
                return -1;
            int active = -1;
            for (int i = 0; i < root.childCount; i++)
                if (root.GetChild(i).gameObject.activeSelf)
                    active = i;
            return active;
        }

        static string VariantName(int i)
        {
            var root = HudSplit.ReticleRoot;
            return root != null && i >= 0 && i < root.childCount ? root.GetChild(i).name : "none";
        }

        static string Name(Collider c) => c != null ? c.name : "none";

        /// <summary>Logs this phase's breaking frames beside the frame before each, 12 per rule at most.</summary>
        public void LogBreaks()
        {
            int from = Math.Max(phaseStart, count - ring.Length + 1);
            if (from > phaseStart + 1)
                Plugin.Log.LogInfo(
                    $"[selftest] {SteadyId} {phase}: the first {from - phaseStart} frames left the ring before the log"
                );
            var logged = new int[breaks.Length];
            for (int k = Math.Max(from, phaseStart + 1); k < count; k++)
            {
                ref var f = ref ring[k % ring.Length];
                if (f.Broke == 0)
                    continue;
                ref var p = ref ring[(k - 1) % ring.Length];
                for (int i = 0; i < breaks.Length; i++)
                {
                    if ((f.Broke & (1 << i)) == 0 || logged[i]++ >= 12)
                        continue;
                    Plugin.Log.LogInfo(
                        F(
                            $"[selftest] {SteadyId} {phase} rule {RuleNames[i]}: frame {k - phaseStart} t {f.T:0.000}, shown {p.Shown}->{f.Shown}, depth {p.Depth:0.00}->{f.Depth:0.00} m, "
                        )
                            + F(
                                $"jump {f.JumpM:0.00} m {f.JumpDeg:0.0} deg, hand turn {f.Turn:0.00} deg, off the use ray {f.Off * 100f:0.0} cm, "
                            )
                            + F(
                                $"ping preview {p.Ping}->{f.Ping} ({f.FromPing:0.00} m from its end), hit '{Name(p.Hit)}' {p.HitDepth:0.00} -> '{Name(f.Hit)}' {f.HitDepth:0.00} m, "
                            )
                            + F(
                                $"variant {VariantName(p.Variant)}->{VariantName(f.Variant)}, focus {f.Focus}, laser {f.Laser} dot {f.Dot} cursor step {f.CursorDeg:0.0} deg over {f.Over}"
                            )
                    );
                }
            }
        }

        public string SweepNote() =>
            F(
                $"{WallFrames} frames on the wall, {SkyFrames} at the 40 m miss; largest jump {maxJumpM:0.00} m / {maxJumpDeg:0.0} deg at a {maxTurn:0.00} deg turn, depth {maxDepthBefore:0.00} -> {maxDepthAfter:0.00} m, hit {MaxHits()}"
            );

        public string PingNote(float seconds) =>
            F(
                $"preview {PingFrames} frames; the reticle on the ping end {onPing}, on the use ray {onRay}, elsewhere {elsewhere}, hidden {hidden}; {switches} switches between the hands ({switches / Mathf.Max(seconds, 0.01f):0.0}/s, record-only)"
            );

        public string FocusNote() =>
            F(
                $"laser drawn without focus {focusFrames} frames; worst cursor step on the held aim {worstCursor:0.0} deg; press found no control {NoControl}, menu stayed open {MenuStayed}; "
            )
            + F(
                $"hover changes on the held aim {overChanges} (designed x{LaserLook.HoverScale:0.0}, record-only); "
            )
            + (
                reticleBack
                    ? F(
                        $"laser dot's last point to the reticle's first {dotToReticle:0.00} m / {dotToReticleDeg:0.0} deg (record-only)"
                    )
                    : "no hand reticle within 1 s of the menu closing"
            );

        public string Counts() =>
            $"rules broken (frames): a {breaks[0]}, b {breaks[1]}, c {breaks[2]}, d cursor jump {breaks[3]}, d no control {NoControl}, d laser without focus {breaks[4]}";

        public IEnumerable<string> Reds()
        {
            if (breaks[1] > 0)
                yield return F(
                    $"regressed (rule b, #430): {breaks[1]} frames took the depth between under {SteadyNear:0} m and the 40 m miss on a sweep step under 1 deg (the script turns {SweepStep:0.0} deg a frame) (largest {maxDepthBefore:0.00} -> {maxDepthAfter:0.00} m, {maxJumpM:0.00} m / {maxJumpDeg:0.0} deg, hit {MaxHits()}); the reticle's depth jumps around a miss again instead of holding and easing (Core ReticleDepth, HandReticle)"
                );
            if (breaks[2] > 0)
                yield return $"reproduced (rule c): the reticle or its variant changed 3 times within 1 s on {breaks[2]} frames with the hand still; supports cause 4 (the game's variant swaps, GUIManager.UpdateReticle) or a flickering hit";
            if (breaks[0] > 0)
                yield return F(
                    $"reproduced (rule a): {breaks[0]} frames with no ping preview in the last two frames put the reticle off the use hand's ray (worst {worstOff * 100f:0.0} cm off, worst jump {worstStillJump:0.00} m with the hand still); supports cause 1 (a fed point from the other hand, HandReticle.Feed) or cause 5 (hits past 16 dropped)"
                );
            if (breaks[3] > 0)
                yield return F(
                    $"reproduced (rule d): the laser cursor moved over 3 deg in one frame on {breaks[3]} frames (worst {worstCursor:0.0} deg) while the aim on Resume turned under 0.5 deg; supports cause 3 (the cursor near a pulled-in menu)"
                );
            if (NoControl > 0 || MenuStayed)
                yield return $"reproduced (rule d): the press on the held Resume aim logged 'found no control' {NoControl} times, menu stayed open {MenuStayed}, laser over '{OverAtPress}' at the press; supports cause 3 (the missed press near a pulled-in menu)";
            if (breaks[4] > 0)
                yield return $"regressed (rule d, laser without focus, #430): the laser drew on {breaks[4]} frames while VRSession.HasFocus was false; the `pointers` gate in UIWorldRuntime.LateUpdate no longer hides it";
        }
    }
}
