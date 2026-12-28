using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Render;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using PeakXR.XR;
using PeakXR.XRInput;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace PeakXR.Rig;

/// <summary>
/// Runs <see cref="VRRig"/>: tracked head, hands and aim inside the tracking space, the tracking origin on
/// the character (or on a comfort view while the game owns the camera), recentering, and the game's
/// <c>MainCamera</c> as the stereo eye camera. Order 600: after MainCameraMovement (500) has run its side
/// effects; LocalAvatar builds the pose from the rig in <see cref="ViewPlaced"/> at the end of LateUpdate.
/// Unverified that Unity honours the order for a runtime-loaded type; if not, the camera still ends at the head
/// (the MainCameraMovement postfix and OnBeforeRender).
/// </summary>
[DefaultExecutionOrder(600)]
internal sealed class RigDriver : MonoBehaviour
{
    private const string Tag = "[rig.camera]";

    /// <summary>Below this ragdoll control the vanilla camera mostly follows the tumbling head
    /// (MainCameraMovement.cs:286 blends by 1 - control), so the view counts as taken.</summary>
    internal const float RagdollControlThreshold = 0.5f;

    /// <summary>Same cap as vanilla characterPovMaxDistance (MainCameraMovement.cs:21).</summary>
    private const float MaxBodyLag = 0.1f;

    /// <summary>How tightly the view follows the body it rides on (per second): filters the body's physics jitter
    /// while <see cref="MaxBodyLag"/> caps the trail.</summary>
    internal const float BodySmoothing = 20f;

    /// <summary>Near plane in real metres, so hands and held items close to the face stay visible.</summary>
    internal const float NearClip = 0.03f;

    /// <summary>Eyes in front of (x) the mass centre and above (y) the hip until the first upright sample of the character; a
    /// guess near the scout's measured (0.25-0.32, 0.95-0.99), so the view starts at the avatar's eyes and the first
    /// sample, which can land seconds after the wake-up fade, needs no blink.</summary>
    private static readonly System.Numerics.Vector2 DefaultEyeOffset = new(0.27f, 0.97f);

    /// <summary>Eyes in front of and above the torso (the root while the body is pitched), same rough guess.</summary>
    private static readonly System.Numerics.Vector2 DefaultTorsoEyeOffset = new(0.1f, 0.4f);

    /// <summary>The eyes are sampled only while the look is within about 20 degrees of level: the animated head
    /// pitches with the look (Look Y), which would carry the eye renderers down and forward.</summary>
    private const float LevelLookY = 0.35f;

    /// <summary>The view stops this far (m) in front of a wall the head went into.</summary>
    private const float WallMargin = 0.05f;

    /// <summary>Follow rate (1/s) of the opt-in cutscene glide; slow, never a cut.</summary>
    private const float CutsceneFollowRate = 1.5f;

    private static RigDriver instance;

    /// <summary>comfort.events wants the horizon-locked chase view this frame (an event set to ThirdPerson).</summary>
    internal static bool EventDetach;

    /// <summary>comfort.events opted in to gliding after a moving cutscene camera instead of fading between
    /// still viewpoints.</summary>
    internal static bool FollowCutscene;

    /// <summary>The first-person eye anchor in world space, the point the view rides; null while the view is
    /// elsewhere. player.locomotion's stance walk follows only while it is set.</summary>
    internal static Vector3? BodyAnchor;

    /// <summary>Raised at the end of every <c>LateUpdate</c>, once the view is placed for this frame, so readers (the
    /// self-test's stance sampler) see this frame's view and stance whatever order Unity runs other LateUpdates in.</summary>
    public static event System.Action ViewPlaced;

    /// <summary>What the lean bends for (<see cref="BodyStance.LeanOffset"/>), level world: D0
    /// less the step back the lean leaves out and the rest a walk or a refused chord left, clamped to the lean limit and
    /// faded while the stick or the stance walk moves the body. avatar.local sends the head as the step's unbent eye plus
    /// P and L plus this (<see cref="LeanRise"/> for its height), here and to every modded copy. Zero while the view is
    /// elsewhere.</summary>
    internal static Vector3 LeanOffset;

    /// <summary>The head's neck height over the neck of a level head at the body's unbent eyes (world m,
    /// <see cref="HeadNeck.Rise"/>) less follow lag and the crouch lift: the sent head's height over the step's eye (a
    /// duck bends the lean down, a look-down on the neck does not). Zero while the view is elsewhere.</summary>
    internal static float LeanRise;

    /// <summary>The player's neck's level speed in the room (m/s, real): past <see cref="BodyStance.HeadWalkSpeed"/> the
    /// neck walks away, and the lean limit eases down to <see cref="BodyStance.WalkLeanLimit"/>. A glance swings the eyes
    /// on the neck, not the neck. Zero while the view is elsewhere.</summary>
    internal static float NeckRoomSpeed { get; private set; }

    /// <summary>player.locomotion's stance walk is walking the body under the head, or settling from it: the view
    /// hold treats it as a room walk and the view's height holds (<see cref="RigMath.FollowVerticalRate"/>).</summary>
    internal static bool StanceWalking;

    /// <summary>The level walk (world) that would put the local body where it belongs under the head: D,
    /// <see cref="HeadOffBody"/> less the step back, measured from the head's neck, so every source counts: a head or
    /// snap turn, a step or lean in the room, and the step back while looking down. player.locomotion walks it off. Zero while the
    /// view is elsewhere or the body faces a hold.</summary>
    internal static Vector3 StanceDebt;

    /// <summary>The rig yaw <see cref="StanceDebt"/> was measured at, NaN while none is: player.locomotion turns its
    /// walk's references by the rig's turn between two measurements (<see cref="StanceWalk.Turn"/>).</summary>
    internal static float StanceDebtYaw = float.NaN;

    /// <summary><see cref="AvatarPatches.Pivot.PlaceRefused"/> as this frame's stance read it, so player.locomotion books
    /// a refusal on the frame the debt first shows it.</summary>
    internal static System.Numerics.Vector2 StancePlaceRefused;

    /// <summary>The view hold's gate reason this frame (<see cref="ViewHoldGate.Why"/>; null when it holds, "view" off
    /// first person): the self-test splits I1's view motion by it.</summary>
    internal static string ViewHoldWhy;

    /// <summary>D0: the player's neck less the body's, level, world metres; what a full bend would close.
    /// <see cref="StanceDebt"/> is this less the step back. Zero while the view is elsewhere or the body faces a
    /// hold.</summary>
    internal static Vector3 HeadOffBody;

    /// <summary>How far the head's neck stands off the body's (|D0| in tracking metres, so the world scale does not move
    /// the limits it meets), measured whatever the body does (climbing, carried, before the first eye sample), where
    /// <see cref="HeadOffBody"/> is zero: player.locomotion's far and stall fades read it. Zero while the view is
    /// elsewhere.</summary>
    internal static float HeadOffBodyDebt { get; private set; }

    /// <summary>The view's artificial step this frame (I1, <see cref="RigMath.ArtificialStep"/>): what this frame's
    /// origin moved the tracked head by, world. A turn about the head and an absorbed walk are zero; a placement, the
    /// follow and an outside force show whole. Zero while the rig is not placed. Set in LateUpdate, so
    /// LocomotionDriver's comfort vignette reads last frame's step as the view's artificial speed.</summary>
    internal static Vector3 ArtificialViewStep { get; private set; }

    /// <summary>
    /// The pivot's inputs from the last <see cref="UpdateStance"/>, for
    /// <see cref="Avatar.AvatarPatches.BodyFacing"/>'s next physics step: the root moved by what is queued or not yet
    /// drawn (P + L), the head H and the debt D0 before the rig turn that step will count, all level world (x, z), so
    /// the shift it queues equals the provisional one this frame added and D0 does not move when it lands (I17).
    /// </summary>
    internal struct PivotInputs
    {
        public bool Valid;
        public System.Numerics.Vector2 Root;
        public System.Numerics.Vector2 Head;
        public System.Numerics.Vector2 Debt;

        /// <summary>The eye model's forward term less the neck's level offset (m): the body's neck ahead of its trunk's mass
        /// centre, or of the torso.</summary>
        public float EyeLessNeck;

        /// <summary>The root's level offset from the trunk's mass centre (<see cref="ViewReach"/>) in the hips' frame,
        /// as a long frame's physics steps turn the hips on this one value; zero over the torso.</summary>
        public System.Numerics.Vector2 Reach;

        /// <summary>The walk's band (m, world): the debt up to it turns with the body (Dk).</summary>
        public float Start;
    }

    internal static PivotInputs Pivot;

    /// <summary>P and L: the pivot's queued and provisional shift plus what it applied that the drawn
    /// root has not shown yet, level world. D0 leaves it out, as the body will stand there.</summary>
    internal static Vector3 PivotOwed { get; private set; }

    /// <summary>Of the pivot's applied pieces, what the drawn root has shown (or the ledger dropped), level world,
    /// cumulative: <c>BodyFacing.Applied - PivotDrawn</c> is L.</summary>
    internal static Vector3 PivotDrawn { get; private set; }

    /// <summary>How far the ground <see cref="ViewHeight"/> reads sits off the feet (level world, <see cref="PivotDrift"/>):
    /// the self-test's height judges read the held offset this intends.</summary>
    internal static Vector3 GroundDrift { get; private set; }

    /// <summary>The body's neck less the player's (world, level): where the body the player sees stands against the
    /// head's neck. The hips' neck, the held twist taken out (<see cref="BodyPivot.HeldTwist"/>). Only log lines
    /// and the self-tests read it: the body slots hang from the tracked neck (#441). Zero while the view is
    /// elsewhere.</summary>
    internal static Vector3 BodyFromView;

    /// <summary>The drawn chest's neck less the player's (world, level): <see cref="BodyFromView"/> plus what the lean
    /// left of the twist's swing (<see cref="Avatar.AvatarPoseDriver.TwistSwingLeft"/>), read by the pack release
    /// log and the self-tests. The same point while the lean takes the swing; off it with the lean closed or under the
    /// tilt cap. Zero while the view is elsewhere.</summary>
    internal static Vector3 ChestFromView;

    /// <summary>A first sample of the local avatar's eyes landed: the pivot has a model to turn about.</summary>
    internal static bool EyesSampled => instance != null && instance.massEyes.Have;

    /// <summary>The local avatar's eyes are measured (avatar.local holds the lean until then, and again while a model
    /// learned with the hands out is learned anew, <see cref="EyeCalibration.Relearn"/>).</summary>
    internal static bool EyeCalibrated => instance != null && instance.massEyes.Converged;

    /// <summary><see cref="EyeCalibrated"/> on a model without the arms' pull: not one learned with the hands out, which
    /// the next still stand with them in learns anew (self-test).</summary>
    internal static bool EyesLearnedHandsIn => EyeCalibrated && !instance.massEyes.HandsOut;

    /// <summary>The eyes now (forward, up of the mass centre with the arms where they are, m), for self-test notes.</summary>
    internal static System.Numerics.Vector2 EyeModel =>
        instance != null && Character.localCharacter is { } c && c != null
            ? new(instance.MassEyesAhead(c), instance.massEyes.Offset.Y)
            : default;

    /// <summary>The view's height is held (<see cref="ViewHeight.Holding"/>); for the self-test.</summary>
    internal static bool ViewHeightHeld => instance != null && instance.viewHeight.Holding;

    /// <summary>The learned eyes' forward part over the trunk's mass centre (m), which no arm moves; for the
    /// self-test.</summary>
    internal static float EyeLearned => instance != null ? instance.massEyes.Offset.X : float.NaN;

    /// <summary>The walk fade the stance last used (<see cref="BodyStance.WalkFade"/>), 1 with no rig; for the
    /// self-test's walk-turn trace (#265).</summary>
    internal static float WalkFadeNow => instance != null ? instance.walkFade : 1f;

    /// <summary>The view rides the local body (first person). False while it is detached (third person, spectate,
    /// rocket, cutscene) or held by the title stage: the tracked hands are then near the view, not the body.</summary>
    internal static bool ViewOnBody = true;

    /// <summary>A takeover view is off the own head (the chase view, or another player's eyes while spectating),
    /// not the title stage, a rocket's own-eyes view or a cutscene shot: avatar.local shows the whole body, head
    /// included, meanwhile.</summary>
    internal static bool ViewDetached;

    /// <summary>World offset the idle-sway hold (<see cref="ViewHold"/>) keeps the view off the body's eye anchor this
    /// frame, up to its deadband; zero when not holding. Read by the self-test, which judges eye placement without it.</summary>
    internal static Vector3 ViewHeld;

    /// <summary><see cref="ViewHold.Band"/> this frame: how far the body may be off the held view before it is carried,
    /// widened by the arms' and held item's reach (#290). Traced; read by the self-test.</summary>
    internal static float ViewHoldBand = ViewHold.Deadband;

    /// <summary>The eye guard (finding: warps into rock) wants black; read by the self-test.</summary>
    internal static bool EyeGuardBlack => instance != null && instance.eyeGuard.Black;

    /// <summary>The eye guard is watching a fresh view (a spawn, warp, jump or takeover): the body and the view are
    /// still settling, so avatar.local does not learn the player's reach meanwhile.</summary>
    internal static bool ViewSettling => instance != null && instance.eyeGuard.Watching;

    /// <summary>Whether a point is inside level geometry: within <see cref="EyeRadius"/> of a surface, or inside a
    /// closed mesh (the first face above it is a back face, and the same collider shows a back face below it too).
    /// Also read by the self-test.</summary>
    internal static bool EyeInside(Vector3 eye) => EyeInside(eye, out _);

    /// <inheritdoc cref="EyeInside(Vector3)"/>
    /// <param name="eye">The point to test.</param>
    /// <param name="by">The collider the eye is in or against (for the log); null when clear.</param>
    internal static bool EyeInside(Vector3 eye, out Collider by)
    {
        by = null;
        if (
            Physics.OverlapSphereNonAlloc(
                eye,
                EyeRadius,
                nearHits,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            ) > 0
        )
        {
            by = nearHits[0];
            return true;
        }
        // A point inside a non-convex mesh collider overlaps nothing, and a default ray from it passes the faces
        // turned away from it; with back faces on, the first face above is a back face (normal up). A one-sided
        // surface overhead (thin platform, ledge, upper floor) looks the same from below, so the same collider must
        // also close the point in from underneath: a back face (normal down) on a ray straight down.
        var backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            if (
                !Physics.Raycast(
                    eye,
                    Vector3.up,
                    out var above,
                    InsideProbeLength,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
                || above.normal.y <= 0f
            )
                return false;
            int count = Physics.RaycastNonAlloc(
                eye,
                Vector3.down,
                insideHits,
                InsideProbeLength,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            );
            for (int i = 0; i < count; i++)
                if (insideHits[i].collider == above.collider && insideHits[i].normal.y < 0f)
                {
                    by = above.collider;
                    return true;
                }
            return false;
        }
        finally
        {
            Physics.queriesHitBackfaces = backfaces;
        }
    }

    private static readonly RaycastHit[] insideHits = new RaycastHit[16];
    private static readonly Collider[] nearHits = new Collider[1];

    /// <summary>An eye closer than this (m) to rock sees the inside of it (near clip 0.03 m).</summary>
    private const float EyeRadius = 0.05f;

    /// <summary>How far up (m) the inside probe looks for the back face of the rock around the eye.</summary>
    private const float InsideProbeLength = 30f;

    /// <summary>A view goal that moves this far (m) in one frame jumped (warp, revive, segment jump).</summary>
    private const float JumpDistance = 1.5f;

    /// <summary>The chase view stays this far (m) in front of rock between it and the watched body.</summary>
    private const float ChaseMargin = 0.3f;

    /// <summary>A chase view pulled closer than this (m) to the watched body rises above it instead.</summary>
    private const float ChaseMinDistance = 1f;

    private readonly EyeGuard eyeGuard = new();
    private readonly ChaseBlock chaseBlock = new();

    /// <summary>This frame's view goal before the chase pull-in: a jump of it is a warp, a pull-in is not.</summary>
    private Vector3 rawGoal;
    private Vector3 lastRawGoal;
    private Vector3 lastGoal;
    private bool haveLastGoal;

    /// <summary>The goal's vertical speed (m/s) averaged over about <see cref="GoalRiseSeconds"/>, so the vertical
    /// follow keeps up with a slope while a stride bob (about 2 Hz) averages out (I1 rate clause, vr.396).</summary>
    private float goalRise;
    private const float GoalRiseSeconds = 1f;

    /// <summary>The goal's vertical speed averaged over <see cref="PivotRiseSeconds"/>, which the follow reads on pivot
    /// steps and near the lag clamp (<see cref="RigMath.PivotGoalRise"/>).</summary>
    private float goalRiseFast;
    private const float PivotRiseSeconds = 0.1f;
    private bool wasLoading;

    private readonly TrackedDevices devices = new();
    private readonly CameraTakeover takeover = new();
    private readonly LongPress recenterPress = new();
    private readonly HoldCue holdCue = new();
    private readonly WallCue wallCue = new();
    private bool recenterLeft = true;

    /// <summary>The recenter hold ring, for the self-test (vr.185); null without a rig driver.</summary>
    internal static HoldCue RecenterCue => instance != null ? instance.holdCue : null;

    /// <summary>Both triggers as sampled, before the start height prompt takes them: [0] left, [1] right.</summary>
    internal static readonly float[] RawTrigger = new float[2];

    /// <summary>The last frame whose sample the prompt takes the triggers from. LateUpdate renews it one frame ahead,
    /// so a driver that stops (disabled, a throw, a rollback) gives them back by itself.</summary>
    private static int takeTriggersUntilFrame = -1;

    /// <summary>The triggers are taken from the game this frame (self-test vr.456).</summary>
    internal static bool TriggersTaken => Time.frameCount <= takeTriggersUntilFrame;

    /// <summary>Unattended two-client runs only (set in SelfTestRunner.MpScript): no start calibration, nobody is
    /// there to pull the trigger. Not a setting: nothing saves or shows it.</summary>
    internal static bool NoStartHeight;

    /// <summary>The start height calibration (Camera.CalibrateHeightOnStart); null without a rig driver.</summary>
    internal static StartHeight StartCalibration => instance != null ? instance.startHeight : null;

    /// <summary>Times the start height prompt went up (self-test).</summary>
    internal static int StartHeightPrompts;

    /// <summary>The last start height outcome or waiting notice shown (self-test).</summary>
    internal static string StartHeightSaid;

    /// <summary>Why the start height prompt is not up, or null (a literal, nothing allocated): the gate's first
    /// failing term, else the blink it waits for. The self-test prints it.</summary>
    internal static string StartHeightGate { get; private set; } = "not armed";

    /// <summary>The start height gate read the game's ground flag as off the ground on its last frame (self-test).</summary>
    internal static bool StartHeightOffGround => instance != null && instance.startHeightAirWas;

    /// <summary><c>XRInputSampler.AfterSample</c>, first of the trigger readers' hooks (rig.camera installs at -900):
    /// while the start height prompt is up the game sees both triggers at rest.</summary>
    internal static void TakeTriggers()
    {
        RawTrigger[0] = VRInput.Left.Trigger;
        RawTrigger[1] = VRInput.Right.Trigger;
        if (Time.frameCount > takeTriggersUntilFrame)
            return;
        VRInput.Left.Trigger = 0f;
        VRInput.Right.Trigger = 0f;
    }

    private readonly StartHeight startHeight = new();

    /// <summary>The measured head height waiting for its blink; NaN when none.</summary>
    private float startHeightY = float.NaN;
    private string startHeightNotice;
    private float startHeightNoticeUntil;
    private StartHeightPhase startHeightWas;
    private string startHeightText;
    private int startHeightTextKey = -1;

    /// <summary>The ring's anchor (HoldCue's "hand") under the prompt's label.</summary>
    private Transform startHeightSpot;

    /// <summary>Where the prompt's label stands, in the origin's local space.</summary>
    private Vector3 startHeightAnchor;

    /// <summary>Seconds off the ground by this driver's own count, and whether the last frame read the flag false.</summary>
    private float startHeightAir;
    private bool startHeightAirWas;

    /// <summary>Room metres from the eyes to the prompt's label, at eye level.</summary>
    private const float SpotAhead = 0.8f;

    /// <summary>World metres the ring sits over its anchor (HoldCue's own offset, HoldCue.cs:19).</summary>
    private const float SpotRing = 0.08f;

    /// <summary>World metres from the anchor up to the label: the mark at <see cref="SpotRing"/> plus ui.affordance's
    /// 0.1 (AffordanceRuntime's label over a spot).</summary>
    private const float SpotLabel = 0.18f;

    /// <summary>Degrees off the look past which the prompt hides and gives the triggers back.</summary>
    private const float SpotCone = 35f;

    /// <summary>The rebind prompt's second line (GameInputIsolation's): smaller and paler.</summary>
    private const string StartHeightSmall = "\n<size=72%><color=#d8f4ee>";

