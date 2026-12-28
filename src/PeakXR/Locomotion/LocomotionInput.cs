using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.Voice;
using PeakXR.VR;
using PeakXR.XR;
using UnityEngine;
using NVector2 = System.Numerics.Vector2;

namespace PeakXR.Locomotion;

/// <summary>
/// Maps the controllers onto the game's <see cref="CharacterInput"/> right after vanilla samples it, through the
/// binding table in PeakXR.Core (docs/controls.md). Values are OR-ed into the vanilla fields, so a keyboard or pad
/// still works next to the controllers. When interact.physical is active it owns grip and trigger (interact, use,
/// drop and throw) and this class leaves those actions alone; otherwise it maps them as button fallbacks.
/// Also runs room-scale following: the character walks after the real head instead of the view being pulled.
/// </summary>
internal static class LocomotionInput
{
    private const byte BackpackSlot = 3;

    private static readonly ActionMapper Mapper = new();
    private static readonly InputRamp Ramp = new();

    /// <summary>Sprint presses (the stick click) since BodyFeedback's sprint line last read them (#450).</summary>
    internal static int SprintClicks;

    /// <summary>The recenter fade's distance (<see cref="RoomAnchorMath.RecenterDistance"/>, tracking m); rig.camera owns
    /// the room anchor itself.</summary>
    private static readonly float RecenterDistance = new RoomAnchorMath().RecenterDistance;

    /// <summary>How far the head's neck stands off the body's, |D0| (tracking m, <see cref="RigDriver.HeadOffBodyDebt"/>): the
    /// far and stall fades and <see cref="WarnFar"/> read it (self-test: vr.140's head-body gap).</summary>
    internal static float HeadOffBody => RigDriver.HeadOffBodyDebt;

    /// <summary>The stance walk gave up against something (self-test: vr.140's stalled walk).</summary>
    internal static bool StanceBlocked => Stance.Blocked;

    /// <summary>The last stance walk rested within its hold band (<see cref="StanceWalk.Closed"/>; self-test: I3's
    /// 0.06 m limit applies only then).</summary>
    internal static bool StanceClosed => Stance.Closed;

    /// <summary>The stance walk itself, for the self-test's tick and torso traces.</summary>
    internal static StanceWalk StanceWalkForTrace => Stance;

    /// <summary>The stance walk still owes a walk: the body can follow and is past the start distance, unblocked, and
    /// no rest holds the debt (<see cref="StanceWalk.Holds"/>; self-test: a step judges the stance once none is
    /// owed).</summary>
    internal static bool StanceOwed { get; private set; }

    /// <summary>Stance walks that rested or ran out of pushes, counted: rig.camera's stance sets its rest offset to what
    /// such a walk leaves (#169), so the body stands upright inside the band.</summary>
    internal static int StanceRests { get; private set; }

    /// <summary>Stance walks that rested short of the hold band, counted (self-test: the step's stance note, so an I3 at
    /// the wider limit reads as "rested short", not closed).</summary>
    internal static int StanceShortRests { get; private set; }

    /// <summary>An outside force (an impulse or a steady force within 3 s, friend contact, a shove), a slide, or steep or
    /// moving ground moves the body this update: <see cref="BodyHold"/> stays off it, whatever its strength (#139), and
    /// stays off under a steady force too, which the walk runs through (<see cref="HoldGate.OutsideActs"/>).</summary>
    internal static bool OutsideNow { get; private set; }

    /// <summary>A shove moves the body (<see cref="ShoveTail"/>, #169): a fast push nothing marked. Closes the
    /// holds' gates (<see cref="HoldInputs.Shove"/>) and stops the walk while it lasts.</summary>
    internal static bool ShoveNow { get; private set; }

    /// <summary>A slide, or steep or moving ground under the feet, moves the body this update: vanilla outside travel the
    /// stick share leaves in the view (#169), as it does a shove's.</summary>
    internal static bool SlideOrGround { get; private set; }

    /// <summary>The pivot's outside gate (#169): an outside impulse, a short friend contact or a shove within 3 s
    /// closes it; a measured steady force leaves it open, as it does the walk.</summary>
    internal static bool PivotHeldOff => ShoveNow || Share.ImpulseRule(Time.time);

    /// <summary>The walk's band (m, world): the pivot carries the debt up to it round with the body, and a rig turn
    /// turns that much of the rest.</summary>
    internal static float StanceStart => Stance.Start;

    /// <summary>The walk rests or is blocked and has not re-armed (<see cref="StanceWalk.Rested"/>,
    /// <see cref="StanceWalk.Blocked"/>): the self-test moves the head until it has. A rested debt past the band is
    /// owed all the same (<see cref="StanceOwed"/>).</summary>
    internal static bool StanceResting => Stance.Rested || Stance.Blocked;

    /// <summary>The walk's at-once distance (m, world): a debt past it walks without the delay. It scales with the world
    /// (<see cref="StanceWalk.AtOnceFor"/> of the lean limit), so the self-test sizes its steps from it.</summary>
    internal static float StanceAtOnce => Stance.AtOnce;

    /// <summary>The debt (m, world) when the current or last push began (<see cref="StanceWalk.PushFrom"/>): the
    /// self-test branches on the walk's own start debt.</summary>
    internal static float StancePushFrom => Stance.PushFrom;

    /// <summary>The current or last stance walk's push count (<see cref="StanceWalk.Pushes"/>): the self-test reads it
    /// as each push's index in its walk (I7, <c>I7B</c>, vr.305).</summary>
    internal static int StancePushes => Stance.Pushes;

    /// <summary>The pushes one stance walk may make (<see cref="StanceWalk.MaxPushes"/>; self-test: vr.305).</summary>
    internal static int StanceMaxPushes => Stance.MaxPushes;

    /// <summary>The body is where its last step left it: neither the stance walk, the stick (its coast included), a climb
    /// nor a warp has moved it since. An open menu leaves it there, and a jump takes the view along. rig.camera keeps the
    /// rest offset whole then (<see cref="RestOffset"/>).</summary>
    internal static bool StanceStands { get; private set; }

    /// <summary>How far (world, level) the body still travels before the stance walk rests: the debt less
    /// <see cref="StanceWalk.PredictedRest"/> while it pushes or settles, else zero. A placement mid-walk puts the view
    /// on that rest point (#169).</summary>
    internal static Vector3 StanceRestAhead { get; private set; }

    /// <summary>rig.camera placed the view on the body (#169): a walk under way coasts out as its own travel, then
    /// resets (<see cref="StanceWalk.Placed"/>).</summary>
    internal static void StancePlaced() => Stance.Placed();

    /// <summary>Frames the body could not walk while the stick was idle and the head was past the lean (self-test:
    /// vr.140's dropouts).</summary>
    internal static int HeadAwayFrames { get; private set; }

    /// <summary>The movement stick (or <see cref="TestPush"/>) is idle this frame (avatar.local's neck fit samples only
    /// a body standing still).</summary>
    internal static bool StickIdle { get; private set; } = true;

    /// <summary>The movement stick's (or <see cref="TestPush"/>'s) length this frame, after the deadzone and the ramp:
    /// rig.camera's stick share runs while it is past 0.1 (#169).</summary>
    internal static float StickMove { get; private set; }

    private static readonly StickCoast Coast = new();

    /// <summary>The stick walks the body, or the body coasts from its walk (<see cref="StickCoast"/>): rig.camera's
    /// stick share runs then.</summary>
    internal static bool StickWalking => Coast.Active;

    /// <summary>The body coasts from a stick walk the stick let go of (self-test: I1 leaves the coast out).</summary>
    internal static bool StickCoasting => Coast.Coasting;

    /// <summary>A stance push this update, not its settle: the pivot holds its queue only then.</summary>
    internal static bool StancePushing { get; private set; }

    /// <summary>A stance push this update that peers see as a slide (<see cref="StanceWalk.Slides"/>, #50): the sync
    /// sends the input without the stance's share.</summary>
    internal static bool StanceSlides => StancePushing && Stance.Slides;

    /// <summary>The current or last push reached peers as a step (<see cref="StanceWalk.PushStepped"/>; self-test: I20
    /// and the MP window's <c>slid</c>).</summary>
    internal static bool StancePushStepped => Stance.PushStepped;

    /// <summary>The push-start debt (m, world) past which a push steps for peers (<see cref="StanceWalk.SlideBound"/>).</summary>
    internal static float StanceSlideBound => Stance.SlideBound;

    /// <summary>The local character's syncer, cached once per character: <see cref="LocomotionPatches.SyncInput"/>
    /// rewrites only its data, never a zombie's or bot's the host also owns.</summary>
    internal static CharacterSyncer LocalSyncer { get; private set; }

