using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The stance judges' per-frame record (design 7.2), owned by the runner, not the product: it runs in
/// <see cref="RigDriver.ViewPlaced"/> between <see cref="StanceJudges.Begin"/> and <see cref="StanceJudges.End"/>, so a
/// blocking shot pauses a step's coroutine without leaving the judges a gap. It computes I1's artificial step from
/// <c>rig.Origin</c> and the sampled head (never from product offsets), I2's placement frames, the
/// physical torso and hip, the feet, the drawn root, the ground on the step's own ray from the feet, the debt, the
/// step warning's ticks, whether only PeakXR moves the body and whether the body is at rest. Steps open
/// <see cref="StanceWindow"/>s over the spans they judge; counters are read as deltas by the judges themselves.
/// </summary>
internal static class StanceSampler
{
    static readonly Action TickAction = Tick;
    static bool subscribed;

    /// <summary>Sampled frames and their unscaled seconds since <see cref="Start"/> (I13's frame rate).</summary>
    internal static int Frames { get; private set; }

    internal static float Seconds { get; private set; }

    /// <summary>Frames I1 judged: only PeakXR moved the body there and on the frame before, and no placement.</summary>
    internal static int JudgedFrames { get; private set; }

    /// <summary>I1: the largest level artificial step in one frame, and their sum (m).</summary>
    internal static float StepMost { get; private set; }

    internal static float StepSum { get; private set; }

    /// <summary><c>I1-height</c>: judged frame pairs, and the range of the running artificial vertical step less the
    /// ground's change under the feet (m).</summary>
    internal static int HeightFrames { get; private set; }

    internal static float HeightRange => heightMax - heightMin;

    /// <summary>I2: placement frames, those not drawn black, and those the game warped without a fade (noted).</summary>
    internal static int Placements { get; private set; }

    internal static int Unfaded { get; private set; }

    internal static int GameWarps { get; private set; }

    /// <summary>Step warning ticks outside any <see cref="StanceJudges.Part"/>: per hand, and the strongest.</summary>
    internal static int OffTicks { get; private set; }

    internal static int DominantTicks { get; private set; }

    internal static float TickPeak { get; private set; }

    /// <summary>Ticks recorded while a part was set (judged under the part, left out of the whole-step count).</summary>
    internal static int PartTicks { get; private set; }

    /// <summary>The body is at rest (design section 1): the head still and the stick idle for 6 s, or 2.5 s after the
    /// last walk rested, on frames that pass the rest gate (only PeakXR moves the body; grounded, upright, no climb,
    /// rope, carry or takeover).</summary>
    internal static bool AtRest { get; private set; }

    /// <summary>The physical torso's level offset from the physical hip in the body's heading frame (z forward).</summary>
    internal static Vector3 TorsoHip { get; private set; }

    /// <summary>I4's baseline (<see cref="StanceJudges.Baseline"/>), null until taken.</summary>
    internal static Vector3? Baseline { get; set; }

    /// <summary>One rest: when it began (s into the step) and the torso-hip offset's largest level change from
    /// <see cref="Baseline"/> through it.</summary>
    internal struct Rest
    {
        public float At;
        public float Most;
    }

    internal static readonly List<Rest> Rests = new();

    /// <summary>One stance push (<see cref="StanceCounters.Pushes"/>): when it began (sampler clock), the mass centre's
    /// level travel from there and the highest a foot rose above its stand, over 1.5 s or until the next push.</summary>
    internal struct Push
    {
        public float At;
        public Vector3 Root0;
        public float FootL0;
        public float FootR0;
        public float Travel;
        public float Lift;
    }

    internal static readonly List<Push> Pushes = new();

    static readonly List<StanceWindow> open = new();

    static float startedAt;
    static float heightRun;
    static float heightMin;
    static float heightMax;
    static bool haveLast;
    static bool lastJudged;
    static Matrix4x4 lastOrigin;
    static Vector3 lastHead;
    static Quaternion lastHeadRot;
    static Vector3 lastRoot;
    static Vector3 lastView;
    static Vector3 lastDebt;
    static float lastGround;
    static bool lastWalking;
    static int lastPushes;
    static float lastLeftFeel;
    static float lastRightFeel;
    static float stillSince;
    static float walkEndedAt;
    static int stepLines;

    // The drawn root over the last frames, for its speed over 0.1 s (I15).
    const int RingSize = 64;
    static readonly float[] ringTime = new float[RingSize];
    static readonly Vector3[] ringRoot = new Vector3[RingSize];
    static int ringNext;
    static int ringCount;

