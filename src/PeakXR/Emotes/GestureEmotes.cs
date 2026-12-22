using System;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Interact;
using PeakXR.Rig;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Emotes;

/// <summary>
/// Gesture emotes (D5): wave a raised open hand side to side to play the game's wave emote, hold a fist out with the
/// thumb up for the thumbs-up. They play through vanilla CharacterAnimations.PlayEmote (A/CharacterAnimations.cs:410,
/// the call the emote wheel makes, EmoteWheel.cs:87), so every peer sees them. The emotes are found by name in the
/// wheel's own data (EmoteWheel.data), so nothing new is hard-coded. Not tracked while climbing (rope and vine too),
/// carrying a friend, passed out, dead, in a menu or with a wheel open, nor on a hand whose grip is busy (a climber's
/// reaching hands look like a wave, an ordinary grip like a thumbs-up). The thumbs-up also needs an empty-handed fist
/// held still out in front, its thumb just lifted off a button (EmoteGestures.ThumbIntent). Gestures track only on
/// the ground and away from holds, so noise is never refused. One wave plays the emote once however long it goes on,
/// and a wave the cooldown refused stays refused until a new wave (WaveGesture.Ongoing); the wave reads the hand's
/// own travel in tracking space, so a head turn or a stick walk is not a wave (#440).
/// </summary>
[DefaultExecutionOrder(31060)]
internal sealed class GestureEmotes : MonoBehaviour
{
    /// <summary>A wave counts from about chin height: 15 cm under the eyes.</summary>
    private const float WaveMargin = -0.15f;

    /// <summary>An open hand: the grip let go.</summary>
    private const float OpenGrip = 0.3f;

    /// <summary>Vanilla ends an emote after 2 s (CharacterAnimations.cs:278); no second one meanwhile.</summary>
    private const float Cooldown = 2f;

    private static Action<CharacterAnimations, string> playEmote;
    private static bool created;

    private readonly WaveGesture leftWave = new();
    private readonly WaveGesture rightWave = new();
    private readonly DwellGesture leftThumb = new() { Dwell = EmoteGestures.ThumbDwell };
    private readonly DwellGesture rightThumb = new() { Dwell = EmoteGestures.ThumbDwell };

    /// <summary>Per hand (left, right): when the thumb was last on a button (<c>Time.unscaledTime</c>), never on a
    /// controller with no thumb sensors (<see cref="EmoteGestures.ThumbJustLifted"/>).</summary>
    private static readonly float[] thumbOnAt = { float.NegativeInfinity, float.NegativeInfinity };

    /// <summary>Gestures were tracked last frame (none of the early outs in <see cref="LateUpdate"/>).</summary>
    private static bool tracking;

    private static readonly float[] playedAt = { float.NegativeInfinity, float.NegativeInfinity };
    private static readonly float[] tookAt = { float.NegativeInfinity, float.NegativeInfinity };

    /// <summary>Per hand: when the lift-free thumbs-up pose began (<c>Time.unscaledTime</c>), -inf while it is not
    /// held. Times the "touch and lift thumb" coach (<see cref="EmoteGestures.ThumbCoach"/>, #146).</summary>
    private static readonly float[] poseAt = { float.NegativeInfinity, float.NegativeInfinity };

    private const string CoachText = "Touch and lift thumb";