    private static Character syncOwner;

    // The last Apply's movement input without the stance's share, and whether its push slides (#50).
    private static bool slideSync;
    private static Vector2 slideSyncInput;

    /// <summary>The movement input to sync while a sliding stance push runs (#50). False when none runs, or when
    /// <see cref="Apply"/> went stale, so the sync then sends the real input: peers see a stride, never a hidden walk.</summary>
    internal static bool SlideSync(out Vector2 sent)
    {
        sent = slideSyncInput;
        return slideSync && Time.frameCount - lastFrame <= 1;
    }

    /// <summary>The rig yaw <see cref="RigDriver.StanceDebt"/> was last measured at, so the walk turns its references
    /// with each rig turn (<see cref="StanceWalk.Turn"/>).</summary>
    private static float lastDebtYaw;

    private static bool haveDebtYaw;

    /// <summary><see cref="RigDriver.StancePlaceRefused"/> at the last input update: the walk books only what the pivot
    /// refused since (<see cref="StanceWalk.Refused"/>).</summary>
    private static NVector2 lastPlaceRefused;

    // The hold-restart trace (vr.54: a held debt past Start restarted its hold with no
    // suppression, piece or placement): the hold last update, the debt and the rig turn since it began, whether the walk
    // was rested or blocked, and the line budget per 10 s.
    private static float lastHeld;
    private static NVector2 heldFromDebt;
    private static float heldTurn;
    private static bool wasResting;
    private static int restartLines;
    private static float restartWindowAt = float.NegativeInfinity;

    private static NVector2 testPush;
    private static float testPushUntil = float.NegativeInfinity;
    private static readonly RecenterFade Fade = new();
    private static readonly object FadeOwner = new FadeOwner("player.locomotion recenter");

    /// <summary>interact.physical is installed and handles interact, use and drop.</summary>
    public static bool PhysicalOwnsHands;

    private static int lastFrame = -10;
    private static int backpackFrame = -10;
    private static bool wroteSticky;

    /// <summary>The body's travel at the last input update was PeakXR's own (<see cref="OwnMotion"/>): the view keeps
    /// it out (<see cref="OwnTravel"/>).</summary>
    private static bool lastOwn;

    /// <summary><see cref="lastOwn"/> for rig.camera's stance: H takes only the view hold out while the view keeps it
    /// out (<see cref="BodyStance.OwnFrame"/>).</summary>
    internal static bool OwnNow => lastOwn;

    private static readonly OwnMotion Own = new();

    /// <summary><c>Time.time</c> of the last outside force on the local body (<see cref="MarkOutside"/>).</summary>
    internal static float OutsideForceAt = float.NegativeInfinity;

    /// <summary>The outside marks read as an impulse or a steady force, and the steady one's baseline w (#169).</summary>
    private static readonly OutsideShare Share = new();

    private static readonly ShoveTail Shove = new();
    private static readonly StanceNotice Notice = new();

    /// <summary>Seconds the stick and the game's eased move input have been idle: a shove starts only after 0.5 s.</summary>
    private static float inputIdleFor;

    /// <summary>The push's level world heading the absorb keeps the own share along under a steady force; zero with no
    /// push or coast running.</summary>
    private static NVector2 absorbHeading;

    /// <summary>
    /// An outside force acted on the local body now: a whole-body push or a force at a point (<see cref="LocomotionPatches"/>),
    /// another character's body touching it (<see cref="FriendContact"/>, <paramref name="contact"/>), or a shove's start.
    /// Read as an impulse (the walk and the holds stop for 3 s) or, marked steadily with a measured baseline, a steady force.
    /// </summary>
    internal static void MarkOutside(bool contact)
    {
        float now = Time.time;
        OutsideForceAt = now;
        Share.Mark(now);
        StanceCounters.CountOutsideMark();
        if (contact)
            StanceCounters.CountContactMark();
        if (!Share.ImpulseRule(now))
            StanceCounters.CountSteadyMark();
    }

    /// <summary>Seconds after a warp (Character.WarpPlayer, Character.cs:1899-1948) the body is still being placed and
    /// settling: no walk, and the view goes onto the body. The self-test's I1 skips the same window.</summary>
    internal const float WarpSettleSeconds = 1f;

    /// <summary>
    /// What of the body's level travel this frame (<paramref name="travel"/>, world) rig.camera's own-travel absorb takes
    /// into the room anchor: all of it while that travel is PeakXR's own (<see cref="OwnMotion"/>: the walk, its coast to
    /// a stop, the body's shift under the head's turn or look down), none after an impulse, and under a steady force only
    /// the push's own share along its heading, less w (<see cref="OwnMotion.OwnShare"/>, #169). Zero when not own.
    /// </summary>
    internal static NVector2 OwnTravel(NVector2 travel, float dt)
    {
        float now = Time.time;
        if (!lastOwn || Share.ImpulseRule(now))
            return NVector2.Zero;
        return Share.Steady(now)
            ? OwnMotion.OwnShare(travel, dt, Share, steady: true, absorbHeading)
            : travel;
    }

    /// <summary>The steady outside force's baseline w (m/s, world, level): zero unless a marked force is steady with no
    /// impulse rule holding (<see cref="OutsideShare"/>). rig.camera's stick share takes the travel less w·dt.</summary>
    internal static NVector2 SteadyW
    {
        get
        {
            float now = Time.time;
            return !Share.ImpulseRule(now) && Share.Steady(now) ? Share.W : NVector2.Zero;
        }
    }

    /// <summary>The one walk that puts the body under the head (<see cref="RigDriver.StanceDebt"/>): turns of every
    /// kind, steps and leans in the room, and the step back while looking down.</summary>
    private static readonly StanceWalk Stance = new();

    /// <summary>The stance hold's body point, paired with the frame-old debt.</summary>
    private static readonly StanceHoldBody HoldBody = new();
    private static readonly StepWarn Warn = new();
    private static readonly RampTrain WarnRamp = HapticVocabulary.StepWarningRamp();

    /// <summary>When the movement stick (or <see cref="TestPush"/>) last moved (unscaled s): a stick walk closes the
    /// offset itself, so the step warning stays quiet <see cref="StepWarn.StickQuiet"/> after it.</summary>
    private static float stickMovedAt = float.NegativeInfinity;

    private static bool warnedFar;
    private static bool pointTriggerLeft;
    private static bool pointTriggerRight;

    /// <summary>The hand that pulled the trigger for <see cref="watchGoal"/>: its cues land there.</summary>
    private static bool watchLeft;
    private static Character watchGoal;
    private static float watchNextPress;
    private static int watchPressesLeft;
    private static readonly Reservation DropReserve = new();
    private static readonly Reservation TalkReserve = new();
    private static readonly Reservation[] ChordReserve = { new(), new(), new(), new() };
    private static readonly Reservation[] SlideReserve = { new(), new() };

    /// <summary>
    /// One-shot backpack press for the hotbar-key patch. Valid this frame and the next, because CharacterItems may
    /// update before CharacterMovement samples input in a frame; consumed when read.
    /// </summary>
    public static bool ConsumeBackpack(CharacterInput input)
    {
        if (
            Time.frameCount - backpackFrame > 1
            || input.itemSwitchBlocked
            || Character.localCharacter == null
            || Character.localCharacter.input != input
        )
            return false;
        backpackFrame = -10;
        return true;
    }

    public static bool IsBackpackSlot(int key)
    {
        // The game's own backpack slot id (Player.cs:47), so a changed hotbar size does not select the wrong slot.
        var p = Player.localPlayer;
        return key == (p != null ? p.backpackSlot.itemSlotID : BackpackSlot);
    }