    /// <summary>The sampler's clock (<c>Time.unscaledTime</c>, the cue capture's too).</summary>
    internal static float Clock => Time.unscaledTime;

    /// <summary>The current values, for windows opened now and for the judges.</summary>
    internal static Vector3 Root { get; private set; }

    internal static Vector3 Feet { get; private set; }

    internal static float Ground { get; private set; } = float.NaN;

    /// <summary>D0, the head's neck off the body's (<see cref="RigDriver.HeadOffBody"/>): I16 and I17 judge its change.</summary>
    internal static Vector3 Debt { get; private set; }

    internal static float FootL { get; private set; }

    internal static float FootR { get; private set; }

    /// <summary>Resets every record and subscribes to <see cref="RigDriver.ViewPlaced"/>.</summary>
    internal static void Start()
    {
        Frames = JudgedFrames = HeightFrames = Placements = Unfaded = GameWarps = 0;
        OffTicks = DominantTicks = PartTicks = 0;
        Seconds = StepMost = StepSum = TickPeak = 0f;
        heightRun = heightMin = heightMax = 0f;
        AtRest = false;
        Baseline = null;
        Rests.Clear();
        Pushes.Clear();
        open.Clear();
        haveLast = false;
        stepLines = 0;
        ringCount = ringNext = 0;
        startedAt = stillSince = Clock;
        walkEndedAt = float.NegativeInfinity;
        lastPushes = StanceCounters.Pushes;
        lastLeftFeel = FeelAt(true);
        lastRightFeel = FeelAt(false);
        var c = Character.localCharacter;
        if (c != null)
            ReadBody(c);
        if (!subscribed)
            RigDriver.ViewPlaced += TickAction;
        subscribed = true;
    }

    internal static void Stop()
    {
        if (subscribed)
            RigDriver.ViewPlaced -= TickAction;
        subscribed = false;
        open.Clear();
    }

    /// <summary>A window over a span a step judges, from this frame's values; <see cref="Close"/> it after.</summary>
    internal static StanceWindow Open(float debtOver = float.PositiveInfinity)
    {
        var w = new StanceWindow(
            debtOver,
            StanceCounters.Pushes,
            Pushes.Count,
            Root,
            Feet,
            Debt,
            FootRel(FootL),
            FootRel(FootR)
        );
        open.Add(w);
        return w;
    }

    internal static void Close(StanceWindow w) => open.Remove(w);

    /// <summary>The frame rate over the whole step so far (I13).</summary>
    internal static float Fps => Seconds > 0f ? Frames / Seconds : float.NaN;

    static float FootRel(float y) => float.IsNaN(Ground) ? y : y - Ground;

    static float FeelAt(bool left) => CueLog.Capture.Hand(left).FeelAt[(int)CueFeel.StepWarn];

    /// <summary>Only PeakXR moves the body (design section 1): the stick idle, no outside force within 3 s, grounded
    /// within 0.25 s, upright, and no takeover, climb, carry or warp. I1 judges only these frames.</summary>
    internal static bool OnlyPeakXR(Character c) =>
        LocomotionInput.StickIdle
        && Time.time - LocomotionInput.OutsideForceAt >= 3f
        && (c.data.isGrounded || c.data.sinceGrounded <= 0.25f)
        && RigDriver.Upright(c)
        && RigDriver.ViewOnBody
        && !RigDriver.ViewDetached
        && !c.data.isRopeClimbing
        && !c.data.isCarried
        && !c.warping;

    /// <summary>The rest gate: <see cref="OnlyPeakXR"/>, grounded this frame and not on a rope.</summary>
    internal static bool RestGate(Character c) => OnlyPeakXR(c) && c.data.isGrounded;

    /// <summary>The physical torso's level offset from the physical hip (rigidbodies), turned into the body's heading
    /// frame so a body turn does not read as a lean (I4).</summary>
    internal static Vector3 TorsoHipOf(Character c)
    {
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        if (
            parts == null
            || !parts.TryGetValue(BodypartType.Torso, out var torso)
            || torso == null
            || c.refs.hip == null
        )
            return Vector3.zero;
        var off = torso.Rig.position - c.refs.hip.Rig.position;
        off.y = 0f;
        return Quaternion.Euler(0f, -RigDriver.BodyHeading(c, 0f), 0f) * off;
    }