    /// <summary>
    /// This empty hand's grip may be the thumbs-up's fist, not a grab (interact.physical, #82): gestures are tracked,
    /// nothing is held, the hand is out in front and short of a reach (<see cref="EmoteGestures.ThumbOutFront"/>) and the thumb is lifted
    /// and up (<see cref="EmoteGestures.ThumbLifted"/>), just now (<see cref="EmoteGestures.ThumbJustLifted"/>). Read live, so it holds on the
    /// frame the grip closes, still or not.
    /// </summary>
    internal static bool ThumbPosed(bool left)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(left) : null;
        if (
            !tracking
            || c == null
            || c.data.currentItem != null
            || hand == null
            || rig.Head == null
            || !ThumbJustLifted(left)
            || !VRInput.Hand(left).Tracked
        )
            return false;
        var head = rig.Head.position;
        var p = Rig.RealScale.Real(hand.position, head);
        var flat = rig.Head.forward;
        flat.y = 0f;
        flat = flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward;
        return EmoteGestures.ThumbOutFront(Vector3.Dot(p - head, flat), head.y - p.y, Stretch(left))
            && EmoteGestures.ThumbLifted(
                LocalAvatar.ControllerCurls(left),
                Vector3.Dot(hand.ThumbSide(), Vector3.up)
            );
    }

    /// <summary>When a gesture emote last played on this hand (<c>Time.unscaledTime</c>).</summary>
    internal static float PlayedAt(bool left) => playedAt[left ? 0 : 1];

    /// <summary>When the thumbs-up last fired on this hand (<c>Time.unscaledTime</c>, the clock of interact.physical's
    /// grip times), played or held back by the cooldown: its fist is the gesture's either way, so it presses no
    /// interact (interact.physical, #82).</summary>
    internal static float TookAt(bool left) => tookAt[left ? 0 : 1];

    private GUIManager gui;
    private Emote wave,
        thumbsUp;
    private float nextAt;

    /// <summary>The last emote a gesture played (its animation name), for the self-test.</summary>
    public static string LastPlayed { get; private set; }

    /// <summary>Emotes played by a gesture since start, for the self-test.</summary>
    public static int PlayCount { get; private set; }

    /// <summary>The wave emote's animation found in the wheel data, or null.</summary>
    public static string WaveAnim { get; private set; }

    /// <summary>The thumbs-up emote's animation found in the wheel data, or null.</summary>
    public static string ThumbsUpAnim { get; private set; }

    private struct Emote
    {
        public string Anim;
    }

    /// <summary>Resolves the game's emote call inside Install, so a rename fails the feature there.</summary>
    internal static void Resolve() =>
        playEmote = GameMember.Delegate<Action<CharacterAnimations, string>>(
            typeof(CharacterAnimations),
            "PlayEmote",
            new[] { typeof(string) }
        );

    /// <summary>On every <see cref="VRSession.Started"/>; the first one's object stays through a VR restart.</summary>
    internal static void Create()
    {
        if (created)
            return;
        created = true;
        var go = new GameObject("PeakXR_GestureEmotes");
        DontDestroyOnLoad(go);
        go.AddComponent<GestureEmotes>();
    }

    private void LateUpdate()
    {
        // Before the early outs: a thumb on the stick through a climb or a menu still came off it just now.
        NoteThumb(true);
        NoteThumb(false);
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var current = GUIManager.instance;
        if (
            !VRSession.Active
            || !EmotesFeature.Gestures.Value
            || c == null
            || current == null
            || rig == null
            || rig.Head == null
            || rig.LeftHand == null
            || rig.RightHand == null
            || c.data.dead
            || c.data.passedOut
            || c.data.fullyPassedOut
            // Airborne: a jump or a fall, where arms fly about and the ground-only emotes would only be refused.
            || !c.data.isGrounded
            || EmoteGestures.Busy(
                c.data.isClimbingAnything,
                c.data.IsCarryingCharacter,
                false,
                c.refs.afflictions.isStruggling
            )
            || c.refs.stats.won
            || current.wheelActive
            || current.windowBlockingInput
            || GUIManager.InPauseMenu
        )
        {
            Reset();
            return;
        }
        tracking = true;
        if (current != gui)
        {
            gui = current;
            Find(current);
        }

        // The gestures are the player's, in real seconds (Speedy Mode, GameUtils.cs:84); the cooldown follows the
        // game's emote, on its clock.
        float dt = Time.unscaledDeltaTime;
        var head = rig.Head.position;
        // The wave reads the hand's own travel in tracking space, along the head's level right there: a head turn, a
        // snap turn or a stick walk moves neither, so a still hand never waves (#440).
        var side = VRInput.HeadRotation * Vector3.right;
        side.y = 0f;
        side = side.sqrMagnitude > 1e-4f ? side.normalized : Vector3.right;
        bool holding = c.data.currentItem != null;
        bool leftFree = !holding || (!LocalHold.TwoHand && !LocalHold.ItemInLeftHand);
        bool rightFree = !holding || (!LocalHold.TwoHand && LocalHold.ItemInLeftHand);
        // A grip that took or started something (a handle, a friend, a lid), or a hand reaching for something (rock
        // at it, the climb ring or the grab glow on it) is busy, not gesturing: reaching up a rock face or for a rope
        // overhead looks like a wave.
        bool leftBusy = HandBusy(true, rig.LeftHand.position);
        bool rightBusy = HandBusy(false, rig.RightHand.position);
        // The gesture thresholds (EmoteGestures, WaveGesture) are the player's real metres around the head.
        var l = Rig.RealScale.Real(rig.LeftHand.position, head);
        var r = Rig.RealScale.Real(rig.RightHand.position, head);
        bool leftOpen =
            leftFree && !leftBusy && VRInput.Left.Tracked && VRInput.Left.Grip < OpenGrip;
        bool rightOpen =
            rightFree && !rightBusy && VRInput.Right.Tracked && VRInput.Right.Grip < OpenGrip;

        // A hand joining a wave the other hand already fired is the same wave: no second emote, no buzz (#440).
        bool leftGoing = leftWave.Ongoing;
        bool rightGoing = rightWave.Ongoing;
        bool wavedLeft =
            leftWave.Update(
                leftOpen && EmoteGestures.Raised(l.y, head.y, WaveMargin),
                VRInput.Left.Position.N(),
                side.N(),
                dt
            ) && !rightGoing;
        bool wavedRight =
            rightWave.Update(
                rightOpen && EmoteGestures.Raised(r.y, head.y, WaveMargin),
                VRInput.Right.Position.N(),
                side.N(),
                dt
            ) && !leftGoing;
        var forward = rig.Head.forward;
        leftThumb.Dwell = EmoteGestures.ThumbDwellAt(Stretch(true));
        rightThumb.Dwell = EmoteGestures.ThumbDwellAt(Stretch(false));
        bool poseLeft = Thumb(true, rig.LeftHand, head, forward, holding, leftBusy);
        bool poseRight = Thumb(false, rig.RightHand, head, forward, holding, rightBusy);
        bool thumbLeft = leftThumb.Update(poseLeft && ThumbJustLifted(true), dt);
        bool thumbRight = rightThumb.Update(poseRight && ThumbJustLifted(false), dt);
        if (thumbLeft)
            tookAt[0] = Time.unscaledTime;
        if (thumbRight)
            tookAt[1] = Time.unscaledTime;
        // Before the cooldown return: the coach answers a thumb the lift window refused, not the cooldown.
        Coach(true, poseLeft, leftThumb.Dwell, rig.LeftHand.position);
        Coach(false, poseRight, rightThumb.Dwell, rig.RightHand.position);
        if (Time.time < nextAt)
        {
            // A dwell gesture fires once per hold and a wave once per wave (WaveGesture.Ongoing): one buzz that the
            // cooldown held it back, never silence, and then nothing. A refused wave stays refused however long it
            // goes on, like a held thumbs-up; the emote comes from a new wave after WaveGesture.Window without a
            // swing (#440). On the hand that would have played (the wave first, as below).
            if (wavedLeft || wavedRight)
                Refuse("wave", wavedLeft);
            else if (thumbLeft || thumbRight)
                Refuse("thumbs-up", thumbLeft);
            return;
        }
        if (wavedLeft || wavedRight)
            Play(c, wave, wavedLeft);
        else if (thumbLeft || thumbRight)
            Play(c, thumbsUp, thumbLeft);
    }

    /// <summary>The thumbs-up pose (EmoteGestures.ThumbIntent) without its lift term: a tracked fist, thumb lifted and
    /// up, held still out in front and short of a reach, empty-handed and not busy. The callers add
    /// <see cref="ThumbJustLifted"/> for the emote; the pose alone times the coach (#146).</summary>
    private static bool Thumb(
        bool left,
        Transform hand,
        Vector3 head,
        Vector3 forward,
        bool holding,
        bool busy
    )
    {
        ref var state = ref VRInput.Hand(left);
        if (!state.Tracked)
            return false;
        var p = Rig.RealScale.Real(hand.position, head);
        var flat = forward;
        flat.y = 0f;
        flat = flat.sqrMagnitude > 1e-4f ? flat.normalized : Vector3.forward;
        return EmoteGestures.ThumbIntent(
            EmoteGestures.ThumbsUp(
                LocalAvatar.ControllerCurls(left),
                Vector3.Dot(hand.ThumbSide(), Vector3.up)
            ),
            true,
            holding,
            busy,
            Vector3.Dot(p - head, flat),
            head.y - p.y,
            state.Velocity.magnitude,
            Stretch(left)
        );
    }

    /// <summary>A teal "touch and lift thumb" ring on a hand whose thumbs-up pose is held past its dwell with the
    /// thumb long off, and no emote fired on this lift (<see cref="EmoteGestures.ThumbCoach"/>, #146).</summary>
    private static void Coach(bool left, bool posed, float dwell, Vector3 handPos)
    {
        int i = left ? 0 : 1;
        if (!posed)
        {
            poseAt[i] = float.NegativeInfinity;
            return;
        }
        float now = Time.unscaledTime;
        if (float.IsNegativeInfinity(poseAt[i]))
            poseAt[i] = now;
        if (
            EmoteGestures.ThumbCoach(
                now - thumbOnAt[i],
                now - poseAt[i],
                dwell,
                tookAt[i] > thumbOnAt[i]
            )
        )
            Affordance.Mark(left, handPos, DenyHint.At(handPos), CoachText);
    }

    private static void NoteThumb(bool left)
    {
        ref var state = ref VRInput.Hand(left);
        if (
            state.PrimaryTouch
            || state.SecondaryTouch
            || state.StickTouch
            || state.ThumbrestTouch
            || state.Primary
            || state.Secondary
        )
            thumbOnAt[left ? 0 : 1] = Time.unscaledTime;
    }

    private static bool ThumbJustLifted(bool left) =>
        EmoteGestures.ThumbJustLifted(Time.unscaledTime - thumbOnAt[left ? 0 : 1]);

    /// <summary>How far this hand is out, on the reach's own measure and arm (Core <see cref="ReachOut"/>,
    /// <see cref="PalmReach.Arm"/>, tracking space), for <see cref="EmoteGestures.ThumbMaxStretch"/> (#146).</summary>
    private static float Stretch(bool left)
    {
        var headRotation = VRInput.HeadRotation.N();
        return ReachOut.Stretch(
            ReachOut.Shoulder(
                HeadNeck.Point(VRInput.HeadPosition.N(), headRotation, HeadNeck.Offset, 1f),
                BodySlotLayout.HeadYawDeg(headRotation),
                left
            ),
            VRInput.Hand(left).Position.N(),
            PalmReach.Arm
        );
    }

    /// <summary>This hand reaches for something (<see cref="EmoteGestures.HandBusy"/>), or holds a caught friend: its
    /// shaking is no wave (#451).</summary>
    private static bool HandBusy(bool left, Vector3 hand) =>
        SocialHands.Instance.HoldsFriend(left)
        || EmoteGestures.HandBusy(
            MidGrab(left),
            AtHold(hand),
            Interact.Climb.ClimbHover.Shown(left),
            // A pointed pick's glow is the aim's, not the hand's: the wave and thumbs-up still read (#270).
            PhysicalInteraction.GripPreview(left) != null
                && !PhysicalInteraction.PreviewPointed(left)
        );

    /// <summary>This hand's grip took or started something (PhysicalInteraction.HandAction: a grab, climb, second
    /// hand, extension), or holds a target. The fallback Interact of a grip on empty air is not busy.</summary>
    private static bool MidGrab(bool left)
    {
        var action = PhysicalInteraction.HandAction(left);
        return (action != GripPressAction.None && action != GripPressAction.Interact)
            || PhysicalInteraction.HandTarget(left) != null;
    }

    /// <summary>Plays the emote. Gestures are only tracked on the ground, so a ground-only emote
    /// (EmoteWheelData.requireGrounded) is never refused from a gesture.</summary>
    private void Play(Character c, Emote emote, bool left)
    {
        if (emote.Anim == null)
            return;
        nextAt = Time.time + Cooldown;
        playedAt[left ? 0 : 1] = Time.unscaledTime;
        LastPlayed = emote.Anim;
        PlayCount++;
        Plugin.Log.LogInfo(
            $"[avatar.emotes] gesture emote '{emote.Anim}' played ({(left ? "left" : "right")} hand)"
        );
        playEmote(c.refs.animations, emote.Anim);
    }

    /// <summary>The emote cooldown held a gesture back: one buzz at the hand, one log line (#440).</summary>
    private static void Refuse(string gesture, bool left)
    {
        Affordance.DenyAtHand(left, DenyReason.TooSoon);
        Plugin.Log.LogInfo(
            $"[avatar.emotes] gesture {gesture} held back by the emote cooldown ({(left ? "left" : "right")} hand)"
        );
    }

    /// <summary>The hand is within reach of terrain it would climb (interact.physical's climb probe: a sphere of
    /// <c>Interaction.ClimbGrabRadius</c> on the terrain map).</summary>
    private static bool AtHold(Vector3 hand)
    {
        var cfg = InteractConfig.Instance;
        return cfg.PhysicalClimb
            && Physics.CheckSphere(
                hand,
                cfg.ClimbRadius,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            );
    }

    private void Find(GUIManager current)
    {
        wave = thumbsUp = default;
        WaveAnim = ThumbsUpAnim = null;
        var wheel =
            current.emoteWheel != null
                ? current.emoteWheel.GetComponentInChildren<EmoteWheel>(true)
                : null;
        if (wheel == null || wheel.data == null)
            return;
        foreach (var d in wheel.data)
        {
            if (d == null || string.IsNullOrEmpty(d.anim))
                continue;
            if (wave.Anim == null && Names(d, "wave"))
                wave = new Emote { Anim = d.anim };
            if (thumbsUp.Anim == null && Names(d, "thumb"))
                thumbsUp = new Emote { Anim = d.anim };
        }
        WaveAnim = wave.Anim;
        ThumbsUpAnim = thumbsUp.Anim;
        Plugin.Log.LogInfo(
            $"[avatar.emotes] gesture emotes: wave '{wave.Anim ?? "none"}', thumbs-up '{thumbsUp.Anim ?? "none"}'"
        );
    }

    private static bool Names(EmoteWheelData d, string word) =>
        d.anim.Contains(word, StringComparison.OrdinalIgnoreCase)
        || (d.emoteName != null && d.emoteName.Contains(word, StringComparison.OrdinalIgnoreCase));

    private void Reset()
    {
        tracking = false;
        // Hands down, not a new wave: a hop, a menu or a climb mid-wave must not re-arm it (#440).
        float dt = Time.unscaledDeltaTime;
        leftWave.Update(false, 0f, dt);
        rightWave.Update(false, 0f, dt);
        leftThumb.Reset();
        rightThumb.Reset();
        poseAt[0] = poseAt[1] = float.NegativeInfinity;
    }
}