    /// <summary>Keeps layout actions off the buttons other features own, so one press never does two jobs: the
    /// button interact.physical uses for drop (e.g. a fixed <c>RightSecondary</c> for a left-handed player, which
    /// would also ping) and <c>Voice.PushToTalkButton</c> (which would also jump, ping or open a wheel while
    /// talking), and the Menu and stick click the bug-report chord holds (<c>Diagnostics.DebugGesture</c>), so it
    /// never pauses, sprints or crouches. All are cleared before any is set, so a shared control stays reserved.</summary>
    private static void ReserveButtons(bool owns, bool dominantLeft)
    {
        DropReserve.Clear();
        TalkReserve.Clear();
        foreach (var r in ChordReserve)
            r.Clear();
        foreach (var r in SlideReserve)
            r.Clear();
        DropReserve.Take(owns, InteractConfig.Instance.DropButton, dominantLeft);
        var talk = VoiceFeature.Settings?.PushToTalkButton;
        TalkReserve.Take(talk != null, talk?.Value, dominantLeft);
        ChordReserve[0].Take(Diagnostics.DebugGesture.MenuTaken(true), true, VRControl.Menu);
        ChordReserve[1].Take(Diagnostics.DebugGesture.MenuTaken(false), false, VRControl.Menu);
        ChordReserve[2].Take(Diagnostics.DebugGesture.StickTaken(true), true, VRControl.StickClick);
        ChordReserve[3]
            .Take(Diagnostics.DebugGesture.StickTaken(false), false, VRControl.StickClick);
        // A Vive wand centre click (B/Y) that slid out ends here: reserved on that frame, its release is no ping tap.
        SlideReserve[0].Take(VRInput.Left.SecondaryCancelled, true, VRControl.Secondary);
        SlideReserve[1].Take(VRInput.Right.SecondaryCancelled, false, VRControl.Secondary);
    }

    /// <summary>One control reserved in <see cref="Mapper"/> by name (<see cref="ButtonName"/>).</summary>
    private sealed class Reservation
    {
        private bool has;
        private bool left;
        private VRControl control;

        public void Clear()
        {
            if (has)
                Mapper.SetReserved(left, control, false);
            has = false;
        }

        public void Take(bool want, string name, bool dominantLeft)
        {
            has =
                want
                && name != null
                && ButtonName.TryParse(name, dominantLeft, out left, out control);
            if (has)
                Mapper.SetReserved(left, control, true);
        }

        public void Take(bool want, bool isLeft, VRControl which)
        {
            has = want;
            left = isLeft;
            control = which;
            if (has)
                Mapper.SetReserved(left, control, true);
        }
    }

    /// <param name="active">The game's <c>playerMovementActive</c>: no menu window or wheel blocks input.</param>
    public static void Apply(Character c, CharacterInput input, bool active)
    {
        float dt = Time.deltaTime;
        lastFrame = Time.frameCount;
        slideSync = false;
        if (c != syncOwner)
        {
            syncOwner = c;
            LocalSyncer = c.GetComponent<CharacterSyncer>();
        }
        bool dominantLeft = VRInput.LeftHanded;
        var item = c.data.currentItem;

        Mapper.DominantLeft = dominantLeft;
        Mapper.ItemInLeft = item != null ? LocalHold.ItemInLeftHand : dominantLeft;
        bool owns = PhysicalOwnsHands;
        Mapper.SetDisabled(VRAction.Interact, owns);
        Mapper.SetDisabled(VRAction.UsePrimary, owns);
        Mapper.SetDisabled(VRAction.UseSecondary, owns);
        Mapper.SetDisabled(VRAction.Drop, owns);
        ReserveButtons(owns, dominantLeft);
        Mapper.MenuHoldSeconds = CameraFeature.RecenterSeconds;
        // One stick, two meanings: items with a scroll function (rope spool, binoculars, guidebook, scout cannon)
        // take up/down as scroll, otherwise it cycles the hotbar.
        // Dead or fully passed out, vanilla spectates a teammate (MainCameraMovement.cs:77) and the same flick
        // picks the next or previous one instead.
        bool spectating = c.data.dead || c.data.fullyPassedOut;
        bool scroll = !spectating && item != null && WantsScroll(item);
        Mapper.SetDisabled(VRAction.HotbarNext, scroll || spectating);
        Mapper.SetDisabled(VRAction.HotbarPrevious, scroll || spectating);
        Mapper.SetDisabled(VRAction.ScrollForward, !scroll);
        Mapper.SetDisabled(VRAction.ScrollBackward, !scroll);
        Mapper.SetDisabled(VRAction.SpectateNext, !spectating);
        Mapper.SetDisabled(VRAction.SpectatePrevious, !spectating);
        // Real time, like rig.camera's recenter hold, so the menu tap and hold share one clock at any timeScale.
        Mapper.Update(
            Controller(VRInput.Left, true),
            Controller(VRInput.Right, false),
            Time.unscaledDeltaTime
        );

        // Vanilla samples these even while input is blocked (CharacterInput.cs:215-219, :269-271): the emote wheel
        // stays open only while Emote is held, and Pause must reach an open menu.
        input.pauseWasPressed |= Mapper.Pressed(VRAction.Pause);
        input.emoteIsPressed |= Mapper.Held(VRAction.Emote);
        // The voice feature merges this into pushToTalkPressed and handles blocked input itself.
        VoiceInput.PushToTalkHeld = Mapper.Held(VRAction.PushToTalk);
        if (!owns)
        {
            input.interactWasPressed |= Mapper.Pressed(VRAction.Interact);
            input.interactIsPressed |= Mapper.Held(VRAction.Interact);
            input.interactWasReleased |= Mapper.Released(VRAction.Interact);
        }
        bool canSwitch = !input.itemSwitchBlocked;
        input.selectSlotForwardWasPressed |= canSwitch && Mapper.Pressed(VRAction.HotbarNext);
        input.selectSlotBackwardWasPressed |= canSwitch && Mapper.Pressed(VRAction.HotbarPrevious);
        // The open emote wheel would turn its page on these two (EmoteWheel.cs:32-39); in VR all pages show at once (#439).
        if (UI.Wheels.RadialWheels.EmoteOpen)
            input.selectSlotForwardWasPressed = input.selectSlotBackwardWasPressed = false;

        var move = active ? MoveStick(dominantLeft, dt) : Ramp.Update(NVector2.Zero, dt);
        if (Time.time < testPushUntil)
            move = testPush;
        StickMove = move.Length();
        StickIdle = StickMove < 0.05f;
        if (!StickIdle)
            stickMovedAt = Time.unscaledTime;
        var room = RoomScale(c, active && StickIdle, dt);
        BodyGestures.Apply(c, input, active, move.Y, Time.unscaledDeltaTime);

        if (!active)
        {
            ClearSticky(input);
            return;
        }

        slideSyncInput = ToUnity(MoveInput.Combine(Num2(input.movementInput), move));
        slideSync = room != NVector2.Zero && StanceSlides;
        input.movementInput = ToUnity(
            MoveInput.Combine(Num2(input.movementInput), MoveInput.Combine(move, room))
        );

        input.jumpWasPressed |= Mapper.Pressed(VRAction.Jump);
        input.jumpIsPressed |= Mapper.Held(VRAction.Jump);
        // 3.1.0 flips the game's sprint latch only under its own Toggle setting (CharacterMovement.cs:259): PeakXR flips it.
        bool sprintPressed = Mapper.Pressed(VRAction.Sprint);
        if (sprintPressed)
            SprintClicks++;
        var sprint = SprintInput.Route(
            LocomotionConfig.SprintToggle,
            c.data.isGrounded,
            c.data.isClimbing,
            sprintPressed,
            Mapper.Held(VRAction.Sprint)
        );
        if (sprint.FlipToggle)
        {
            ref bool latch = ref LocomotionPatches.SprintToggleEnabled(c.refs.movement);
            latch = !latch;
        }
        input.sprintToggleWasPressed |= sprint.TogglePress;
        input.sprintToggleIsPressed |= sprint.ToggleHeld;
        input.sprintIsPressed |= sprint.Held;
        if (LocomotionConfig.CrouchToggle)
        {
            input.crouchToggleWasPressed |= Mapper.Pressed(VRAction.Crouch);
        }
        else
        {
            input.crouchWasPressed |= Mapper.Pressed(VRAction.Crouch);
            input.crouchIsPressed |= Mapper.Held(VRAction.Crouch);
        }

        if (!owns)
        {
            input.usePrimaryWasPressed |= Mapper.Pressed(VRAction.UsePrimary);
            input.usePrimaryIsPressed |= Mapper.Held(VRAction.UsePrimary);
            input.usePrimaryWasReleased |= Mapper.Released(VRAction.UsePrimary);
            input.useSecondaryWasPressed |= Mapper.Pressed(VRAction.UseSecondary);
            input.useSecondaryIsPressed |= Mapper.Held(VRAction.UseSecondary);
            input.useSecondaryWasReleased |= Mapper.Released(VRAction.UseSecondary);
            input.dropWasPressed |= Mapper.Pressed(VRAction.Drop);
            input.dropIsPressed |= Mapper.Held(VRAction.Drop);
            input.dropWasReleased |= Mapper.Released(VRAction.Drop);
        }

        input.scrollForwardWasPressed |= Mapper.Pressed(VRAction.ScrollForward);
        input.scrollForwardIsPressed |= Mapper.Held(VRAction.ScrollForward);
        input.scrollBackwardWasPressed |= Mapper.Pressed(VRAction.ScrollBackward);
        input.scrollBackwardIsPressed |= Mapper.Held(VRAction.ScrollBackward);
        // Spectating reads its own next/previous (CharacterInput.cs:254-255).
        input.spectateRightWasPressed |= Mapper.Pressed(VRAction.SpectateNext);
        input.spectateLeftWasPressed |= Mapper.Pressed(VRAction.SpectatePrevious);
        PointToWatch(c, input, dominantLeft, spectating);
        if (spectating)
        {
            if (Mapper.Pressed(VRAction.SpectateNext))
                DenyLoneSpectate(c, VRAction.SpectateNext, dominantLeft);
            if (Mapper.Pressed(VRAction.SpectatePrevious))
                DenyLoneSpectate(c, VRAction.SpectatePrevious, dominantLeft);
        }
        input.unselectSlotWasPressed |= canSwitch && Mapper.Pressed(VRAction.PutAway);
        DenyBlockedSwitch(c, dominantLeft);
        // No selectBackpackWasPressed: the game samples it (CharacterInput.cs:257) but never reads it.
        if (Mapper.Pressed(VRAction.Backpack))
            backpackFrame = Time.frameCount;
        input.pingWasPressed |= Mapper.Pressed(VRAction.Ping);
        wroteSticky = true;
    }