    static void ReadBody(Character c)
    {
        Root = RigDriver.ViewRoot(c);
        Feet = RigDriver.FeetMid(c);
        Ground = SelfTestRunner.GroundY(Feet);
        Debt = RigDriver.HeadOffBody;
        TorsoHip = TorsoHipOf(c);
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        FootL =
            parts != null && parts.TryGetValue(BodypartType.Foot_L, out var l) && l != null
                ? l.transform.position.y
                : Feet.y;
        FootR =
            parts != null && parts.TryGetValue(BodypartType.Foot_R, out var r) && r != null
                ? r.transform.position.y
                : Feet.y;
    }

    static float Level(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    static void Tick()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        if (c == null || rig == null || rig.Origin == null || rig.Head == null)
        {
            haveLast = false;
            return;
        }
        float now = Clock;
        float dt = Time.unscaledDeltaTime;
        Frames++;
        Seconds += dt;
        ReadBody(c);
        var head = VRInput.HeadPosition;
        var headRot = VRInput.HeadRotation;
        var origin = rig.Origin.localToWorldMatrix;
        var view = rig.Head.position;
        var step = RigDriver.LastViewStep;
        bool placed = step.Frame == Time.frameCount && step.Snap;
        bool black = FadeView.Alpha >= 0.99f;
        bool own = OnlyPeakXR(c);
        // A placement and a black frame are I2's; I1 skips them like the frames something else moves the body.
        bool judged = own && !placed && !black;
        if (placed)
        {
            Placements++;
            if (!black)
            {
                if (c.warping)
                    GameWarps++;
                else
                    Unfaded++;
            }
        }
        var headMove = Vector3.zero;
        if (haveLast)
        {
            headMove = origin.MultiplyVector(head - lastHead);
            if (judged && lastJudged)
                JudgeStep(origin.MultiplyPoint3x4(head) - lastOrigin.MultiplyPoint3x4(head));
        }
        Ticks(now);
        PushEpisodes(now);
        TrackRest(c, now, head, headRot, own);
        RootRing(now);
        float rootSpeed = RootSpeed(now);
        for (int i = 0; i < open.Count; i++)
            open[i].Add(now, dt, haveLast, headMove, view - lastView, Root - lastRoot, rootSpeed);
        lastJudged = judged;
        lastOrigin = origin;
        lastHead = head;
        lastHeadRot = headRot;
        lastRoot = Root;
        lastView = view;
        lastDebt = Debt;
        lastGround = Ground;
        haveLast = true;
    }

    static void JudgeStep(Vector3 a)
    {
        float level = Level(a);
        StepMost = Mathf.Max(StepMost, level);
        StepSum += level;
        JudgedFrames++;
        if (!float.IsNaN(Ground) && !float.IsNaN(lastGround))
        {
            heightRun += a.y - (Ground - lastGround);
            heightMin = Mathf.Min(heightMin, heightRun);
            heightMax = Mathf.Max(heightMax, heightRun);
            HeightFrames++;
        }
        // The frame I1 fails on, with what may cause it (the lean extreme lines vr.45 logged before).
        if (level > 0.002f && stepLines < 10)
        {
            stepLines++;
            Plugin.Log.LogInfo(
                FormattableString.Invariant(
                    $"[selftest] stance step f{Time.frameCount} dt {Time.unscaledDeltaTime * 1000f:0.0} ms level {level:0.0000} m height {a.y:0.0000} m ground {Ground - lastGround:0.0000} m walking {RigDriver.StanceWalking} debt {Level(Debt):0.000} m"
                )
            );
        }
    }

    static void Ticks(float now)
    {
        bool domLeft = VRInput.LeftHanded;
        float l = FeelAt(true);
        float r = FeelAt(false);
        if (l > lastLeftFeel)
            WarnTick(now, domLeft, true);
        if (r > lastRightFeel)
            WarnTick(now, !domLeft, false);
        lastLeftFeel = l;
        lastRightFeel = r;
    }

    static void WarnTick(float now, bool dominant, bool left)
    {
        float amplitude = CueLog.Capture.Hand(left).FeelAmplitude[(int)CueFeel.StepWarn];
        for (int i = 0; i < open.Count; i++)
            open[i].AddTick(now, dominant, amplitude);
        if (StanceJudges.Part != null)
        {
            PartTicks++;
            return;
        }
        if (dominant)
            DominantTicks++;
        else
            OffTicks++;
        TickPeak = Mathf.Max(TickPeak, amplitude);
    }