    private const string StartHeightWaitText =
        "Height check: stand still" + StartHeightSmall + "on the ground, look ahead</color></size>";
    private readonly SpectateFloor spectateFloor = new();
    private readonly DesktopMirror mirror = new();

    // Cameras kept out of the headset while the fallback renders, with the eye mask each had.
    private readonly List<(Camera Cam, StereoTargetEyeMask Eye)> silencedCameras = new();
    private readonly List<AudioListener> mutedListeners = new();
    private readonly object wallFadeOwner = new FadeOwner("rig.camera wall or eye guard");
    private Camera[] cameraBuffer = new Camera[16];

    private VRRig rig;
    private bool headTracked;

    // The late HMD read's change to the frame-start sample, for the perf line (#307).
    private bool lateHeadRead;
    private Vector3 lateHeadMove;
    private Quaternion lateHeadTurn = Quaternion.identity;

    private MainCamera boundMain;
    private Camera boundCam;
    private MainCameraMovement boundMovement;
    private AudioListener mainListener;
    private float savedNear;

    private Camera fallbackCam;
    private AudioListener fallbackListener;
    private bool fallbackActive;
    private float nextListenerScan;
    private float nextListenerFind;
    private AudioListener[] sceneListeners = System.Array.Empty<AudioListener>();

    private Character boundCharacter;

    /// <summary>The eyes over the trunk's mass centre (upright; <see cref="ViewReach"/> takes the arms out of the root) and
    /// over the torso (pitched bodies), learned together.</summary>
    private readonly EyeCalibration massEyes = new(DefaultEyeOffset);
    private readonly EyeCalibration torsoEyes = new(DefaultTorsoEyeOffset);

    /// <summary>A first eye sample that would visibly move the view (<see cref="EyeCalibration.FirstSampleNeedsBlink"/>),
    /// waiting for black: a fade already on its way, else its own blink (<see cref="LandPendingEyes"/>). Applied when
    /// the view is black or the takeover switches at black.</summary>
    private bool pendingEyes;
    private float pendingEyesSince;
    private System.Numerics.Vector2 pendingMassEyes,
        pendingTorsoEyes;
    private bool pendingHandsIn;
    private string pendingEyesLog;

    /// <summary>The view's root: the mass centre upright on foot, where the lean runs, and in a tumble, whose torso
    /// circles it; the torso on a pitched body under control (climbing, hanging, gliding), where a root at the hip puts
    /// the eyes 0.8 (1 - cos pitch) off, twice the torso's error. It switches in one frame with the jump latched
    /// (<see cref="UpdateRootLatch"/>), so no glide at a climb start or top-out.</summary>
    private RootLatch rootLatch = new();

    /// <summary>The eye model the view uses now, e: over the torso or the mass centre, as <see cref="rootLatch"/> says.</summary>
    private EyeCalibration RootEyes => rootLatch.OnTorso ? torsoEyes : massEyes;
    private Vector3 anchor;
    private readonly ViewMotionLimit chaseLimit = new();
    private Vector3 lastOriginWritten;
    private bool haveOriginWritten;

    /// <summary>
    /// One LateUpdate's view motion, recorded where it is made so a reader pairs each move with its own frame time
    /// (a coroutine samples the previous LateUpdate's write with the next frame's dt, which turns frame-time jitter
    /// into fake jolts). <c>Anchor</c> is the follow (limited while chasing); <c>Origin</c> the rig origin's move
    /// this frame, including every other writer (room anchor, turn, the spectate push).
    /// </summary>
    internal struct ViewStepTrace
    {
        public int Frame;
        public float Dt;
        public Vector3 Anchor;
        public Vector3 Origin;
        public Vector3 ChaseVelocity;
        public bool Chasing;
        public bool Snap;

        /// <summary>The level world move the own-travel absorb took into the room anchor this frame (the origin moves
        /// back by it; zero when none).</summary>
        public Vector3 Absorbed;

        /// <summary><c>viewGoal - before</c>: the lag the follow started from (after this frame's rigid shifts).</summary>
        public Vector3 LagIn;

        /// <summary><c>viewGoal - anchor</c>: the lag after the follow.</summary>
        public Vector3 LagOut;

        /// <summary>This frame's first-person goal.</summary>
        public Vector3 Goal;

        /// <summary><see cref="ViewHeld"/>: the view hold's and height's offset from the goal.</summary>
        public Vector3 Held;

        /// <summary>The follow's vertical rate this frame (1/s, <see cref="RigMath.ViewVerticalRate"/>).</summary>
        public float VerticalRate;
    }

    /// <summary>The last LateUpdate's <see cref="ViewStepTrace"/> (self-test).</summary>
    internal static ViewStepTrace LastViewStep;

    /// <summary>Self-test: the <c>Time.frameCount</c> of the last root-latch switch the view hid, -1 before any.</summary>
    internal static int RootSwitchFrame { get; private set; } = -1;

    /// <summary>Self-test: that switch frame's goal on the old root.</summary>
    internal static Vector3 RootSwitchFrom { get; private set; }
    private bool snap = true;

    /// <summary>Eased push that keeps a spectate view out of the watched body (<see cref="RigMath.ClearOfBody"/>).</summary>
    private Vector3 clearShift,
        clearVelocity;
    private const float ClearSmoothSeconds = 0.12f;

    /// <summary>Self-test (vr.16): log the turn per frame while set.</summary>
    internal static float TraceTurnsUntil;

    /// <summary>Self-test (the snaps in the two-client steps): the lean trace runs on every frame and physics step until
    /// this time, so a run shows the body and the debt at each of them around a snap.</summary>
    internal static float TraceEveryStepUntil;

    /// <summary>Self-test (vr.45, vr.15): while set, rig.camera, avatar.local and player.locomotion log the lean
    /// chain every <see cref="LeanTraceEvery"/> s (unscaled), so a run shows which stage did not happen.</summary>
    internal static float TraceLeanUntil;

    internal const float LeanTraceEvery = 0.25f;

    /// <summary>True on the ticks a lean trace line is due for <paramref name="next"/>; advances it.</summary>
    internal static bool LeanTraceDue(ref float next)
    {
        float now = Time.unscaledTime;
        if (now < TraceEveryStepUntil)
            return true;
        // Debug mode (Debug.Mode) keeps the lean trace running.
        if ((now >= TraceLeanUntil && !Diagnostics.DebugLog.Verbose) || now < next)
            return false;
        next = now + LeanTraceEvery;
        return true;
    }

    private float nextLeanTrace;

    private ViewKind shownKind;
    private Character shownTarget;
    private Transform staticSource;
    private Vector3 staticPoint;
    private Vector3 staticSourceLast;
    private float staticSince;
    private bool haveSavedYaw;
    private float savedYaw;

    private bool needInitialRecenter = true;
    private bool pendingRecenter;
    private bool pendingHeight;
    private bool lastSeated;
    private bool headBlocked;
    private Vector3 blockedEye;

    internal static void OnVRStarted()
    {
        if (instance == null)
            instance = Create();
        instance.enabled = true;
        StereoWidth.Install();
    }

    internal static void OnVRStopped()
    {
        if (instance != null)
            instance.enabled = false;
    }

    private static RigDriver Create()
    {
        var root = new GameObject("PeakXR.VRRig");
        DontDestroyOnLoad(root);
        var newRig = root.AddComponent<VRRig>();
        newRig.Origin = root.transform;
        newRig.Head = Child("Head", root.transform);
        newRig.LeftHand = Child("LeftHand", root.transform);
        newRig.RightHand = Child("RightHand", root.transform);
        newRig.LeftAim = Child("LeftAim", root.transform);
        newRig.RightAim = Child("RightAim", root.transform);
        VRRig.Instance = newRig;
        Plugin.Log.LogInfo($"{Tag} VRRig created");
        return root.AddComponent<RigDriver>();
    }