    /// <summary>
    /// Self-test only (vr.316's push-response window): <paramref name="input"/> stands in for the
    /// player's movement stick for <paramref name="seconds"/> of game time, where <see cref="Apply"/> reads the stick
    /// and before the room-scale term. So every gate that asks whether the stick moved (the absorb, the body hold,
    /// own motion, the stance walk's stick suppression) sees stick input, and the view follows the body as it does under
    /// the stick. Nothing outside the self-test sets it, so play never sees it.
    /// </summary>
    internal static void TestPush(Vector2 input, float seconds)
    {
        testPush = new NVector2(input.x, input.y);
        testPushUntil = Time.time + seconds;
    }

    /// <summary>
    /// Self-test only: false keeps the standing body where it is instead of stepping it under the head. In play the
    /// walk halts on moving or steep ground, through its own suppression. Not a setting: nothing saves or shows it, and play never sees it.
    /// </summary>
    internal static bool BodyFollows = true;

    /// <summary>Called every frame by the driver: if the game stopped sampling (scene change, no character),
    /// drop held state and any recenter fade so the screen never stays black.</summary>
    public static void Watchdog()
    {
        if (Time.frameCount - lastFrame <= 1)
            return;
        if (Fade.Target > 0f)
        {
            Fade.Reset();
            VRFade.Clear(FadeOwner);
        }
        Mapper.Reset();
        VoiceInput.PushToTalkHeld = false;
        Ramp.Reset();
        StickIdle = true;
        StickMove = 0f;
        Coast.Reset();
        StancePushing = false;
        slideSync = false;
        haveDebtYaw = false;
        lastOwn = false;
        StanceRestAhead = Vector3.zero;
        OutsideNow = false;
        ShoveNow = false;
        SlideOrGround = false;
        StanceStands = false;
        StepWarning(canFollow: false);
        BodyGestures.Reset();
    }

    /// <summary>One controller as the layout reads it. Its stick click comes through the stick chord's window
    /// (<see cref="XRInput.StickChordInput.Click"/>), so the first stick of a recenter chord never sprints or
    /// crouches.</summary>
    private static ControllerInput Controller(in HandState h, bool left) =>
        new()
        {
            Trigger = h.Trigger,
            Grip = h.Grip,
            Primary = h.Primary,
            Secondary = h.Secondary,
            StickClick = XRInput.StickChordInput.Click(left),
            Menu = h.Menu,
            Stick = Num2(h.Stick),
        };

    private static NVector2 MoveStick(bool dominantLeft, float dt)
    {
        ref var hand = ref VRInput.Hand(!dominantLeft);
        // A chord holding this stick's click (recenter, bug report) is not a walk: a Vive wand's rim click walks.
        var raw = Diagnostics.DebugGesture.StickTaken(!dominantLeft)
            ? NVector2.Zero
            : Num2(hand.Stick);
        var stick = Stick.Apply(raw, LocomotionConfig.Deadzone, 0.95f);
        if (LocomotionConfig.HandRelative && hand.Tracked && VRInput.HeadTracked)
            stick = MoveInput.HandRelative(
                stick,
                HeadYaw(),
                MoveInput.Yaw(GripAxes.Fingers(hand.Rotation).N())
            );
        Ramp.RiseTime = ComfortConfig.MoveSmoothing;
        return Ramp.Update(stick, dt);
    }

    private static float HeadYaw() => MoveInput.Yaw((VRInput.HeadRotation * Vector3.forward).N());

