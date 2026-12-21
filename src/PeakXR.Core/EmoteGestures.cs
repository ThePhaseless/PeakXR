using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// Emotes acted out with the hands instead of picked from the wheel (D5): a raised open hand swung side to side
/// waves, an empty fist held out in front with the thumb up is a thumbs-up. Also the emote wheel's own gate, so a
/// refused open gets a cue.
/// </summary>
public static class EmoteGestures
{
    /// <summary>A hand counts as raised once it is above <paramref name="headY"/> plus <paramref name="margin"/>
    /// (negative: below the eyes, about shoulder-to-chin height).</summary>
    public static bool Raised(float handY, float headY, float margin) => handY > headY + margin;

    /// <summary>
    /// A thumbs-up on a controller: the grip closed and the index on the trigger (a fist), the thumb lifted off every
    /// button, and the thumb side of the hand (<paramref name="thumbUp"/>: the controller's up axis dotted with world
    /// up) pointing up.
    /// </summary>
    public static bool ThumbsUp(in FingerCurls c, float thumbUp) =>
        ThumbLifted(c, thumbUp)
        && c.Index >= FingerCurlMapper.TriggerTouchCurl
        && c.Middle > 0.6f
        && c.Ring > 0.6f
        && c.Pinky > 0.5f;

    /// <summary>The thumbs-up's thumb: lifted off every button with the thumb side up. With the grip closing, the fist
    /// may be a thumbs-up before its fingers have curled (issue #82).</summary>
    public static bool ThumbLifted(in FingerCurls c, float thumbUp) =>
        c.Thumb < 0.3f && thumbUp > 0.7f;

    /// <summary>A thumbs-up is held at least this far in front of the eyes (flat), clear of a fist at your side.</summary>
    public const float ThumbReach = 0.3f;

    /// <summary>...and at most this far below the eyes: chest height or above, not a fist at the hip.</summary>
    public const float ThumbDrop = 0.45f;

    /// <summary>...and slower than this (m/s) for the whole dwell: a swing or a reach is not a gesture.</summary>
    public const float StillSpeed = 0.3f;

    /// <summary>How long the pose is held before the emote plays.</summary>
    public const float ThumbDwell = 0.6f;

    /// <summary>...at most this much of the arm out (shoulder to hand, against the reach-out's arm, never under
    /// <see cref="ReachOut.MinArm"/>): past it a still fist is a reach (#146). Fixed, whatever the reach-out's own
    /// settings: a limit on them closed the window, and a fist past it lost the pose and pressed interact at once
    /// (#82).</summary>
    public const float ThumbMaxStretch = 0.9f;

    /// <summary>Past this much of the arm the hold is <see cref="ThumbFarDwell"/>: a fist stalled mid-reach goes to
    /// every peer, and a real thumbs-up there can take the wait.</summary>
    public const float ThumbFarStretch = 0.75f;

    /// <summary>Under <see cref="GripIntent.GestureMaxWait"/>, or the fist's interact comes due first.</summary>
    public const float ThumbFarDwell = 1f;

    /// <summary>How long the pose is held at <paramref name="stretch"/> of the arm before the emote plays.</summary>
    public static float ThumbDwellAt(float stretch) =>
        stretch > ThumbFarStretch ? ThumbFarDwell : ThumbDwell;

    /// <summary>A thumbs-up lifts the thumb: it was on a button at most this long ago (s), which covers raising the fist
    /// and the longer dwell. A fist in the same place whose thumb has long been off is a reach that stopped, and a false
    /// emote goes to every peer (#146).</summary>
    public const float ThumbLiftWindow = 2.5f;

    /// <summary>The thumb came off a button <paramref name="sinceTouch"/> seconds ago, recently enough to mean it. Never
    /// on a controller that has reported no thumb touch: without the sensor every fist reads as a lifted thumb.</summary>
    public static bool ThumbJustLifted(float sinceTouch) => sinceTouch <= ThumbLiftWindow;

