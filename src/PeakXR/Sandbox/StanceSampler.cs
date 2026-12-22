using System;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// The stance judges' per-frame record, owned by the runner, not the product: it runs in
/// <see cref="RigDriver.ViewPlaced"/> between <see cref="StanceJudges.Begin"/> and <see cref="StanceJudges.End"/>, so a
/// blocking shot pauses a step's coroutine without leaving the judges a gap. It computes I1's artificial step from
/// <c>rig.Origin</c> and the sampled head (never from product offsets), I2's placement frames, the
/// physical torso and hip, the feet, the drawn root, the ground under each foot, the debt, the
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

    /// <summary>Root-latch switches judged on their own (I1 skips them with the game's moves), and the worst of their
    /// three terms (m): lag, hold past the body's frame travel, origin.</summary>
    internal static int SwitchFrames { get; private set; }

    internal static float SwitchMost { get; private set; }

    /// <summary><c>I1-height</c>: judged frame pairs, and the range of the running artificial vertical step less the
    /// ground's change under the feet (m).</summary>
    internal static int HeightFrames { get; private set; }

    internal static float HeightRange => heightMax - heightMin;

    /// <summary><c>I1-height</c>'s speed clause: judged frames whose vertical artificial step passed what the follow's
    /// vertical rate allows from its lag (<see cref="RigDriver.ViewStepTrace.VerticalRate"/>), and the worst excess (m).</summary>
    internal static int HeightFast { get; private set; }

    internal static float HeightFastMost { get; private set; }

    /// <summary><c>I1-height</c>'s settle clause: frames 2 s after PeakXR last moved the feet (and the stick, its coast
    /// and every unjudged frame), and the most the view sat off the body's eye height there (m): the follow's vertical
    /// lag plus the view-height hold, what a player sees once the body stands.</summary>
    internal static int HeightSettleFrames { get; private set; }

    internal static float HeightSettleMost { get; private set; }

    /// <summary>The most <see cref="HeldRelearn"/> took out of a settled frame's gap (m): the judge's line names it.</summary>
    internal static float HeightRelearned { get; private set; }

    internal static int HeightSettleFrame { get; private set; } = -1;

    static readonly StandingDrift standDrift = new();
    static readonly HeldRelearn heldRelearn = new();

    /// <summary><c>I1-height</c>'s drift clause (vr.45-lean): how far the view's height over the standing body moved
    /// between the step's stands (m).</summary>
    internal static float HeightDrift => standDrift.Range;

    internal static int HeightStands => standDrift.Stands;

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

    /// <summary>The body is at rest: the head still and the stick idle for 6 s, or 2.5 s after the
    /// last walk rested, on frames that pass the rest gate (only PeakXR moves the body; grounded, upright, no climb,
    /// rope, carry or takeover).</summary>
    internal static bool AtRest { get; private set; }

    /// <summary>The physical torso's level offset from the physical hip in the body's heading frame (z forward).</summary>
    internal static Vector3 TorsoHip { get; private set; }

    /// <summary>The drawn hip's level offset from <see cref="Root"/> in the body's heading frame: a rigid body turn or a
    /// pivot piece leaves it, the arms' recoil on the hip moves it (vr.45b-arm-drag, #183).</summary>
    internal static Vector3 HipRoot { get; private set; }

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

    /// <summary>One stance push (<see cref="StanceCounters.Pushes"/>): when it began (sampler clock), its index in its
    /// walk (<see cref="LocomotionInput.StancePushes"/>, 1 for a walk's first push), the mass centre's level travel from
    /// there, the highest a foot rose above its stand and the most of the game's step clip it played
    /// (<see cref="GaitOf"/>), over 1.5 s or until the next push. I20 (#50): its start debt
    /// and slide bound, whether it reached peers as a slide (read until the next push), and its push frames whose
    /// character sync was read and those that carried a move bit.</summary>
    internal struct Push
    {
        public float At;
        public int Index;
        public Vector3 Root0;
        public float FootL0;
        public float FootR0;
        public float Travel;
        public float Lift;
        public Vector2 Gait;
        public float From;
        public float Bound;
        public bool Slid;
        public int Frames;
        public int Sent;
    }

    internal static readonly List<Push> Pushes = new();

    /// <summary>I20: stance push frames with no local syncer, so the sync was not read (a note).</summary>
    internal static int NoSyncerFrames { get; private set; }

    /// <summary><c>I20-stick</c>: frames with the stick held and a move bit in the local input, and those whose synced
    /// bits differed from it: a stick walk always reaches peers as the gait (#50).</summary>
    internal static int StickFrames { get; private set; }

    internal static int StickMismatch { get; private set; }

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
    static float lastStandGround;
    static float settledFor;
    static int heightFastLines;
    static bool lastWalking;
    static int lastPushes;
    static float lastLeftFeel;
    static float lastRightFeel;
    static float stillSince;
    static float walkEndedAt;
    static Vector3 lastLeftHand;
    static Vector3 lastRightHand;
    static float handsMovedAt;
    static int stepLines;
    static int switchLines;
    static RigDriver.ViewStepTrace lastStep;

    // I1-height's worst settle frame, by its parts (#169): the follow's vertical lag, the view-height hold, the
    // vertical rate, the goal's vertical speed (NaN without last frame's step), the view hold's gate and the crouch lift.
    static float settleLag;
    static float settleHeld;
    static float settleRate;
    static float settleGoalSpeed;
    static string settleWhy;
    static float settleCrouch;

    // This frame's judged values for the open windows' noise floor, NaN on a frame that does not judge them: the I1
    // level view step, the I1-height gap (Held.y - LagOut.y), the rate clause's excess and I3's drawn eyes. Tick
    // clears them once the windows have read them.
    static float frameStep = float.NaN;
    static float frameGap = float.NaN;
    static float frameExcess = float.NaN;
    static float frameEyes = float.NaN;

    /// <summary>A |goal vertical speed| over this (m/s) restarts the settle clock: the body's eye height itself moves,
    /// which the rate clause judges (vr.40: goal -0.943 m/s mid-crouch, settle gap
    /// 0.036 m).</summary>
    const float GoalStillSpeed = 0.1f;

    /// <summary>A lean over this (m, level) is no stand for <c>I1-height</c>. A standing body rests up to 0.042 m off the
    /// head.</summary>
    const float StandingLean = 0.05f;

    /// <summary>The product's stance walk, for the tick and torso attribution and vr.317's off point.</summary>
    internal static StanceWalk Walk => LocomotionInput.StanceWalkForTrace;

    // The last frame the body climbed or hung (Time.time), for OnlyPeakXR's grounded grace.
    static float climbedAt = float.NegativeInfinity;

    // The last frame the top-out walk ran (Time.time), for OnlyPeakXR's mantle grace.
    static float mantledAt = float.NegativeInfinity;

    // The last frame a shove moved the body (Time.time, LocomotionInput.ShoveNow), for OnlyPeakXR's 3 s.
    static float shoveAt = float.NegativeInfinity;

    // The last warp seen (Character.timeLastWarped) and whether its landing still slides, for OnlyPeakXR.
    static float warpSeenAt = float.NaN;
    static bool warpLanding;

    // A warp's landing ends by this long after it, or once the body moves slower than WarpLandSpeed (m/s).
    const float WarpLandSeconds = 3f;
    const float WarpLandSpeed = 0.02f;

    // A ragdoll's getup, for OnlyPeakXR (#239), and the frames it armed and the view came back on, for its line.
    static readonly GetupLatch getup = new();
    static int getupArmedFrame = -1;
    static int getupBackFrame = -1;

    // Frames this getup's latch alone kept from the judges (every other OnlyPeakXR condition held): 0 means the run
    // did not need it, as when the getup's own shove covered the slide.
    static int getupOnlyFrames;

    // A body off the ground sinking faster than this (m/s) falls: 0.15 s of free fall, past the 1.3 m/s a stance walk
    // at its 2 m/s (StanceWalk.PushSpeed) sinks down a 40 degree slope.
    const float FallSpeed = 1.5f;

    // The last time the body hold held (Time.time), for StepCause's "hold ended".
    static float holdOnAt = float.NegativeInfinity;

    // BodyHold.MaxAfterLean: an episode (a lean or a swing) outlives its arming by at most this long (s).
    const float HoldEpisodeSeconds = 3f;

    // The dominance the last frame's ticks were attributed by, so a tick on the frame it flips keeps the old hand.
    static bool lastDomLeft;

    /// <summary>The top-out walk leaves the body coasting up the ledge lip: vr.54 read
    /// about 0.4 s of grounded frames up to 0.11 m each, after "char move-forward off".</summary>
    const float MantleSettleSeconds = 1f;

    // The rig's yaw on the last sampled frame, for the turn I17 leaves out (DebtJump).
    static float lastRigYaw;

    /// <summary>This frame's rig turn (degrees, <c>rig.Origin</c>'s yaw since the last sampled frame), as
    /// <c>RigDriver.UpdateRest</c> reads it.</summary>
    internal static float RigTurn { get; private set; }

    // The body's heading on the last sampled frame, for HeadingRate.
    static float lastHeading;

    /// <summary>The body's heading rate this frame (deg/s, <see cref="RigDriver.BodyHeading"/>) and whether the
    /// body hold holds it (<see cref="Avatar.AvatarPoseDriver.BodyHeld"/>): I5's lift note.</summary>
    internal static float HeadingRate { get; private set; }

    /// <summary><see cref="HeadingRate"/> less this frame's <see cref="RigTurn"/> (deg/s): the body's own turn under the
    /// rig, without a snap or a smooth turn.</summary>
    internal static float OwnHeadingRate { get; private set; }

    internal static bool BodyHeldNow { get; private set; }

    // I1's level sum split by what moved the view that frame (StepCauses), in CauseNames order.
    static readonly string[] CauseNames =
    {
        "walk",
        "own",
        "hold gave up",
        "no lean",
        "hold ended",
        "view hold edge",
        "other",
    };
    const int OtherCause = 6;
    static readonly float[] causeSums = new float[CauseNames.Length];

    // I1's "other" share split by the view hold's gate reason (RigDriver.ViewHoldWhy, "on" when it holds); the keys are
    // the gate's literals, so nothing allocates per frame after a key's first frame.
    static readonly Dictionary<string, float> otherBy = new(StringComparer.Ordinal);
    static Avatar.AvatarPoseDriver driver;

    // I1-height diagnostics (#169): which frames move the judged range, and the same rule on a ray that stays put.
    const int TopSize = 5;
    static readonly HeightFrame[] top = new HeightFrame[TopSize];
    static readonly IComparer<HeightFrame> ByPart = Comparer<HeightFrame>.Create(
        (x, y) => Mathf.Abs(y.Part).CompareTo(Mathf.Abs(x.Part))
    );
    static readonly RunSpan viewRun = new();
    static readonly RunSpan rootRun = new();
    static readonly RunSpan groundRun = new();
    static readonly RunSpan fixedRun = new();
    static readonly RunSpan fixedGroundRun = new();

    // I1-view-ground (#107): the fixed-probe rule summed only over still frames near a pin the baseline sets.
    static readonly StillViewGround stillView = new();

    // The same sum with the walk's ease counted as still: a note beside the judged one.
    static readonly StillViewGround stillViewEase = new();

    // Time.time of the last frame the stance walk walked.
    static float walkedAt = float.NegativeInfinity;
    static int topCount;
    static int heightLines;
    static int fixedFrames;
    static int heightMinFrame;
    static int heightMaxFrame;
    static bool haveFixed;
    static Vector3 fixedAt;
    static float fixedGround = float.NaN;
    static float lastFixedGround = float.NaN;
    static Collider feetHit;
    static float feetDist;
    static Collider fixedHit;
    static float fixedDist;

    /// <summary>One judged frame's share of <c>I1-height</c> (<see cref="Part"/>, the view's artificial vertical step
    /// less the ground's change under the feet) with what could cause it.</summary>
    struct HeightFrame
    {
        public int Frame;
        public float Part;
        public float ViewY;
        public float RootY;
        public float GroundStep;
        public Collider FeetHit;
        public float FeetDist;
        public float FixedStep;
        public Collider FixedHit;
        public float FixedDist;
        public float FeetOff;
        public bool Grounded;
        public float SinceGrounded;
    }

    /// <summary>The range of a running sum, the way <c>I1-height</c> reads its own.</summary>
    sealed class RunSpan
    {
        float sum;
        float min;
        float max;

        internal float Span => max - min;

        internal void Reset() => sum = min = max = 0f;

        internal void Add(float d)
        {
            sum += d;
            min = Mathf.Min(min, sum);
            max = Mathf.Max(max, sum);
        }
    }

    // The drawn root over the last frames, for its speed over 0.1 s (a note beside I15 on a smooth turn).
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

    /// <summary>The ground under FeetMid on the step's own ray: the fixed-probe and height diagnostics only.</summary>
    internal static float Ground { get; private set; } = float.NaN;

    /// <summary>The ground under each foot (<see cref="ProbeShort"/>, NaN on a miss), and the higher of the two the body
    /// stands on. Each foot is measured over the ground under itself: the mid-feet ray read the slope's run under a
    /// turned pose (I5, decomp <c>Character.cs:1569-1586</c>) and the drop below a ledge
    /// (vr.307 1.238 m).</summary>
    internal static float GroundL { get; private set; } = float.NaN;

    internal static float GroundR { get; private set; } = float.NaN;

    internal static float StandGround { get; private set; } = float.NaN;

    /// <summary>D0, the head's neck off the body's (<see cref="RigDriver.HeadOffBody"/>): I16 and I17 judge its change.</summary>
    internal static Vector3 Debt { get; private set; }

    internal static float FootL { get; private set; }

    internal static float FootR { get; private set; }

    /// <summary>The pivot's applied pieces and what of them the drawn root has shown (level world, cumulative), so a
    /// window judges the mass centre less the pivot's own pieces (I5, I15).</summary>
    internal static Vector3 Applied { get; private set; }

    internal static Vector3 Drawn { get; private set; }

    /// <summary>The welded item's level shift of <see cref="Root"/> and its mass, 0 with none welded
    /// (<see cref="RigDriver.RootItemShift"/>): I15's equip snap reads the root without it (#264).</summary>
    internal static Vector3 ItemShift { get; private set; }

    internal static float ItemMass { get; private set; }

    /// <summary>Resets every record and subscribes to <see cref="RigDriver.ViewPlaced"/>.</summary>
    internal static void Start()
    {
        Frames = JudgedFrames = HeightFrames = Placements = Unfaded = GameWarps = 0;
        OffTicks = DominantTicks = PartTicks = 0;
        Seconds = StepMost = StepSum = TickPeak = SwitchMost = 0f;
        SwitchFrames = switchLines = 0;
        climbedAt = mantledAt = shoveAt = float.NegativeInfinity;
        warpSeenAt = float.NaN;
        warpLanding = false;
        getup.Reset();
        getupArmedFrame = getupBackFrame = -1;
        getupOnlyFrames = 0;
        holdOnAt = float.NegativeInfinity;
        lastDomLeft = VRInput.LeftHanded;
        Array.Clear(causeSums, 0, causeSums.Length);
        RigTurn = HeadingRate = OwnHeadingRate = 0f;
        heightRun = heightMin = heightMax = 0f;
        HeightFast = HeightSettleFrames = heightFastLines = 0;
        HeightFastMost = HeightSettleMost = HeightRelearned = settledFor = 0f;
        HeightSettleFrame = -1;
        standDrift.Reset();
        otherBy.Clear();
        viewRun.Reset();
        rootRun.Reset();
        groundRun.Reset();
        fixedRun.Reset();
        fixedGroundRun.Reset();
        stillView.Clear();
        stillViewEase.Clear();
        walkedAt = float.NegativeInfinity;
        topCount = heightLines = fixedFrames = heightMinFrame = heightMaxFrame = 0;
        haveFixed = false;
        AtRest = false;
        Baseline = null;
        Rests.Clear();
        Pushes.Clear();
        NoSyncerFrames = StickFrames = StickMismatch = 0;
        open.Clear();
        haveLast = false;
        stepLines = 0;
        ringCount = ringNext = 0;
        startedAt = stillSince = Clock;
        walkEndedAt = float.NegativeInfinity;
        handsMovedAt = float.NegativeInfinity;
        lastPushes = StanceCounters.Pushes;
        lastLeftFeel = FeelAt(true);
        lastRightFeel = FeelAt(false);
        var c = Character.localCharacter;
        if (c != null)
        {
            ReadBody(c);
            FixProbe();
            lastHeading = RigDriver.BodyHeading(c, 0f);
        }
        // After the pose build: the build hooks first, so this frame's pose is in by the time Tick runs.
        Avatar.LocalAvatar.HookViewPlaced();
        if (!subscribed)
            RigDriver.ViewPlaced += TickAction;
        subscribed = true;
    }

    internal static void Stop()
    {
        if (subscribed && HeightFrames > 0)
            LogHeight();
        if (subscribed && HeightSettleFrame >= 0)
            Plugin.Log.LogInfo(
                FormattableString.Invariant(
                    $"[selftest] stance height settle worst f{HeightSettleFrame}: gap {HeightSettleMost:0.000} m, follow lag {settleLag:0.000} m, view-height hold {settleHeld:0.000} m, rate {settleRate:0.00}, goal vertical speed {settleGoalSpeed:0.000} m/s, view hold {settleWhy}, crouch lift {settleCrouch:0.000} m"
                )
            );
        if (subscribed && getup.Active)
            Plugin.Log.LogInfo(
                FormattableString.Invariant(
                    $"[selftest] stance getup latch {StanceJudges.Step} still on at the step's end: armed f{getupArmedFrame}, view back {(getupBackFrame >= 0 ? FormattableString.Invariant($"f{getupBackFrame}") : "not yet")}, {getup.HeldFrames} frames held after it, {getupOnlyFrames} left out by the latch alone"
                )
            );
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
            FootRelL(FootL),
            FootRelR(FootR),
            Applied,
            Drawn
        );
        open.Add(w);
        return w;
    }

    internal static void Close(StanceWindow w)
    {
        // A coroutine that waits on the counter closes in the push's own frame, before Tick records it
        // (vr.307-control); a push raised before the window opened is not its push (w.Pushes is 0 then).
        if (w.Pushes > 0 && StanceCounters.Pushes > lastPushes)
            w.FirstPush(Clock);
        open.Remove(w);
        w.LogJump();
    }

    /// <summary>The frame rate over the whole step so far (I13).</summary>
    internal static float Fps => Seconds > 0f ? Frames / Seconds : float.NaN;

    /// <summary>A foot's height over the ground under itself (<see cref="GroundL"/>, <see cref="GroundR"/>).</summary>
    internal static float FootRelL(float y) => float.IsNaN(GroundL) ? y : y - GroundL;

    internal static float FootRelR(float y) => float.IsNaN(GroundR) ? y : y - GroundR;

    static float FeelAt(bool left) => CueLog.Capture.Hand(left).FeelAt[(int)CueFeel.StepWarn];

    /// <summary>Only PeakXR moves the body (docs/design.md, Stance rules): the stick idle, no outside force or shove
    /// within 3 s (a shove is I1's "outside force" too, vr.148: 0.079 m "hold off"), grounded
    /// within 0.25 s, upright, and no takeover, climb, carry or warp. A warp is the game's move and the settle after it
    /// (<see cref="LocomotionInput.WarpSettleSeconds"/>), whose re-placements put the view on the settling body
    /// (vr.305: 0.0119 m frames at debt 0). A warp is one of the game's own moves, its landing slide
    /// included: the latch ends on the first frame after that settle the body moves slower than
    /// 0.02 m/s, or 3 s after the warp (vr.310, vr.395). A ragdoll's getup is the game's move too, its slide back
    /// over the feet included (<see cref="GetupLatch"/>, #239: kept by the owner, 0.06-0.36 m of view slide after the
    /// fade-in): from the view's own ragdoll rule (<c>RigDriver.PlaceOrigin</c>: passed out, <c>fallSeconds</c>, or
    /// ragdoll control under <see cref="RigDriver.RagdollControlThreshold"/>) until the view is back on the body and
    /// the body moves slower than 0.02 m/s, or 3 s after the view came back. A drop off a ledge and its landing slide
    /// are left out the same way (<see cref="FallSpeed"/>, #470). I1 judges only these
    /// frames.
    /// The 0.25 s grace counts only from 0.25 s after the last climb or hang: both reset <c>sinceGrounded</c> every step
    /// (decomp <c>CharacterClimbing.cs:274</c>, <c>:227</c>), so the fall or carry right after read as grounded (vr.46,
    /// vr.54). No game timer covers the time after a hang
    /// (<c>sinceClimbHandle</c> is zeroed only in <c>StartHang</c>, <c>:663</c>), hence the sampler's own. The top-out
    /// walk is PeakXR's input through the game's movement (<see cref="Interact.PhysicalInteraction.Mantling"/>), which
    /// <see cref="LocomotionInput.StickIdle"/> does not see, and the body coasts on from it for
    /// <see cref="MantleSettleSeconds"/>. The body's coast after the stick's release is the stick's travel too
    /// (<see cref="LocomotionInput.StickCoasting"/>; vr.395).</summary>
    internal static bool OnlyPeakXR(Character c) => OnlyPeakXRButGetup(c) && !getup.Active;

    /// <summary><see cref="OnlyPeakXR"/> without the getup latch, to count the frames the latch alone keeps out.</summary>
    static bool OnlyPeakXRButGetup(Character c) =>
        LocomotionInput.StickIdle
        && !LocomotionInput.StickCoasting
        && Time.time - LocomotionInput.OutsideForceAt >= 3f
        && Time.time - shoveAt >= 3f
        && (c.data.isGrounded || c.data.sinceGrounded <= 0.25f && Time.time - climbedAt >= 0.25f)
        && !Interact.PhysicalInteraction.Mantling
        && Time.time - mantledAt >= MantleSettleSeconds
        && RigDriver.Upright(c)
        && RigDriver.ViewOnBody
        && !RigDriver.ViewDetached
        && !c.data.isRopeClimbing
        && !c.data.isCarried
        && !c.warping
        && Time.time - c.timeLastWarped >= LocomotionInput.WarpSettleSeconds
        && !warpLanding;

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
        return InHeading(c, torso.Rig.position - c.refs.hip.Rig.position);
    }

    /// <summary><paramref name="off"/> made level and turned into the body's heading frame (z forward).</summary>
    static Vector3 InHeading(Character c, Vector3 off)
    {
        off.y = 0f;
        // The hips the parts stand on: between a snap and the physics step that counts it the body's heading has
        // turned and the parts have not, and the torso's 0.04 m ahead of the hip read rotated by the snap (vr.300:
        // 0.031 m at 45 degrees, #169).
        float heading = c.IsLocal ? Avatar.AvatarPatches.BodyFacing.StepHips : float.NaN;
        if (float.IsNaN(heading))
            heading = RigDriver.BodyHeading(c, 0f);
        return Quaternion.Euler(0f, -heading, 0f) * off;
    }

    static void ReadBody(Character c)
    {
        Root = RigDriver.ViewRoot(c);
        ItemShift = RigDriver.RootItemShift;
        ItemMass = RigDriver.RootItem != null ? RigDriver.RootItem.mass : 0f;
        Feet = RigDriver.FeetMid(c);
        Ground = Probe(Feet, out feetHit, out feetDist);
        Debt = RigDriver.HeadOffBody;
        Applied = Avatar.AvatarPatches.BodyFacing.Applied;
        Drawn = RigDriver.PivotDrawn;
        TorsoHip = TorsoHipOf(c);
        HipRoot =
            c.refs.hip != null ? InHeading(c, c.refs.hip.transform.position - Root) : Vector3.zero;
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        var footL =
            parts != null && parts.TryGetValue(BodypartType.Foot_L, out var l) && l != null
                ? l.transform.position
                : Feet;
        var footR =
            parts != null && parts.TryGetValue(BodypartType.Foot_R, out var r) && r != null
                ? r.transform.position
                : Feet;
        FootL = footL.y;
        FootR = footR.y;
        GroundL = ProbeShort(footL);
        GroundR = ProbeShort(footR);
        StandGround =
            float.IsNaN(GroundL) ? GroundR
            : float.IsNaN(GroundR) ? GroundL
            : Mathf.Max(GroundL, GroundR);
    }

    /// <summary>The ground right under <paramref name="at"/>: from 0.5 m above down 1 m, so a foot over a ledge reads
    /// nothing rather than the drop below; NaN on a miss.</summary>
    static float ProbeShort(Vector3 at) =>
        Physics.Raycast(
            at + Vector3.up * 0.5f,
            Vector3.down,
            out var hit,
            1f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        )
            ? hit.point.y
            : float.NaN;

    /// <summary>The ground <see cref="ViewHeight"/> reads less the ground under the feet (m), 0 without a drift or a
    /// ground under either.</summary>
    static float DriftHeight()
    {
        var drift = RigDriver.GroundDrift;
        if (drift.sqrMagnitude < 1e-8f)
            return 0f;
        float d = Probe(Feet - drift, out _, out _) - Probe(Feet, out _, out _);
        return float.IsNaN(d) ? 0f : d;
    }

    /// <summary><see cref="SelfTestRunner.GroundY"/>'s ray, keeping what it hit for the <c>I1-height</c> lines.</summary>
    static float Probe(Vector3 at, out Collider hitCollider, out float distance)
    {
        if (
            Physics.Raycast(
                at + Vector3.up,
                Vector3.down,
                out var hit,
                4f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            hitCollider = hit.collider;
            distance = hit.distance;
            return hit.point.y;
        }
        hitCollider = null;
        distance = float.NaN;
        return float.NaN;
    }

    /// <summary>Pins the fixed ground probe at the step's first FeetMid.</summary>
    static void FixProbe()
    {
        fixedAt = Feet;
        haveFixed = true;
        lastFixedGround = fixedGround = Probe(fixedAt, out fixedHit, out fixedDist);
    }

    /// <summary>Re-pins the fixed probe under today's feet and starts <c>I1-view-ground</c> there (the step's baseline,
    /// after any warp). The next fixed step reads 0, so the running fixed-probe note goes on without a jump.</summary>
    internal static void PinViewGround()
    {
        FixProbe();
        stillView.Pin();
        stillViewEase.Pin();
    }

    /// <summary><c>I1-view-ground</c>'s range since the pin (m).</summary>
    internal static float StillRange => stillView.Range;

    /// <summary><c>I1-view-ground</c>'s still frames since the pin.</summary>
    internal static int StillFrames => stillView.Frames;

    /// <summary><c>I1-view-ground</c>'s range with the walk's ease (<see cref="RigMath.WalkEaseSeconds"/>) counted as
    /// still (m): a note.</summary>
    internal static float StillRangeWithEase => stillViewEase.Range;

    /// <summary>The view's own vertical steps summed over the session: the range's split, beside the fixed ground.</summary>
    internal static float ViewSpan => viewRun.Span;

    /// <summary>The pinned probe's ground steps summed over the session.</summary>
    internal static float FixedGroundSpan => fixedGroundRun.Span;

    static float Level(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    static System.Numerics.Vector2 Num(Vector2 v) => new(v.x, v.y);

    /// <summary>Steps the getup latch (#239; a fall arms it too, #470) and logs its end: the frame it armed, the frame the view came back, why
    /// and at what speed it let go, and the frames it took from the judges, so a rig run shows the window it skipped.</summary>
    static void Getup(Character c, float speed, float fallSpeed)
    {
        // The game's getup: Character.RPCA_Fall (Character.cs:1792) sets fallSeconds, under which the target control
        // is 0 (CharacterData.cs:492); control then climbs 0.5/s to 0.5 and 1/s past it (Character.cs:1131-1144).
        // A drop off a ledge is the game's move the same way: the landing slid the body 0.02-0.09 m with no push of
        // PeakXR's (vr.307, #470). It starts with nothing under either foot, before the speed tells.
        bool down =
            c.data.passedOut
            || c.data.fallSeconds > 0f
            || c.data.currentRagdollControll < RigDriver.RagdollControlThreshold
            || !c.data.isGrounded && (float.IsNaN(StandGround) || fallSpeed > FallSpeed);
        if (down && !getup.Active)
        {
            getupArmedFrame = Time.frameCount;
            getupBackFrame = -1;
            getupOnlyFrames = 0;
        }
        bool hadBack = !float.IsNaN(getup.BackAt);
        bool viewBack = RigDriver.ViewOnBody && !RigDriver.ViewDetached && FadeView.Alpha < 0.99f;
        bool ended = getup.Update(down, viewBack, speed, Time.time);
        if (!hadBack && !float.IsNaN(getup.BackAt))
            getupBackFrame = Time.frameCount;
        if (!ended)
            return;
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[selftest] stance getup latch {StanceJudges.Step}: armed f{getupArmedFrame}, view back f{getupBackFrame}, released f{Time.frameCount} {Time.time - getup.BackAt:0.00} s after it on {getup.Ended} at {speed:0.000} m/s, {getup.HeldFrames} frames held after it, {getupOnlyFrames} left out by the latch alone"
            )
        );
    }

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
        if (c.data.isClimbingAnything || c.data.currentClimbHandle != null)
            climbedAt = Time.time;
        if (Interact.PhysicalInteraction.Mantling)
            mantledAt = Time.time;
        if (LocomotionInput.ShoveNow)
            shoveAt = Time.time;
        if (c.timeLastWarped != warpSeenAt)
        {
            warpSeenAt = c.timeLastWarped;
            warpLanding = true;
        }
        float sinceWarp = Time.time - c.timeLastWarped;
        var v = RigDriver.ViewVelocity(c);
        if (
            warpLanding
            && (
                sinceWarp >= WarpLandSeconds
                || sinceWarp >= LocomotionInput.WarpSettleSeconds
                    && new Vector2(v.x, v.z).magnitude < WarpLandSpeed
            )
        )
            warpLanding = false;
        Getup(c, new Vector2(v.x, v.z).magnitude, -v.y);
        driver = Avatar.AvatarPoseDriver.Of(c);
        BodyHeldNow = driver != null && driver.BodyHeld;
        if (BodyHeldNow)
            holdOnAt = Time.time;
        float heading = RigDriver.BodyHeading(c, 0f);
        HeadingRate = haveLast && dt > 0f ? Mathf.DeltaAngle(lastHeading, heading) / dt : 0f;
        float rigYaw = rig.Origin.eulerAngles.y;
        RigTurn = haveLast ? Mathf.DeltaAngle(lastRigYaw, rigYaw) : 0f;
        OwnHeadingRate = haveLast && dt > 0f ? HeadingRate - RigTurn / dt : 0f;
        if (!haveFixed)
            FixProbe();
        else
            fixedGround = Probe(fixedAt, out fixedHit, out fixedDist);
        var head = VRInput.HeadPosition;
        var headRot = VRInput.HeadRotation;
        var origin = rig.Origin.localToWorldMatrix;
        var view = rig.Head.position;
        var step = RigDriver.LastViewStep;
        bool placed = step.Frame == Time.frameCount && step.Snap;
        bool black = FadeView.Alpha >= 0.99f;
        bool ownButGetup = OnlyPeakXRButGetup(c);
        bool own = ownButGetup && !getup.Active;
        if (ownButGetup && !own)
            getupOnlyFrames++;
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
            // The debt is measured at the neck (RigDriver HeadOffBody), so the neck's room motion is what it may follow;
            // the eye swings 0.08 m about the neck on a turn, which read as a 0.03-0.06 m "jump" on slow frames (#169).
            headMove = origin.MultiplyVector(
                (
                    HeadNeck.Point(head.N(), headRot.N(), HeadNeck.Offset, 1f)
                    - HeadNeck.Point(lastHead.N(), lastHeadRot.N(), HeadNeck.Offset, 1f)
                ).U()
            );
            if (judged && lastJudged)
                JudgeStep(
                    c,
                    origin.MultiplyPoint3x4(head) - lastOrigin.MultiplyPoint3x4(head),
                    Root.y - lastRoot.y,
                    step
                );
            if (
                RigDriver.RootSwitchFrame == Time.frameCount
                && step.Frame == Time.frameCount
                && lastStep.Frame == Time.frameCount - 1
                && !placed
                && !black
                && !c.warping
                && Time.time - c.timeLastWarped >= LocomotionInput.WarpSettleSeconds
                && Quaternion.Angle(origin.rotation, lastOrigin.rotation) < 0.01f
            )
                JudgeSwitch(step, origin, head);
        }
        HeightSettle(judged, step, dt);
        if (judged && open.Count > 0)
        {
            float eyes = StanceJudges.EyesOff(c, out float facing);
            // As I3 reads it: only with the body facing within 6 degrees of the look.
            if (facing <= 6f)
                frameEyes = eyes;
        }
        Ticks(now);
        PushEpisodes(now, c);
        Vector3 leftHand = VRInput.Left.Position;
        Vector3 rightHand = VRInput.Right.Position;
        if (
            haveLast
            && (
                SelfTestChecks.HandMoved((leftHand - lastLeftHand).N())
                || SelfTestChecks.HandMoved((rightHand - lastRightHand).N())
            )
        )
            handsMovedAt = now;
        TrackRest(c, now, head, headRot, own);
        RootRing(now);
        float rootSpeed = RootSpeed(now);
        for (int i = 0; i < open.Count; i++)
        {
            open[i].Add(now, dt, haveLast, headMove, view - lastView, Root - lastRoot, rootSpeed);
            open[i].AddFloor(frameStep, frameGap, frameExcess, frameEyes);
        }
        frameStep = frameGap = frameExcess = frameEyes = float.NaN;
        lastJudged = judged;
        lastOrigin = origin;
        lastHead = head;
        lastHeadRot = headRot;
        lastLeftHand = leftHand;
        lastRightHand = rightHand;
        lastRoot = Root;
        lastView = view;
        lastDebt = Debt;
        lastStandGround = StandGround;
        lastFixedGround = fixedGround;
        lastStep = step;
        lastHeading = heading;
        lastRigYaw = rigYaw;
        haveLast = true;
    }

    /// <summary>
    /// One root-latch switch, judged on its own (I1 leaves it out, since a switch comes exactly when the game moves the
    /// body). lag: the goal's level jump less the anchor's move between the two follows, 0 for a hidden switch and the
    /// whole jump for a missing or partial rigid shift. hold: the view hold's own one-frame change, which carries the
    /// jump when <c>ViewHold.Shift</c> is skipped, allowed the body's frame travel at the gate's speed. origin: the
    /// origin's step less the follow and the absorb, which catches a leak into the room anchor or the origin.
    /// </summary>
    static void JudgeSwitch(RigDriver.ViewStepTrace step, Matrix4x4 origin, Vector3 head)
    {
        float lag = Level(
            step.LagIn
                - lastStep.LagOut
                - (RigDriver.RootSwitchFrom - lastStep.Goal)
                - (step.Held - lastStep.Held)
        );
        float hold = Level(step.Held - lastStep.Held);
        float holdAllow = ViewHoldGate.MaxSpeed * step.Dt;
        float originOff = Level(
            origin.MultiplyPoint3x4(head)
                - lastOrigin.MultiplyPoint3x4(head)
                - (step.Anchor - step.Absorbed)
        );
        SwitchFrames++;
        SwitchMost = Mathf.Max(SwitchMost, Mathf.Max(lag, Mathf.Max(originOff, hold - holdAllow)));
        if (switchLines >= 10)
            return;
        switchLines++;
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[selftest] stance switch f{Time.frameCount}: lag {lag:0.0000} m, hold {hold:0.0000} m (allowed {holdAllow:0.0000} m over 0.01), origin {originOff:0.0000} m; follow {Level(step.Anchor):0.0000} m, absorb {Level(step.Absorbed):0.0000} m"
            )
        );
    }

    static void JudgeStep(Character c, Vector3 a, float rootY, RigDriver.ViewStepTrace step)
    {
        float level = Level(a);
        frameStep = level;
        StepMost = Mathf.Max(StepMost, level);
        StepSum += level;
        int cause = StepCause();
        causeSums[cause] += level;
        string holdWhy = RigDriver.ViewHoldWhy ?? "on";
        if (cause == OtherCause)
        {
            otherBy.TryGetValue(holdWhy, out float sum);
            otherBy[holdWhy] = sum + level;
        }
        JudgedFrames++;
        // The follow runs at its full rate in the air, and a fall is the game's move (vr.307).
        if (step.Frame == Time.frameCount && c.data.isGrounded)
            JudgeHeightRate(a.y, step);
        // The running sum stays a note: the ground under the stand (the higher foot's), from frame to frame.
        if (!float.IsNaN(StandGround) && !float.IsNaN(lastStandGround))
        {
            heightRun += a.y - (StandGround - lastStandGround);
            heightMin = Mathf.Min(heightMin, heightRun);
            heightMax = Mathf.Max(heightMax, heightRun);
            HeightFrames++;
            HeightDiagnostics(c, a.y, rootY);
        }
        // The frame I1 fails on, with what may cause it (the lean extreme lines vr.45 logged before).
        if (level > StanceJudges.I1FrameStep && stepLines < 10)
        {
            stepLines++;
            Plugin.Log.LogInfo(
                FormattableString.Invariant(
                    $"[selftest] stance step f{Time.frameCount} dt {Time.unscaledDeltaTime * 1000f:0.0} ms level {level:0.0000} m height {a.y:0.0000} m ground {StandGround - lastStandGround:0.0000} m walking {RigDriver.StanceWalking} debt {Level(Debt):0.000} m cause {CauseNames[cause]} view hold {holdWhy}"
                )
            );
        }
    }

    /// <summary><c>I1-height</c>'s speed clause on one judged pair: the view's vertical artificial step never exceeds
    /// what the follow's vertical rate takes of its lag that frame (<see cref="RigMath.Follow"/>), with 0.5 mm for
    /// rounding. It catches the lag clamp and other origin writers, not the rate itself.</summary>
    static void JudgeHeightRate(float viewY, RigDriver.ViewStepTrace step)
    {
        // RigMath.Follow's own blend: a zero rate holds, a negative one jumps.
        float blend = step.VerticalRate == 0f ? 0f : ExpSmooth.Factor(step.VerticalRate, step.Dt);
        float allowed = blend * Mathf.Abs(step.LagIn.y) + 0.0005f;
        float over = Mathf.Abs(viewY) - allowed;
        frameExcess = over;
        if (over <= StanceJudges.I1HeightRateSlack)
            return;
        HeightFast++;
        HeightFastMost = Mathf.Max(HeightFastMost, over);
        if (heightFastLines >= 5)
            return;
        heightFastLines++;
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[selftest] stance height fast f{Time.frameCount}: {viewY:0.0000} m, allowed {allowed:0.0000} m, rate {step.VerticalRate:0.00}, lag {step.LagIn.y:0.0000} m"
            )
        );
    }

    /// <summary><c>I1-height</c>'s settle clause: 2 s after PeakXR last moved the feet, with the stick idle, out of its
    /// coast and every frame judged, the view's anchor sits within <see cref="StanceJudges.I1HeightSettle"/> of the body's eye height (the follow's
    /// vertical lag plus the view-height hold: <c>Held - LagOut</c> is the anchor less the goal), less the held offset
    /// the pivot's drift intends (<see cref="RigDriver.GroundDrift"/>: the ground the view reads less the ground under
    /// the feet, #107) and what the learned eyes' height changed by under the hold (<see cref="HeldRelearn"/>: a stand that
    /// came from a slope onto level ground, #318). A goal moving faster than <see cref="GoalStillSpeed"/> restarts the 2 s, and so does a lean past
    /// <see cref="StandingLean"/>: the body sinks under it (0.016 m at the median, 0.024 m at most over 124 launches) and
    /// the held view stays up by design, so the gap there is the body's own (#356).</summary>
    static void HeightSettle(bool judged, RigDriver.ViewStepTrace step, float dt)
    {
        float goalSpeed =
            lastStep.Frame == step.Frame - 1 && step.Dt > 0f
                ? (step.Goal.y - lastStep.Goal.y) / step.Dt
                : float.NaN;
        if (judged && step.Frame == Time.frameCount)
            frameGap = Mathf.Abs(step.Held.y - step.LagOut.y);
        bool feetMoving =
            RigMath.MovesTheFeet(
                RigDriver.StanceWalking,
                Time.time - Avatar.AvatarPatches.BodyFacing.LastPieceAt
            )
            || !LocomotionInput.StickIdle
            || LocomotionInput.StickCoasting
            || !judged
            || Mathf.Abs(goalSpeed) > GoalStillSpeed
            || Level(RigDriver.LeanOffset) > StandingLean;
        settledFor = feetMoving ? 0f : settledFor + dt;
        bool settled = settledFor >= 2f && step.Frame == Time.frameCount;
        // Less what the eyes' model learned anew under the held view: no slip, the view keeps its height by design.
        float relearned = heldRelearn.Update(RigDriver.EyeModel.Y, RigDriver.ViewHeightHeld);
        float offBody = settled ? step.Held.y - step.LagOut.y - DriftHeight() + relearned : 0f;
        standDrift.Add(offBody, settled, dt);
        if (!settled)
            return;
        HeightRelearned = Mathf.Max(HeightRelearned, Mathf.Abs(relearned));
        float gap = Mathf.Abs(offBody);
        HeightSettleFrames++;
        if (gap > HeightSettleMost)
        {
            HeightSettleMost = gap;
            HeightSettleFrame = Time.frameCount;
            settleLag = step.LagOut.y;
            settleHeld = step.Held.y;
            settleRate = step.VerticalRate;
            settleGoalSpeed = goalSpeed;
            settleWhy = RigDriver.ViewHoldWhy ?? "on";
            settleCrouch = VRRig.Instance != null ? VRRig.Instance.CrouchLift : float.NaN;
        }
    }

    /// <summary>What moved the view on a judged frame, the first that holds (<see cref="CauseNames"/>): the walk,
    /// PeakXR's own travel, the body hold gave up, the body hold off and not held for <see cref="HoldEpisodeSeconds"/>
    /// (nothing armed it: no lean or swing, <c>BodyHold.Update</c>) or off within that of holding (it ended: its budget,
    /// a kick, its gate), the view hold at its band's edge, else other. vr.148's and vr.54's reds were never held (no
    /// lean); vr.273's crept on the beach face's sand after its hold ended (#239).</summary>
    static int StepCause()
    {
        if (RigDriver.StanceWalking)
            return 0;
        if (LocomotionInput.OwnNow)
            return 1;
        if (driver != null && driver.BodyGaveUp)
            return 2;
        if (driver != null && !driver.BodyHeld)
            return Time.time - holdOnAt < HoldEpisodeSeconds ? 4 : 3;
        return Level(RigDriver.ViewHeld) >= RigDriver.ViewHoldBand - 0.002f ? 5 : OtherCause;
    }

    /// <summary>I1's level sum split by cause (a note, <see cref="StepCause"/>).</summary>
    internal static string StepCauses
    {
        get
        {
            var parts = new string[causeSums.Length];
            for (int i = 0; i < causeSums.Length; i++)
                parts[i] = FormattableString.Invariant($"{CauseNames[i]} {causeSums[i]:0.000} m");
            string causes = string.Join(", ", parts);
            if (otherBy.Count == 0)
                return causes;
            var by = new List<string>(otherBy.Count);
            foreach (var kv in otherBy)
                by.Add(FormattableString.Invariant($"{kv.Key} {kv.Value:0.000} m"));
            return causes + "; other by view hold: " + string.Join(", ", by);
        }
    }

    /// <summary>
    /// Splits one judged frame of <c>I1-height</c> into its parts, so a rerun tells the product moving the view
    /// (view and fixed-probe ranges large) from the FeetMid ray jumping as the feet move (ground under the feet large,
    /// view and fixed-probe ranges small). Logs frames past 5 mm as they happen, ten per step, and keeps the top five.
    /// </summary>
    static void HeightDiagnostics(Character c, float viewY, float rootY)
    {
        float groundStep = StandGround - lastStandGround;
        float fixedStep = fixedGround - lastFixedGround;
        if (heightRun <= heightMin)
            heightMinFrame = Time.frameCount;
        if (heightRun >= heightMax)
            heightMaxFrame = Time.frameCount;
        viewRun.Add(viewY);
        rootRun.Add(rootY);
        groundRun.Add(groundStep);
        if (!float.IsNaN(fixedStep))
        {
            fixedRun.Add(viewY - fixedStep);
            fixedGroundRun.Add(fixedStep);
            fixedFrames++;
            bool walking = RigDriver.StanceWalking || LocomotionInput.StanceOwed;
            if (RigDriver.StanceWalking)
                walkedAt = Time.time;
            // The view follows the ground a stance walk reached at the walk's slow rate, easing to the grounded one
            // over RigMath.WalkEaseSeconds after it ("the ground the walk reached is still owed"): that height is the
            // walk's (#107, b55: vr.45's slope pushes paid 0.01-0.03 m after the walk flag fell).
            stillView.Add(
                viewY,
                fixedStep,
                walking || Time.time - walkedAt < RigMath.WalkEaseSeconds,
                Level(Feet - fixedAt)
            );
            stillViewEase.Add(viewY, fixedStep, walking, Level(Feet - fixedAt));
        }
        var h = new HeightFrame
        {
            Frame = Time.frameCount,
            Part = viewY - groundStep,
            ViewY = viewY,
            RootY = rootY,
            GroundStep = groundStep,
            FeetHit = feetHit,
            FeetDist = feetDist,
            FixedStep = fixedStep,
            FixedHit = fixedHit,
            FixedDist = fixedDist,
            FeetOff = Level(Feet - fixedAt),
            Grounded = c.data.isGrounded,
            SinceGrounded = c.data.sinceGrounded,
        };
        if (Mathf.Abs(h.Part) >= 0.005f && heightLines < 10)
        {
            heightLines++;
            Plugin.Log.LogInfo("[selftest] stance height frame " + Describe(h));
        }
        if (topCount < TopSize)
        {
            top[topCount++] = h;
            return;
        }
        int least = 0;
        for (int i = 1; i < TopSize; i++)
            if (Mathf.Abs(top[i].Part) < Mathf.Abs(top[least].Part))
                least = i;
        if (Mathf.Abs(h.Part) > Mathf.Abs(top[least].Part))
            top[least] = h;
    }

    static string Describe(HeightFrame h) =>
        FormattableString.Invariant(
            $"f{h.Frame} part {h.Part:0.0000} m: view {h.ViewY:0.0000} m, body {h.RootY:0.0000} m, ground under the stand {h.GroundStep:0.0000} m (mid-feet ray hit {Name(h.FeetHit)} at {h.FeetDist:0.000} m), fixed probe ground {h.FixedStep:0.0000} m (hit {Name(h.FixedHit)} at {h.FixedDist:0.000} m), feet {h.FeetOff:0.000} m off the probe, grounded {h.Grounded} since {h.SinceGrounded:0.00} s"
        );

    static string Name(Collider hit) => hit != null ? hit.name : "nothing";

    /// <summary>The step's <c>I1-height</c> split: the judged range beside the view's, the body's and the ground's own
    /// ranges, the same rule on the fixed probe, and the five frames that moved it most.</summary>
    static void LogHeight()
    {
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[selftest] stance height {StanceJudges.Step}: range {HeightRange:0.000} m over {HeightFrames} of {JudgedFrames} judged frames (low f{heightMinFrame}, high f{heightMaxFrame}); view alone {viewRun.Span:0.000} m, body {rootRun.Span:0.000} m, ground under the stand {groundRun.Span:0.000} m; fixed probe at ({fixedAt.x:0.00}, {fixedAt.z:0.00}): range {fixedRun.Span:0.000} m over {fixedFrames} frames, its ground {fixedGroundRun.Span:0.000} m"
            )
        );
        Array.Sort(top, 0, topCount, ByPart);
        for (int i = 0; i < topCount; i++)
            Plugin.Log.LogInfo($"[selftest] stance height top {i + 1}: {Describe(top[i])}");
    }

    /// <summary>Attributes this frame's step-warning ticks by the dominance of the frame before: a tick on the frame
    /// <c>Input.DominantHand</c> flips was raised for the old hand (vr.317 left-handed).</summary>
    static void Ticks(float now)
    {
        bool domLeft = lastDomLeft;
        lastDomLeft = VRInput.LeftHanded;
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

    static readonly int InputX = Animator.StringToHash("Input X");
    static readonly int InputY = Animator.StringToHash("Input Y");

    /// <summary>The game's damped movement input in its animator (CharacterAnimations.cs:185-196), right and forward: the
    /// share of the step clip in its Movement blend tree.</summary>
    static Vector2 GaitOf(Character c)
    {
        var animator = c.refs.animator;
        return animator != null
            ? new Vector2(animator.GetFloat(InputX), animator.GetFloat(InputY))
            : Vector2.zero;
    }

    static void PushEpisodes(float now, Character c)
    {
        int pushes = StanceCounters.Pushes;
        if (pushes > lastPushes)
        {
            Pushes.Add(
                new Push
                {
                    At = now,
                    Index = LocomotionInput.StancePushes,
                    Root0 = Root,
                    FootL0 = FootRelL(FootL),
                    FootR0 = FootRelR(FootR),
                    From = LocomotionInput.StancePushFrom,
                    Bound = LocomotionInput.StanceSlideBound,
                }
            );
            for (int i = 0; i < open.Count; i++)
                open[i].FirstPush(now);
        }
        lastPushes = pushes;
        // What peers decode (#50): GetDataToWrite runs the SyncInput postfix, so this is exactly what is sent.
        var syncer = LocomotionInput.LocalSyncer;
        var sent = System.Numerics.Vector2.Zero;
        if (syncer != null && (LocomotionInput.StancePushing || !LocomotionInput.StickIdle))
            sent = MoveInput.Synced(Num(syncer.GetDataToWrite().movementInput));
        var local = MoveInput.Synced(Num(c.input.movementInput));
        if (syncer != null && !LocomotionInput.StickIdle && local != System.Numerics.Vector2.Zero)
        {
            StickFrames++;
            if (sent != local)
                StickMismatch++;
        }
        if (Pushes.Count == 0)
            return;
        int last = Pushes.Count - 1;
        var p = Pushes[last];
        // PushStepped stays set after the push ends, so the last read is the push's final verdict.
        p.Slid = !LocomotionInput.StancePushStepped;
        if (LocomotionInput.StancePushing)
        {
            if (syncer == null)
                NoSyncerFrames++;
            else
            {
                p.Frames++;
                if (sent != System.Numerics.Vector2.Zero)
                    p.Sent++;
            }
        }
        if (now - p.At > 1.5f)
        {
            Pushes[last] = p;
            return;
        }
        p.Travel = Mathf.Max(p.Travel, Level(Root - p.Root0));
        p.Lift = Mathf.Max(
            p.Lift,
            Mathf.Max(FootRelL(FootL) - p.FootL0, FootRelR(FootR) - p.FootR0)
        );
        var gait = GaitOf(c);
        if (gait.sqrMagnitude > p.Gait.sqrMagnitude)
            p.Gait = gait;
        Pushes[last] = p;
    }

    /// <summary>A new I4 baseline (<see cref="StanceJudges.Baseline"/> with retake): the rest running now spans the
    /// pose change it follows and read it against the old baseline, so it is dropped, and the next rest starts from
    /// here. Rests that ended before stay, judged against the baseline they stood on.</summary>
    internal static void RestartRest()
    {
        if (AtRest && Rests.Count > 0)
            Rests.RemoveAt(Rests.Count - 1);
        AtRest = false;
        stillSince = Clock;
    }

    /// <summary>The most chest twist over the hips (degrees, <c>BodyFacing.Twist</c>) a frame of an I4 rest stands with.</summary>
    const float RestTwistMost = 3f;

    /// <summary>The chest stands over the hips. A twisted one (#183) leans the torso off the hip by design, so it is no
    /// rest and no baseline (I4): vr.45 took its baseline in a twist vr.29 had left and read every untwisted rest
    /// 0.07 m off it (#356). NaN (no model) is untwisted.</summary>
    internal static bool Untwisted =>
        !(Mathf.Abs(Avatar.AvatarPatches.BodyFacing.Twist) > RestTwistMost);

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
        // A deliberate lean inside the band bends the torso by design; a rest is the body standing (I4 at ~14 s).
        bool standing = Level(RigDriver.LeanOffset) < 0.01f;
        if (!(own && RestGate(c) && still && !walking && standing && Untwisted))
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
        // After a step that turned the heading and not the pose (a closed gate, a refused turn), the game swings the
        // parts round over the next steps: until then the torso's 0.04 m ahead of the hip reads rotated by the turn
        // (0.031 m at 45 degrees, 0.057 m at 90), so those frames read no offset. The torso also follows the arms: a
        // scripted hand drop under a still head swung it 0.02-0.04 m (#268), so frames just after a hand moved read none.
        float off = SelfTestChecks.RestOffset(
            Level(TorsoHip - baseline),
            now - Avatar.AvatarPatches.BodyFacing.UnturnedAt,
            now - handsMovedAt
        );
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

    /// <summary>The level debt's change this frame less the neck's room motion and the rig turn's designed carry
    /// (I17): a rig turn turns the kept part Dk with the rig on the snap's own frame (as <c>RigDriver.UpdateRest</c>
    /// turns the rest), so only change beyond that is a jump.</summary>
    internal static float DebtJump(Vector3 headMove) =>
        Level(
            Debt
                - BodyStance.TurnRest(lastDebt.N(), RigTurn, LocomotionInput.StanceStart).U()
                - headMove
        );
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
    readonly Vector3 applied0;
    readonly Vector3 drawn0;
    readonly Vector3 itemShift0 = StanceSampler.ItemShift;
    readonly int pieces0 = StanceCounters.Pieces;
    readonly int pieceRepeats0 = StanceCounters.PieceRepeats;
    readonly int holdSteps0 = StanceCounters.HoldSteps;
    readonly int holdRepeats0 = StanceCounters.HoldStepRepeats;
    readonly int ledge0 = StanceCounters.LedgeRefusals;
    readonly int sweep0 = StanceCounters.SweepRefusals;
    readonly int turn0 = StanceCounters.TurnRefusals;
    readonly float dropped0 = StanceCounters.PivotDropped;
    readonly int exhaustions0 = StanceCounters.Exhaustions;
    readonly float stick0 = StanceCounters.StickAbsorbed;
    readonly System.Numerics.Vector2 share0 = StanceCounters.StickShare;
    Vector2 viewDisp;
    Vector2 rootDisp;

    internal StanceWindow(
        float debtOver,
        int pushes0,
        int pushIndex0,
        Vector3 root0,
        Vector3 feet0,
        Vector3 debt0,
        float footL0,
        float footR0,
        Vector3 applied0,
        Vector3 drawn0
    )
    {
        this.applied0 = applied0;
        this.drawn0 = drawn0;
        this.debtOver = debtOver;
        this.pushes0 = pushes0;
        PushIndex0 = pushIndex0;
        this.root0 = root0;
        this.feet0 = feet0;
        this.debt0 = debt0;
        this.footL0 = footL0;
        this.footR0 = footR0;
    }

    /// <summary>Pivot pieces applied, hold steps, the pivot's ledge, sweep and turn refusals, and the ledger's dropped metres
    /// since the window opened (<see cref="StanceCounters"/>); pieces and hold steps a <c>Time.fixedTime</c> repeated.</summary>
    internal int Pieces => StanceCounters.Pieces - pieces0;

    internal int PieceRepeats => StanceCounters.PieceRepeats - pieceRepeats0;

    internal int HoldSteps => StanceCounters.HoldSteps - holdSteps0;

    internal int HoldRepeats => StanceCounters.HoldStepRepeats - holdRepeats0;

    internal int LedgeRefusals => StanceCounters.LedgeRefusals - ledge0;

    internal int SweepRefusals => StanceCounters.SweepRefusals - sweep0;

    /// <summary>Rigid turns the sweep refused since the window opened: each left the game's leg swing.</summary>
    internal int TurnRefusals => StanceCounters.TurnRefusals - turn0;

    internal float Dropped => StanceCounters.PivotDropped - dropped0;

    /// <summary>Walks that ran out of pushes since the window opened (I6's tally counts a close only without one).</summary>
    internal int Exhausted => StanceCounters.Exhaustions - exhaustions0;

    /// <summary>Level travel the stick share took into the room anchor since the window opened (m).</summary>
    internal float StickAbsorbed => StanceCounters.StickAbsorbed - stick0;

    /// <summary>The stick share's level travel (x, 0, z, m) since the window opened, live like <see cref="StickAbsorbed"/>:
    /// the vector a judge subtracts from the body's travel.</summary>
    internal Vector3 StickShare
    {
        get
        {
            var d = StanceCounters.StickShare - share0;
            return new Vector3(d.X, 0f, d.Y);
        }
    }

    /// <summary>The level length of the pivot's applied pieces since the window opened.</summary>
    internal float PieceTravel => Level(StanceSampler.Applied - applied0);

    /// <summary>I5: the mass centre's largest distance from where it was beyond the pivot's own pieces as drawn
    /// (<see cref="RigDriver.PivotDrawn"/>, so a piece Unity has not drawn yet is no slide). I15's snap: the same against
    /// the applied pieces on the last frame, once they have all been drawn. I15 judges a smooth turn with it.</summary>
    internal float RootOffPiecesMost { get; private set; }

    internal float RootOffPieces { get; private set; }

    /// <summary>#264: <see cref="RootOffPieces"/> on the root less the welded item (the body's parts alone), and the
    /// item's level shift of the root at the open and on the last frame, with its mass then (0 with none welded).</summary>
    internal float RootOffPiecesBare { get; private set; }

    internal Vector3 ItemShift0 => itemShift0;

    internal Vector3 ItemShiftEnd { get; private set; }

    internal float ItemMassEnd { get; private set; }

    /// <summary>vr.45b-arm-drag: the largest level change of <see cref="StanceSampler.HipRoot"/> from the window's first
    /// frame (m): hands swinging round a body that has not turned push its hip off the still mass centre (#183).</summary>
    internal float HipDragMost { get; private set; }

    Vector3 hipRoot0;

    /// <summary>The first <see cref="StanceSampler.Pushes"/> entry inside this window.</summary>
    internal int PushIndex0 { get; }

    /// <summary>Stance pushes started since the window opened (<see cref="StanceCounters.Pushes"/>).</summary>
    internal int Pushes => StanceCounters.Pushes - pushes0;

    internal int Frames { get; private set; }

    internal float Seconds { get; private set; }

    internal float Fps => Seconds > 0f ? Frames / Seconds : float.NaN;

    /// <summary>The longest frame in the window (s, unscaled): a judge timed in frames allows one.</summary>
    internal float FrameMost { get; private set; }

    /// <summary>The noise floor's per-frame maxima over the frames that judge each (NaN while none did): I1's level
    /// view step, <c>I1-height</c>'s gap (|Held.y - LagOut.y|) on frames with a view step and its rate clause's excess,
    /// and I3's drawn eyes off the view; <see cref="FloorFrames"/> counts the frames I1 judged.</summary>
    internal float ViewStepMost { get; private set; } = float.NaN;

    internal float HeightGapMost { get; private set; } = float.NaN;

    internal float HeightExcessMost { get; private set; } = float.NaN;

    internal float EyesOffMost { get; private set; } = float.NaN;

    internal int FloorFrames { get; private set; }

    /// <summary>The mass centre's (<see cref="RigDriver.ViewRoot"/>) and the feet's largest distance from where they
    /// were, and the highest a foot rose above its stand (each over the ground under itself).</summary>
    internal float RootMost { get; private set; }

    internal float FeetMost { get; private set; }

    internal float LiftMost { get; private set; }

    // Where LiftMost last rose: the foot, the body's heading rate, the hold, the pieces so far and the frame.
    bool liftLeft;
    float liftHeadingRate;
    bool liftHeld;
    int liftPieces;
    int liftFrame = -1;

    /// <summary>I5's lift attribution: which foot rose most and what the body did on that frame; empty without a
    /// lift.</summary>
    internal string LiftNote =>
        liftFrame < 0
            ? ""
            : FormattableString.Invariant(
                $"lift on {(liftLeft ? "L" : "R")} at f{liftFrame}: heading {liftHeadingRate:0} deg/s, hold {(liftHeld ? "on" : "off")}, {liftPieces} pieces"
            );

    /// <summary>I16: the debt's largest change from the window's start.</summary>
    internal float DebtMost { get; private set; }

    /// <summary>I17: the debt's largest jump in one frame beyond the head's own room motion, on frames where the turn
    /// machinery acts (a rig turn, the heading turning, pivot pieces pending, or a piece or rotation applied this
    /// frame), and on every other frame (own creep after a head turn, a note).</summary>
    internal float DebtJumpTurn => turnJump.Most;

    internal float DebtJumpOther => otherJump.Most;

    /// <summary>The largest level debt (m): what a hold really held, printed beside its ticks.</summary>
    internal float DebtPeak { get; private set; }

    // I17's attribution at each kind's worst jump.
    Jump turnJump = new() { Frame = -1 };
    Jump otherJump = new() { Frame = -1 };

    /// <summary>A worst debt jump and what the body and the rig did on its frame.</summary>
    struct Jump
    {
        public float Most;
        public int Frame;
        public float RigTurn;
        public float HeadingRate;
        public float Pending;
        public bool Piece;
        public bool Walking;
    }

    /// <summary>The drawn root's fastest level speed over 0.1 s (m/s): a note on vr.300's smooth turns beside I15, no
    /// longer asserted (#205).</summary>
    internal float RootSpeedMost { get; private set; }

    /// <summary>I18: the view's and the drawn root's summed level travel, and the most the view moved past the root in
    /// one frame.</summary>
    internal float ViewTravel { get; private set; }

    internal float RootTravel { get; private set; }

    internal float ViewPastMost { get; private set; }

    /// <summary>I18: the most the view's level displacement since the window opened led the root's, along the root's
    /// travel (I18: never further than the body); NaN until the root has moved 0.05 m. The per-frame
    /// <see cref="ViewPastMost"/> reads the follow's lag catching up as the body slows, which no frame shows as a lead
    /// (vr.309 "right" 0.0125 m). With a <see cref="LeadAxis"/>, along that axis from
    /// <see cref="LeadAxisFrom"/> of root travel instead: on the root's own travel, stride sway read as lead
    /// (vr.309c, 0.0026 m over 2.48 m).</summary>
    internal float LeadMost { get; private set; } = float.NaN;

    /// <summary>The level axis (x, z, normalized by the caller) <see cref="LeadMost"/> is read along, such as a stick
    /// walk's heading; zero reads it along the root's own travel.</summary>
    internal Vector2 LeadAxis { get; set; }

    /// <summary>The root travel (m) before a <see cref="LeadAxis"/> lead is read: the walk's first stride is no lead.</summary>
    internal const float LeadAxisFrom = 0.3f;

    /// <summary>The pivot's pieces the drawn root has shown since the window opened (<see cref="RigDriver.PivotDrawn"/>):
    /// they move the body under a still view.</summary>
    internal Vector3 DrawnPieces => StanceSampler.Drawn - drawn0;

    /// <summary>I11: the most the physical torso sat forward of <see cref="StanceSampler.Baseline"/>; NaN without one.</summary>
    internal float TorsoMost { get; private set; } = float.NaN;

    // Where TorsoMost last rose: the frame and the walk's phase.
    int torsoFrame = -1;
    string torsoPhase;

    /// <summary>I11's torso attribution: the frame <see cref="TorsoMost"/> was read on and the walk's phase there
    /// (a lean bends while idle; a push or settle is the walk's own); empty without one.</summary>
    internal string TorsoNote =>
        torsoFrame < 0 ? "" : FormattableString.Invariant($"at f{torsoFrame}, walk {torsoPhase}");

    // What the walk read at the first and last tick.
    TickAt firstTick;
    TickAt lastTick;

    struct TickAt
    {
        public string Phase;
        public float ToStep;
        public float WarnToStep;
        public float Held;
        public float Debt;

        /// <summary>A step can come from here by the warning's own gate: the walk idle, unblocked
        /// (<c>LocomotionInput.StepWarning</c> suppresses on Blocked or Suppressed, <see cref="StepWarn"/> is quiet while
        /// walking) and inside <c>Stretch + OffMargin</c> of its step, where the warning stays on. It restates that
        /// gate, so false means the gate regressed, not that the no-false-positive rule held. <see cref="WarnToStep"/>
        /// is measured from the rest point while the walk rests, so this is the walk's own test, which the absolute
        /// debt would misread after a rest.</summary>
        public bool CanStep;
    }

    /// <summary>The walk at the first and last tick: its phase, how far it was from its step
    /// (<see cref="StanceWalk.ToStep"/>) and from the step the warning reads (<see cref="StanceWalk.WarnToStep"/>), how
    /// long the debt had held and the level debt; empty without a tick.</summary>
    internal string TickNote =>
        float.IsNaN(FirstTickAt)
            ? ""
            : "first tick " + Describe(firstTick) + ", last " + Describe(lastTick);

    static string Describe(TickAt t) =>
        FormattableString.Invariant(
            $"walk {t.Phase}, {t.ToStep:0.000} m to the step ({t.WarnToStep:0.000} m warned), held {t.Held:0.00} s, debt {t.Debt:0.000} m, can step {t.CanStep}"
        );

    static TickAt TickNow()
    {
        var walk = StanceSampler.Walk;
        return new TickAt
        {
            Phase = Phase(),
            ToStep = walk != null ? walk.ToStep : float.NaN,
            WarnToStep = walk != null ? walk.WarnToStep : float.NaN,
            Held = walk != null ? walk.HeldSeconds : float.NaN,
            Debt = Level(StanceSampler.Debt),
            CanStep =
                walk != null
                && walk.State == StanceWalkPhase.Idle
                && walk.Reason == StanceBlock.None
                && !(walk.WarnToStep > StepWarn.Stretch + StepWarn.OffMargin),
        };
    }

    static string Phase()
    {
        var walk = StanceSampler.Walk;
        return walk == null ? "unknown"
            : walk.State == StanceWalkPhase.Push ? "Push"
            : walk.State == StanceWalkPhase.Settle ? "Settle"
            : "Idle";
    }

    /// <summary>Step warning ticks inside the window, per hand, the strongest, and the first and last (sampler clock).</summary>
    internal int OffTicks { get; private set; }

    internal int DominantTicks { get; private set; }

    internal int Ticks => OffTicks + DominantTicks;

    internal float TickPeak { get; private set; }

    internal float FirstTickAt { get; private set; } = float.NaN;

    /// <summary>The first tick's <see cref="TickAt.CanStep"/>; false without a tick.</summary>
    internal bool FirstTickCanStep => !float.IsNaN(FirstTickAt) && firstTick.CanStep;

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
        if (Frames == 0)
            hipRoot0 = StanceSampler.HipRoot;
        HipDragMost = Mathf.Max(HipDragMost, Level(StanceSampler.HipRoot - hipRoot0));
        Frames++;
        Seconds += dt;
        FrameMost = Mathf.Max(FrameMost, dt);
        RootMost = Mathf.Max(RootMost, Level(StanceSampler.Root - root0));
        RootOffPiecesMost = Mathf.Max(
            RootOffPiecesMost,
            Level(StanceSampler.Root - root0 - (StanceSampler.Drawn - drawn0))
        );
        RootOffPieces = Level(StanceSampler.Root - root0 - (StanceSampler.Applied - applied0));
        ItemShiftEnd = StanceSampler.ItemShift;
        ItemMassEnd = StanceSampler.ItemMass;
        RootOffPiecesBare = Level(
            StanceSampler.Root
                - ItemShiftEnd
                - (root0 - itemShift0)
                - (StanceSampler.Applied - applied0)
        );
        FeetMost = Mathf.Max(FeetMost, Level(StanceSampler.Feet - feet0));
        float liftL = StanceSampler.FootRelL(StanceSampler.FootL) - footL0;
        float liftR = StanceSampler.FootRelR(StanceSampler.FootR) - footR0;
        float lift = Mathf.Max(liftL, liftR);
        if (lift > LiftMost)
        {
            LiftMost = lift;
            liftLeft = liftL >= liftR;
            liftHeadingRate = StanceSampler.HeadingRate;
            liftHeld = StanceSampler.BodyHeldNow;
            liftPieces = Pieces;
            liftFrame = Time.frameCount;
        }
        DebtMost = Mathf.Max(DebtMost, Level(StanceSampler.Debt - debt0));
        DebtPeak = Mathf.Max(DebtPeak, Level(StanceSampler.Debt));
        if (float.IsNaN(DebtOverAt) && Level(StanceSampler.Debt) >= debtOver)
            DebtOverAt = now;
        if (!float.IsNaN(rootSpeed))
            RootSpeedMost = Mathf.Max(RootSpeedMost, rootSpeed);
        if (
            StanceSampler.Baseline is { } baseline
            && (float.IsNaN(TorsoMost) || StanceSampler.TorsoHip.z - baseline.z > TorsoMost)
        )
        {
            TorsoMost = StanceSampler.TorsoHip.z - baseline.z;
            torsoFrame = Time.frameCount;
            torsoPhase = Phase();
        }
        if (!haveLast)
            return;
        float jump = StanceSampler.DebtJump(headMove);
        float pending = Avatar.AvatarPatches.BodyFacing.Pending.magnitude;
        bool piece = Time.time - Avatar.AvatarPatches.BodyFacing.LastPieceAt < Time.deltaTime;
        bool turning =
            Mathf.Abs(StanceSampler.RigTurn) > 0.01f
            || Mathf.Abs(StanceSampler.HeadingRate) > 1f
            || pending > 0.001f
            || piece;
        if (turning)
            Record(ref turnJump, jump, pending, piece);
        else
            Record(ref otherJump, jump, pending, piece);
        float view = Level(viewMove);
        float root = Level(rootMove);
        ViewTravel += view;
        RootTravel += root;
        ViewPastMost = Mathf.Max(ViewPastMost, view - root);
        viewDisp += new Vector2(viewMove.x, viewMove.z);
        rootDisp += new Vector2(rootMove.x, rootMove.z);
        float travelled = rootDisp.magnitude;
        if (LeadAxis != Vector2.zero)
        {
            if (travelled >= LeadAxisFrom)
            {
                float lead = Vector2.Dot(viewDisp - rootDisp, LeadAxis);
                LeadMost = float.IsNaN(LeadMost) ? lead : Mathf.Max(LeadMost, lead);
            }
        }
        else if (travelled >= 0.05f)
        {
            float lead = Vector2.Dot(viewDisp - rootDisp, rootDisp / travelled);
            LeadMost = float.IsNaN(LeadMost) ? lead : Mathf.Max(LeadMost, lead);
        }
    }

    /// <summary>One frame's noise-floor values from <see cref="StanceSampler"/>, NaN where that frame judged none.</summary>
    internal void AddFloor(float viewStep, float heightGap, float heightExcess, float eyesOff)
    {
        if (!float.IsNaN(viewStep))
            FloorFrames++;
        ViewStepMost = Most(ViewStepMost, viewStep);
        HeightGapMost = Most(HeightGapMost, heightGap);
        HeightExcessMost = Most(HeightExcessMost, heightExcess);
        EyesOffMost = Most(EyesOffMost, eyesOff);
    }

    static float Most(float most, float v) =>
        float.IsNaN(v) ? most
        : float.IsNaN(most) ? v
        : Mathf.Max(most, v);

    static void Record(ref Jump j, float jump, float pending, bool piece)
    {
        if (jump <= j.Most)
            return;
        j.Most = jump;
        j.Frame = Time.frameCount;
        j.RigTurn = StanceSampler.RigTurn;
        j.HeadingRate = StanceSampler.HeadingRate;
        j.Pending = pending;
        j.Piece = piece;
        j.Walking = RigDriver.StanceWalking;
    }

    /// <summary>I17's attribution, once per window on its close: each kind's worst debt jump past 0.01 m with what the
    /// body and the rig did on that frame.</summary>
    internal void LogJump()
    {
        LogJump("turn", turnJump);
        LogJump("no turn", otherJump);
    }

    static void LogJump(string kind, Jump j)
    {
        if (j.Most <= StanceJudges.I17TurnJump || j.Frame < 0)
            return;
        Plugin.Log.LogInfo(
            FormattableString.Invariant(
                $"[selftest] stance debt jump ({kind}) f{j.Frame}: {j.Most:0.000} m, rig turn {j.RigTurn:0.0}, heading rate {j.HeadingRate:0}, pending {j.Pending:0.000} m, piece this frame {j.Piece}, walking {j.Walking}"
            )
        );
    }

    internal void AddTick(float now, bool dominant, float amplitude)
    {
        if (dominant)
            DominantTicks++;
        else
            OffTicks++;
        TickPeak = Mathf.Max(TickPeak, amplitude);
        var at = TickNow();
        if (float.IsNaN(FirstTickAt))
        {
            FirstTickAt = now;
            FirstTickAmplitude = amplitude;
            firstTick = at;
        }
        lastTick = at;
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

    static float Level(Vector3 v) => new Vector2(v.x, v.z).magnitude;
}