    /// <summary>
    /// Room-scale: rig.camera keeps <see cref="VRRig.RoomAnchor"/> over the body, so stepping moves the view exactly like
    /// the real head. The stance walk (<see cref="RigDriver.StanceDebt"/>, measured at the head's neck with the follow lag
    /// or view hold taken out) walks the body under the head with stick input, and rig.camera's absorb takes that walk's
    /// travel (<see cref="OwnTravel"/> says which travel is own), so the view never moves on its own. A blocked walk past
    /// the lean limit, or a head 1 m from a body that cannot follow, gets one fade-out, a placement at black, fade-in;
    /// a settling warp asks for a placement every frame. No teleport, no rig pulling.
    /// </summary>
    private static NVector2 RoomScale(Character c, bool stickIdle, float dt)
    {
        var rig = VRRig.Instance;
        // A recenter from the headset's menu jumped the head off the body (#341): the placement on its way brings the
        // view back, so nothing is walked, faded or warned about until then.
        if (rig == null || rig.Origin == null || XRSessionState.Recenter.Pending)
        {
            Stance.Reset();
            haveDebtYaw = false;
            lastHeld = 0f;
            Coast.Reset();
            StancePushing = false;
            slideSync = false;
            lastOwn = false;
            Own.Reset();
            RigDriver.StanceWalking = false;
            StanceStands = false;
            StanceOwed = false;
            StanceRestAhead = Vector3.zero;
            OutsideNow = false;
            ShoveNow = false;
            SlideOrGround = false;
            Notice.Update(Time.time, 0f, suppressed: false, 0f, 0f);
            StepWarning(canFollow: false);
            suppressFirst = -1;
            suppressSeen = 0;
            return NVector2.Zero;
        }

        var data = c.data;
        // A warp places the body (respawns, segment jumps, scripted moves): nothing to walk, and the view goes with it.
        bool warped = c.warping || Time.time - c.timeLastWarped < WarpSettleSeconds;
        // A body on a lit or burning rocket is not standing: the burn zeroes sinceGrounded every step
        // (CharacterMovement.cs:547) and reads movementInput as steering torque (:555-564), and a walk in the fuse
        // tilted the body (vr.630 F, #300).
        bool ride = AvatarPoseDriver.RocketRide(c);
        // A walking stride can leave the ground for a frame; that must not end a walk (and its settle), which hands the
        // walk's travel to the view.
        bool airborne = !data.isGrounded && data.sinceGrounded >= 0.25f;
        bool onFeet =
            data.fullyConscious
            && !data.isClimbingAnything
            && data.currentClimbHandle == null
            // The top-out walk moves the body onto the ledge under its own input: a walk toward the head behind it
            // fought that walk, and its stall's recenter fade moved the gripping hands (vr.54, run 54).
            && !PhysicalInteraction.Mantling
            && data.carrier == null
            && !warped
            && !ride;
        bool standing = onFeet && !airborne;
        // Not stickIdle, which an open menu closes too.
        bool stays = onFeet && StickIdle;
        // Own travel needs no walk: a look, pitch or lean creep is absorbed (I1) with the body held too, where no walk or
        // coast exists and only those windows open.
        bool canOwn = RigDriver.BodyAnchor != null && stickIdle && standing;
        bool canFollow = canOwn && BodyFollows;
        // The brakes and the shove read the whole body's velocity, as RigDriver.ViewRoot weighs it: the game moves a
        // part with a pull answered on its parent and the hip (Bodypart.cs:193-205), so hand motion leaves this still
        // where an arm-less sum reads the recoil as walking.
        var bodyVelocity = RigDriver.ViewVelocity(c);
        var level = new NVector2(bodyVelocity.x, bodyVelocity.z);
        Coast.Update(StickMove, (level - SteadyW).Length(), dt);
        float now = Time.time;
        // A pivot piece in the last 0.1 s moves the body too (#169).
        bool pieceWithinTenth = RigMath.MovesTheFeet(
            false,
            now - AvatarPatches.BodyFacing.LastPieceAt
        );
        bool peakXRMoving = Stance.Walking || Own.Coasting || pieceWithinTenth;
        // A shove (#169): a standing body flying off at over 0.6 m/s less w with no input of any kind (the
        // stick, or the game's eased input: a keyboard, the mantle's walk) and nothing of PeakXR's moving it. Speed
        // along a marked force's drift is that force's: a ramping wind's lead over w is no shove, which would freeze w
        // (vr.305); a friend's shove across or against the wind still is. None starts before the force's w is
        // measured: the impulse rule already stops everything a shove would, and a shove would freeze w.
        inputIdleFor =
            stickIdle && data.worldMovementInput_Lerp.sqrMagnitude < 0.01f ? inputIdleFor + dt : 0f;
        var w = SteadyW;
        bool shoving = Shove.Update(
            now,
            level,
            w,
            standing && inputIdleFor >= 0.5f,
            peakXRMoving,
            pieceWithinTenth,
            Share.Drift(now),
            Share.Unmeasured(now)
        );
        if (shoving && !ShoveNow)
        {
            StanceCounters.CountShove();
            MarkOutside(contact: false);
        }
        ShoveNow = shoving;
        // An impulse, a shove, a slide, steep ground or a moving surface under the feet: vanilla motion of body and view
        // alike, never walked back, and the walk waits. A measured steady force is not one of them: the walk runs on the
        // own share above its w (#169).
        bool impulse = Share.ImpulseRule(now) || shoving;
        bool steady = !impulse && Share.Steady(now);
        w = steady ? Share.W : NVector2.Zero;
        // Pieces move the body under a still view, and a steady force moves body and view together; the debt is a
        // frame old, so the root that pairs with it is the last update's.
        var rootNow = RigDriver.ViewRoot(c);
        var drawn = RigDriver.PivotDrawn;
        var body = HoldBody.Next(
            new NVector2(rootNow.x, rootNow.z),
            new NVector2(drawn.x, drawn.z),
            w,
            dt
        );
        bool slideOrGround =
            data.sinceFallSlide < HoldGate.SlideCooldown
            || data.isGrounded && OnMovingOrSteepGround(c);
        SlideOrGround = slideOrGround;
        bool suppress = impulse || slideOrGround;
        OutsideNow = HoldGate.OutsideActs(Share, now) || shoving || slideOrGround;
        // w freezes while PeakXR moves the body or the stick does, and through a shove or off the ground (a fall, a
        // launch), whose speed is no steady force; it is measured again after.
        Share.Sample(dt, level * dt, peakXRMoving || shoving || !standing, stickIdle);
        var debt3 = rig.Origin.InverseTransformVector(RigDriver.StanceDebt);
        var debt = new NVector2(debt3.x, debt3.z);
        // The view takes the body's place over a warp, so it leaves no debt (a turn just before it) to walk off at the
        // spot it was put on (run 9, vr.44b: the walk took the body 2.3 m from the wall it was warped to).
        if (warped)
            RigDriver.RequestPlacement(cut: false);
        // The lean limit is real metres; the walk's distances are world metres, as the debt is.
        float leanLimit = LocomotionConfig.LeanRadius * rig.Scale;
        Stance.AtOnce = Stance.AtOnceFor(leanLimit);
        Stance.InputSlew = c.refs.movement.movementTurnSpeed;
        // World heading: a snap or smooth turn mid-walk would turn tracking-space debt against the walk's heading and
        // use up its walk back.
        var worldDebt = RigDriver.StanceDebt;
        // The walk brakes on the body's speed: it coasts on after the request stops (cf6aa3e: 0.1-0.16 m past the view).
        // Under a steady force its coast and headway read the own share, the speed less w.
        var levelVelocity = bodyVelocity - new Vector3(w.X, 0f, w.Y);
        // Where the feet stand against the body: a push that leaves them behind springs back onto them (#52).
        var feet = RigDriver.FeetMid(c) - rootNow;
        var phase = Stance.State;
        float phaseFor = Stance.PhaseSeconds;
        float bodyYaw = RigDriver.BodyHeading(c, rig.Origin.eulerAngles.y);
        var wasReason = Stance.Reason;
        bool wasBlocked = Stance.Blocked;
        var walkDebt = new NVector2(worldDebt.x, worldDebt.z);
        // The debt's kept part turned with the rig since it was last measured: so do the walk's
        // references, or a snap mid-settle reads as the head moving on (vr.300).
        float debtYaw = RigDriver.StanceDebtYaw;
        float debtTurn =
            haveDebtYaw && !float.IsNaN(debtYaw) ? Mathf.DeltaAngle(lastDebtYaw, debtYaw) : 0f;
        if (haveDebtYaw && !float.IsNaN(debtYaw))
        {
            Stance.Turn(debtTurn, body);
            // A chord the ledge guard or the sweep refused is no step: the walk rests on it as the lean's rest does,
            // and a settle or push ends on it (vr.307). Before Stance.Update, which
            // reads the walk's flag.
            var refusedNow = RigDriver.StancePlaceRefused - lastPlaceRefused;
            if (refusedNow != NVector2.Zero)
                Stance.Refused(refusedNow);
        }
        lastPlaceRefused = RigDriver.StancePlaceRefused;
        lastDebtYaw = debtYaw;
        haveDebtYaw = !float.IsNaN(debtYaw);
        // A head that jumps back when tracking returns is no step: the walk waits Delay after it (#169).
        var worldRequest = Stance.Update(
            walkDebt,
            new NVector2(levelVelocity.x, levelVelocity.z),
            data.worldMovementInput_Lerp.magnitude,
            canFollow,
            dt,
            new NVector2(feet.x, feet.z),
            bodyYaw,
            suppress,
            VRInput.HeadTracked,
            body,
            stays: stays
        );
        if (Stance.HeldSeconds > 0f && lastHeld == 0f)
        {
            heldFromDebt = walkDebt;
            heldTurn = 0f;
        }
        else
            heldTurn += debtTurn;
        if (
            lastHeld >= 0.1f
            && Stance.HeldSeconds < lastHeld
            && !Stance.Walking
            && walkDebt.Length() > Stance.Start
            && (Time.unscaledTime < RigDriver.TraceLeanUntil || Diagnostics.DebugLog.Verbose)
        )
        {
            if (Time.unscaledTime - restartWindowAt >= 10f)
            {
                restartWindowAt = Time.unscaledTime;
                restartLines = 0;
            }
            if (restartLines < 5)
            {
                restartLines++;
                bool rearmed = wasResting && !(Stance.Rested || Stance.Blocked);
                var drift = Stance.HeldDrift;
                string path =
                    !canFollow || suppress ? "halt"
                    : rearmed ? "rearm"
                    : Stance.HeldMoving ? "moving"
                    : drift.Length() > Stance.HoldBand ? "drift"
                    : "inside";
                Plugin.Log.LogInfo(
                    System.FormattableString.Invariant(
                        $"[player.locomotion] stance hold restarted after {lastHeld:0.00} s: path {path} t{Time.unscaledTime:0.00}; halt follow {canFollow} stick-idle {stickIdle} grounded {data.isGrounded} since-grounded {data.sinceGrounded:0.00} conscious {data.fullyConscious} climbing {data.isClimbingAnything} handle {data.currentClimbHandle != null} mantling {PhysicalInteraction.Mantling} carried {data.carrier != null} warped {warped} anchor {RigDriver.BodyAnchor != null} impulse {impulse} slide-or-ground {slideOrGround} tracked {VRInput.HeadTracked}; drift ({drift.X:0.000},{drift.Y:0.000}) {drift.Length():0.000} band {Stance.HoldBand:0.000} debt-speed {Stance.DebtSpeed:0.000} travel {Stance.HeldTravel.Length():0.000} turn {heldTurn:0.0} debt-moved {NVector2.Distance(walkDebt, heldFromDebt):0.000}; rearm {rearmed}; body-v ({level.X:0.000},{level.Y:0.000})"
                    )
                );
            }
        }
        lastHeld = Stance.HeldSeconds;
        wasResting = Stance.Rested || Stance.Blocked;
        if (Stance.State == StanceWalkPhase.Push && phase != StanceWalkPhase.Push)
            StanceCounters.CountPush();
        // Once per walk that gives up, and per suppression that begins: a suppression ending on a blocked walk puts its
        // reason back without a second count.
        if (Stance.Blocked && !wasBlocked)
            StanceCounters.CountBlock(Stance.Reason);
        else if (Stance.Reason == StanceBlock.Suppressed && wasReason != StanceBlock.Suppressed)
            StanceCounters.CountBlock(StanceBlock.Suppressed);
        // A walk that rested, or gave up after all its pushes (not a stall against something), leaves its leftover to the
        // rest offset (#169).
        if (Stance.RestedThisUpdate)
        {
            StanceRests++;
            if (Stance.Rested && !Stance.Closed)
                StanceShortRests++;
        }
        var ahead = Stance.Walking ? walkDebt - Stance.PredictedRest : NVector2.Zero;
        StanceRestAhead = new Vector3(ahead.X, 0f, ahead.Y);
        float owed = walkDebt.Length();
        if (Stance.State != phase)
            TraceStance(
                phase,
                phaseFor,
                owed,
                worldRequest.Length(),
                new NVector2(worldDebt.x, worldDebt.z),
                new NVector2(feet.x, feet.z),
                bodyYaw,
                new NVector2(levelVelocity.x, levelVelocity.z)
            );
        var request3 =
            Quaternion.Inverse(rig.Origin.rotation)
            * new Vector3(worldRequest.X, 0f, worldRequest.Y);
        var request = new NVector2(request3.x, request3.z);
        bool following = canFollow && Stance.Walking;
        RigDriver.StanceWalking = following;
        StanceStands = stays && !Stance.Walking && !Coast.Active;
        StancePushing = following && Stance.State == StanceWalkPhase.Push;
        bool waiting = canFollow && Stance.Reason == StanceBlock.Suppressed;
        // The suppression's first kind and every kind seen, reset on the edge CountBlock(StanceBlock.Suppressed) counts
        // and recorded while waiting: the notice fires after the delay, when the kind holding the walk may have ended
        // (vr.305: a wind's impulse tail).
        if (Stance.Reason != StanceBlock.Suppressed)
        {
            suppressFirst = -1;
            suppressSeen = 0;
        }
        else if (waiting)
        {
            int k = SuppressedBy(data, shoving, suppress);
            if (suppressFirst < 0)
                suppressFirst = k;
            suppressSeen |= 1 << k;
        }
        StanceOwed =
            canFollow
            && Stance.Reason == StanceBlock.None
            && !Stance.Holds(walkDebt)
            && Stance.Owes(walkDebt);
        float facing = AvatarPatches.BodyFacing.Heading;
        StepWarning(
            canFollow,
            glancing: BodyTurn.HeadOnNeck(facing, RigDriver.LookHeading(c, facing)) != 0f
        );
        // No silent failure: a debt past the band that waited the walk's delay behind a suppression gets one notice.
        if (Notice.Update(now, owed, waiting, Stance.Start, Stance.Delay))
            NoticeSuppressed(c, owed, suppressFirst, suppressSeen);
        // A body that cannot follow (stick walking, airborne, climbing, carried) is moved by something else: a coast
        // kept over that would claim its travel once it can follow again.
        // The stick's coast is the stick's travel, which the stick share takes, never own motion. Own still tracks the
        // look through it: a snap in the coast opens its pose and creep windows, or the creep the hold lets go later
        // would slide the view (I1).
        bool stickCoast = Coast.Coasting && !Stance.Walking;
        if (!canOwn)
            Own.Reset();
        var driver = AvatarPoseDriver.Of(c);
        lastOwn =
            canOwn
            && Own.Update(
                Stance.Walking,
                (level - w).Length(),
                new NVector2(data.lookValues.x, data.lookValues.y),
                suppress,
                dt,
                driver != null && driver.BodyHeld,
                bodyYaw,
                driver != null && driver.BodyGaveUp,
                // The body's slip under PeakXR's bend is PeakXR's travel (I1 vr.45 "other by view hold: lean"), and so
                // is its settling over the planted feet after a stick walk: 0.07 m in the 2 s after the coast, where the
                // view hold takes 0.05 (I1 vr.395: 0.038 m in the view, #380). Under a steady force that is the force's.
                leaning: (stickCoast && !Share.Steady(now))
                    || (RigDriver.ViewHoldWhy == ViewHoldGate.LeanReason && !Stance.Walking)
            )
            && !stickCoast;
        var heading = Stance.Heading;
        absorbHeading =
            Stance.Walking || Own.Coasting ? new NVector2(heading.X, heading.Y) : NVector2.Zero;
        // A walk that cannot get the body within the lean limit (a wall, a friend) ends in the recenter.
        bool stalled = Stance.StuckPast(leanLimit, owed);
        if (!canFollow && stickIdle && HeadOffBody > LocomotionConfig.LeanRadius)
            HeadAwayFrames++;
        // The ride's head-body gap is the game's camera takeover, nothing to come back to.
        WarnFar(c, canFollow || ride, stickIdle, stalled);
        Fade.DrawnFade = UI.Common.FadeView.Alpha;
        // A solo pause stops scaled time (PauseMenuHandler.cs:21-24): a fade begun then could never finish and would
        // hold black over the pause menu. No fade until the clock runs again.
        if (dt <= 0f)
            Fade.Reset();
        else if (Fade.Update(stalled || HeadOffBody > RecenterDistance, dt))
        {
            RigDriver.RequestPlacement(cut: true);
            Stance.Placed();
        }
        if (Fade.Target > 0f)
            VRFade.Set(FadeOwner, Fade.Target);
        else
            VRFade.Clear(FadeOwner);
        var stick = MoveInput.TrackingToStick(request, HeadYaw());
        if (RigDriver.LeanTraceDue(ref nextLeanTrace))
        {
            Plugin.Log.LogInfo(
                System.FormattableString.Invariant(
                    $"[player.locomotion] room t{Time.unscaledTime:0.00} head-body {HeadOffBody:0.000} debt ({debt.X:0.000},{debt.Y:0.000}) follow {canFollow} walking {Stance.Walking} blocked {Stance.Blocked} held {Stance.HeldSeconds:0.00} stick fwd {stick.Y:0.00} right {stick.X:0.00} body-v ({bodyVelocity.x:0.000},{bodyVelocity.z:0.000})"
                )
            );
        }
        return stick;
    }