    /// <summary>The thumb came off a button long ago (past <see cref="ThumbLiftWindow"/>) on a controller that has
    /// reported a touch. A never-touched controller has no thumb sensor, so a lift cannot be asked of it (#146).</summary>
    public static bool ThumbLongOff(float sinceTouch) =>
        sinceTouch > ThumbLiftWindow && !float.IsPositiveInfinity(sinceTouch);

    /// <summary>How long (s) the "touch and lift thumb" coach shows once it is due.</summary>
    public const float ThumbCoachFor = 2f;

    /// <summary>The lift-free thumbs-up pose held <paramref name="held"/> s, past its <paramref name="dwell"/>, with
    /// the thumb <see cref="ThumbLongOff"/> and no emote fired on this lift: the player meant a thumbs-up the lift
    /// window refused, so coach the lift (#146). Shown for <see cref="ThumbCoachFor"/> s.</summary>
    public static bool ThumbCoach(
        float sinceTouch,
        float held,
        float dwell,
        bool firedSinceTouch
    ) =>
        !firedSinceTouch
        && ThumbLongOff(sinceTouch)
        && held >= dwell
        && held < dwell + ThumbCoachFor;

    /// <summary>
    /// The body is doing something with its hands (climbing, on a rope or vine, carrying a friend, a grip that took or
    /// started something, struggling free of a web or fly trap): any hand pose now is part of that, not an emote.
    /// Emotes are seen by every peer, so a false one is broadcast.
    /// </summary>
    public static bool Busy(
        bool climbingAnything,
        bool carrying,
        bool midGrab,
        bool struggling = false
    ) => climbingAnything || carrying || midGrab || struggling;

    /// <summary>
    /// One hand is reaching for something, not gesturing: its grip took or started something, it is at rock it would
    /// climb, the climb ring shows under it (a ledge in or just past reach), or the grab glow shows what it would take
    /// (a rope, vine, handle or item in reach). Open hands raised for a rope overhead read as a wave (issue #84).
    /// </summary>
    public static bool HandBusy(bool midGrab, bool atRock, bool climbRing, bool grabGlow) =>
        midGrab || atRock || climbRing || grabGlow;

    /// <summary>
    /// A deliberate thumbs-up this frame: the <see cref="ThumbsUp"/> pose with a thumb that just came off a button
    /// (<paramref name="thumbJustLifted"/>, <see cref="ThumbJustLifted"/>), no item held, the body
    /// not <see cref="Busy"/>, the hand held out in front (<paramref name="forward"/> metres ahead of the eyes,
    /// <paramref name="belowEyes"/> metres under them, <paramref name="stretch"/> of the arm,
    /// <see cref="ThumbOutFront"/>) and still (<paramref name="speed"/> m/s).
    /// </summary>
    public static bool ThumbIntent(
        bool pose,
        bool thumbJustLifted,
        bool holdingItem,
        bool busy,
        float forward,
        float belowEyes,
        float speed,
        float stretch
    ) =>
        pose
        && thumbJustLifted
        && !holdingItem
        && !busy
        && ThumbOutFront(forward, belowEyes, stretch)
        && speed <= StillSpeed;

    /// <summary>Where a thumbs-up is held: <paramref name="forward"/> metres ahead of the eyes (flat) and
    /// <paramref name="belowEyes"/> metres under them, out in front at chest height or above, and no further out than
    /// <see cref="ThumbMaxStretch"/> of the arm. A reach's neutral wrist has the thumb side up and a thumb that is off
    /// the buttons reads as lifted, so a false one goes to every peer (#146).</summary>
    public static bool ThumbOutFront(float forward, float belowEyes, float stretch) =>
        forward >= ThumbReach && belowEyes <= ThumbDrop && stretch <= ThumbMaxStretch;

    /// <summary>
    /// Why the game will not open the emote wheel (GUIManager.UpdateEmoteWheel, A/GUIManager.cs:587-595, and
    /// canEmote :312-322), or <see cref="DenyReason.None"/> when it opens.
    /// </summary>
    public static DenyReason WheelRefusal(
        bool dead,
        bool won,
        bool climbing,
        bool otherWheel,
        bool windowBlocking
    )
    {
        if (climbing && !dead && !won)
            return DenyReason.NotWhileClimbing;
        return dead || won || climbing || otherWheel || windowBlocking
            ? DenyReason.NotNow
            : DenyReason.None;
    }
}