    static void PushEpisodes(float now)
    {
        int pushes = StanceCounters.Pushes;
        if (pushes > lastPushes)
        {
            Pushes.Add(
                new Push
                {
                    At = now,
                    Root0 = Root,
                    FootL0 = FootRel(FootL),
                    FootR0 = FootRel(FootR),
                }
            );
            for (int i = 0; i < open.Count; i++)
                open[i].FirstPush(now);
        }
        lastPushes = pushes;
        if (Pushes.Count == 0)
            return;
        int last = Pushes.Count - 1;
        var p = Pushes[last];
        if (now - p.At > 1.5f)
            return;
        p.Travel = Mathf.Max(p.Travel, Level(Root - p.Root0));
        p.Lift = Mathf.Max(p.Lift, Mathf.Max(FootRel(FootL) - p.FootL0, FootRel(FootR) - p.FootR0));
        Pushes[last] = p;
    }

    static void TrackRest(Character c, float now, Vector3 head, Quaternion headRot, bool own)
    {
        bool walking = RigDriver.StanceWalking;
        if (lastWalking && !walking)
            walkEndedAt = now;
        lastWalking = walking;
        bool still =
            haveLast
            && (head - lastHead).sqrMagnitude < 1e-6f
            && Quaternion.Angle(headRot, lastHeadRot) < 0.2f;
        bool was = AtRest;
        if (!(own && RestGate(c) && still && !walking))
        {
            stillSince = now;
            AtRest = false;
        }
        else
            AtRest =
                now - stillSince >= 6f
                || walkEndedAt >= stillSince - 0.1f && now - stillSince >= 2.5f;
        if (Baseline is not { } baseline || !AtRest)
            return;
        float off = Level(TorsoHip - baseline);
        if (!was)
            Rests.Add(new Rest { At = now - startedAt, Most = off });
        else if (Rests.Count > 0)
        {
            var r = Rests[Rests.Count - 1];
            r.Most = Mathf.Max(r.Most, off);
            Rests[Rests.Count - 1] = r;
        }
    }

    static void RootRing(float now)
    {
        ringTime[ringNext] = now;
        ringRoot[ringNext] = Root;
        ringNext = (ringNext + 1) % RingSize;
        ringCount = Mathf.Min(ringCount + 1, RingSize);
    }

    /// <summary>The drawn root's level speed over the last 0.1 s (m/s), NaN until 0.1 s is sampled.</summary>
    static float RootSpeed(float now)
    {
        for (int k = 1; k < ringCount; k++)
        {
            int i = (ringNext - 1 - k + RingSize) % RingSize;
            float age = now - ringTime[i];
            if (age >= 0.1f)
                return Level(Root - ringRoot[i]) / age;
        }
        return float.NaN;
    }

    /// <summary>The level debt's change this frame less the head's own room motion (I17).</summary>
    internal static float DebtJump(Vector3 headMove) => Level(Debt - lastDebt - headMove);
}

/// <summary>A span a stance step judges (a turn, a hold, a glance), fed by <see cref="StanceSampler"/> every frame
/// it is open. Values are maxima over the span unless named otherwise; distances are level, in metres.</summary>
internal sealed class StanceWindow
{
    readonly float debtOver;
    readonly int pushes0;
    readonly Vector3 root0;
    readonly Vector3 feet0;
    readonly Vector3 debt0;
    readonly float footL0;
    readonly float footR0;

    internal StanceWindow(
        float debtOver,
        int pushes0,
        int pushIndex0,
        Vector3 root0,
        Vector3 feet0,
        Vector3 debt0,
        float footL0,
        float footR0
    )
    {
        this.debtOver = debtOver;
        this.pushes0 = pushes0;
        PushIndex0 = pushIndex0;
        this.root0 = root0;
        this.feet0 = feet0;
        this.debt0 = debt0;
        this.footL0 = footL0;
        this.footR0 = footR0;
    }

    /// <summary>The first <see cref="StanceSampler.Pushes"/> entry inside this window.</summary>
    internal int PushIndex0 { get; }

    /// <summary>Stance pushes started since the window opened (<see cref="StanceCounters.Pushes"/>).</summary>
    internal int Pushes => StanceCounters.Pushes - pushes0;

    internal int Frames { get; private set; }

    internal float Seconds { get; private set; }

    internal float Fps => Seconds > 0f ? Frames / Seconds : float.NaN;

    /// <summary>The mass centre's (<see cref="RigDriver.ViewRoot"/>) and the feet's largest distance from where they
    /// were, and the highest a foot rose above its stand (over the ground on the feet's ray).</summary>
    internal float RootMost { get; private set; }

    internal float FeetMost { get; private set; }

    internal float LiftMost { get; private set; }