    /// <summary>
    /// The step warning (#169): faint RAMP ticks on the off hand in the last stretch before the walk's next
    /// step, silent while the walk walks. It reads <see cref="StanceWalk.WarnToStep"/>: while the head is still moving
    /// only the at-once step can come, so it does not tick for the delayed one. Quiet when no step can come or the offset
    /// closes another way: VR off, the setting off, a body that cannot follow (the stick, a climb, a
    /// carry, a warp), the stick within <see cref="StepWarn.StickQuiet"/>, a walking neck, or the walk blocked,
    /// suppressed or waiting out tracking loss. While the head is turned on its neck (<paramref name="glancing"/>) the
    /// warning starts only in the last 0.02 m (<see cref="StepWarn.GlanceMargin"/>), so a glance's error cannot start it.
    /// </summary>
    private static void StepWarning(bool canFollow, bool glancing = false)
    {
        float now = Time.unscaledTime;
        bool suppressed =
            !VRSession.Active
            || !LocomotionConfig.StepWarning
            || !canFollow
            || now - stickMovedAt < StepWarn.StickQuiet
            || RigDriver.NeckRoomSpeed > StepWarn.NeckWalkSpeed
            || Stance.Blocked
            || Stance.Reason == StanceBlock.Suppressed;
        int on = Warn.On;
        int off = Warn.Off;
        int ticks = Warn.Ticks;
        // The whole walk, settles included, is the body moving: the warning stays gone until it ends.
        bool tick = Warn.Update(now, Stance.WarnToStep, suppressed, Stance.Walking, glancing);
        StanceCounters.CountStepWarn(Warn.On - on, Warn.Off - off, Warn.Ticks - ticks);
        if (!tick)
            return;
        // StepWarn paces the ticks on the vocabulary ramp's own 0.3-0.1 s curve; the ramp gives the felt pulse.
        WarnRamp.Reset();
        WarnRamp.TryTick(now, StepWarn.Urgency(Stance.WarnToStep), out var pulse);
        bool left = VRInput.OffHandLeft;
        bool delivered = Haptics.Play(left, pulse, HapticPriority.Cue, duckTail: false);
        CueLog.Capture.Feel(left, CueFeel.StepWarn, pulse.Amplitude, delivered, Haptics.Muted, now);
    }