    private static Transform Child(string name, Transform parent)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        return t;
    }

    private void Awake()
    {
        rig = GetComponent<VRRig>();
        // Dies with the rig root and follows the origin when it is placed later in the frame.
        startHeightSpot = new GameObject("PeakXR.StartHeightSpot").transform;
        startHeightSpot.SetParent(rig.Origin, false);

        // Renders to the headset only while the game's camera is disabled (end cutscenes deactivate the
        // MainCamera object, PeakHandler.cs:77): the view never rides a cutscene camera.
        var go = new GameObject("PeakXR.FallbackCamera");
        go.transform.SetParent(rig.Head, false);
        fallbackCam = go.AddComponent<Camera>();
        fallbackCam.enabled = false;
        fallbackCam.stereoTargetEye = StereoTargetEyeMask.Both;
        DisableAutoTracking(fallbackCam, true);
        fallbackListener = go.AddComponent<AudioListener>();
        fallbackListener.enabled = false;
    }

    private void OnEnable()
    {
        LatePose.SetRig(OnBeforeRender);
        mirror.Enable();
        needInitialRecenter = true;
        snap = true;
        startHeightAir = 0f;
        startHeightAirWas = false;
        // Every VR start asks for the height again (#456): one frame's height stood for the whole session.
        if (CameraFeature.CalibrateHeightOnStartValue && !NoStartHeight)
            startHeight.Arm();
    }

    private void OnDisable()
    {
        LatePose.SetRig(null);
        mirror.Disable();
        holdCue.Show(null, null, 0f, 0f);
        wallCue.Show(null, null, false, Vector3.zero);
        spectateFloor.Hide();
        SetFallback(false);
        UnbindMainCamera();
        takeover.Reset(false);
        // The reset drops any blink a pending first eye sample waits for: take a fresh one when VR is back.
        pendingEyes = false;
        shownKind = ViewKind.FirstPerson;
        VRFade.Clear(this);
        VRFade.Clear(wallFadeOwner);
        headBlocked = false;
        eyeGuard.Reset();
        chaseBlock.Reset();
        haveLastGoal = false;
        ViewDetached = false;
        BodyAnchor = null;
        haveAbsorbAnchor = false;
        shareDebt = Vector3.zero;
        cutRequested = warpRequested = false;
        startHeight.Cancel();
        takeTriggersUntilFrame = -1;
        startHeightNotice = null;
        StartHeightGate = "not armed";
        startHeightAir = 0f;
        startHeightAirWas = false;
        // A measure that never reached its blink must not blink at the next start.
        if (!float.IsNaN(startHeightY))
        {
            pendingHeight = false;
            startHeightY = float.NaN;
        }
    }

    private void OnDestroy()
    {
        holdCue.Destroy();
        wallCue.Destroy();
        spectateFloor.Destroy();
        if (instance == this)
            instance = null;
        if (VRRig.Instance == rig)
            VRRig.Instance = null;
    }

    private void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        BindMainCamera();
        UpdateHead();
        UpdateHands();

        var c = Character.localCharacter;
        if (c != boundCharacter)
        {
            // New scene or respawned character: calibrate again once the head is tracked.
            boundCharacter = c;
            massEyes.Reset();
            torsoEyes.Reset();
            pendingEyes = false;
            EyeSamples = 0;
            EyeSampleAt = float.NegativeInfinity;
            standingEye.Reset();
            shareDebt = Vector3.zero;
            needInitialRecenter = c != null;
            snap = true;
            // A spawn or respawn can put the body (and the eyes) in rock.
            if (c != null)
                eyeGuard.Arm();
        }
        UpdateEyeOffset(c, dt);
        LandPendingEyes(dt);
        MeasureStandingEye(c, standUpright, standEyePoint);
        HandleRecenterInput(c, dt);

        BodyAnchor = null;
        LeanOffset = Vector3.zero;
        LeanRise = 0f;
        NeckRoomSpeed = 0f;
        StanceDebt = HeadOffBody = Vector3.zero;
        StanceDebtYaw = float.NaN;
        StancePlaceRefused = AvatarPatches.Pivot.PlaceRefused;
        HeadOffBodyDebt = 0f;
        ArtificialViewStep = Vector3.zero;
        BodyFromView = ChestFromView = Vector3.zero;
        Pivot = default;
        PivotOwed = Vector3.zero;
        if (rig.OriginOverride)
        {
            // The title stage and its menus stand at the game's own size; the scale returns behind the load.
            ApplyScale(1f);
            rig.Scale = 1f;
            haveScale = false;
            ResetTakeover();
            // The stage places the origin itself (TitleStage re-latches on Recentered).
            if (pendingRecenter)
            {
                pendingRecenter = false;
                RaiseRecentered();
            }
        }
        else
            PlaceOrigin(c, dt);
        ViewOnBody = !rig.OriginOverride && shownKind == ViewKind.FirstPerson;
        // Off the own head only: the chase view, or another player's eyes. A rocket's FollowFirstPerson rides the
        // own eyes (target is the local player), and Static cutscene shots keep vanilla's hidden body.
        ViewDetached =
            !rig.OriginOverride
            && (
                shownKind == ViewKind.ThirdPerson
                || shownKind == ViewKind.FollowFirstPerson
                    && shownTarget != null
                    && shownTarget != c
            );

        CheckHeadInWall(c, dt);
        DriveCamera();
        mirror.FlatView(
            VRSession.Active
            && XRBootstrapDriver.HeadsetHidden
            && CameraFeature.Mirror.Value != MirrorEye.Off
                ? rig.HeadCamera
                : null
        );
        TraceTurn(c);
        TraceLeanView(c);
        ViewPlaced?.Invoke();
    }

    /// <summary>Lean trace, view side: where the view root sits against the hip and torso (forward, right in the
    /// look frame), the root latch and its k, the lean offset with its rest and walk fade, the calibrated eyes, and the rig
    /// origin.</summary>
    private void TraceLeanView(Character c)
    {
        if (c == null || c.refs.hip == null || !LeanTraceDue(ref nextLeanTrace))
            return;
        var f = Quaternion.Euler(0f, BodyHeading(c, 0f), 0f) * Vector3.forward;
        var r = new Vector3(f.z, 0f, -f.x);
        var root = ViewRoot(c);
        var hip = c.refs.hip.Rig.position;
        var torso = c.Center;
        var origin = rig.Origin.position;
        var eyes = RootEyes.Offset;
        // What the arms pull the root by, and what of that the view leaves out (#318, #368).
        var reach = ViewReach(c);
        var feet = FeetMid(c) - root;
        var seen = RenderersFromModel(c);
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"{Tag} lean-view t{Time.unscaledTime:0.00} root ({root.x:0.000},{root.z:0.000}) root-hip f{Vector3.Dot(root - hip, f):0.000} r{Vector3.Dot(root - hip, r):0.000} torso-hip f{Vector3.Dot(torso - hip, f):0.000} r{Vector3.Dot(torso - hip, r):0.000} root {(rootLatch.OnTorso ? "torso" : "mass")} k {rootLatch.K:0.000} lean-offset f{Vector3.Dot(LeanOffset, f):0.000} r{Vector3.Dot(LeanOffset, r):0.000} rise {LeanRise:0.000} eyes f{eyes.X:0.000} u{eyes.Y:0.000} converged {massEyes.Converged} origin ({origin.x:0.000},{origin.z:0.000}) origin-y {origin.y:0.000} hip-y {hip.y:0.000} debt f{Vector3.Dot(StanceDebt, f):0.000} r{Vector3.Dot(StanceDebt, r):0.000} walking {StanceWalking} body-view f{Vector3.Dot(BodyFromView, f):0.000} r{Vector3.Dot(BodyFromView, r):0.000} view-hold {viewHoldWhy ?? "on"} {viewHold.Offset:0.000} band {viewHold.Band:0.000} renderers-model f{Vector3.Dot(seen, f):0.000} r{Vector3.Dot(seen, r):0.000} rest f{Vector3.Dot(rest.Now.U(), f):0.000} r{Vector3.Dot(rest.Now.U(), r):0.000} view-height {(viewHeight.Holding ? "held" : "free")} {viewHeight.Offset:0.000} ground-y {groundY:0.000} pivot-drift {pivotDrift.Offset.Length():0.000} lean-limit {leanLimit:0.000} feet f{Vector3.Dot(feet, f):0.000} r{Vector3.Dot(feet, r):0.000} reach f{Vector3.Dot(reach, f):0.000} r{Vector3.Dot(reach, r):0.000} arms-off f{Vector3.Dot(ArmsOff, f):0.000} r{Vector3.Dot(ArmsOff, r):0.000} arms-gap f{arms.Gap.X * f.x + arms.Gap.Y * f.z:0.000} r{arms.Gap.X * r.x + arms.Gap.Y * r.z:0.000} walk-fade {walkFade:0.00} neck-speed {NeckRoomSpeed:0.00} frame {Time.frameCount}"
            )
        );
    }

    /// <summary>Latest HMD pose right before rendering: the lowest-latency head tracking Unity offers.</summary>
    private void OnBeforeRender()
    {
        if (!VRSession.Active)
            return;
        UpdateHead();
        if (!fallbackActive && boundCam != null)
            boundCam.transform.SetPositionAndRotation(EyePosition(), rig.Head.rotation);
        PerfProbe.NoteBeforeRender(lateHeadRead, lateHeadMove, lateHeadTurn);
    }

    private Vector3 EyePosition() => headBlocked ? blockedEye : rig.Head.position;

    private bool haveScale;

    /// <summary>The scout's standing eye height over the ground (game units) for <c>Camera.WorldScaleMode</c> Auto:
    /// measured over a steady stand on flat ground (<see cref="MeasureStandingEye"/>), kept across scenes (every
    /// scout is built the same), the scout's usual stand (<see cref="StandingEye.DefaultScoutEye"/>) until a measure
    /// differs from it by more than <see cref="StandingEye.Deadband"/>.</summary>
    private static float avatarStandingEye = StandingEye.DefaultScoutEye;

    /// <summary>The scale's two eye heights, the player's (m) and the scout's (game units), for the self-test (vr.341c).</summary>
    internal static (float Real, float Avatar) ScaleEyes =>
        (instance != null ? instance.AutoRealEye() : float.NaN, avatarStandingEye);

    /// <summary>World units per real metre the settings ask for now. Auto: the calibrated standing eye height (a
    /// standing adult's in seated mode or without a floor-level tracking space, where none is known) over the
    /// scout's, so head-to-floor is the same in the room and in the game. Its inputs only change on a calibration,
    /// a seated switch, a standing-eye measure past its deadband or a setting, and each change lands behind a blink.</summary>
    private float WantScale()
    {
        if (CameraFeature.WorldScaleModeValue == WorldScaleMode.Manual)
            return WorldScale.RigScale(CameraFeature.WorldScaleValue);
        return WorldScale.RigScale(WorldScale.Auto(AutoRealEye(), avatarStandingEye));
    }

    private float AutoRealEye() =>
        rig.SeatedMode || !XRRuntimeInfo.FloorTracking
            ? HeightCalibration.DefaultStandingEyeHeight
            : heightSession.StandingEye;

    private void LogScale()
    {
        if (CameraFeature.WorldScaleModeValue == WorldScaleMode.Manual)
            Plugin.Log.LogInfo(
                $"{Tag} World scale {CameraFeature.WorldScaleValue:0.00} (manual): rig x{rig.Scale:0.00}"
            );
        else
            Plugin.Log.LogInfo(
                $"{Tag} World scale auto {1f / rig.Scale:0.00}: real eyes {AutoRealEye():0.00} m{(rig.SeatedMode ? " (seated: a standing adult's)" : "")} over the scout's standing {avatarStandingEye:0.000} ({(haveStandingEye ? "measured" : "default until measured")}); rig x{rig.Scale:0.000}{(haveStandingEye ? ", the game floor on the real floor" : "")}"
            );
    }

    /// <summary>The tracking space's world size (<see cref="VRRig.Scale"/>): head motion, hand reach and, through
    /// <see cref="StereoWidth"/>, the eye separation all scale together.</summary>
    private void ApplyScale(float scale)
    {
        var s = Vector3.one * scale;
        if (rig.Origin.localScale == s)
            return;
        rig.Origin.localScale = s;
        // Cameras stay unscaled (the fallback rides the head): StereoWidth widens the eyes, once.
        if (fallbackCam != null)
            fallbackCam.transform.localScale = Vector3.one / scale;
    }

    private void UpdateHead()
    {
        headTracked = VRInput.HeadTracked;
        lateHeadRead = false;
        if (!headTracked)
            return;
        // VRInput is the head (a self-test may script it: vr.45 leans, vr.40 crouches); the late read adds only the
        // HMD's motion since the sampler, so unscripted this is the late pose itself.
        var p = VRInput.HeadPosition;
        var r = VRInput.HeadRotation;
        if (devices.TryGetHead(out var late, out var lateRotation))
        {
            var move = late - XRInputSampler.SampledHeadPosition;
            var turn = Quaternion.Inverse(XRInputSampler.SampledHeadRotation) * lateRotation;
            p += move;
            r *= turn;
            lateHeadRead = true;
            lateHeadMove = move;
            lateHeadTurn = turn;
        }
        rig.Head.SetLocalPositionAndRotation(p, r);
    }

    private void UpdateHands()
    {
        UpdateHand(true, rig.LeftHand, rig.LeftAim);
        UpdateHand(false, rig.RightHand, rig.RightAim);
    }

    private void UpdateHand(bool left, Transform grip, Transform aim)
    {
        ref var h = ref VRInput.Hand(left);
        // The one place tracked hands become the rig's: grabs, gestures, the avatar arm and the net pose all read
        // these transforms, so the seated reach gain lands everywhere once. The aim moves with the grip.
        if (!h.Tracked)
            return;
        var drop = new Vector3(0f, SeatedReachY(h.Position.y) - h.Position.y, 0f);
        grip.SetLocalPositionAndRotation(h.Position + drop, h.Rotation);
        aim.SetLocalPositionAndRotation(h.AimPosition + drop, h.AimRotation);
    }

    /// <summary>The world pose <see cref="UpdateHand"/> would give the <paramref name="left"/> grip from the newest
    /// <see cref="VRInput"/> sample, through the origin as it stands now, without moving any transform: the avatar
    /// refreshes its pose's hands from it after each sample (EarlyUpdate), so the physics ticks before this frame's
    /// LateUpdate read the newest controller sample while every reader of the rig hands keeps the frame's (#308).
    /// False with no enabled rig or an untracked hand.</summary>
    internal static bool TrackedHand(bool left, out Vector3 position, out Quaternion rotation)
    {
        position = default;
        rotation = Quaternion.identity;
        ref var h = ref VRInput.Hand(left);
        if (instance == null || !instance.enabled || instance.rig == null || !h.Tracked)
            return false;
        var p = h.Position;
        p.y = instance.SeatedReachY(p.y);
        var origin = instance.rig.Origin;
        position = origin.TransformPoint(p);
        rotation = origin.rotation * h.Rotation;
        return true;
    }

    /// <summary>Tracking-space hand Y after the seated reach gain (identity standing, at gain 1 or outside VR).</summary>
    private float SeatedReachY(float y)
    {
        if (!VRSession.Active || !rig.SeatedMode)
            return y;
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        // shortcut: the virtual floor assumes the avatar's eyes 1.65 m over its feet, as the height calibration does;
        // read the feet if a character's proportions ever differ.
        return SeatedReach.Y(
            y,
            eye,
            eye - HeightCalibration.DefaultStandingEyeHeight,
            rig.SeatedReachGain,
            true
        );
    }

    /// <summary>
    /// Learns where the character's eyes are relative to the torso (forward and up in its facing frame) while the
    /// body stands still, upright and looking level, as a slow average so idle sway does not reach the view. The eyes are the
    /// face's eye renderers (CustomizationRefs.EyeRenderers, CharacterCustomization.cs:282). Not the vanilla camera
    /// point <c>head.TransformPoint(up * 1 + forward * -0.5)</c> (Character.cs:1398): that sits on top of the head,
    /// about 0.2 m above the eyes, and straight over the torso, so looking down showed the top of your own body.
    /// </summary>
    private void UpdateEyeOffset(Character c, float dt)
    {
        if (c == null)
            return;
        var d = c.data;
        standUpright = false;
        EyeGate = EyeStandGate(c, d);
        if (EyeGate != null)
            return;
        // Only unbent eyes, with the hands in once the model converged (EyeCalibration.MaySample): a bend puts them
        // on the headset, which would carry the head's offset into the anchor, and a reaching arm pulls the body after
        // it. The reach is the player's own, in real metres, measured from the head the hands hang from.
        var driver = AvatarPoseDriver.Of(c);
        var mass = (ViewRoot(c) - ViewReach(c)).N();
        var head = rig.Head.position.N();
        var left = rig.LeftHand.position.N();
        var right = rig.RightHand.position.N();
        bool handsIn = EyeCalibration.HandsIn(
            head,
            VRInput.Left.Tracked,
            left,
            VRInput.Right.Tracked,
            right,
            rig.Scale
        );
        float bend = driver != null ? driver.LeanDegrees : 0f;
        float facing = BodyHeading(c, 0f);
        standUpright =
            StandingEye.MayMeasure(bend, handsIn)
            && TryEyePoint(c, out standEyePoint)
            && EyeInRange(RigMath.EyeOffset(standEyePoint.N(), mass, facing));
        massEyes.Relearn(bend, handsIn);
        bool leaning = !massEyes.MaySample(bend, handsIn);
        EyeBend = bend;
        EyeStillAt = Time.unscaledTime;
        EyeReach = Mathf.Max(
            VRInput.Left.Tracked ? EyeCalibration.LevelReach(head, left, rig.Scale) : 0f,
            VRInput.Right.Tracked ? EyeCalibration.LevelReach(head, right, rig.Scale) : 0f
        );
        if (leaning)
        {
            EyeGate = EyeStillGate = handsIn || !massEyes.Converged ? "spine bent" : "hands out";
            return;
        }
        if (!TryEyePoint(c, out var eye))
        {
            EyeGate = EyeStillGate = "no eye point";
            return;
        }
        var sample = RigMath.EyeOffset(eye.N(), mass, facing);
        var torsoSample = RigMath.EyeOffset(eye.N(), c.Center.N(), facing);
        if (!EyeInRange(sample))
        {
            EyeGate = EyeStillGate = "sample out of range";
            return;
        }
        EyeGate = EyeStillGate = null;
        // One first sample waits for its blink; newer ones would not match the line logged for it.
        if (pendingEyes)
        {
            EyeGate = EyeStillGate = "first sample waits for a blink";
            return;
        }
        bool first = !massEyes.Have;
        // The first sample replaces the starting guess outright: a glide from the guess is the slow drift the still
        // stand gate exists to avoid. It comes long after the view was placed, so a change big enough to see lands
        // behind a blink (PlaceOrigin applies it at black), never as a jump in view; later samples glide.
        bool blink =
            first
            && (
                massEyes.FirstSampleNeedsBlink(sample)
                || torsoEyes.FirstSampleNeedsBlink(torsoSample)
            );
        if (blink)
        {
            pendingMassEyes = sample;
            pendingTorsoEyes = torsoSample;
            pendingHandsIn = handsIn;
            pendingEyesSince = Time.unscaledTime;
        }
        else
        {
            massEyes.Sample(sample, leaning, dt, handsIn);
            torsoEyes.Sample(torsoSample, leaning, dt);
            EyeSamples++;
            EyeSampleAt = Time.unscaledTime;
        }
        if (first)
        {
            // The ground straight under the eyes: data.groundPos is one ground contact (CharacterMovement.cs:722-752)
            // and can sit on a step or slope edge (run 6 logged 1.65 m eyes in one scene and 1.46 m in the next).
            float ground = Physics.Raycast(
                eye,
                Vector3.down,
                out var under,
                4f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
                ? under.point.y
                : d.groundPos.y;
            // The first sample only: the standing height is measured over a steady stand (MeasureStandingEye).
            var line =
                $"{Tag} Eyes {sample.X:0.00} m ahead of the body's mass centre and {sample.Y:0.00} m above the hip, "
                + $"{eye.y - ground:0.00} m above the ground on the first still stand, {(EyeReach > 0f ? $"the farther hand {EyeReach:0.00} real m (level) from the head" : "no hand tracked")}; the player's calibrated "
                + $"eyes {RigMath.TrackedEyeHeight(rig.HeightOffset):0.00} m, idle {(c.refs.animations != null && AvatarPatches.AnimIdle != null ? AvatarPatches.AnimIdle(c.refs.animations) : -1)}";
            if (blink)
            {
                // Logged when it lands, once the view is black.
                pendingEyes = true;
                pendingEyesLog = line;
            }
            else
                Plugin.Log.LogInfo(line + "; applied at once (too small a change to see)");
        }
    }

    /// <summary>Eyes over the body as a standing scout's are (forward and up from its mass centre): not a ragdoll's head
    /// half a metre off, which neither the eye model nor the standing eye height may read.</summary>
    private static bool EyeInRange(System.Numerics.Vector2 sample) =>
        sample.Y > 0.1f && sample.Y < 2f && Mathf.Abs(sample.X) < 0.5f;

    /// <summary>Why the last frame took no eye sample (null: it took one; a literal, nothing allocated), the spine
    /// bend and the farthest tracked hand's level reach (real metres) from the head it last weighed, and how many samples
    /// the mass model took since the character was bound: the self-test prints them beside a stance it judges (vr.45c,
    /// #318).</summary>
    internal static string EyeGate { get; private set; } = "not run";

    internal static float EyeBend { get; private set; }
    internal static float EyeReach { get; private set; }
    internal static int EyeSamples { get; private set; }

    /// <summary>The verdict of the last frame that stood still enough to weigh the bend and the hands (the case's rest
    /// pose, where the model re-learns or stays), when that was and when the last sample landed (unscaled seconds).</summary>
    internal static string EyeStillGate { get; private set; } = "no still stand yet";

    internal static float EyeStillAt { get; private set; } = float.NegativeInfinity;
    internal static float EyeSampleAt { get; private set; } = float.NegativeInfinity;

    /// <summary>The still stand <see cref="UpdateEyeOffset"/> samples on, or the first gate that holds it back.</summary>
    private string EyeStandGate(Character c, CharacterData d)
    {
        if (!d.fullyConscious)
            return "not conscious";
        if (!d.isGrounded || d.isClimbingAnything || d.isCrouching || d.fallSeconds > 0f)
            return "not standing";
        if (d.currentRagdollControll < 0.9f)
            return "ragdoll";
        if (Mathf.Abs(d.lookDirection.y) > LevelLookY || d.lookDirection_Flat.sqrMagnitude < 1e-4f)
            return "look not level";
        // Mid-turn the look heading is new but the ragdoll still faces the old one: a skewed sample.
        // Past BodyTurn's band a turn is due: within it the body stands on its own heading, which the sample uses.
        if (
            Mathf.Abs(Mathf.DeltaAngle(BodyHeading(c, 0f), LookHeading(c, 0f))) > BodyTurn.HeadSlack
        )
            return "turn due";
        // A chest twisted over the hips skews the torso the sample is taken in (NaN while off: no twist).
        if (Mathf.Abs(AvatarPatches.BodyFacing.Twist) > BodyTurn.HeadSlack)
            return "chest twisted";
        // A pivot on its way moves the body under the eyes, and a heading that just turned has not settled.
        if (PivotOwed.sqrMagnitude > 1e-6f)
            return "pivot owed";
        if (AvatarPatches.BodyFacing.HeadingStillSeconds < 0.6f)
            return "heading settling";
        // The first sample (taken whole) waits for a still stand, past the beach wake-up: the first upright frame after
        // the wake-up fall reads a body still rising (eyes 1.32-1.43 m over the ground against 1.77 m standing),
        // and the calibration kept what that frame said (run 21: eyes 0.16 m ahead of the mass centre on that
        // frame, 0.12 m for the whole beach, a taller back-tilted stand and a hip bobbing 0.03 m; run 20: 0.25 m).
        if (!massEyes.Have && d.passedOutOnTheBeach > 0f)
            return "beach wake-up";
        // Every sample waits for a still stand: the model is the standing pose's eyes, which the stance and the lean
        // use. The lean is on whenever the body stands, so a sample taken walking was kept for good (run 17: the
        // stick walk's eyes 0.13 m ahead of the mass centre, the spawn's random idle, CharacterCustomization.cs:110,
        // 0.29 m; the drawn eyes then stood 0.16 m off the view after every stance step).
        if (d.avarageVelocity.sqrMagnitude >= StillSpeed * StillSpeed)
            return "moving";
        return null;
    }

    /// <summary>Why nobody can be asked or told this frame, or null: there is a body, the player sees the game and
    /// can answer. The start calibration waits silently here: none of it counts toward the waiting notice, whose
    /// advice (stand still, on the ground, look ahead) would be wrong or unseen. Every term also hides a prompt that
    /// is up.</summary>
    private string StartHeightAbsent(Character c)
    {
        if (c == null || !headTracked || LoadingScreenHandler.loading)
            return "no body";
        if (needInitialRecenter)
            return "body not placed yet";
        if (!XRBootstrapDriver.HeadsetOn || !VRSession.HasFocus)
            return "headset off or no focus";
        if (!ViewOnBody)
            return "view off the body";
        var d = c.data;
        // The beach wake-up is 3 s (Character.cs:2084), as long as the waiting notice's count.
        if (!d.fullyConscious || d.dead || d.passedOutOnTheBeach > 0f)
            return "not conscious";
        if (UI.Common.UsesRingView.MenuOpen)
            return "menu open";
        // The practice teaches the triggers and gives its own instructions; it ends at the title, and the prompt
        // comes at the next body.
        if (UI.Guide.PracticeRun.Running)
            return "practice running";
        // The wall fade is black for as long as the head stays in the rock.
        if (headBlocked || eyeGuard.Black)
            return "head in a wall";
        // Hidden until it has landed; the player's own then ends the calibration in Recenter.
        if (pendingRecenter || XRSessionState.Recenter.Pending)
            return "recenter on its way";
        // Not tracking: a controller hanging by the side is out of the headset's cameras and still sends its
        // trigger, and that is the pose the prompt asks for.
        if (VRInput.Left.Disconnected || VRInput.Right.Disconnected)
            return "a controller is off";
        if (!Affordance.Enabled)
            return "ui.affordance off";
        return null;
    }

    /// <summary>Why the player is too busy for the start height prompt, or null: they stand idle on the ground and
    /// can see it. Call only when <see cref="StartHeightAbsent"/> is null. These frames count toward the waiting
    /// notice. Every term holds a prompt back and hides one that is up, so none can make it flap; the last is for a
    /// prompt that is up (<paramref name="shown"/>), and its other side is Core's level look. A blink is not here:
    /// it only delays the prompt (see UpdateStartHeight).</summary>
    private string StartHeightBusy(Character c, bool shown, bool offLeft)
    {
        var d = c.data;
        // Upright(c) without its glider clause, which reads the raw ground flag: a glider in the air is off the
        // ground below.
        if (
            d.isClimbingAnything
            || d.currentClimbHandle != null
            || d.currentRagdollControll < RagdollControlThreshold
        )
            return "climbing or ragdolled";
        // The ground flag drops for single physics steps on a still stand (CharacterMovement.cs:757), so it is
        // read with a grace, by this driver's own count: the game zeroes the time since grounded in the air
        // (jetpack CharacterMovement.cs:605-610, super jump :503, jump charge :662).
        if (startHeightAir > GripIntent.GroundGrace || d.fallSeconds > 0f || d.isCarried)
            return "not standing on the ground";
        if (!Locomotion.LocomotionInput.StickIdle)
            return "moving";
        if (!Affordance.MarkFree(offLeft))
            return "the off hand's cue is in use";
        if (
            shown
            && Vector3.Angle(rig.Head.forward, StartHeightLabel() - rig.Head.position) > SpotCone
        )
            return "looking away";
        return null;
    }

    /// <summary>
    /// The start height calibration (Camera.CalibrateHeightOnStart, #456): at each VR start, once the player stands
    /// idle and looks ahead, a label asks for a trigger pull; the dominant hand's trigger measures a still 2 s stand,
    /// the off hand's skips. Both triggers are taken from the game while the prompt or the measure is up, and after
    /// either until both rest. The height lands behind the recenter's blink (<see cref="pendingHeight"/>).
    /// </summary>
    private void UpdateStartHeight(Character c, float dt)
    {
        TellStartHeight();
        if (!startHeight.Pending && !startHeight.TakesTriggers)
            return;
        // No return: the update below still gives the triggers back once they rest.
        if (!CameraFeature.CalibrateHeightOnStartValue || NoStartHeight)
            startHeight.Cancel();
        bool offLeft = VRInput.OffHandLeft;
        bool shown = startHeight.Phase is StartHeightPhase.Prompt or StartHeightPhase.Measuring;
        // Seconds off the ground, from the first frame that reads the flag false (that frame is 0, so a long frame
        // on a one-step drop is no fall).
        bool air = c != null && !c.data.isGrounded;
        startHeightAir = air && startHeightAirWas ? startHeightAir + dt : 0f;
        startHeightAirWas = air;
        if (shown)
            PoseStartHeightSpot();
        string absent = StartHeightAbsent(c);
        string busy = absent ?? StartHeightBusy(c, shown, offLeft);
        // A blink running or due (a first eye sample waits up to 3 s for one) would open the prompt onto black: it
        // delays the prompt going up, and passes over one that is up.
        bool clear = takeover.Fade <= 0f && !pendingEyes && !pendingHeight;
        StartHeightGate = busy ?? (clear ? null : "a blink is on its way");
        var fwd = rig.Head.localRotation * Vector3.forward;
        float pitch = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;
        // The dominant hand confirms, the off hand skips.
        var e = startHeight.Update(
            absent == null,
            busy == null,
            clear,
            RawTrigger[offLeft ? 1 : 0],
            RawTrigger[offLeft ? 0 : 1],
            rig.Head.localPosition.y,
            pitch,
            Time.unscaledTime,
            dt
        );
        // Also renews the lease while the release latch holds after a hide.
        if (startHeight.TakesTriggers)
            takeTriggersUntilFrame = Time.frameCount + 1;
        StartHeightEdges(offLeft);
        if (e != StartHeightEvent.None)
            StartHeightOutcome(e, offLeft);
        if (startHeight.WaitNoticeDue && Tell(StartHeightWaitText))
            startHeight.WaitNoticed();
        ShowStartHeight(offLeft);
    }

    /// <summary>The prompt going up and the pull that starts the measure, each felt.</summary>
    private void StartHeightEdges(bool offLeft)
    {
        var now = startHeight.Phase;
        if (now == startHeightWas)
            return;
        if (startHeightWas == StartHeightPhase.Waiting && now == StartHeightPhase.Prompt)
        {
            PlaceStartHeightSpot();
            StartHeightPrompts++;
            // Both hands tick: the triggers are asked for.
            Affordance.Contact(true);
            Affordance.Contact(false);
            Plugin.Log.LogInfo($"{Tag} Start height: asking");
        }
        else if (startHeightWas == StartHeightPhase.Prompt && now == StartHeightPhase.Measuring)
            // The pull did nothing in the game: felt instead.
            Affordance.Contact(!offLeft);
        // A Retry (Measuring back to Prompt) keeps the spot.
        startHeightWas = now;
    }

    private void StartHeightOutcome(StartHeightEvent e, bool offLeft)
    {
        bool set = false;
        switch (e)
        {
            case StartHeightEvent.Measured:
                set = StartHeight.Changes(
                    startHeight.Value,
                    XRRuntimeInfo.FloorTracking,
                    rig.SeatedMode ? HeightMode.Seated : HeightMode.Standing,
                    XRBootstrapDriver.KnownWorn,
                    rig.HeightOffset
                );
                if (set)
                {
                    startHeightY = startHeight.Value;
                    pendingHeight = true;
                }
                // The number is the headset over a tracked floor; seated or without a floor only the eye level is set.
                startHeightNotice =
                    !rig.SeatedMode && XRRuntimeInfo.FloorTracking
                        ? System.FormattableString.Invariant(
                            $"Eye height set: {startHeight.Value:0.00} m"
                        )
                        : "Eye height set";
                startHeightNoticeUntil = Time.unscaledTime + 5f;
                break;
            case StartHeightEvent.Skipped:
                Affordance.Cancel(offLeft);
                startHeightNotice =
                    "Height kept"
                    + StartHeightSmall
                    + "Hold both sticks in to set it</color></size>";
                startHeightNoticeUntil = Time.unscaledTime + 5f;
                break;
            case StartHeightEvent.Retry:
                // No notice: the prompt's text says it.
                Affordance.Cancel(!offLeft);
                break;
        }
        Plugin.Log.LogInfo(
            $"{Tag} Start height: {e}, head {startHeight.Value:0.000} m, offset {rig.HeightOffset:0.000} {(set ? "changes" : "kept")}, "
                + $"floor tracking {XRRuntimeInfo.FloorTracking}, seated {rig.SeatedMode}"
        );
    }

    /// <summary>The prompt's mark and text at the spot, the lit triggers, and while measuring the haptic ramp, so
    /// the measure is felt without looking at anything.</summary>
    private void ShowStartHeight(bool offLeft)
    {
        var phase = startHeight.Phase;
        if (phase is not (StartHeightPhase.Prompt or StartHeightPhase.Measuring))
            return;
        var at = startHeightSpot.position + Vector3.up * SpotRing;
        // The off hand's hover slot, drawn at the spot.
        Affordance.Mark(offLeft, at, DenyHint.At(at), StartHeightText(offLeft), forceText: true);
        UI.Controllers.ControllerHints.Mark(offLeft, VRControl.Trigger);
        if (phase == StartHeightPhase.Prompt)
            UI.Controllers.ControllerHints.Mark(!offLeft, VRControl.Trigger);
        else
            Affordance.Progress(!offLeft, startHeight.Progress);
    }

    /// <summary>The prompt's text, one cached string rebuilt only when what it says changes, so the mark gets the
    /// same instance every frame.</summary>
    private string StartHeightText(bool offLeft)
    {
        bool measuring = startHeight.Phase == StartHeightPhase.Measuring;
        int key =
            (
                measuring ? 4
                : startHeight.Retrying ? 2
                : 0
            )
            | (offLeft ? 1 : 0)
            | (rig.SeatedMode ? 8 : 0);
        if (key == startHeightTextKey && startHeightText != null)
            return startHeightText;
        startHeightTextKey = key;
        string dom = offLeft ? "RIGHT" : "LEFT",
            off = offLeft ? "LEFT" : "RIGHT";
        string domTrigger = TriggerGlyph(!offLeft),
            offTrigger = TriggerGlyph(offLeft);
        string skip = StartHeightSmall + off + " " + offTrigger + ": skip</color></size>";
        startHeightText =
            measuring ? "Hold still" + skip
            : startHeight.Retrying
                ? "Could not measure: hold still\n" + dom + " " + domTrigger + ": try again" + skip
            : (rig.SeatedMode ? "Sit up straight" : "Stand straight")
                + ", look ahead\n"
                + dom
                + " "
                + domTrigger
                + ": set height"
                + skip;
        return startHeightText;
    }

    private static string TriggerGlyph(bool left) =>
        ControllerLabels.Glyph(VRControl.Trigger, left, XRInputSampler.ControllerName(left));

    /// <summary>A start height notice at the off hand, with its text forced on. False (a refusal shows at that hand,
    /// the rate limit, no ui.affordance) leaves the caller to try again next frame.</summary>
    private bool Tell(string text)
    {
        bool left = VRInput.OffHandLeft;
        var hand = rig.Hand(left);
        if (
            hand == null
            || !Affordance.Inform(
                left,
                hand.position,
                DenyReason.Coach,
                DenyHint.On(hand),
                text,
                forceText: true
            )
        )
            return false;
        StartHeightSaid = text;
        return true;
    }

    /// <summary>The result or skip notice, once the blink that carries the height is over. It runs at the top of the
    /// next frame at the earliest, when the prompt's mark is no longer written, so the notice keeps the label.</summary>
    private void TellStartHeight()
    {
        if (startHeightNotice == null)
            return;
        if (Time.unscaledTime > startHeightNoticeUntil)
        {
            startHeightNotice = null;
            return;
        }
        if (pendingHeight || takeover.Fade > 0f)
            return;
        if (Tell(startHeightNotice))
            startHeightNotice = null;
    }

    /// <summary>Stands the prompt ahead of the level look, at eye level: the player is asked to look ahead, so
    /// that is where the text is. The label point is kept in the origin's space, in room metres; the ring and the
    /// mark hang under it by the world metres HoldCue and ui.affordance draw them at.</summary>
    private void PlaceStartHeightSpot()
    {
        var fwd = rig.Head.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f)
            fwd = rig.Origin.forward;
        fwd.Normalize();
        startHeightAnchor = rig.Origin.InverseTransformPoint(
            rig.Head.position + fwd * (SpotAhead * rig.Scale)
        );
        PoseStartHeightSpot();
    }

    /// <summary>Every frame the prompt is shown: a world scale that lands meanwhile scales the origin, and the
    /// world-metre offset must not scale with it.</summary>
    private void PoseStartHeightSpot() =>
        startHeightSpot.position = StartHeightLabel() - Vector3.up * SpotLabel;

    private Vector3 StartHeightLabel() => rig.Origin.TransformPoint(startHeightAnchor);

    /// <summary>
    /// A pending first eye sample lands inside a fade that is black anyway (scene load, respawn, loading screen) when one
    /// comes within <see cref="EyeCalibration.FadeWaitSeconds"/>; only then does it ask for a blink of its own, again
    /// every frame, so a blink dropped on the way (a takeover reset) never leaves it pending for good.
    /// </summary>
    private void LandPendingEyes(float dt)
    {
        if (!pendingEyes)
            return;
        switch (
            EyeCalibration.Land(
                UI.Common.FadeView.Alpha >= 0.99f,
                Time.unscaledTime - pendingEyesSince
            )
        )
        {
            case EyeLanding.Now:
                ApplyPendingEyes(dt, "applied inside a fade");
                snap = true;
                break;
            case EyeLanding.Blink:
                takeover.Blink();
                break;
        }
    }

    private void ApplyPendingEyes(float dt, string how)
    {
        pendingEyes = false;
        massEyes.Sample(pendingMassEyes, false, dt, pendingHandsIn);
        torsoEyes.Sample(pendingTorsoEyes, false, dt);
        EyeSamples++;
        EyeSampleAt = Time.unscaledTime;
        Plugin.Log.LogInfo($"{pendingEyesLog}; {how}");
    }

    /// <summary>Ground at most this tilted (cos 8 degrees) counts as flat for the standing eye height.</summary>
    private const float FlatGroundY = 0.99f;

    /// <summary>Body speed (m/s) under which the scout counts as standing still.</summary>
    private const float StillSpeed = 0.2f;

    /// <summary>This character's standing eye height over flat ground (<see cref="StandingEye"/>).</summary>
    private readonly StandingEye standingEye = new();

    private static bool haveStandingEye;

    /// <summary>This frame's stand passed <see cref="EyeStandGate"/>, <see cref="StandingEye.MayMeasure"/> (both hands in,
    /// the spine bent under <see cref="StandingEye.MaxBendDegrees"/>) and <see cref="EyeInRange"/>, and where the eyes were:
    /// what <see cref="MeasureStandingEye"/> reads. Not the eye model's gate, whose bend limit is for where the eyes sit
    /// across the body (#367).</summary>
    private bool standUpright;
    private Vector3 standEyePoint;

    /// <summary>The scout's standing eye was measured this session (Auto scale then puts the game floor on the real floor), for the self-test.</summary>
    internal static bool StandingEyeMeasured => haveStandingEye;

    /// <summary>
    /// Measures the scout's standing eye height for the Auto world scale the way the floor is judged: its eyes to the
    /// ground under them, over a steady stand (the eye offset's stand with both hands in, a spine bent under
    /// <see cref="StandingEye.MaxBendDegrees"/>, still, no stick, flat ground that the
    /// game's own ground contact agrees with), as a median (<see cref="StandingEye"/>). Not the animation's head
    /// target (targetHeadHeight, CharacterRagdoll.cs:213-218): run 10's physics head sat 0.08-0.09 m under it in
    /// every scene (the standing force, CharacterMovement.cs:711-719, only pushes toward it), so the floor missed by
    /// that much, and the first upright frame at the beach, soon after its wake-up fall (Character.cs:2080-2085),
    /// read the scout 0.14 m lower than at the airport with bent legs (hip 0.43 m against 0.57 m over the ground,
    /// eyes 0.99 m over the hip in both). The session keeps one value, starting from <see cref="StandingEye.DefaultScoutEye"/>;
    /// any measure, the first included, changes it only past <see cref="StandingEye.Deadband"/>.
    /// </summary>
    private void MeasureStandingEye(Character c, bool upright, Vector3 eye)
    {
        if (c == null || standingEye.Measured)
            return;
        var d = c.data;
        float height = float.NaN;
        if (
            upright
            && d.passedOutOnTheBeach <= 0f
            && d.groundNormal.y >= FlatGroundY
            && d.avarageVelocity.sqrMagnitude < StillSpeed * StillSpeed
            && c.input.movementInput.sqrMagnitude < 0.01f
            && Physics.Raycast(
                eye,
                Vector3.down,
                out var under,
                4f,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
            && under.normal.y >= FlatGroundY
            && Mathf.Abs(under.point.y - d.groundPos.y) < 0.05f
        )
            height = eye.y - under.point.y;
        if (!standingEye.Update(!float.IsNaN(height), height, Time.unscaledTime))
            return;
        float measured = standingEye.Value;
        float before = avatarStandingEye;
        avatarStandingEye = StandingEye.Keep(before, measured);
        string from = haveStandingEye ? "" : "the default ";
        string kept =
            (
                avatarStandingEye == before
                    ? $"kept {from}{before:0.000} (within {StandingEye.Deadband:0.00} m)"
                    : $"changed from {from}{before:0.000}"
            ) + (haveStandingEye ? "" : ", first this session");
        haveStandingEye = true;
        float ground = eye.y - height;
        float hip = c.refs.hip != null ? c.refs.hip.Rig.position.y - ground : float.NaN;
        var head = CameraPatches.GetBodypart(c, BodypartType.Head);
        float pose =
            head != null && head.Rig != null
                ? d.targetHeadHeight + eye.y - head.Rig.position.y
                : float.NaN;
        // The scale this asks for lands at the next blink; the floor line reads this scene's stand through it.
        float want = WantScale();
        bool auto = CameraFeature.WorldScaleModeValue == WorldScaleMode.Auto;
        Plugin.Log.LogInfo(
            $"{Tag} Scout stands with its eyes {measured:0.000} m over flat ground (median of {standingEye.Count} frames after {StandingEye.SettleSeconds:0} s still, spread {standingEye.Spread:0.000} m, spine bent {EyeBend:0.00} deg on the last, hip {hip:0.00} m, animation head target {pose:0.00} m); using {avatarStandingEye:0.000} m, {kept}; "
                + $"world scale {1f / want:0.000} {(auto ? $"auto = {AutoRealEye():0.00} / {avatarStandingEye:0.000}" : "manual")}, rig x{want:0.000}: "
                + $"the game floor is reached {WorldScale.FloorReach(measured, AutoRealEye(), want):0.000} m above the real one{(auto ? " (auto: within 0.02)" : "")}"
        );
    }

    /// <summary>On foot and under control: the view may ride the mass centre and avatar.local may lean.</summary>
    internal static bool Upright(Character c)
    {
        var d = c.data;
        return !d.isClimbingAnything
            && d.currentClimbHandle == null
            && !(d.currentItem != null && d.currentItem.gliderHold && !d.isGrounded)
            && d.currentRagdollControll >= RagdollControlThreshold;
    }

    /// <summary>The avatar's eye renderers against the eye model the stance debt uses (run 9: up to 0.12 m apart after
    /// turns), the lean trace's renderers-model; zero without a body anchor or eye renderers. Also read by the
    /// self-test's I3 line.</summary>
    internal static Vector3 RenderersFromModel(Character c) =>
        instance != null && BodyAnchor != null && TryEyeRenderers(c, out var drawn)
            ? drawn - instance.BodyEye(c, BodyHeading(c, 0f))
            : Vector3.zero;

    /// <summary>Middle of the face's eye renderers; without them, the old top-of-head point (no forward offset).</summary>
    private static bool TryEyePoint(Character c, out Vector3 eye)
    {
        if (TryEyeRenderers(c, out eye))
            return true;
        var head = CameraPatches.GetBodypart(c, BodypartType.Head);
        if (head == null)
            return false;
        var center = c.Center;
        eye = new Vector3(
            center.x,
            head.transform.position.y + head.transform.lossyScale.y,
            center.z
        );
        return true;
    }

    /// <summary>Middle of the face's eye renderers (CustomizationRefs.EyeRenderers); false when there are none.
    /// Also read by the self-test (vr.08).</summary>
    internal static bool TryEyeRenderers(Character c, out Vector3 eye)
    {
        var custom = c.refs.customization;
        var eyes = custom != null && custom.refs != null ? custom.refs.EyeRenderers : null;
        eye = Vector3.zero;
        int n = 0;
        if (eyes != null)
        {
            for (int i = 0; i < eyes.Length; i++)
            {
                var r = eyes[i];
                if (r == null)
                    continue;
                var b = r.bounds;
                if (b.extents.sqrMagnitude <= 0f)
                    continue;
                eye += b.center;
                n++;
            }
        }
        if (n == 0)
            return false;
        eye /= n;
        return true;
    }

    private void HandleRecenterInput(Character c, float dt)
    {
        UpdateStartHeight(c, dt);
        recenterPress.Seconds = CameraFeature.RecenterSeconds;
        // A Menu the bug-report chord holds is not a recenter hold.
        bool left = VRInput.Left.Menu && !Diagnostics.DebugGesture.MenuTaken(true),
            right = VRInput.Right.Menu && !Diagnostics.DebugGesture.MenuTaken(false);
        // Both sticks clicked: the recenter every controller has (a Touch Menu may never reach the game).
        bool sticks = XRInput.StickChordInput.Held;
        // The ring goes to the controller whose button is held; with both down it stays where it is.
        if (sticks && !left && !right)
            recenterLeft = VRInput.OffHandLeft;
        else if (left != right)
            recenterLeft = left;
        bool fired = recenterPress.Update(left || right || sticks, dt);
        // The same ring fills at the prompt, ahead of the look, while the start calibration measures
        // (Camera.CalibrateHeightOnStart).
        bool measuring =
            recenterPress.HeldSeconds <= 0f && startHeight.Phase == StartHeightPhase.Measuring;
        holdCue.Show(
            measuring ? startHeightSpot : rig.Hand(recenterLeft),
            rig.Head,
            measuring ? 1f : recenterPress.HeldSeconds,
            measuring ? startHeight.Progress : recenterPress.Progress
        );
        RememberLook(c);
        // The runtime moved its tracking space from its own menu (#341): the same recenter, once the jump is in the pose.
        if (
            XRSessionState.Recenter.Update(
                Time.unscaledTime,
                headTracked && XRBootstrapDriver.HeadsetOn
            )
        )
        {
            fired = true;
            // With no body yet (the title, a load) the recenter below measures nothing.
            if (!XRRuntimeInfo.FloorTracking)
                heightSession.Moved();
        }
        if (fired || rig.RecenterRequested)
        {
            rig.RecenterRequested = false;
            rig.RecenterAskedFrame = Time.frameCount;
            pendingRecenter = true;
        }
        if (rig.SeatedMode != lastSeated)
            pendingHeight = true;
        if (headTracked)
            heightSession.Watch(rig.Head.localPosition.y, rig.SeatedMode, dt);
        if (needInitialRecenter && headTracked && c != null)
        {
            // First frame with a body: nothing to fade from yet (loading just ended).
            needInitialRecenter = false;
            Recenter(c, HeightCause.SceneLoad);
            pendingRecenter = false;
        }
    }

    /// <summary>The look's heading off the rig's (degrees) on the last three frames before the runtime's tracking space
    /// moved, oldest first; NaN without a body. The jump turns the head, and with it the look, up to a frame or two
    /// either side of the event, so the oldest is the one a recenter goes back to: the world must not turn (#169). Off
    /// the rig's, so a stick turn before the blink's black stays.</summary>
    private float lookBefore = float.NaN,
        lookBetween = float.NaN,
        lookLast = float.NaN;

    private void RememberLook(Character c)
    {
        if (c == null)
            lookBefore = lookBetween = lookLast = float.NaN;
        else if (!XRSessionState.Recenter.Pending)
        {
            var look = c.data.lookDirection_Flat;
            lookBefore = lookBetween;
            lookBetween = lookLast;
            lookLast = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg - rig.Origin.eulerAngles.y;
        }
    }

    /// <summary>The session's height rule: measured once, on request, or after a long wrong stand (survives scenes).</summary>
    private static readonly HeightSession heightSession = new();

    private void Recenter(Character c, HeightCause cause)
    {
        var hp = rig.Head.localPosition;
        // The room anchor is placed in PlaceOrigin, once the yaw below is set (snap is a placement): the zero-debt anchor
        // in first person, the head itself in a detached view.
        if (cause == HeightCause.Recenter)
        {
            // A recenter that lands between a start measure and its blink takes its own frame, not the stale value.
            startHeightY = float.NaN;
            // The player's own recenter takes the height just below: the start calibration has nothing left to ask.
            // Only here: a recenter at the title or in the loading room places the view and never comes with this
            // cause (LateUpdate's OriginOverride branch, PlaceOrigin's no-body return, the SceneLoad landing), so the
            // prompt still comes at the next body. Not the runtime's: a session start may raise it.
            if (!XRSessionState.Recenter.Pending)
                startHeight.Cancel();
        }
        // A scene load re-places and re-yaws only: a player seated, kneeling or leaning there keeps their height.
        bool measure = heightSession.ShouldMeasure(cause);
        if (measure)
            CalibrateHeight();
        if (c != null)
        {
            var look = c.data.lookDirection_Flat;
            var hmd = rig.Head.localRotation * Vector3.forward;
            if (look.sqrMagnitude > 1e-4f && (hmd.x * hmd.x + hmd.z * hmd.z) > 1e-4f)
            {
                bool jumped =
                    cause == HeightCause.Recenter
                    && XRSessionState.Recenter.Pending
                    && !float.IsNaN(lookBefore);
                float yaw = RigMath.RecenterYaw(
                    jumped
                        ? lookBefore + rig.Origin.eulerAngles.y
                        : Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg,
                    Mathf.Atan2(hmd.x, hmd.z) * Mathf.Rad2Deg
                );
                // Aimed at the look, not the body (#169): a recenter must not turn the world by the
                // head-on-neck angle. The body then turns to the rested head while BodyHold holds it, and the next
                // look write repeats this look.
                SetRigYaw(yaw);
                // After a jump the next write turns the look back with the rig instead.
                if (!jumped)
                    Look.LookPatches.RebaseLook(yaw);
            }
        }
        snap = true;
        if (cause == HeightCause.Recenter)
            holdAtOnce = true;
        Plugin.Log.LogInfo(
            $"{Tag} Recentered ({cause}): head y {hp.y:0.00} m, height offset {rig.HeightOffset:0.00} m {(measure ? "measured" : "kept")}, "
                + $"floor tracking {XRRuntimeInfo.FloorTracking}, seated {rig.SeatedMode}"
        );
        RaiseRecentered();
    }

    private void RaiseRecentered()
    {
        XRSessionState.Recenter.Landed();
        rig.RaiseRecentered();
    }

    private void CalibrateHeight()
    {
        lastSeated = rig.SeatedMode;
        pendingHeight = false;
        // A start calibration's measured stand, else this frame's head.
        float y = float.IsNaN(startHeightY) ? rig.Head.localPosition.y : startHeightY;
        startHeightY = float.NaN;
        heightSession.Measured(y);
        rig.HeightOffset = RigMath.HeightOffset(
            XRRuntimeInfo.FloorTracking,
            rig.SeatedMode ? HeightMode.Seated : HeightMode.Standing,
            y,
            XRBootstrapDriver.KnownWorn
        );
        if (!rig.SeatedMode && XRRuntimeInfo.FloorTracking)
            heightSession.Stood(y);
    }

    private void ResetTakeover()
    {
        spectateFloor.Hide();
        if (haveSavedYaw)
            SetRigYaw(savedYaw);
        haveSavedYaw = false;
        takeover.Reset(false);
        shownKind = ViewKind.FirstPerson;
        shownTarget = null;
        staticSource = null;
        snap = true;
        VRFade.Clear(this);
    }

    private void PlaceOrigin(Character c, float dt)
    {
        bool cutscene = boundMain != null && !boundMain.gameObject.activeInHierarchy;
        if (c == null && !cutscene)
        {
            ResetTakeover();
            return;
        }

        var camOverride = boundMain != null ? CameraPatches.CamOverride(boundMain) : null;
        // Binoculars stay first person: a zoomed view is impossible in a headset (MainCamera.cs:27 via
        // Action_ShowBinocularOverlay.cs:29); scripted overrides (Action_OverrideCamera.cs:7) are shown still.
        bool scripted = camOverride != null && camOverride is not CameraOverride_Binoculars;
        bool spectating = c != null && (c.data.fullyPassedOut || c.data.dead);
        bool rocketing = boundMovement != null && CameraPatches.IsRocketing(boundMovement);
        // The own rescue-hook pull drops the body into a fall (RescueHook.cs:407): the player's own aimed move, so the
        // view stays on the body and the hands at the wall it pulls them to.
        bool ragdoll =
            c != null
            && (
                c.data.passedOut
                || !Interact.Aim.OwnGrapple.Covers(c)
                    && (
                        c.data.fallSeconds > 0f
                        || c.data.currentRagdollControll < RagdollControlThreshold
                    )
            );
        var state = CameraPolicy.State(cutscene, scripted, spectating, rocketing, ragdoll);
        var kind = CameraPolicy.View(
            state,
            CameraFeature.TakeoverViewEntry.Value,
            CameraFeature.DetachOnRagdoll.Value,
            EventDetach
        );
        var target = c;
        if (state == CameraState.Spectate && MainCameraMovement.specCharacter != null)
            target = MainCameraMovement.specCharacter;
        Transform source =
            state == CameraState.Override ? camOverride.transform
            : state == CameraState.Cutscene ? FindCutsceneCamera()
            : null;

        bool want = CameraPolicy.IsDetached(kind);
        if (
            takeover.Detached
            && want
            && (kind != shownKind || target != shownTarget || source != staticSource)
        )
            takeover.Blink();
        // A new world scale lands behind the same blink as a recenter (Camera.WorldScale, WorldScaleMode).
        float wantScale = WantScale();
        if (!haveScale)
        {
            // The first placement: nothing to fade from yet.
            rig.Scale = wantScale;
            ApplyScale(rig.Scale);
            haveScale = true;
            LogScale();
        }
        bool pendingScale = !Mathf.Approximately(wantScale, rig.Scale);
        if (pendingRecenter || pendingHeight || pendingScale)
            takeover.Blink();

        takeover.FadeSeconds = CameraFeature.FadeSeconds.Value;
        // The drawn fade eases at UI.FadeSeconds, slower than this ramp: switch only once it is black.
        takeover.DrawnFade = UI.Common.FadeView.Alpha;
        takeover.Update(want, dt);
        if (takeover.SwitchedThisFrame)
        {
            var newKind = takeover.Detached ? kind : ViewKind.FirstPerson;
            // A new view (not a re-placing blink, which the eye guard itself can ask for) may start in rock.
            if (newKind != shownKind || target != shownTarget)
                eyeGuard.Arm();
            shownKind = newKind;
            shownTarget = target;
            staticSource = source;
            staticPoint = source != null ? source.position : anchor;
            staticSourceLast = staticPoint;
            staticSince = Time.unscaledTime;
            snap = true;
            if (pendingEyes)
                ApplyPendingEyes(dt, "applied behind a blink");
            if (pendingRecenter)
            {
                Recenter(c, HeightCause.Recenter);
                // Back on the body, the recenter's yaw replaces the one saved before the shot.
                if (shownKind != ViewKind.Static)
                    haveSavedYaw = false;
            }
            else if (pendingHeight)
                CalibrateHeight();
            pendingRecenter = false;
            // After the recenter, which would otherwise turn a still shot's viewer away from the cutscene camera.
            FaceStaticView(source);
            // The recenter or calibration just above may have measured a new height: one blink carries both.
            wantScale = WantScale();
            if (!Mathf.Approximately(wantScale, rig.Scale))
            {
                rig.Scale = wantScale;
                ApplyScale(rig.Scale);
                LogScale();
            }
        }
        if (takeover.Fade > 0f)
            VRFade.Set(this, takeover.Fade);
        else
            VRFade.Clear(this);

        float yaw = rig.Origin.eulerAngles.y;
        // player.locomotion's placement requests: its recenter fade at black places the view on the body like a
        // recenter; a settling warp re-places only the room anchor and keeps the follow.
        if (cutRequested && shownKind == ViewKind.FirstPerson)
        {
            snap = true;
            holdAtOnce = true;
        }
        bool warpPlace = warpRequested && shownKind == ViewKind.FirstPerson;
        cutRequested = warpRequested = false;
        warpPlace |= UpdateRootLatch(c, dt);
        // Read before TryGoal, which snaps a still shot every frame: only a real placement re-places a detached view.
        bool placed = snap;
        if (!TryGoal(c, yaw, out var goal, out float rate, out float maxLag))
        {
            spectateFloor.Hide();
            haveLastGoal = false;
            return;
        }
        // Warps, revives and segment jumps move the body (and the goal) metres in one frame; the chase pull-in
        // starting or stopping moves only the pulled goal, which is not a jump.
        if (shownKind != ViewKind.ThirdPerson)
            rawGoal = goal;
        bool jumped =
            haveLastGoal && (rawGoal - lastRawGoal).sqrMagnitude > JumpDistance * JumpDistance;
        if (jumped)
            eyeGuard.Arm();
        // A placement or a jump is no slope: the average starts again from 0.
        if (!haveLastGoal || snap || warpPlace || jumped)
            goalRise = goalRiseFast = 0f;
        else if (dt > 0f)
        {
            goalRise = Mathf.Lerp(
                goalRise,
                (goal.y - lastGoal.y) / dt,
                ExpSmooth.Factor(1f / GoalRiseSeconds, dt)
            );
            goalRiseFast = Mathf.Lerp(
                goalRiseFast,
                (goal.y - lastGoal.y) / dt,
                ExpSmooth.Factor(1f / PivotRiseSeconds, dt)
            );
        }
        lastGoal = goal;
        lastRawGoal = rawGoal;
        haveLastGoal = true;
        DrawPivot(c, goal, shownKind == ViewKind.FirstPerson && !snap);
        // The stance walk or the pivot moves the feet under a still head, so the stride bob stays out of the view.
        bool feetMoving = RigMath.MovesTheFeet(
            StanceWalking,
            Time.time - AvatarPatches.BodyFacing.LastPieceAt
        );
        sinceWalk = feetMoving ? 0f : sinceWalk + dt;
        // The standing body's idle sway stays out of the view (ViewHold); goal keeps the body's own point, so the held
        // offset is lag like the follow's, and neither the debt nor the lean reads it as head motion (H = V - lag).
        Vector3 viewGoal;
        if (shownKind == ViewKind.FirstPerson && !snap)
        {
            var extra = Vector3.up * rig.CrouchLift;
            viewHoldWhy = ViewHoldGate.Why(ViewHoldNow(c, dt));
            ViewHoldWhy = viewHoldWhy;
            // After the jump test and the ledger, which read the root itself.
            UpdateArms(c, yaw, warpPlace, goal);
            goal -= ArmsOff;
            var body = (goal - extra).N();
            // UpdateArms took the arms' shift off the body point; the reach only widens the hold's band, for the trunk a fast
            // reach throws back. In the play space's frame, so a turn is none (#290).
            var reach = rootLatch.OnTorso
                ? Vector3.zero
                : Quaternion.Euler(0f, -yaw, 0f) * ViewReach(c);
            reach.y = 0f;
            if (holdAtOnce)
            {
                // A deliberate recenter rides the body behind its black, then holds from the first visible frame (#290).
                if (UI.Common.FadeView.Alpha >= FadeCut.BlackLevel)
                    viewHold.Reset(holdAtOnce: true);
                else
                    holdAtOnce = false;
            }
            // A lean in motion carries the held offset whole; the debt never reads it (H = V - lag).
            var held = (
                ViewHoldGate.CarriesThrough(viewHoldWhy)
                    ? viewHold.Lean(body, reach.N())
                    : viewHold.Update(body, reach.N(), viewHoldWhy == null, dt)
            ).U();
            ViewHoldBand = viewHold.Band;
            // The height rides the ground, not the hip, while only PeakXR moves the body (#10, run 14).
            held.y = viewHeight.Update(held.y, GroundUnder(c), ViewHeightOpen(c), dt);
            if (viewHeight.Jump != 0f)
                LogGroundJump();
            viewGoal = held + extra;
            ViewHeld = viewGoal - goal;
        }
        else
        {
            viewHold.Reset();
            arms.Drop();
            viewHeight.Reset();
            GroundDrift = Vector3.zero;
            viewGoal = goal;
            viewHoldWhy = ViewHoldWhy = "view";
            ViewHeld = Vector3.zero;
            ViewHoldBand = ViewHold.Deadband;
            // Kept on the snap frame, which is still first person; another view drops it.
            if (shownKind != ViewKind.FirstPerson)
                holdAtOnce = false;
        }
        float lastLagY =
            LastViewStep.Frame == Time.frameCount - 1 ? LastViewStep.LagOut.y : float.NaN;
        float verticalRate = RigMath.ViewVerticalRate(
            rate,
            shownKind == ViewKind.FirstPerson && c.data.isGrounded && !c.data.isClimbingAnything,
            feetMoving,
            sinceWalk,
            // The fast average on pivot steps and near the clamp (RigMath.PivotGoalRise), on last frame's lag: this
            // frame's sits just past half the clamp on a steady climb at low fps and would let the stride bob in.
            RigMath.PivotGoalRise(
                goalRise,
                goalRiseFast,
                Time.time - AvatarPatches.BodyFacing.LastPieceAt,
                lastLagY,
                Mathf.Max(maxLag, 0f)
            ),
            Mathf.Max(maxLag, 0f),
            // Past half the clamp, ramping up to the view's own rate (RigMath.ViewVerticalRate): this frame's lag, so
            // a one-frame goal drop raises the rate before the clamp can drag the view (vr.307).
            viewGoal.y - anchor.y
        );
        var before = anchor;
        anchor = snap
            ? goal
            : RigMath.Follow(anchor.N(), viewGoal.N(), dt, rate, verticalRate, maxLag).U();
        // The detached chase moves the view without the player (spectating, passed out, or a tumble or launch set to it):
        // artificial locomotion, so it eases in and out at a capped acceleration and speed (ViewMotionLimit). A body
        // that gets away re-places the view behind a fade (TryGoal's Blink), never a fast glide.
        bool chasing = shownKind == ViewKind.ThirdPerson && !snap;
        bool snapped = snap;
        if (chasing)
            anchor = chaseLimit.Step(before.N(), anchor.N(), viewGoal.N(), dt).U();
        else
            chaseLimit.Reset();
        LastViewStep = new ViewStepTrace
        {
            Frame = Time.frameCount,
            Dt = dt,
            Anchor = anchor - before,
            ChaseVelocity = chaseLimit.Velocity.U(),
            Chasing = chasing,
            Snap = snapped,
            LagIn = viewGoal - before,
            LagOut = viewGoal - anchor,
            Goal = goal,
            Held = ViewHeld,
            VerticalRate = verticalRate,
        };
        bool firstPerson = shownKind == ViewKind.FirstPerson;
        if (firstPerson)
        {
            BodyAnchor = anchor;
            // The room anchor's one writer (VRRig.RotateYaw aside), before the origin is placed from it: a placement, or
            // this frame's own travel, so a walking body never shows as a frame of view motion.
            if (snap || warpPlace)
                Place(c, yaw, goal);
            else
                AbsorbOwnTravel(c, yaw);
        }
        else
        {
            haveAbsorbAnchor = false;
            shareDebt = Vector3.zero;
            // A detached view placed (a switch or recenter, behind its blink) starts with the head on its point: no
            // walked-off room or first-person eye-forward offset carries over.
            if (placed)
            {
                var hp = rig.Head.localPosition;
                roomAnchor.Recenter(new System.Numerics.Vector2(hp.x, hp.z));
                rig.RoomAnchor = roomAnchor.Anchor;
            }
        }
        var lag = anchor - goal;
        snap = false;

        var origin = RigMath.OriginPosition(
            anchor.N(),
            yaw,
            rig.RoomAnchor,
            RigMath.TrackedEyeHeight(rig.HeightOffset),
            rig.Scale
        );
        ApplyScale(rig.Scale);
        rig.Origin.SetPositionAndRotation(origin.U(), Quaternion.Euler(0f, yaw, 0f));
        if (firstPerson)
            UpdateStance(c, yaw, lag);

        // Spectating: the watched player's head and body never fill the eyes (a lean or a slow follow can carry the
        // view into them); a dead one is parked out of the world (Character.DeathPos, Character.cs:560), so skipped.
        bool watching = state == CameraState.Spectate && shownKind != ViewKind.FirstPerson;
        var push = Vector3.zero;
        if (watching && shownTarget != null && shownTarget != c && !shownTarget.data.dead)
        {
            var eye = rig.Head.position;
            push =
                RigMath.ClearOfBody(eye.N(), shownTarget.Head.N(), shownTarget.Center.N()).U()
                - eye;
        }
        if (!watching || takeover.SwitchedThisFrame)
        {
            // A new view starts behind a fade: no easing to carry over.
            clearShift = push;
            clearVelocity = Vector3.zero;
        }
        else
        {
            // Eased (critically damped), so the view does not shake 1:1 with the remote head's network jitter.
            clearShift = Vector3.SmoothDamp(
                clearShift,
                push,
                ref clearVelocity,
                ClearSmoothSeconds,
                float.PositiveInfinity,
                dt
            );
        }
        if (clearShift.sqrMagnitude > 1e-8f)
            rig.Origin.position += clearShift;
        var written = rig.Origin.position;
        if (LastViewStep.Frame == Time.frameCount)
            LastViewStep.Origin = haveOriginWritten ? written - lastOriginWritten : Vector3.zero;
        ArtificialViewStep = haveOriginWritten
            ? RigMath
                .ArtificialStep(
                    rig.Head.localPosition.N(),
                    written.N(),
                    yaw,
                    rig.Scale,
                    lastOriginWritten.N(),
                    lastOriginYaw,
                    lastOriginScale
                )
                .U()
            : Vector3.zero;
        // k bleeds only while view motion from any cause masks it (the stick, an outside force, a fall); the head's own
        // motion in the room is not in the artificial step. The move term is the stick alone (LocomotionInput.StickIdle):
        // movementInput also carries the stance walk, which moves the body under a still view, and the climb pulls,
        // top-out walk and lunge (PhysicalInteraction), plus WASD or a gamepad, which bleed only at the view-speed rate.
        // So climbing leaves k held until the next black frame; held k never moves the view.
        if (firstPerson && dt > 0f)
            rootLatch.Bleed(
                dt,
                Locomotion.LocomotionInput.StickIdle || c.input == null
                    ? 0f
                    : c.input.movementInput.magnitude,
                new Vector2(ArtificialViewStep.x, ArtificialViewStep.z).magnitude / dt
            );
        lastOriginWritten = written;
        lastOriginYaw = yaw;
        lastOriginScale = rig.Scale;
        haveOriginWritten = true;
        spectateFloor.Tick(watching, rig);
    }

    /// <summary>Player.locomotion's placement requests (<see cref="RequestPlacement"/>), consumed by the next
    /// <see cref="PlaceOrigin"/>.</summary>
    private static bool cutRequested,
        warpRequested;

    /// <summary>
    /// player.locomotion asks for a zero-debt placement this frame. <paramref name="cut"/>: its recenter fade is
    /// black, so the view is placed on the body as a recenter would (<see cref="snap"/>). Otherwise a warp settles: only
    /// the room anchor is re-placed, every frame of it, and the follow goes on.
    /// </summary>
    internal static void RequestPlacement(bool cut)
    {
        if (cut)
            cutRequested = true;
        else
            warpRequested = true;
    }

    private readonly ArmsShift arms = new();

    // shortcut: the swing after a turn left to the game is not measured, 0.5 s is a guess; read it off lean-view if a view slides.
    private const float ArmsTrailSeconds = 0.5f;

    private float armsHeadedAt = float.NegativeInfinity;
    private bool armsHeaded;
    private Rigidbody armsItem;
    private Vector3 armsItemShift;
    private Vector3 armsRoot;

    /// <summary>What of the arms' reach the view leaves out now (<see cref="ArmsShift"/>, level world m).</summary>
    internal static Vector3 ViewArmsOff => instance != null ? instance.ArmsOff : Vector3.zero;

    private Vector3 ArmsOff => new(arms.Off.X, 0f, arms.Off.Y);

    /// <summary>This frame's <see cref="ArmsOff"/>; none over the torso, which the arms do not move.</summary>
    /// <param name="placing">A settling warp re-places the room anchor this frame: the shift starts over with it.</param>
    /// <param name="root">The view root this frame, the arms in it.</param>
    private void UpdateArms(Character c, float yaw, bool placing, Vector3 root)
    {
        // Less the pivot's pieces, which this frame's rigid shifts took out so far.
        var travel = root - armsRoot - shiftedThisFrame;
        armsRoot = root;
        if (rootLatch.OnTorso)
        {
            arms.Drop();
            return;
        }
        if (placing)
        {
            RigidShift(ArmsOff);
            arms.Drop();
        }
        // The pose trails a heading whose turn the pivot left to the game (a refusal, a slide, a steep slope), or that
        // comes or goes, until the game has swung the body round.
        bool headed = !float.IsNaN(AvatarPatches.BodyFacing.Heading);
        if (headed != armsHeaded)
            armsHeadedAt = Time.unscaledTime;
        armsHeaded = headed;
        bool trails =
            Time.unscaledTime - Mathf.Max(armsHeadedAt, AvatarPatches.BodyFacing.UnturnedAt)
            < ArmsTrailSeconds;
        // A standing body: the holds' gate, but for an outside force on it, since a reach toward a friend who touches the
        // player is the reach it was.
        var feet = AvatarPoseDriver.GateInputs(c);
        feet.Outside = Locomotion.LocomotionInput.SlideOrGround;
        bool stands =
            HoldGate.Free(feet)
            && !viewHoldIn.Jumping
            && !viewHoldIn.RoomWalking
            && !Locomotion.LocomotionInput.StickCoasting;
        var reach = TurnedReach(c, yaw);
        // Identity, not Unity's ==, as DrawPivot: a destroyed item that leaves the weld is still a change.
        var welded = ReferenceEquals(rootItem, armsItem)
            ? Vector3.zero
            : rootItemShift - armsItemShift;
        armsItem = rootItem;
        armsItemShift = rootItemShift;
        float twist = AvatarPatches.BodyFacing.Twist;
        float hips = BodyHeading(c, yaw) - (float.IsNaN(twist) ? 0f : twist);
        var at = new System.Numerics.Vector2(reach.x, reach.z);
        // An equip puts the arms on their animation over three steps (CharacterItems.cs:599-623), and nothing pulls on the
        // trunk for it. The drawn pose shows a step's jump up to a step late, on the frame after that.
        bool snapped =
            AvatarPoseDriver.Of(c) is { } driver
            && Time.time - driver.PoseSnappedAt < 2f * Time.fixedDeltaTime + Time.deltaTime;
        arms.Step(
            at,
            hips,
            stands && !trails ? new System.Numerics.Vector2(travel.x, travel.z) : null,
            // A trailing pose pays nothing, so what it lends comes back whole; nor does a jump, which hides no slide, or a
            // paused world.
            stands || !c.data.isGrounded
                ? 0f
                : Time.deltaTime,
            snapped ? arms.Moved(at, hips) : new System.Numerics.Vector2(welded.x, welded.z)
        );
        if (arms.Rigid != System.Numerics.Vector2.Zero)
            RigidShift(new Vector3(-arms.Rigid.X, 0f, -arms.Rigid.Y));
    }

    /// <summary><see cref="ViewReach"/> at this frame's headings: the pose still stands on the last physics step's, so a rig
    /// turn no step has counted yet turns it, as it does the headings.</summary>
    private static Vector3 TurnedReach(Character c, float yaw) =>
        Quaternion.AngleAxis(UncountedTurn(yaw), Vector3.up) * ViewReach(c);

    private static float UncountedTurn(float yaw)
    {
        float turn = Mathf.DeltaAngle(AvatarPatches.BodyFacing.CountedRigYaw, yaw);
        return float.IsNaN(turn) ? 0f : turn;
    }

    /// <summary>The reach the stance counts with (<see cref="ArmsShift.Used"/>), or the pose's own without one.</summary>
    private Vector3 StanceReach(Character c) =>
        arms.Have
            ? new Vector3(arms.Used.X, 0f, arms.Used.Y)
            : TurnedReach(c, rig.Origin.eulerAngles.y);

    /// <summary>The room anchor's math: the absorb's cap and the placement (<see cref="RoomAnchorMath"/>).</summary>
    private readonly RoomAnchorMath roomAnchor = new();

    /// <summary>The eye anchor at the last absorb or placement, the start of this frame's travel.</summary>
    private Vector3 lastAbsorbAnchor;
    private bool haveAbsorbAnchor;

    /// <summary>The debt UpdateStance last measured: LateUpdate zeroes <see cref="StanceDebt"/> before AbsorbOwnTravel runs.</summary>
    private Vector3 shareDebt;

    /// <summary>The stick walk's level travel velocity (m/s, world) averaged over <see cref="ShareHeadingSeconds"/>: the
    /// heading the stick share absorbs along (<see cref="RoomAnchorMath.StickShareAlong"/>, held to the walk's travel
    /// past its furthest point toward the debt (<see cref="StickShareNet"/>)), so stride sway across the walk is never
    /// taken. Zero while the share is closed.</summary>
    private System.Numerics.Vector2 shareHeading;
    private const float ShareHeadingSeconds = 0.3f;

    /// <summary>The stick share's cap at the walk's furthest point toward the debt (#196).</summary>
    private readonly StickShareNet shareNet = new();

    /// <summary>This frame's rigid shifts (<see cref="RigidShift"/>), which the absorb leaves out of the travel.</summary>
    private Vector3 shiftedThisFrame;

    private float lastOriginYaw;
    private float lastOriginScale = 1f;

    /// <summary>
    /// The root latch, first on the follow chain: on the frame the root switches, the goal's level jump goes into
    /// a rigid shift and its vertical jump into k, so the view does not move; the switch logs both. A first-person
    /// placement starts a fresh latch, so a body placed on a climb rides the torso at once and one placed standing or lying
    /// the mass centre; the placement's own clear (<see cref="OnPlaced"/>) drops k. A switch while
    /// the body warps, or with a level jump over <see cref="JumpDistance"/>, is the warp's jump: it returns true, and the
    /// caller places the view on the body instead.
    /// </summary>
    private bool UpdateRootLatch(Character c, float dt)
    {
        if (c == null)
            return false;
        bool firstPerson = shownKind == ViewKind.FirstPerson;
        // A placement is rare (a recenter, a takeover's fade, a new character); a still shot's per-frame snap is not first person.
        if (snap && firstPerson)
            rootLatch = new RootLatch();
        bool wasTorso = rootLatch.OnTorso;
        if (
            !rootLatch.Update(dt, LatchUpright(c), c.data.currentRagdollControll)
            || snap
            || !firstPerson
        )
            return false;
        // Less the arms' shift, as the view followed it; the new root starts without one.
        var from = FirstPersonGoal(c, wasTorso) - ArmsOff;
        arms.Drop();
        var jump = FirstPersonGoal(c, rootLatch.OnTorso) - from;
        // The ledger reads the root's travel, which the switch just jumped: what it still owed counts as drawn.
        ledger.Settle();
        haveLedgerGoal = false;
        float level = new Vector2(jump.x, jump.z).magnitude;
        // TryCheckpoint off a climb drops control and warps in one frame (Character.cs:661-663), and until the game
        // has moved the body ViewCentre is the warp's target: holding that jump back read the head 2 m off the body and
        // warned far (#180).
        if (c.warping || level > JumpDistance)
        {
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"{Tag} root latch to the {(rootLatch.OnTorso ? "torso" : "mass centre")} with a warp: level {level:0.000} m, the view placed on the body"
                )
            );
            return true;
        }
        RootSwitchFrame = Time.frameCount;
        RootSwitchFrom = from;
        RigidShift(jump);
        rootLatch.Latch(-jump.y);
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"{Tag} root latch to the {(rootLatch.OnTorso ? "torso" : "mass centre")}: level {level:0.000} m shifted, {-jump.y:0.000} m latched, k {rootLatch.K:0.000} m"
            )
        );
        return false;
    }

    /// <summary><see cref="Upright"/> as the root latch reads it: the glider's airborne term waits out
    /// <see cref="HoldGate.GroundGrace"/>, so a one-tick ground drop (CharacterMovement.cs:757) never flips the root.
    /// Ragdoll control is the latch's own (<see cref="RootLatch.TumbleControl"/>, <see cref="RootLatch.ReturnControl"/>).</summary>
    private static bool LatchUpright(Character c)
    {
        var d = c.data;
        return !d.isClimbingAnything
            && d.currentClimbHandle == null
            && !(
                d.currentItem != null
                && d.currentItem.gliderHold
                && !d.isGrounded
                && d.sinceGrounded >= HoldGate.GroundGrace
            );
    }

    /// <summary>The first-person goal on the mass centre or the torso: the root at eye height,
    /// <c>root + up·(e.Y + k + CrouchLift)</c>. No forward or yaw term: the eyes' forward part is the room
    /// anchor's (<see cref="Place"/>), so a turn about the head moves no goal and a new eye model moves only the debt.</summary>
    private Vector3 FirstPersonGoal(Character c, bool onTorso) =>
        (onTorso ? ViewCentre(c) : ViewRoot(c))
        + Vector3.up * ((onTorso ? torsoEyes : massEyes).Offset.Y + rootLatch.K + rig.CrouchLift);

    /// <summary>
    /// A zero-debt placement: the room anchor goes where the player's neck lands on the body's neck at the body's
    /// own heading (<see cref="RigMath.ZeroDebtAnchor"/>), so D0 is zero for any headset yaw. The goal has no forward or
    /// yaw term, so the forward part lives here. Measured against <paramref name="goal"/>, the frame H reads, so a warp's
    /// re-placement under follow lag owes nothing either. During a stance push or its coast the neck lands where the walk
    /// will rest (<see cref="Locomotion.LocomotionInput.StanceRestAhead"/>): the absorb takes the rest of the walk, so no
    /// coast is left over as a fresh debt.
    /// </summary>
    private void Place(Character c, float yaw, Vector3 goal)
    {
        float bodyYaw = BodyHeading(c, yaw);
        var bodyForward = Quaternion.Euler(0f, bodyYaw, 0f) * Vector3.forward;
        var bodyNeck = BodyStance.BodyNeck(
            (
                BodyEye(c, bodyYaw)
                + Locomotion.LocomotionInput.StanceRestAhead
                // The stance owes D0 against the hips' neck (UpdateStance), so a placement while twisted lands there.
                + HeldTwist(bodyYaw, EyeLessNeck)
            ).N(),
            bodyForward.N(),
            HeadNeck.Offset,
            rig.Scale
        );
        roomAnchor.Recenter(
            RigMath.ZeroDebtAnchor(
                rig.Head.localPosition.N(),
                rig.Head.localRotation.N(),
                yaw,
                goal.N(),
                bodyNeck,
                HeadNeck.Offset,
                rig.Scale
            )
        );
        rig.RoomAnchor = roomAnchor.Anchor;
        OnPlaced();
    }

    /// <summary>What every zero-debt placement starts over: the view is on the body with nothing owed or latched, and its
    /// jump is no travel for the absorb. A stance walk under way coasts out as its own travel first.</summary>
    private void OnPlaced()
    {
        Locomotion.LocomotionInput.StancePlaced();
        Avatar.AvatarPatches.Pivot.DropQueued();
        ledger.Reset();
        haveLedgerGoal = false;
        rest.Reset();
        frameOwn = false;
        rootLatch.Clear();
        lastAbsorbAnchor = anchor;
        haveAbsorbAnchor = true;
        shareDebt = Vector3.zero;
        shareNet.Reset();
        shiftedThisFrame = Vector3.zero;
    }

    /// <summary>The pivot ledger: applied, not yet drawn, booked from the pivot's pieces.</summary>
    private readonly PivotLedger ledger = new();
    private System.Numerics.Vector2 ledgerBooked;
    private Vector3 ledgerGoal;
    private bool haveLedgerGoal;
    private Rigidbody ledgerItem;
    private Vector3 ledgerItemShift;

    /// <summary>
    /// The pivot ledger's step, on the follow chain after the goal: the part of the root's drawn level travel
    /// along L becomes a rigid shift, so the view stays still however Unity draws a pivot piece; 0.1 s after the last
    /// piece what the body has not shown is dropped, with a line past 0.005 m. Off the body (<paramref name="draw"/>
    /// false, a placement among them) the ledger books nothing and starts over. On a frame where the welded item
    /// changes, the travel leaves the item out: the weld adding or dropping its mass moves the root with no body travel
    /// (vr.315 I15: a 0.08 m grip snap booked and then dropped, #169).
    /// </summary>
    private void DrawPivot(Character c, Vector3 goal, bool draw)
    {
        var applied = AvatarPatches.BodyFacing.Applied;
        var total = new System.Numerics.Vector2(applied.x, applied.z);
        var fresh = total - ledgerBooked;
        ledgerBooked = total;
        if (!draw)
        {
            ledger.Reset();
            haveLedgerGoal = false;
        }
        else
        {
            if (fresh != System.Numerics.Vector2.Zero)
                ledger.Book(fresh, AvatarPatches.BodyFacing.LastPieceAt);
            ViewRoot(c);
            var itemShift = rootLatch.OnTorso ? Vector3.zero : rootItemShift;
            var travel = haveLedgerGoal ? goal - ledgerGoal : Vector3.zero;
            // Identity, not Unity's ==: a destroyed item that leaves the weld is still a change.
            if (haveLedgerGoal && !ReferenceEquals(rootItem, ledgerItem))
                travel -= itemShift - ledgerItemShift;
            ledgerGoal = goal;
            haveLedgerGoal = true;
            ledgerItem = rootItem;
            ledgerItemShift = itemShift;
            var rigid = ledger.Draw(
                new System.Numerics.Vector2(travel.x, travel.z),
                Time.time,
                out float dropped
            );
            if (rigid != System.Numerics.Vector2.Zero)
                RigidShift(new Vector3(rigid.X, 0f, rigid.Y));
            if (dropped > 0f)
            {
                StanceCounters.CountPivotDrop(dropped);
                if (dropped > 0.005f)
                    Plugin.Log.LogInfo(
                        System.FormattableString.Invariant(
                            $"{Tag} pivot ledger dropped {dropped:0.000} m the body did not show {PivotLedger.DropAfter:0.0} s after its last piece"
                        )
                    );
            }
        }
        var outstanding = ledger.Outstanding;
        PivotDrawn = new Vector3(total.X - outstanding.X, 0f, total.Y - outstanding.Y);
    }

    /// <summary>
    /// A rigid shift: the eye anchor, the view hold's held point and the room anchor move by one level world
    /// vector in the same frame, so the view does not move, the follow sees no lag, the hold neither holds nor releases,
    /// and the own-travel absorb leaves it out. For the root latch's level jump and the pivot ledger's drawn pieces.
    /// </summary>
    internal void RigidShift(Vector3 shift)
    {
        shift.y = 0f;
        anchor += shift;
        viewHold.Shift(shift.N());
        rig.RoomAnchor += RigMath.RoomDelta(shift.N(), rig.Origin.eulerAngles.y, rig.Scale);
        shiftedThisFrame += shift;
    }

    /// <summary>
    /// The own-travel absorb: the eye anchor's level travel since the last frame, less this frame's rigid shifts,
    /// goes into the room anchor while player.locomotion says it is PeakXR's own (<see cref="Locomotion.LocomotionInput.OwnTravel"/>:
    /// the walk, its coast to a stop, the body's shift under the head's turn or look down), under the absorb's cap
    /// (<see cref="RoomAnchorMath.Absorb"/>), so the origin placed right after carries no frame of it (0.02-0.04 m
    /// as a coast outlived the walk's settle). An impulse keeps it all in the view; under a steady force only the own
    /// share along the push is taken. While the stick walks the body on its feet instead, the stick share
    /// (<see cref="RoomAnchorMath.StickShareAlong"/>, held to the walk's travel past its furthest point toward the debt
    /// (<see cref="StickShareNet"/>)) takes the part of the travel less w·dt that carries the
    /// body along the walk's own heading (<see cref="shareHeading"/>) into <see cref="StanceDebt"/>, so the walk itself
    /// closes the offset with no glide and sway across the walk stays in the view; never through a shove, an
    /// impulse (<see cref="Locomotion.LocomotionInput.PivotHeldOff"/>), a slide or steep or moving ground
    /// (<see cref="Locomotion.LocomotionInput.SlideOrGround"/>), whose travel stays in the view.
    /// </summary>
    private void AbsorbOwnTravel(Character c, float yaw)
    {
        var travel = anchor - lastAbsorbAnchor - shiftedThisFrame;
        bool had = haveAbsorbAnchor;
        lastAbsorbAnchor = anchor;
        haveAbsorbAnchor = true;
        shiftedThisFrame = Vector3.zero;
        bool walking = Locomotion.LocomotionInput.StickWalking;
        TraceStickWalk(walking);
        if (!had || !headTracked)
        {
            shareHeading = System.Numerics.Vector2.Zero;
            shareNet.Reset();
            return;
        }
        var level = new System.Numerics.Vector2(travel.x, travel.z);
        var own = Locomotion.LocomotionInput.OwnTravel(level, Time.deltaTime);
        string why = own != System.Numerics.Vector2.Zero ? "own motion" : StickShareWhy(c);
        bool stick = why == null;
        float alpha = 0f;
        if (!stick)
        {
            shareHeading = System.Numerics.Vector2.Zero;
            shareNet.Reset();
        }
        else
        {
            float dt = Time.deltaTime;
            var t = level - Locomotion.LocomotionInput.SteadyW * dt;
            if (dt > 0f)
                shareHeading = System.Numerics.Vector2.Lerp(
                    shareHeading,
                    t / dt,
                    ExpSmooth.Factor(1f / ShareHeadingSeconds, dt)
                );
            // shortcut: the cap lives as long as the share heading, so a gate that flickers (ground near the slope limit) restarts it; track the walk edge instead if the vr.309 family shows the share past net travel again.
            own = shareNet.Take(
                new System.Numerics.Vector2(shareDebt.x, shareDebt.z),
                t,
                shareHeading
            );
            float tl = t.Length();
            alpha = tl > 1e-6f ? own.Length() / tl : 0f;
        }
        if (
            walking
            && !string.Equals(why ?? "on", stickShareLogged, System.StringComparison.Ordinal)
        )
            TraceStickShare(c, why, alpha, own, shareDebt);
        if (own == System.Numerics.Vector2.Zero)
            return;
        var delta = RigMath.RoomDelta(
            new System.Numerics.Vector3(own.X, 0f, own.Y),
            yaw,
            rig.Scale
        );
        var ra0 = rig.RoomAnchor;
        roomAnchor.Anchor = rig.RoomAnchor;
        bool absorbed = roomAnchor.Absorb(delta, Time.unscaledDeltaTime);
        if (absorbed && stick)
            StanceCounters.CountStickAbsorb(own);
        // Under a black fade the view takes it unseen: no jump to report.
        if (!absorbed && UI.Common.FadeView.Alpha < FadeCut.BlackLevel)
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"{Tag} kept out of the room anchor: {delta.Length():0.000} m in {Time.unscaledDeltaTime * 1000f:0} ms, {(stick ? "stick walk" : "own motion")}, the view takes it"
                )
            );
        rig.RoomAnchor = roomAnchor.Anchor;
        var d = rig.RoomAnchor - ra0;
        if (LastViewStep.Frame == Time.frameCount)
            LastViewStep.Absorbed =
                RigMath.RotateYaw(yaw, new System.Numerics.Vector3(d.X, 0f, d.Y)).U() * rig.Scale;
    }

    /// <summary>Why the stick share is closed this frame, null when the stick walks the body on its feet: the
    /// stick past 0.1 or its coast (<see cref="Locomotion.LocomotionInput.StickWalking"/>), upright, grounded within
    /// 0.25 s, not climbing, carried or on a handle (<see cref="Upright"/>), no shove or impulse holding the pivot off,
    /// and no slide or steep or moving ground (<see cref="StickShareGate"/>): it is the
    /// player's own stick. The stance walk's own input never counts: that travel is own.</summary>
    private static string StickShareWhy(Character c)
    {
        var d = c.data;
        return StickShareGate.Why(
            Locomotion.LocomotionInput.StickWalking,
            StanceWalking,
            Upright(c),
            d.isGrounded || d.sinceGrounded < 0.25f,
            d.carrier != null,
            Locomotion.LocomotionInput.PivotHeldOff,
            Locomotion.LocomotionInput.SlideOrGround
        );
    }

    /// <summary>The stick share's last traced reason ("on" while open), "" outside a stick walk.</summary>
    private static string stickShareLogged = "";

    private static bool stickShareWalking;

    /// <summary><see cref="StanceCounters.StickAbsorbed"/> when the stick walk began.</summary>
    private static float stickAbsorbed0;

    /// <summary>Reason lines this stick walk: ground near the walkable limit or a hop flips the gate every few
    /// frames, so a walk logs at most <see cref="StickShareMaxLines"/>.</summary>
    private static int stickShareLines;

    private const int StickShareMaxLines = 10;

    /// <summary>The stick share's lines print only while the self-test traces or in debug mode, like the lean's
    /// (<see cref="TraceLeanUntil"/>): every walk in play would otherwise log.</summary>
    private static bool StickShareTraced =>
        Time.unscaledTime < TraceLeanUntil || Diagnostics.DebugLog.Verbose;

    /// <summary>One line per stick walk with the metres the share took, so a walk that never absorbs
    /// does not go unseen.</summary>
    private static void TraceStickWalk(bool walking)
    {
        if (walking == stickShareWalking)
            return;
        stickShareWalking = walking;
        stickShareLogged = "";
        stickShareLines = 0;
        if (walking)
        {
            stickAbsorbed0 = StanceCounters.StickAbsorbed;
            return;
        }
        if (!StickShareTraced)
            return;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"{Tag} stick share took {StanceCounters.StickAbsorbed - stickAbsorbed0:0.000} m over the walk"
            )
        );
    }

    /// <summary>The stick share's reason on each change through a stick walk, with the terms that close it: the slope
    /// and the game's slide clock read only on these edge frames.</summary>
    private static void TraceStickShare(
        Character c,
        string why,
        float alpha,
        System.Numerics.Vector2 own,
        Vector3 debt
    )
    {
        if (!StickShareTraced || stickShareLines >= StickShareMaxLines)
            return;
        stickShareLines++;
        stickShareLogged = why ?? "on";
        var inputs = AvatarPoseDriver.GateInputs(c);
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"{Tag} stick share {stickShareLogged}: stick {Locomotion.LocomotionInput.StickMove:0.00}{(Locomotion.LocomotionInput.StickCoasting ? " (coast)" : "")}, debt {new Vector2(debt.x, debt.z).magnitude:0.000} m, alpha {alpha:0.00}, slope {inputs.SlopeDeg:0} deg of {inputs.MaxSlopeDeg:0}, since slide {inputs.SinceFallSlide:0.00} s, own {own.Length():0.000} m"
            )
        );
    }

    /// <summary>
    /// The stance (<see cref="BodyStance"/>), on the view just placed: <see cref="StanceDebt"/> is the head's neck
    /// (<see cref="HeadNeck"/>) less the body's neck behind its unbent eyes at its own heading (<see cref="BodyEye"/>;
    /// the body turns about its mass centre with the eyes 0.24 m ahead, Character.SetRotation, Character.cs:1583-1586,
    /// on <see cref="Avatar.AvatarPatches.BodyFacing"/>'s heading), less the step back while looking down beyond what
    /// the body's eyes already lead its mass centre by (<see cref="BodyStance.StepBack(float, float)"/>, never below 0).
    /// Measured, not added up from the view's shifts, so a turn in the room, a snap or smooth turn, a step, a lean
    /// and the look-down all count. player.locomotion walks it off; the lean bends for it meanwhile
    /// (<see cref="LeanOffset"/>), except for the step back and the rest a walk or a refused chord left.
    /// </summary>
    private void UpdateStance(Character c, float yaw, Vector3 lag)
    {
        float bodyYaw = BodyHeading(c, yaw);
        var bodyForward = Quaternion.Euler(0f, bodyYaw, 0f) * Vector3.forward;
        var eye = BodyEye(c, bodyYaw);
        var view = rig.Head.position;
        // H is the head as the body's frame sees it (the view less follow lag and the view hold; while PeakXR's
        // own motion holds the view still and until its lag catches up, the view hold only, BodyStance.OwnFrame), N its
        // neck, S the body's; a head turning, pitching or rolling on the neck moves neither, so it owes nothing.
        frameOwn = BodyStance.OwnFrame(
            Locomotion.LocomotionInput.OwnNow,
            frameOwn,
            lag.N(),
            ViewHeld.N()
        );
        var head = BodyStance.FrameHead(view.N(), lag.N(), ViewHeld.N(), frameOwn);
        var headRot = rig.Head.rotation.N();
        // S less the view's own neck (lag included): how far the drawn body stands off the player, whatever the follow
        // lag or the view hold.
        var viewDebt = BodyStance.NeckDebt(
            view.N(),
            headRot,
            eye.N(),
            bodyForward.N(),
            HeadNeck.Offset,
            rig.Scale
        );
        // The held twist W: the chest turned over still hips swings the neck point round the spine, and the pieces
        // follow the hips (Pivot.Shift), so a glance moves no foot; the lean bends the chest back by the swing
        // (AvatarPoseDriver.ApplyTorsoTwist), so the body's neck stays the hips' one. T and H at this frame's rig yaw:
        // the twist is the same after a rig turn, where StepHips misses one the next step has not counted yet.
        float eyeLessNeck = EyeLessNeck;
        var held = HeldTwist(bodyYaw, eyeLessNeck);
        BodyFromView = new Vector3(-viewDebt.X, 0f, -viewDebt.Z) + held;
        var twistDriver = AvatarPoseDriver.Of(c);
        // What the lean left is the last physics step's: a rig turn no step has counted yet turns it with the body.
        float uncountedTurn = Mathf.DeltaAngle(AvatarPatches.BodyFacing.CountedRigYaw, yaw);
        ChestFromView =
            BodyFromView
            + (
                twistDriver != null && !float.IsNaN(uncountedTurn)
                    ? Quaternion.AngleAxis(uncountedTurn, Vector3.up) * twistDriver.TwistSwingLeft
                    : Vector3.zero
            );
        // On a wall, rope or vine, or carried, the body faces its hold, not the look (Character.SetRotation,
        // Character.cs:1569-1586): nothing to step under. Before the first eye sample the eyes are a guess, which the
        // sample then replaces behind a blink: no walk on the guess.
        bool stands = !c.data.isClimbingAnything && c.data.carrier == null && massEyes.Have;
        float back = stands ? BodyStance.StepBack(c.data.lookValues.y, EyesAhead(c)) : 0f;
        // D0 is owed against the hips' neck: the held twist is no step to walk (the lean takes its swing).
        var d0 =
            BodyStance
                .NeckDebt(head, headRot, eye.N(), bodyForward.N(), HeadNeck.Offset, rig.Scale)
                .U() - held;
        d0 -= PivotTerms(c, yaw, head, stands, d0, eyeLessNeck);
        HeadOffBodyDebt = d0.magnitude / Mathf.Max(rig.Scale, 0.01f);
        HeadOffBody = stands ? d0 : Vector3.zero;
        StanceDebt = HeadOffBody - bodyForward * back;
        StanceDebtYaw = yaw;
        StancePlaceRefused = AvatarPatches.Pivot.PlaceRefused;
        shareDebt = StanceDebt;
        // The lean never bends for the step back (the skip); a glance or a turned head on the neck owes no debt, so it
        // bends nothing either (the head bone turns on its own neck).
        var skip = BodyStance.LeanSkip(StanceDebt.N(), bodyForward.N(), back).U();
        // The chord a closed gate will refuse stays out: the lean subtracts it as rest already (pivotRefusing).
        UpdateRest(stands, yaw, d0 - skip - pivotRefusing);
        float dt = Time.unscaledDeltaTime;
        // A walker is upright: the stick or the stance walk moving the body fades the lean (walkFade; vr.395: the
        // head trailing the step read as a 10.6 degree lean).
        walkFade = BodyStance.WalkFade(
            walkFade,
            !Locomotion.LocomotionInput.StickIdle,
            StanceWalking,
            dt
        );
        // The limit eases down while the player's neck walks away in the room, which the walk is about to close; the lean
        // only shrinks then (#97, vr.396: 0.41 m owed, 24 degrees).
        var neck = HeadNeck.Point(
            VRInput.HeadPosition.N(),
            VRInput.HeadRotation.N(),
            HeadNeck.Offset,
            1f
        );
        NeckRoomSpeed = headMotion.Update(new System.Numerics.Vector3(neck.X, 0f, neck.Z), dt);
        // The rest a refused chord is about to leave: the step will refuse the provisional pivot a closed gate holds back.
        var kept = rest.Now.U();
        var free = d0 - skip - kept - pivotRefusing;
        float bent = new Vector2(free.x, free.z).magnitude;
        leanLimit = BodyStance.LeanLimit(
            leanLimit,
            Locomotion.LocomotionConfig.LeanRadius * rig.Scale,
            BodyStance.WalkLeanLimit * rig.Scale,
            NeckRoomSpeed,
            float.IsNaN(leanLimit) ? bent : Mathf.Min(bent, leanLimit),
            dt
        );
        LeanOffset = BodyStance
            .LeanOffset(d0.N(), skip.N(), (kept + pivotRefusing).N(), leanLimit, walkFade)
            .U();
        // Read at the neck: a pitch about the neck lowers the eyes, not the body. Reading the eyes stooped the
        // body 0.10 m at a -45 degree look-down, and the slip landed in the debt (vr.273).
        LeanRise =
            HeadNeck.Rise((view - lag).N(), headRot, HeadNeck.Offset, rig.Scale, eye.y)
            - rig.CrouchLift;
    }

    /// <summary>
    /// The rest offset (<c>rest</c>) on this frame's <paramref name="free"/> (D0 less the skip and
    /// the chord a closed gate is about to refuse, which the refusal adds once the step books it): turned
    /// with the kept part by each rig turn, plus each chord and piece the pivot refused, set whole when a walk rests or
    /// runs out of pushes, then taken as far as the debt reaches (<see cref="RestOffset"/>). It turns on the frame the
    /// rig does (<paramref name="yaw"/>), not on the step that counts it, as the provisional pivot turns D0 then (I17).
    /// Off its feet (climbing, carried, before the first eye sample) the body owes no walk and keeps no rest.
    /// </summary>
    private void UpdateRest(bool stands, float yaw, Vector3 free)
    {
        var refused = AvatarPatches.Pivot.Queue.Refused;
        int rests = Locomotion.LocomotionInput.StanceRests;
        float turn = Mathf.DeltaAngle(restYaw, yaw);
        var newlyRefused = new Vector3(refused.X - restRefused.X, 0f, refused.Y - restRefused.Y);
        bool rested = rests != restWalks;
        restYaw = yaw;
        restRefused = refused;
        restWalks = rests;
        // The totals run on across characters and scenes: only what changes from the first read on counts.
        bool seeded = restSeeded;
        restSeeded = true;
        if (!stands || !seeded)
        {
            rest.Reset();
            return;
        }
        rest.Update(
            free.N(),
            rested,
            turn,
            Locomotion.LocomotionInput.StanceStart,
            newlyRefused.N(),
            Locomotion.LocomotionInput.StanceStands
        );
    }

    /// <summary><c>rest</c>: the leftover the lean leaves out (<see cref="UpdateRest"/>), level world; 0 at a
    /// placement.</summary>
    private readonly RestOffset rest = new();
    private float restYaw;
    private System.Numerics.Vector2 restRefused;
    private int restWalks;
    private bool restSeeded;

    /// <summary>The provisional pivot a closed gate will refuse at the next physics step: the lean counts
    /// it as rest already, so the chord bends nothing between the snap and that step.</summary>
    private Vector3 pivotRefusing;

    /// <summary>The walk fade (<see cref="BodyStance.WalkFade"/>).</summary>
    private float walkFade = 1f;

    /// <summary>The eye model's forward term less the neck's level offset (m): the body's neck ahead of the trunk's mass
    /// centre (or the torso), which no arm moves.</summary>
    private float EyeLessNeck => RootEyes.Offset.X + HeadNeck.Offset.Z * rig.Scale;

    /// <summary>How far (m) the eyes stand ahead of the root the body turns about, with the arms where they are.</summary>
    private float EyesAhead(Character c) =>
        rootLatch.OnTorso ? torsoEyes.Offset.X : MassEyesAhead(c);

    private float MassEyesAhead(Character c) =>
        massEyes.Offset.X - RigMath.EyeOffset(StanceReach(c).N(), default, BodyHeading(c, 0f)).X;

    /// <summary>The held twist W (<see cref="BodyPivot.HeldTwist"/>) at the chest heading <paramref name="bodyYaw"/>,
    /// level world; zero while the model is off.</summary>
    private static Vector3 HeldTwist(float bodyYaw, float eyeLessNeck)
    {
        var w = BodyPivot.HeldTwist(bodyYaw - AvatarPatches.BodyFacing.Twist, bodyYaw, eyeLessNeck);
        return new Vector3(w.X, 0f, w.Y);
    }

    /// <summary>
    /// P and L in the stance, what D0 leaves out of <paramref name="drawnDebt"/> (the neck less the
    /// drawn body's, the held twist already out), the body standing where the pivot puts it: the queued P, L, and the
    /// provisional pivot, the rig turn no physics step has counted yet
    /// (<see cref="Avatar.AvatarPatches.BodyFacing.CountedRigYaw"/>) from the debt before that turn, so a snap moves no
    /// debt between its Update and the step. The provisional part is queued only while the gate was last open, as a
    /// closed one refuses it. Publishes <see cref="Pivot"/> and <see cref="PivotOwed"/>.
    /// </summary>
    private Vector3 PivotTerms(
        Character c,
        float yaw,
        System.Numerics.Vector3 head,
        bool stands,
        Vector3 drawnDebt,
        float eyeLessNeck
    )
    {
        var facing = AvatarPatches.BodyFacing.Pending;
        var queued = new Vector3(
            facing.x + ledger.Outstanding.X,
            0f,
            facing.z + ledger.Outstanding.Y
        );
        var debt = drawnDebt - queued;
        // Before the uncounted turn, as the root: the step that counts it turns them.
        var reach = rootLatch.OnTorso
            ? Vector3.zero
            : Quaternion.AngleAxis(-UncountedTurn(yaw), Vector3.up) * StanceReach(c);
        var root = (rootLatch.OnTorso ? ViewCentre(c) : ViewRoot(c)) + queued;
        var r = new System.Numerics.Vector2(root.x, root.z);
        var h = new System.Numerics.Vector2(head.X, head.Z);
        float uncounted = Mathf.DeltaAngle(AvatarPatches.BodyFacing.CountedRigYaw, yaw);
        // The debt before the uncounted turn: the head's neck turned back about the head, the body's heading with it.
        var away = new System.Numerics.Vector2(debt.x, debt.z) + r - h;
        var before = YawMath.Rotate(away, -uncounted) - (r - h);
        bool valid = stands && !float.IsNaN(AvatarPatches.BodyFacing.Heading);
        float start = Locomotion.LocomotionInput.StanceStart;
        Pivot = new PivotInputs
        {
            Valid = valid,
            Root = r,
            Head = h,
            Debt = before,
            EyeLessNeck = eyeLessNeck,
            Reach = YawMath.Rotate(
                new System.Numerics.Vector2(reach.x, reach.z),
                -AvatarPatches.BodyFacing.StepHips
            ),
            Start = start,
        };
        var provisional = valid
            ? BodyPivot.RigShift(uncounted, r, h, before, start)
            : System.Numerics.Vector2.Zero;
        var p = new Vector3(provisional.X, 0f, provisional.Y);
        bool open = AvatarPatches.BodyFacing.GateOpen;
        pivotRefusing = open ? Vector3.zero : p;
        PivotOwed = queued + (open ? p : Vector3.zero);
        return PivotOwed;
    }

    /// <summary>H takes only the view hold out (<see cref="BodyStance.OwnFrame"/>).</summary>
    private bool frameOwn;

    /// <summary>The lean limit eased for walking (<see cref="BodyStance.LeanLimit"/>).</summary>
    private float leanLimit = float.NaN;

    /// <summary>The player's neck's level speed in the room (<see cref="NeckRoomSpeed"/>).</summary>
    private readonly LeanMotion headMotion = new();

    /// <summary>Self-test (vr.16): one line per frame of eye, rig and body yaw, torso and the eye model's forward offset.</summary>
    private void TraceTurn(Character c)
    {
        if (Time.unscaledTime >= TraceTurnsUntil || c == null)
            return;
        var eye = rig.Head.position;
        var torso = c.Center;
        // The hips' own heading: rigCreator stands that way only inside the physics tick (#376).
        float bodyYaw = AvatarPatches.BodyFacing.StepHips;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"{Tag} turn f{Time.frameCount} eye ({eye.x:0.000},{eye.z:0.000}) rig {rig.Origin.eulerAngles.y:0.0} body {bodyYaw:0.0} torso ({torso.x:0.000},{torso.z:0.000}) offset {EyesAhead(c):0.000} view-hold {viewHoldWhy ?? "on"} {viewHold.Offset:0.000}"
            )
        );
    }

    /// <summary>
    /// The head can lean up to 1 m from a blocked body before room-scale recenters, so it can enter rock or a wall.
    /// Then the view fades to black and the camera stays on the body's side of the surface; the game's interact,
    /// thorn and climb-start rays start at the camera (Interaction.cs:204, :158, CharacterClimbing.cs:556), so a
    /// VR player cannot see, grab or climb through geometry. The chase view does the same against the watched
    /// body, and when its anchor still trails behind the rock it is re-placed (in front of it) behind a blink.
    /// After a jump (<see cref="EyeGuard"/>: warp, revive, segment jump, spawn, new takeover view) an eye found
    /// inside rock also holds black, without moving the view, until the body settles out of it.
    /// </summary>
    private void CheckHeadInWall(Character c, float dt)
    {
        headBlocked = false;
        bool chase = shownKind == ViewKind.ThirdPerson;
        bool onBody = shownKind == ViewKind.FirstPerson || shownKind == ViewKind.FollowFirstPerson;
        var watched = shownTarget != null ? shownTarget : c;
        // Spawns land while the loading screen still shows (yieldForCharacterSpawn): watch from when it lifts.
        bool loading = LoadingScreenHandler.loading;
        if (wasLoading && !loading && c != null)
            eyeGuard.Arm();
        wasLoading = loading;
        bool live = c != null && !rig.OriginOverride && headTracked && !loading;
        // A dead body is parked out of the world (Character.DeathPos, Character.cs:560): nothing to test against.
        bool chaseLive = chase && watched != null && !watched.data.dead;
        if (live && (shownKind == ViewKind.FirstPerson || chaseLive))
        {
            // The view stands at ViewCentre, a warp's target until the game has moved the body: read from
            // Center, the whole way back lay between them and every long warp went black with the wall cue's note (#358).
            var from = ViewCentre(chase ? watched : c);
            if (
                Physics.Linecast(
                    from,
                    rig.Head.position,
                    out var hit,
                    HelperFunctions.terrainMapMask,
                    QueryTriggerInteraction.Ignore
                )
            )
            {
                headBlocked = true;
                blockedEye = Vector3.MoveTowards(hit.point, from, WallMargin);
            }
        }
        if (chase)
        {
            // A body tumbling past boulders or a climber on a ledge passes behind rock for a moment all the time:
            // only a lasting block hides the view, and a trailing view re-places at most once per interval.
            if (
                chaseBlock.Update(dt, headBlocked, Vector3.Distance(anchor, lastGoal) > ChaseMargin)
            )
                takeover.Blink();
            headBlocked = chaseBlock.Blocked;
        }
        else
        {
            chaseBlock.Update(dt, false, false);
        }
        bool wasBlack = eyeGuard.Black;
        var eye = EyePosition();
        Collider rock = null;
        bool inside = live && (onBody || chase) && eyeGuard.Watching && EyeInside(eye, out rock);
        eyeGuard.Update(dt, inside);
        if (eyeGuard.Black != wasBlack)
            Plugin.Log.LogInfo(
                eyeGuard.Black
                    ? $"{Tag} Eye inside rock after a jump ({shownKind}): holding black; eye {eye}, in {(rock != null ? rock.name + " (" + LayerMask.LayerToName(rock.gameObject.layer) + ")" : "?")}"
                : inside
                    ? $"{Tag} Eye still inside rock after {eyeGuard.MaxHoldSeconds:0} s: view back anyway"
                : $"{Tag} Eye clear of rock: view back"
            );
        if (headBlocked || eyeGuard.Black)
            VRFade.Set(wallFadeOwner, 1f);
        else
            VRFade.Clear(wallFadeOwner);
        // Say why it is black: toward the body is open space for a head leaned into rock; the chase view and the
        // eye guard clear by themselves, so they get the ring alone.
        bool leaned = headBlocked && !chase && c != null;
        wallCue.Show(
            rig.Head,
            rig.HeadCamera != null ? rig.HeadCamera.transform : null,
            headBlocked || eyeGuard.Black,
            leaned ? ViewCentre(c) - rig.Head.position : Vector3.zero
        );
    }

    /// <summary><paramref name="to"/>, or pulled toward <paramref name="from"/> to stop <see cref="ChaseMargin"/>
    /// short of rock between them.</summary>
    private static Vector3 ClearChase(Vector3 from, Vector3 to) =>
        Physics.Linecast(
            from,
            to,
            out var wall,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        )
            ? RigMath.PullIn(from.N(), to.N(), wall.distance, ChaseMargin).U()
            : to;

    /// <summary>Where the player's calibrated eyes go this frame, and how the anchor follows it.</summary>
    private bool TryGoal(Character c, float yaw, out Vector3 goal, out float rate, out float maxLag)
    {
        rate = BodySmoothing;
        maxLag = MaxBodyLag;
        goal = anchor;
        var target = shownTarget != null ? shownTarget : c;
        switch (shownKind)
        {
            case ViewKind.FirstPerson:
                if (c == null)
                    return false;
                goal = FirstPersonGoal(c, rootLatch.OnTorso);
                return true;
            case ViewKind.FollowFirstPerson:
                if (target == null)
                    return false;
                goal = BodyEye(target, yaw);
                return true;
            case ViewKind.ThirdPerson:
                if (target == null)
                    return false;
                float distance = CameraFeature.ThirdPersonDistance.Value;
                goal = RigMath
                    .ThirdPersonPoint(
                        ViewCentre(target).N(),
                        yaw,
                        distance,
                        CameraFeature.ThirdPersonHeight.Value
                    )
                    .U();
                // Rock between the body and the chase point: the point comes in front of it, so a view re-placed
                // behind a fade (CheckHeadInWall) never lands inside the rock. Pulled in to the body (a wall at its
                // back), it rises above the body instead, so the view never sits inside the watched character.
                rawGoal = goal;
                var from = ViewCentre(target);
                goal = ClearChase(from, goal);
                if (Vector3.Distance(from, goal) < ChaseMinDistance)
                    goal = ClearChase(
                        from,
                        from + Vector3.up * Mathf.Max(ChaseMinDistance, distance)
                    );
                rate = CameraFeature.ThirdPersonFollow.Value;
                maxLag = -1f;
                // A still or slow view that lost the body re-places itself behind a fade.
                if (!snap && Vector3.Distance(anchor, goal) > Mathf.Max(4f, 3f * distance))
                    takeover.Blink();
                return true;
            default:
                if (FollowCutscene && staticSource != null)
                {
                    goal = staticSource.position;
                    rate = CutsceneFollowRate;
                    maxLag = -1f;
                    return true;
                }
                // A still viewpoint: when the shot cuts or travels away, fade and re-place it.
                if (staticSource != null)
                {
                    var p = staticSource.position;
                    if (
                        RigMath.ReplaceStillView(
                            Vector3.Distance(p, staticSourceLast),
                            Vector3.Distance(p, staticPoint),
                            Time.unscaledTime - staticSince
                        )
                    )
                        takeover.Blink();
                    staticSourceLast = p;
                }
                goal = staticPoint;
                snap = true;
                return true;
        }
    }

    /// <summary>
    /// At black, turn the tracking space so the player faces where the cutscene camera looks (only yaw: the
    /// horizon stays level), and turn it back when the view returns to the body, so the character's heading
    /// is the same as before the shot.
    /// </summary>
    private void FaceStaticView(Transform source)
    {
        if (shownKind == ViewKind.Static && source != null)
        {
            if (!haveSavedYaw)
            {
                savedYaw = rig.Origin.eulerAngles.y;
                haveSavedYaw = true;
            }
            var fwd = source.forward;
            var hmd = rig.Head.localRotation * Vector3.forward;
            if ((fwd.x * fwd.x + fwd.z * fwd.z) > 1e-4f && (hmd.x * hmd.x + hmd.z * hmd.z) > 1e-4f)
            {
                float yaw = RigMath.RecenterYaw(
                    Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg,
                    Mathf.Atan2(hmd.x, hmd.z) * Mathf.Rad2Deg
                );
                SetRigYaw(yaw);
            }
            return;
        }
        if (shownKind != ViewKind.Static && haveSavedYaw)
        {
            SetRigYaw(savedYaw);
            haveSavedYaw = false;
        }
    }

    /// <summary>A rig-yaw write that is no player turn (a recenter, a takeover's restore, a static view's face and
    /// restore): the body's heading stays where it is in the world and no pivot is queued.</summary>
    private void SetRigYaw(float yaw)
    {
        float before = rig.Origin.eulerAngles.y;
        rig.Origin.rotation = Quaternion.Euler(0f, yaw, 0f);
        Avatar.AvatarPatches.Pivot.Rebase(before, yaw);
    }

    private readonly ViewHold viewHold = new();

    /// <summary>A deliberate recenter's placement: re-arm the view hold while the screen is black (#290).</summary>
    private bool holdAtOnce;
    private readonly ViewHeight viewHeight = new();
    private readonly PivotDrift pivotDrift = new();
    private ViewHoldInputs viewHoldIn;
    private float groundY = float.NaN;
    private float sinceWalk = float.PositiveInfinity;

    /// <summary>The terrain under the feet (<see cref="FeetMid"/>), NaN without any within reach: what
    /// <see cref="ViewHeight"/> keeps the view's height over. A lean leaves the feet planted; under the hip, which a
    /// bend slides back, the ray read 0.127 m of sand in vr.45's leans and the view followed it (#107, run 15). While
    /// the height holds, the feet less the pivot's swing (<see cref="PivotDrift"/>): a head turned in place moved them
    /// 0.3 m up the sand in b54's vr.45b. Traced.</summary>
    private float GroundUnder(Character c)
    {
        var feet = FeetMid(c);
        var drift = pivotDrift.Update(
            new System.Numerics.Vector2(feet.x, feet.z),
            viewHeight.Holding,
            RigMath.MovesTheFeet(false, Time.time - AvatarPatches.BodyFacing.LastPieceAt),
            StanceWalking
        );
        GroundDrift = new Vector3(drift.X, 0f, drift.Y);
        groundY = Physics.Raycast(
            feet - GroundDrift + Vector3.up * 0.3f,
            Vector3.down,
            out var hit,
            3f,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        )
            ? hit.point.y
            : float.NaN;
        return groundY;
    }

    private int groundJumpsUnlogged;
    private float groundJumpLoggedAt = float.NegativeInfinity;

    /// <summary>A ground ray jump that released <see cref="ViewHeight"/> (#242), at most twice a second with how many
    /// went since: a ray on a ledge's edge can flicker every frame.</summary>
    private void LogGroundJump()
    {
        groundJumpsUnlogged++;
        if (Time.unscaledTime - groundJumpLoggedAt < 0.5f)
            return;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[rig.camera] view height released f{Time.frameCount}: the ground under the feet moved {viewHeight.Jump:0.000} m in one frame, to {groundY:0.000} m ({groundJumpsUnlogged} since the last line)"
            )
        );
        groundJumpLoggedAt = Time.unscaledTime;
        groundJumpsUnlogged = 0;
    }

    /// <summary><see cref="ViewHeight"/>'s gate: the body is free as for the lean (grounded, upright, not carried,
    /// sliding, bouncing or in water), with no move input but the stance walk's, no jump, no outside force and no
    /// crouch (the game's, or the physical crouch's lift): those move the body for real and the view goes with it.</summary>
    private bool ViewHeightOpen(Character c)
    {
        var inputs = AvatarPoseDriver.GateInputs(c);
        inputs.MoveInput &= !StanceWalking;
        return HoldGate.Free(inputs)
            && !viewHoldIn.Jumping
            && !viewHoldIn.Outside
            && !c.data.isCrouching
            && rig.CrouchLift <= 0f;
    }

    /// <summary>This frame's closed <see cref="ViewHoldGate"/>, or null while the view holds. Traced.</summary>
    private string viewHoldWhy;

    private readonly LeanMotion leanMotion = new();

    /// <summary>The local body for <see cref="ViewHoldGate"/>: the lean's body gate (grounded, upright, no stick,
    /// not carried, swimming, warping, sliding or bouncing), how fast the lean moves the eyes, the speed of what the
    /// view rides (<see cref="ViewVelocity"/>, so waving the arms releases nothing), a jump, a room-scale walk. Only this player's view reads it; the body and what peers see are untouched.</summary>
    private ViewHoldInputs ViewHoldNow(Character c, float dt)
    {
        var d = c.data;
        var driver = AvatarPoseDriver.Of(c);
        return viewHoldIn = new ViewHoldInputs
        {
            BodyFree = HoldGate.Free(AvatarPoseDriver.GateInputs(c)),
            LeanSpeed = leanMotion.Update(
                (driver != null ? driver.EyeLeanShift : Vector3.zero).N(),
                dt
            ),
            // Level: a crouch's drop is height, ViewHeight's job (vr.40).
            Speed = Vector3.ProjectOnPlane(ViewVelocity(c), Vector3.up).magnitude,
            Jumping = d.isJumping || (c.input != null && c.input.jumpWasPressed),
            RoomWalking = StanceWalking,
            Outside =
                Time.time - Locomotion.LocomotionInput.OutsideForceAt < ViewHoldGate.OutsideSeconds,
        };
    }

    /// <summary>The avatar's calibrated eyes at <paramref name="yaw"/>: for the local player over the root
    /// <see cref="rootLatch"/> picks (the stance and the placements read it at the body's heading); for a watched player
    /// over the torso.</summary>
    private Vector3 BodyEye(Character c, float yaw) =>
        c != Character.localCharacter || rootLatch.OnTorso
            ? RigMath.EyeAnchor(ViewCentre(c).N(), yaw, torsoEyes.Offset).U()
            : RigMath.EyeAnchor((ViewRoot(c) - StanceReach(c)).N(), yaw, massEyes.Offset).U();

    /// <summary>The heading the body faces, the frame the eyes are measured in (<see cref="UpdateEyeOffset"/>): the local
    /// VR body's chest heading (T, <see cref="Avatar.AvatarPatches.BodyFacing.Heading"/>), else its flat look
    /// (Character.cs:1393), or <paramref name="fallback"/> without one.</summary>
    internal static float BodyHeading(Character c, float fallback)
    {
        float own = c.IsLocal ? Avatar.AvatarPatches.BodyFacing.Heading : float.NaN;
        return float.IsNaN(own) ? LookHeading(c, fallback) : own;
    }

    /// <summary>What a tracking-space <see cref="BodyYaw"/> (the belt, a friend reach's shoulders) follows: looking level,
    /// the chest heading (T, <see cref="Avatar.AvatarPatches.BodyFacing.Heading"/>) the eyes and the pose stand on, so a
    /// glance turns neither off it; looking down (from <paramref name="lookDownPitch"/>) or without a heading, the head,
    /// which <see cref="BodyYaw"/> then holds. Without a character (the title) the last run's heading is still there, so
    /// the head answers.</summary>
    internal static float BodyYawInput(System.Numerics.Quaternion headRot, float lookDownPitch)
    {
        float head = BodySlotLayout.HeadYawDeg(headRot);
        var origin = VRRig.Instance != null ? VRRig.Instance.Origin : null;
        float heading = Avatar.AvatarPatches.BodyFacing.Heading;
        return
            Character.localCharacter == null
            || float.IsNaN(heading)
            || origin == null
            || BodySlotLayout.HeadPitchDeg(headRot) >= lookDownPitch
            ? head
            : heading - origin.eulerAngles.y;
    }

    /// <summary>The flat look's heading (Character.cs:1393), or <paramref name="fallback"/> without one.</summary>
    internal static float LookHeading(Character c, float fallback)
    {
        var f = c.data.lookDirection_Flat;
        return f.sqrMagnitude > 1e-4f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : fallback;
    }

    private static Character rootCharacter;
    private static int rootFrame = -1;
    private static Vector3 rootCached;

    /// <summary>The welded item <see cref="ViewRoot"/> counted last, and how far its mass moved that root.</summary>
    private static Rigidbody rootItem;
    private static Vector3 rootItemShift;
    private static Vector3 rootReach;

    /// <summary>The welded item <see cref="ViewRoot"/> last counted (null for none), and its level shift of that root:
    /// the self-test's I15 reads the root with and without it (#264).</summary>
    internal static Rigidbody RootItem => rootItem;

    internal static Vector3 RootItemShift => rootItemShift;

    /// <summary>The view root's level offset from the trunk's mass centre (the ragdoll but the arms, without the welded
    /// item): what the arms and a held item move the root by with no body travel (#290). This frame's, for c.</summary>
    internal static Vector3 ViewReach(Character c)
    {
        ViewRoot(c);
        return rootReach;
    }

    /// <summary>The body's middle as the view reads it: <c>Character.VirtualCenter</c> (Character.cs:258), but the body
    /// itself as soon as a warp has put it down (<see cref="RigMath.WarpLanded"/>, #472). A dead body is parked far away
    /// (Character.DeathPos, Character.cs:560): its stand-in is where it fell.</summary>
    internal static Vector3 ViewCentre(Character c)
    {
        var standIn = c.VirtualCenter;
        var body = c.Center;
        return
            !c.data.dead
            && RigMath.WarpLanded(
                Vector3.Distance(standIn, body),
                Time.time - c.timeLastWarped,
                Time.fixedDeltaTime
            )
            ? body
            : standIn;
    }

    /// <summary>
    /// The point the first-person view rides: the ragdoll's level mass centre at hip height (<see cref="MassCentre"/>).
    /// Under control the parts are slippery (CharacterRagdoll.cs:93-100) and only pull on each other, with half of each
    /// pull pushed back onto the hip (Bodypart.cs:193-205), so bending forward (the game's look-down pose or
    /// avatar.local's lean) slides the hips back and the torso forward while this point stays: the view never moves
    /// unless the head or the whole body does. Height comes from the hip, which the stand force holds
    /// (CharacterMovement.cs:711-720); <see cref="ViewHeight"/> keeps the view's height on the ground instead while only
    /// PeakXR moves the body. A dead character keeps the game's stand-in point
    /// (<c>Character.VirtualCenter</c>, Character.cs:258), a warping one only until the game has moved it
    /// (<see cref="ViewCentre"/>). A held item welded to a hand (CharacterItems.cs:647-650,
    /// or avatar.local's one-hand weld) is part of the same system and counts. Outside forces do move it, as they
    /// should: walking, a push, or a wall or rock the body leans against; nothing here fights that contact.
    /// The mass centre is computed once per frame (cached for the last character asked); the stand-in's lead is added
    /// on every call, since a warp sent after the frame's first call (Character.cs:1915-1918) starts it mid-frame and
    /// <c>LocalAvatar.BuildPose</c> takes the same live term back out of the hands (#297).
    /// </summary>
    internal static Vector3 ViewRoot(Character c)
    {
        if (c == rootCharacter && Time.frameCount == rootFrame)
            return rootCached + (ViewCentre(c) - c.Center);
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partList : null;
        var hip = c.refs.hip;
        if (parts == null || hip == null)
        {
            // No cache for the stand-in, so the item fields never speak for another character's cached root.
            rootFrame = -1;
            rootItem = null;
            rootItemShift = Vector3.zero;
            rootReach = Vector3.zero;
            return c.VirtualCenter;
        }
        var centre = new MassCentre();
        // Every part but the arms (Bodypart.partType, Bodypart.cs:17; BodypartType.cs:3-33): what a reach leaves still.
        var trunk = new MassCentre();
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var body = part != null ? part.Rig : null;
            // The interpolated pose, like everything the view shows; Rigidbody.worldCenterOfMass is the 50 Hz state.
            if (body != null)
            {
                var at = DrawnCentre(body).N();
                centre.Add(at, body.mass);
                if (
                    part.partType
                    is not (
                        BodypartType.Arm_L
                        or BodypartType.Elbow_L
                        or BodypartType.Hand_L
                        or BodypartType.Finger_L
                        or BodypartType.Arm_R
                        or BodypartType.Elbow_R
                        or BodypartType.Hand_R
                        or BodypartType.Finger_R
                    )
                )
                    trunk.Add(at, body.mass);
            }
        }
        var bare = centre.Root(0f);
        var itemBody = WeldedItem(c);
        if (itemBody != null)
            centre.Add(DrawnCentre(itemBody).N(), itemBody.mass);
        rootItem = itemBody;
        rootItemShift = (centre.Root(0f) - bare).U();
        rootReach = (centre.Root(0f) - trunk.Root(0f)).U();
        rootCharacter = c;
        rootFrame = Time.frameCount;
        rootCached = centre.Root(hip.transform.position.y).U();
        return rootCached + (ViewCentre(c) - c.Center);
    }

    /// <summary>A body's mass centre on its drawn (interpolated) pose, unscaled like <c>Rigidbody.worldCenterOfMass</c>:
    /// <c>TransformPoint</c> applied the bone's scale, which put the view root a body-fixed 0.016 m off the centre the
    /// rigid turn rotates about, so every turn swung it by that offset's chord (vr.315 level snap 90: 0.023 m, #169).</summary>
    private static Vector3 DrawnCentre(Rigidbody body)
    {
        var t = body.transform;
        return t.position + t.rotation * body.centerOfMass;
    }

    /// <summary>Midpoint of the feet as drawn (the interpolated pose, on <see cref="ViewRoot"/>'s virtual offset), or
    /// <see cref="ViewRoot"/> without them: where the body stands, which a lean does not move.</summary>
    internal static Vector3 FeetMid(Character c)
    {
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        if (
            parts == null
            || !parts.TryGetValue(BodypartType.Foot_L, out var l)
            || !parts.TryGetValue(BodypartType.Foot_R, out var r)
            || l == null
            || r == null
        )
            return ViewRoot(c);
        return (l.transform.position + r.transform.position) * 0.5f + (ViewCentre(c) - c.Center);
    }

    /// <summary>
    /// The velocity of the system <see cref="ViewRoot"/> follows: every ragdoll part plus the welded held item,
    /// mass-weighted. The game moves a part with a pull answered on its parent and the hip (Bodypart.cs:193-205), so
    /// moving hands leave it still while the rest of the body recoils; only outside forces and the walk change it.
    /// </summary>
    internal static Vector3 ViewVelocity(Character c)
    {
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partList : null;
        if (parts == null)
            return c.data.avarageVelocity;
        var momentum = Vector3.zero;
        float mass = 0f;
        for (int i = 0; i < parts.Count; i++)
        {
            var body = parts[i] != null ? parts[i].Rig : null;
            if (body == null)
                continue;
            momentum += body.linearVelocity * body.mass;
            mass += body.mass;
        }
        var itemBody = WeldedItem(c);
        if (itemBody != null)
        {
            momentum += itemBody.linearVelocity * itemBody.mass;
            mass += itemBody.mass;
        }
        return mass > 0f ? momentum / mass : c.data.avarageVelocity;
    }

    /// <summary>The held item's body when it is welded to a hand (CharacterItems.cs:647-650, or avatar.local's
    /// one-hand weld), so it moves as part of the body; otherwise null.</summary>
    internal static Rigidbody WeldedItem(Character c)
    {
        var item = c.data.currentItem;
        var itemBody = item != null ? item.rig : null;
        return
            itemBody != null
            && (
                Welded(c, BodypartType.Hand_L, itemBody)
                || Welded(c, BodypartType.Hand_R, itemBody)
                || AvatarPoseDriver.Of(c) is { } driver && driver.Welds(itemBody)
            )
            ? itemBody
            : null;
    }

    private static bool Welded(Character c, BodypartType hand, Rigidbody item) =>
        c.refs.ragdoll.partDict.TryGetValue(hand, out var part)
        && part.Rig != null
        && part.Rig.TryGetComponent(out FixedJoint joint)
        && joint.connectedBody == item;

    /// <summary>The camera the game renders its end cutscene with (any enabled screen camera but ours).</summary>
    private Transform FindCutsceneCamera()
    {
        if (staticSource != null && staticSource.gameObject.activeInHierarchy)
            return staticSource;
        int count = Camera.allCamerasCount;
        if (cameraBuffer.Length < count)
            cameraBuffer = new Camera[count * 2];
        count = Camera.GetAllCameras(cameraBuffer);
        Transform found = null;
        for (int i = 0; i < count; i++)
        {
            var cam = cameraBuffer[i];
            if (found == null && IsSceneScreenCamera(cam))
                found = cam.transform;
            cameraBuffer[i] = null;
        }
        return found;
    }

    /// <summary>A camera of the loaded level that renders to the screen (cutscene cameras). PeakXR's own cameras
    /// (rig, loading space) all live in DontDestroyOnLoad, the rig's scene, and are left alone. Not the build index:
    /// the islands load Level_N from asset bundles (LoadingScreenHandler.cs:188-216), which gives them -1 (#58).</summary>
    private bool InLevel(GameObject go) => go.scene != gameObject.scene;

    private bool IsSceneScreenCamera(Camera cam) =>
        cam.targetTexture == null && InLevel(cam.gameObject);

    private void BindMainCamera()
    {
        var main = MainCamera.instance;
        if (main == boundMain && (main == null || boundCam != null))
            return;
        UnbindMainCamera();
        boundMain = main;
        if (main == null)
            return;
        boundCam = CameraPatches.Cam(main);
        boundMovement = main.GetComponent<MainCameraMovement>();
        mainListener = main.GetComponent<AudioListener>();
        if (boundCam == null)
            return;
        savedNear = boundCam.nearClipPlane;
        boundCam.stereoTargetEye = StereoTargetEyeMask.Both;
        DisableAutoTracking(boundCam, true);
        CopyToFallback(boundCam);
        Plugin.Log.LogInfo($"{Tag} Driving '{main.name}' from the headset");
    }

    private void UnbindMainCamera()
    {
        if (boundCam != null)
        {
            boundCam.nearClipPlane = savedNear;
            DisableAutoTracking(boundCam, false);
        }
        boundMain = null;
        boundCam = null;
        boundMovement = null;
        mainListener = null;
    }

    private void CopyToFallback(Camera src)
    {
        // The loading space zeroes the game camera's mask while shown; keep the last real one (or Everything).
        if (src.cullingMask != 0)
            fallbackCam.cullingMask = src.cullingMask;
        fallbackCam.clearFlags = src.clearFlags;
        fallbackCam.backgroundColor = src.backgroundColor;
        fallbackCam.farClipPlane = src.farClipPlane;
        fallbackCam.depth = src.depth;
        var s = src.GetUniversalAdditionalCameraData();
        var d = fallbackCam.GetUniversalAdditionalCameraData();
        // Same for post: the loading space turns it off with the mask.
        if (src.cullingMask != 0)
            d.renderPostProcessing = s.renderPostProcessing;
        d.volumeLayerMask = s.volumeLayerMask;
        d.antialiasing = s.antialiasing;
        d.renderShadows = s.renderShadows;
    }

    private void DriveCamera()
    {
        bool mainLive = boundCam != null && boundMain.gameObject.activeInHierarchy;
        // Only when the game switched its camera off (end cutscene); with no game camera at all (between
        // scenes) whatever the UI shows keeps rendering.
        SetFallback(boundCam != null && !mainLive && VRSession.Active);
        // Real centimetres in front of the eye, at any world scale.
        float near = NearClip * rig.Scale;
        if (mainLive)
        {
            if (boundCam.nearClipPlane != near)
                boundCam.nearClipPlane = near;
            boundCam.transform.SetPositionAndRotation(EyePosition(), rig.Head.rotation);
            rig.HeadCamera = boundCam;
        }
        else
        {
            fallbackCam.nearClipPlane = near;
            rig.HeadCamera = fallbackActive ? fallbackCam : null;
        }
        if (fallbackActive)
            KeepFallbackExclusive();
    }

    /// <summary>
    /// Switches headset rendering and the audio listener between the game's camera and the rig's own.
    /// While the rig's camera is in use, other screen cameras (cutscene cameras) stop rendering to the
    /// headset and their listeners are muted; voice chat distance follows the active listener.
    /// </summary>
    private void SetFallback(bool on)
    {
        if (on == fallbackActive)
            return;
        fallbackActive = on;
        fallbackCam.enabled = on;
        fallbackListener.enabled = on;
        if (on)
        {
            Plugin.Log.LogInfo($"{Tag} Game camera disabled (cutscene): rendering from the rig");
            nextListenerScan = 0f;
            nextListenerFind = 0f;
            KeepFallbackExclusive();
            PointVoiceAt(fallbackListener);
            return;
        }

        foreach (var (cam, eye) in silencedCameras)
        {
            if (cam == null)
                continue;
            cam.stereoTargetEye = eye;
            cam.GetUniversalAdditionalCameraData().allowXRRendering = true;
        }
        silencedCameras.Clear();
        for (int i = 0; i < mutedListeners.Count; i++)
            if (mutedListeners[i] != null)
                mutedListeners[i].enabled = true;
        mutedListeners.Clear();
        if (mainListener != null)
            PointVoiceAt(mainListener);
    }

    private void KeepFallbackExclusive()
    {
        int count = Camera.allCamerasCount;
        if (cameraBuffer.Length < count)
            cameraBuffer = new Camera[count * 2];
        count = Camera.GetAllCameras(cameraBuffer);
        for (int i = 0; i < count; i++)
        {
            var cam = cameraBuffer[i];
            cameraBuffer[i] = null;
            // URP draws a camera into the eyes by allowXRRendering, not by the eye mask (HeadsetContext.ToHeadset, #58);
            // the mask is set too for Unity's own camera state.
            if (!IsSceneScreenCamera(cam) || !HeadsetContext.ToHeadset(cam))
                continue;
            silencedCameras.Add((cam, cam.stereoTargetEye));
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.GetUniversalAdditionalCameraData().allowXRRendering = false;
        }

        // Cutscene cameras switch on their own listeners by animation; check twice a second, not per frame. The
        // listeners (inactive ones too) are found once and every 5 s after, for any spawned later.
        float now = Time.unscaledTime;
        if (now < nextListenerScan)
            return;
        nextListenerScan = now + 0.5f;
        if (now >= nextListenerFind)
        {
            nextListenerFind = now + 5f;
            sceneListeners = FindObjectsByType<AudioListener>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None
            );
        }
        foreach (var l in sceneListeners)
        {
            if (l == null || !l.isActiveAndEnabled || !InLevel(l.gameObject))
                continue;
            l.enabled = false;
            mutedListeners.Add(l);
        }
    }

    private static void PointVoiceAt(AudioListener listener)
    {
        foreach (var v in FindObjectsByType<CharacterVoiceHandler>(FindObjectsSortMode.None))
            CameraPatches.VoiceListener(v) = listener;
    }

    /// <summary>The rig sets the camera pose itself; Unity must not also apply the HMD pose to it.</summary>
    private static void DisableAutoTracking(Camera cam, bool disabled)
    {
#pragma warning disable CS0618 // XRDevice lives in the deprecated VRModule, but it is the only switch for implicit camera tracking.
        XRDevice.DisableAutoXRCameraTracking(cam, disabled);
#pragma warning restore CS0618
    }
}