    /// <summary>I16: the debt's largest change from the window's start. I17: its largest jump in one frame beyond the
    /// head's own room motion.</summary>
    internal float DebtMost { get; private set; }

    internal float DebtJumpMost { get; private set; }

    /// <summary>I15: the drawn root's fastest level speed over 0.1 s (m/s).</summary>
    internal float RootSpeedMost { get; private set; }

    /// <summary>I18: the view's and the drawn root's summed level travel, and the most the view moved past the root in
    /// one frame.</summary>
    internal float ViewTravel { get; private set; }

    internal float RootTravel { get; private set; }

    internal float ViewPastMost { get; private set; }

    /// <summary>I11: the most the physical torso sat forward of <see cref="StanceSampler.Baseline"/>; NaN without one.</summary>
    internal float TorsoMost { get; private set; } = float.NaN;

    /// <summary>Step warning ticks inside the window, per hand, the strongest, and the first and last (sampler clock).</summary>
    internal int OffTicks { get; private set; }

    internal int DominantTicks { get; private set; }

    internal int Ticks => OffTicks + DominantTicks;

    internal float TickPeak { get; private set; }

    internal float FirstTickAt { get; private set; } = float.NaN;

    internal float LastTickAt { get; private set; } = float.NaN;

    /// <summary>vr.317: the first and last tick's amplitude (the warning rises as the debt closes on the step), and the
    /// runs of ticks, a gap over <see cref="TickGap"/> ending one (the warning switched off and on again).</summary>
    internal float FirstTickAmplitude { get; private set; } = float.NaN;

    internal float LastTickAmplitude { get; private set; } = float.NaN;

    internal int TickRuns { get; private set; }

    /// <summary>Longer than the warning's slowest interval (0.3 s, <see cref="StepWarn.Interval"/>) with margin.</summary>
    internal const float TickGap = 0.45f;

    /// <summary>When the debt first reached the window's threshold, and when its first push began (sampler clock).</summary>
    internal float DebtOverAt { get; private set; } = float.NaN;

    internal float FirstPushAt { get; private set; } = float.NaN;

    internal void Add(
        float now,
        float dt,
        bool haveLast,
        Vector3 headMove,
        Vector3 viewMove,
        Vector3 rootMove,
        float rootSpeed
    )
    {
        Frames++;
        Seconds += dt;
        RootMost = Mathf.Max(RootMost, Level(StanceSampler.Root - root0));
        FeetMost = Mathf.Max(FeetMost, Level(StanceSampler.Feet - feet0));
        LiftMost = Mathf.Max(
            LiftMost,
            Mathf.Max(Rel(StanceSampler.FootL) - footL0, Rel(StanceSampler.FootR) - footR0)
        );
        DebtMost = Mathf.Max(DebtMost, Level(StanceSampler.Debt - debt0));
        if (float.IsNaN(DebtOverAt) && Level(StanceSampler.Debt) >= debtOver)
            DebtOverAt = now;
        if (!float.IsNaN(rootSpeed))
            RootSpeedMost = Mathf.Max(RootSpeedMost, rootSpeed);
        if (StanceSampler.Baseline is { } baseline)
            TorsoMost = Mathf.Max(
                float.IsNaN(TorsoMost) ? float.NegativeInfinity : TorsoMost,
                StanceSampler.TorsoHip.z - baseline.z
            );
        if (!haveLast)
            return;
        DebtJumpMost = Mathf.Max(DebtJumpMost, StanceSampler.DebtJump(headMove));
        float view = Level(viewMove);
        float root = Level(rootMove);
        ViewTravel += view;
        RootTravel += root;
        ViewPastMost = Mathf.Max(ViewPastMost, view - root);
    }

    internal void AddTick(float now, bool dominant, float amplitude)
    {
        if (dominant)
            DominantTicks++;
        else
            OffTicks++;
        TickPeak = Mathf.Max(TickPeak, amplitude);
        if (float.IsNaN(FirstTickAt))
        {
            FirstTickAt = now;
            FirstTickAmplitude = amplitude;
        }
        if (float.IsNaN(LastTickAt) || now - LastTickAt > TickGap)
            TickRuns++;
        LastTickAt = now;
        LastTickAmplitude = amplitude;
    }

    internal void FirstPush(float now)
    {
        if (float.IsNaN(FirstPushAt))
            FirstPushAt = now;
    }

    static float Rel(float y) => float.IsNaN(StanceSampler.Ground) ? y : y - StanceSampler.Ground;

    static float Level(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