    /// <summary>Lean trace only: one line per stance walk phase change (push, settle, done, given up), so a run shows
    /// each push's length and how far the body sprang back after it (walks of a few frames, 85 % back).</summary>
    private static void TraceStance(
        StanceWalkPhase from,
        float seconds,
        float debt,
        float request,
        NVector2 worldDebt,
        NVector2 feet,
        float yaw,
        NVector2 velocity
    )
    {
        if (Time.unscaledTime >= RigDriver.TraceLeanUntil && !Diagnostics.DebugLog.Verbose)
            return;
        var heading = Stance.Heading;
        var bodyFeet = YawMath.Rotate(feet, -yaw);
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[player.locomotion] stance t{Time.unscaledTime:0.00} {from} {seconds:0.00} s -> {Stance.State}{(Stance.Blocked ? " (blocked)" : Stance.Rested ? " (rested)" : "")}: debt {debt:0.000} m, push {Stance.Pushes} from {Stance.PushFrom:0.000} m, closest {Stance.Closest:0.000} m, request {request:0.00}, push-len {Stance.PushSeconds:0.00} s, headway {Stance.Headway:0.000} m, spring-back {Stance.SpringBack:0.000} m, feet-behind {Stance.FeetBehind:0.000} m, slew {Stance.InputSlew:0.0}/s, along {NVector2.Dot(worldDebt, heading):0.000} across {NVector2.Dot(worldDebt, new NVector2(heading.Y, -heading.X)):0.000} feet f{bodyFeet.Y:0.000} r{bodyFeet.X:0.000} yaw-off {Mathf.DeltaAngle(Stance.SteppedYaw, yaw):0.0} v-along {NVector2.Dot(velocity, heading):0.000} push-off {Mathf.DeltaAngle(yaw, YawMath.Yaw(heading)):0} reason {Stance.Reason}{(from == StanceWalkPhase.Settle ? SettleTrace(heading) : "")}"
            )
        );
    }

    /// <summary>What a settle that ended saw of the view's travel since its push, or since the view last moved on in
    /// it (<c>re-anchored</c>, how often), along the line's push (the new one when it pushed again): the debt's change and the body point's travel the head-moved
    /// test sums, and the velocity's integral beside them, so the line says whether the head or the body moved the view
    /// (#123).</summary>
    private static string SettleTrace(NVector2 heading) =>
        System.FormattableString.Invariant(
            $" settle-view {Stance.SettleView.Length():0.000} (debt {NVector2.Dot(Stance.SettleDebtChange, heading):+0.000;-0.000}, body {NVector2.Dot(Stance.SettleBody, heading):+0.000;-0.000}, body-pt {NVector2.Dot(Stance.SettleBodyPoint, heading):+0.000;-0.000}) debt-speed {Stance.DebtSpeed:0.00} re-anchored {Stance.SettleAnchors} moved-on {Stance.MovedOn}"
        );

    /// <summary>The kinds of suppression, indexed by <see cref="SuppressedBy"/> and named in the notice's log line.</summary>
    private static readonly string[] SuppressReasons =
    {
        "head tracking loss",
        "a shove",
        "an outside impulse",
        "a steady outside force with no baseline yet",
        "a slide",
        "steep or moving ground",
    };

    /// <summary>The kind (<see cref="SuppressReasons"/> index) that began the current suppression, -1 when none.</summary>
    private static int suppressFirst = -1;

    /// <summary>Every kind seen in the current suppression, one bit per <see cref="SuppressReasons"/> index.</summary>
    private static int suppressSeen;

    /// <summary>What keeps the walk waiting, as a <see cref="SuppressReasons"/> index: head tracking loss when nothing
    /// outside (<paramref name="outside"/>) suppresses it.</summary>
    private static int SuppressedBy(CharacterData data, bool shoving, bool outside)
    {
        if (!outside)
            return 0;
        if (shoving)
            return 1;
        if (Share.ImpulseRule(Time.time))
            return Share.Steady(Time.time) ? 3 : 2;
        return data.sinceFallSlide < HoldGate.SlideCooldown ? 4 : 5;
    }

    /// <summary>The other kinds in <paramref name="seen"/> than <paramref name="first"/>, for the log line only.</summary>
    private static string OtherReasons(int first, int seen)
    {
        var others = new System.Collections.Generic.List<string>();
        for (int k = 0; k < SuppressReasons.Length; k++)
        {
            if (k != first && (seen & (1 << k)) != 0)
                others.Add(SuppressReasons[k]);
        }
        return others.Count == 0 ? "none" : string.Join(", ", others);
    }

    /// <summary>The suppressed walk's notice (#169): NotNow on the off hand, the ring at the feet and one soft
    /// tick, once per suppression; the log names the kind that began the suppression, the others seen since, and the
    /// outside share's state.</summary>
    private static void NoticeSuppressed(Character c, float owed, int first, int seen)
    {
        StanceCounters.CountSuppressionCue();
        var feet = c.data.isGrounded ? c.data.groundPos : c.Center;
        bool shown = Affordance.Inform(
            VRInput.OffHandLeft,
            feet,
            DenyReason.NotNow,
            DenyHint.At(feet),
            HintText.BodyWaits,
            keep: true
        );
        float now = Time.time;
        Plugin.Log.LogInfo(
            System.FormattableString.Invariant(
                $"[player.locomotion] stance walk waits for {SuppressReasons[first]} (also {OtherReasons(first, seen)}): debt {owed:0.000} m held {Stance.Delay:0.0} s, share steady {Share.Steady(now)} baseline {Share.HasBaseline} acting {Share.Acting(now)}, notice {(shown ? "shown" : "not shown (another cue on the hand)")}"
            )
        );
    }

    private static readonly RaycastHit[] groundHits = new RaycastHit[4];

    /// <summary>Frames (the check runs from CharacterInput.Sample) on which a loose body that cannot carry the feet was
    /// seen moving under the ground point or a foot (<see cref="HoldGate.Carries"/>): the self-test's proof that a dropped item came under the foot.</summary>
    internal static int LooseUnderfoot { get; private set; }

    /// <summary>The body stands on ground steeper than it can stand on (it slides, CharacterMovement's max angle) or on
    /// a moving body that carries it (<see cref="HoldGate.Carries"/>): the game moves it, not PeakXR. A dropped item
    /// rolling under the foot counted too, and let the view go (#382). It looks under the game's ground point and under
    /// each foot: the ground point is the step's highest contact (CharacterMovement.cs:724-752) and jumps between the
    /// feet, so an item under the other foot went unseen (vr.321, 1 drop in 6).</summary>
    private static bool OnMovingOrSteepGround(Character c)
    {
        var d = c.data;
        var gate = AvatarPoseDriver.GateInputs(c);
        if (!(gate.SlopeDeg < gate.MaxSlopeDeg))
            return true;
        bool loose = false;
        var parts = c.refs.ragdoll != null ? c.refs.ragdoll.partDict : null;
        bool moving =
            MovingUnder(d.groundPos, ref loose)
            || MovingUnderFoot(parts, BodypartType.Foot_L, d.groundPos.y, ref loose)
            || MovingUnderFoot(parts, BodypartType.Foot_R, d.groundPos.y, ref loose);
        if (loose)
            LooseUnderfoot++;
        return moving;
    }

    private static bool MovingUnderFoot(
        System.Collections.Generic.Dictionary<BodypartType, Bodypart> parts,
        BodypartType foot,
        float groundY,
        ref bool loose
    )
    {
        if (parts == null || !parts.TryGetValue(foot, out var part) || part == null)
            return false;
        var at = part.transform.position;
        return MovingUnder(new Vector3(at.x, groundY, at.z), ref loose);
    }

    /// <summary>A body moving under <paramref name="ground"/> that carries the feet; <paramref name="loose"/> notes one
    /// that cannot.</summary>
    private static bool MovingUnder(Vector3 ground, ref bool loose)
    {
        int n = Physics.RaycastNonAlloc(
            ground + Vector3.up * 0.2f,
            Vector3.down,
            groundHits,
            0.5f,
            HelperFunctions.AllPhysicalExceptCharacter,
            QueryTriggerInteraction.Ignore
        );
        for (int i = 0; i < n; i++)
        {
            var body = groundHits[i].rigidbody;
            if (body == null)
                continue;
            var v = body.GetPointVelocity(groundHits[i].point);
            if (!(v.x * v.x + v.z * v.z > 0.05f * 0.05f))
                continue;
            if (HoldGate.Carries(body.mass, body.isKinematic))
                return true;
            loose = true;
        }
        return false;
    }

    private static float nextLeanTrace;

    /// <summary>Head this far (m) from a body that cannot follow: warned before the 1 m recenter fade.</summary>
    private const float FarWarning = 0.8f;

    /// <summary>
    /// The head drifted from a body that cannot step after it (climbing, hanging, airborne, carried), or the body's
    /// stance walk stalled against something: before the recenter fade, a NotNow refusal on the dominant hand with a ring at the body's feet, the spot to come back to.
    /// Once per drift; armed again back inside half the distance.
    /// </summary>
    private static void WarnFar(Character c, bool canFollow, bool stickIdle, bool stalled)
    {
        float far = HeadOffBody;
        if (far < FarWarning * 0.5f)
            warnedFar = false;
        // A walk the body could not finish also fades: it gets the same reason.
        if (warnedFar || !stickIdle || (!stalled && (canFollow || far < FarWarning)))
            return;
        warnedFar = true;
        var feet = c.data.isGrounded ? c.data.groundPos : c.Center;
        // One hand, and not one busy with its own action (BodyFeedback.BodyHand): one refusal ring shows at a time.
        if (BodyFeedback.BodyHand(VRInput.LeftHanded, out bool hand))
            Affordance.DenyKept(
                hand,
                feet,
                DenyReason.NotNow,
                DenyHint.At(feet),
                HintText.BodyStays
            );
    }

    /// <summary>Widest angle (degrees) between the pointing hand and a teammate it picks.</summary>
    private const float PointCone = 15f;

    /// <summary>Seconds between the stepped switches: the game's switch transition (MainCameraMovement.cs:193-201,
    /// sinceSwitch over 0.2 s) must finish before the next one counts.</summary>
    private const float WatchStep = 0.6f;

    /// <summary>
    /// WS-D4: while spectating, point either hand at a teammate and pull its trigger to watch them. Vanilla
    /// only steps through players (SwapSpecPlayer, MainCameraMovement.cs:221), so this presses its own "next" once
    /// per <see cref="WatchStep"/> until that teammate is watched: nothing new reaches the network. A contact tick
    /// when the view lands on them; CantSwitch at the hand when nobody is pointed at or they cannot be watched.
    /// </summary>
    private static void PointToWatch(
        Character c,
        CharacterInput input,
        bool dominantLeft,
        bool spectating
    )
    {
        bool pressedLeft = TriggerPressed(ref pointTriggerLeft, VRInput.Left, spectating);
        bool pressedRight = TriggerPressed(ref pointTriggerRight, VRInput.Right, spectating);
        if (!spectating)
        {
            watchGoal = null;
            return;
        }
        var spec = MainCameraMovement.specCharacter;
        if (pressedLeft || pressedRight)
        {
            // Both at once: the dominant hand points.
            watchLeft = pressedLeft && pressedRight ? dominantLeft : pressedLeft;
            var pick = PointedTeammate(c, watchLeft);
            if (pick == null)
                Affordance.DenyKeptAtHand(
                    watchLeft,
                    DenyReason.CantSwitch,
                    default,
                    HintText.WatchNobody
                );
            else if (pick == spec)
                Affordance.Contact(watchLeft);
            else
            {
                watchGoal = pick;
                watchPressesLeft = Character.AllCharacters.Count + 1;
                watchNextPress = 0f;
            }
        }
        if (watchGoal == null)
            return;
        if (spec == watchGoal)
        {
            Affordance.Contact(watchLeft);
            watchGoal = null;
            return;
        }
        // Your own body cannot be switched away from (MainCameraMovement.cs:189).
        if (!watchGoal.data.canBeSpectated || watchPressesLeft <= 0 || spec == c)
        {
            Affordance.DenyKeptAtHand(
                watchLeft,
                DenyReason.CantSwitch,
                default,
                HintText.WatchRefused
            );
            watchGoal = null;
            return;
        }
        if (Time.unscaledTime < watchNextPress)
            return;
        input.spectateRightWasPressed = true;
        watchPressesLeft--;
        watchNextPress = Time.unscaledTime + WatchStep;
    }

    /// <summary>A tracked hand's trigger crossed into a full pull this frame (0.7 in, 0.3 out).</summary>
    private static bool TriggerPressed(ref bool down, in HandState hand, bool spectating)
    {
        bool now = spectating && hand.Tracked && hand.Trigger > (down ? 0.3f : 0.7f);
        bool pressed = now && !down;
        down = now;
        return pressed;
    }

    /// <summary>The watchable teammate nearest that hand's pointing ray, within <see cref="PointCone"/>.</summary>
    private static Character PointedTeammate(Character self, bool dominantLeft)
    {
        var rig = VRRig.Instance;
        // The aim pose: the ray out of the controller's front, not the grip's +Z (along the handle).
        var aim = rig != null ? rig.Aim(dominantLeft) : null;
        if (aim == null)
            return null;
        Character best = null;
        float bestAngle = PointCone;
        foreach (var ch in Character.AllCharacters)
        {
            if (ch == null || ch == self || ch.isBot || !ch.data.canBeSpectated)
                continue;
            float angle = Vector3.Angle(aim.forward, ch.Center - aim.position);
            if (angle < bestAngle)
            {
                bestAngle = angle;
                best = ch;
            }
        }
        return best;
    }

    /// <summary>
    /// A spectate flick with nobody else to watch: your own body (solo, or the last one standing) cannot be
    /// switched away from (MainCameraMovement.HandleSpecSelection, :189), and a lone teammate has no next one
    /// (SwapSpecPlayer, :221). CantSwitch at the hand whose stick flicked.
    /// </summary>
    private static readonly VRAction[] SwitchActions =
    {
        VRAction.HotbarNext,
        VRAction.HotbarPrevious,
        VRAction.PutAway,
        VRAction.Backpack,
    };

    /// <summary>A stick item switch, X put-away or X-hold backpack the game will ignore (CharacterItems.DoSwitching,
    /// CharacterItems.cs:735: climbing, on a rope, mid-use, a sticky item, locked from switching) gets the body
    /// slots' refusal cue at the pressing hand instead of nothing.</summary>
    private static void DenyBlockedSwitch(Character c, bool dominantLeft)
    {
        foreach (var action in SwitchActions)
        {
            if (!Mapper.Pressed(action))
                continue;
            if (Inventory.BodyInventory.SwitchBlocked(c))
                Affordance.DenyAtHand(
                    ActionLeft(action, dominantLeft),
                    Inventory.BodyInventory.BlockReason(c)
                );
            return;
        }
    }

    /// <summary>The controller an action is on, for its cue (the off hand if the layout does not say).</summary>
    private static bool ActionLeft(VRAction action, bool dominantLeft) =>
        ControllerLabels.ForAction(
            action,
            dominantLeft,
            LocalHold.ItemInLeftHand,
            out var actionLeft,
            out _
        )
            ? actionLeft
            : !dominantLeft;

    private static void DenyLoneSpectate(Character c, VRAction action, bool dominantLeft)
    {
        var spec = MainCameraMovement.specCharacter;
        bool other = false;
        if (spec != null && spec != c)
        {
            foreach (var ch in PlayerHandler.GetAllPlayerCharacters())
            {
                if (ch != spec && ch.data.canBeSpectated && !ch.isBot)
                {
                    other = true;
                    break;
                }
            }
        }
        if (other)
            return;
        Affordance.DenyKeptAtHand(
            ActionLeft(action, dominantLeft),
            DenyReason.CantSwitch,
            default,
            HintText.WatchNoOneElse
        );
    }

    /// <summary>
    /// The held item reacts to scroll: the game's own scroll prompt flag (GUIManager.cs:1207) or a subscribed
    /// scroll-button handler (Item.cs:170-176).
    /// </summary>
    private static bool WantsScroll(Item item) =>
        item.UIData.hasScrollingInteract
        || item.OnScrollForwardPressed != null
        || item.OnScrollBackwardPressed != null
        || item.OnScrollForwardHeld != null
        || item.OnScrollBackwardHeld != null;

    /// <summary>
    /// ResetInput does not clear these while input is blocked (CharacterInput.cs:304 vs :212), so a press written on
    /// the last unblocked frame would repeat every frame a menu stays open. Clear them once on that transition.
    /// </summary>
    private static void ClearSticky(CharacterInput input)
    {
        if (!wroteSticky)
            return;
        wroteSticky = false;
        input.pingWasPressed = false;
        input.scrollForwardWasPressed = input.scrollForwardIsPressed = false;
        input.scrollBackwardWasPressed = input.scrollBackwardIsPressed = false;
        input.spectateLeftWasPressed = input.spectateRightWasPressed = false;
        input.sprintToggleIsPressed = false;
    }

    private static NVector2 Num2(Vector2 v) => new(v.x, v.y);

    private static Vector2 ToUnity(NVector2 v) => new(v.X, v.Y);
}
