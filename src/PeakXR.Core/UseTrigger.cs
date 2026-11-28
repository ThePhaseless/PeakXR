namespace PeakXR.Core;

/// <summary>
/// Which trigger is the game's primary use and which the secondary. The holding hand's is primary; empty-handed the
/// dominant hand's, like the mouse buttons. While exactly one hand holds the climber (a wall, rope, vine or handle) and
/// nothing is held, that hand is primary, so the free hand is the secondary use (the empty-hand reach to a friend,
/// Character.cs:1243). A piton from the pockets comes from a hand on the wall instead (<see cref="UseTrigger.Piton"/>).
/// </summary>
public static class UseHands
{
    public static bool PrimaryLeft(
        bool holding,
        bool itemLeft,
        bool dominantLeft,
        bool leftClimbs,
        bool rightClimbs
    ) =>
        holding ? itemLeft
        : leftClimbs != rightClimbs ? leftClimbs
        : dominantLeft;
}

/// <summary>
/// One hand's trigger as a use button. A fist that closes on a hold squeezes the trigger with the grip, so a hand whose
/// grip holds the climber is no use button: while climbing, the secondary use sets a piton from the pockets
/// (CharacterItems.cs:1019), and while hanging the uses run the held item. A trigger squeezed into a climb, or held while
/// its role (primary or secondary) changed, stays muted until it opens: no fresh press comes out of it. A press made
/// after the hand settled on the climber (<see cref="ClimbPress"/>) and kept down for <see cref="HoldSeconds"/> sets a
/// piton at that hand (<see cref="Piton"/>), so a closing fist never does. Any closing fist is the same: a trigger
/// squeezed with its grip (<see cref="InFist"/>) is no use until it opens, so a fist closing on a pickup never starts
/// using the item it took (issue #48).
/// </summary>
public sealed class UseTrigger
{
    /// <summary>A press this long after the hand took its hold is a deliberate one, not part of the closing fist.</summary>
    public const float SettleSeconds = 0.3f;

    /// <summary>How long a <see cref="ClimbPress"/> stays down before it sets a piton: long enough that a brushed
    /// trigger does nothing, short beside the game's own piton cast.</summary>
    public const float HoldSeconds = 0.3f;

    private bool held,
        muted,
        pressedPrimary;
    private float climbing;

    /// <summary>The trigger drives its hand's use this frame.</summary>
    public bool Down { get; private set; }

    /// <summary><see cref="Down"/> started this frame: a press that counts as a use, so a muted trigger (in a fist or
    /// on the climber) never gives one. For cues that answer a press (issue #74).</summary>
    public bool Pressed { get; private set; }

    /// <summary>This frame's press was made deliberately by a hand that has held the climber for
    /// <see cref="SettleSeconds"/>: not part of a closing fist.</summary>
    public bool ClimbPress { get; private set; }

    /// <summary>A <see cref="ClimbPress"/> is still down and its hand still holds the climber.</summary>
    public bool ClimbHold { get; private set; }

    /// <summary>This frame's press was muted by a closing fist (<see cref="InFist"/>), off the climber: a pull made
    /// with the grip may have been meant, so the caller can say it did not count (issue #48).</summary>
    public bool FistPress { get; private set; }

    /// <summary>Seconds the <see cref="ClimbHold"/> has lasted; 0 without one.</summary>
    public float ClimbHeld { get; private set; }

    /// <summary>The <see cref="ClimbHold"/> has lasted <see cref="HoldSeconds"/>: set a piton at this hand.</summary>
    public bool Piton => ClimbHold && ClimbHeld >= HoldSeconds;

    /// <param name="trigger">The trigger is held.</param>
    /// <param name="climbs">The hand's grip holds the climber.</param>
    /// <param name="primary">The hand's trigger is the primary use this frame (<see cref="UseHands"/>).</param>
    /// <param name="dt">Real frame time: <see cref="SettleSeconds"/> and <see cref="HoldSeconds"/> time the player's
    /// hand, whatever the game's time scale.</param>
    /// <param name="fist">The hand's grip is still closing (<see cref="InFist"/>): a trigger held now is part of the
    /// fist.</param>
    public void Update(bool trigger, bool climbs, bool primary, float dt, bool fist = false)
    {
        bool pressed = trigger && !held;
        // A fist's press is never deliberate, however long the hand has held on (a toggle grip's unlatch squeeze).
        ClimbPress = pressed && climbs && !fist && climbing >= SettleSeconds;
        FistPress = pressed && fist && !climbs;
        ClimbHold = ClimbPress || (ClimbHold && trigger && climbs);
        ClimbHeld = ClimbHold && !ClimbPress ? ClimbHeld + dt : 0f;
        if (!trigger)
            muted = false;
        else if (pressed)
        {
            muted = climbs || fist;
            pressedPrimary = primary;
        }
        else if (climbs || fist || primary != pressedPrimary)
            muted = true;
        climbing = climbs ? climbing + dt : 0f;
        held = trigger;
        bool was = Down;
        Down = trigger && !muted;
        Pressed = Down && !was;
    }

    /// <summary>A grip closed less than <see cref="SettleSeconds"/> ago is still closing: a full fist's index reaches
    /// the trigger a few frames after the grip.</summary>
    public static bool InFist(bool gripHeld, float gripClosedFor) =>
        gripHeld && gripClosedFor < SettleSeconds;

    public void Reset()
    {
        held = muted = false;
        climbing = 0f;
        Down = Pressed = ClimbPress = ClimbHold = FistPress = false;
        ClimbHeld = 0f;
    }
}