/// <summary>
/// A wave: the raised hand swings side to side at least <see cref="Swings"/> times, each swing at least
/// <see cref="Amplitude"/> metres, all within <see cref="Window"/> seconds. It fires once and then goes on
/// (<see cref="Ongoing"/>) until a whole <see cref="Window"/> passes with no swing, hand up or down: a hand that
/// keeps waving, or reads down for a moment (a hop, a menu), is the same wave (#440). Allocation-free.
/// </summary>
public sealed class WaveGesture
{
    public float Amplitude = 0.07f;
    public int Swings = 3;
    public float Window = 1.6f;

    private bool tracking,
        fired;
    private Vector3 last;
    private float travel,
        low,
        high,
        extreme,
        since;
    private int direction,
        swings;

    /// <summary>The wave fired and still goes on: its last swing came within <see cref="Window"/>.</summary>
    public bool Ongoing => fired;

    /// <summary>
    /// Feed it the hand's position and the level sideways axis every frame, both in a frame a head turn or a stick
    /// walk does not move (tracking space). The swing is the hand's own travel along the axis, summed frame to
    /// frame, so a still hand never waves however the head turns (#440).
    /// </summary>
    /// <returns>True on the frame the wave completes.</returns>
    public bool Update(bool raised, Vector3 hand, Vector3 side, float dt)
    {
        travel = raised && tracking ? travel + Vector3.Dot(hand - last, side) : 0f;
        last = hand;
        return Update(raised, travel, dt);
    }

    /// <summary>As above, from the hand's sideways position itself.</summary>
    /// <returns>True on the frame the wave completes.</returns>
    public bool Update(bool raised, float lateral, float dt)
    {
        // since: from the first swing until the wave fires, then from the last swing.
        if (fired || swings > 0)
        {
            since += dt;
            if (since > Window)
                Reset();
        }
        if (!raised)
        {
            // The swing count is lost; a wave that fired goes on until its window runs out.
            tracking = false;
            direction = swings = 0;
            return false;
        }
        if (!tracking)
        {
            tracking = true;
            low = high = lateral;
            return false;
        }
        if (direction == 0)
        {
            low = lateral < low ? lateral : low;
            high = lateral > high ? lateral : high;
            if (high - low < Amplitude)
                return false;
            direction = lateral >= high ? 1 : -1;
            extreme = lateral;
            swings = 1;
            since = 0f;
        }
        else if (direction > 0)
        {
            if (lateral > extreme)
                extreme = lateral;
            else if (extreme - lateral >= Amplitude)
                Turn(-1, lateral);
        }
        else if (lateral < extreme)
            extreme = lateral;
        else if (lateral - extreme >= Amplitude)
            Turn(1, lateral);

        if (fired || swings < Swings)
            return false;
        fired = true;
        since = 0f;
        return true;
    }

    private void Turn(int to, float lateral)
    {
        direction = to;
        extreme = lateral;
        swings++;
        if (fired)
            since = 0f;
    }

    // Leaves travel alone: a window expiry while raised restarts the baseline at the current travel.
    private void Reset()
    {
        tracking = fired = false;
        direction = swings = 0;
        since = 0f;
    }
}

/// <summary>A pose held for <see cref="Dwell"/> seconds (a thumbs-up). Fires once,
/// then waits for the pose to break before it can fire again.</summary>
public sealed class DwellGesture
{
    public float Dwell = 0.4f;

    private float held;
    private bool fired;

    /// <returns>True on the frame the pose completes.</returns>
    public bool Update(bool posed, float dt)
    {
        if (!posed)
        {
            Reset();
            return false;
        }
        if (fired)
            return false;
        held += dt;
        if (held < Dwell)
            return false;
        fired = true;
        return true;
    }

    public void Reset()
    {
        held = 0f;
        fired = false;
    }
}
