namespace PeakXR.Core;

/// <summary>What the body and the head ray say this physics step, for <see cref="LookDownLock"/>. The plugin casts
/// the ray; the lock only judges.</summary>
public struct LookDownInputs
{
    /// <summary><c>HoldGate.Free</c> as the torso model uses it, with the head tracked.</summary>
    public bool Free;

    /// <summary>The held item's use is held or casting, or a piton is being hammered from the belt
    /// (<c>climbingSpikeCastProgress &gt; 0</c>).</summary>
    public bool ItemInUse;

    /// <summary>Degrees below level of an aimed item's aim with a finger on its trigger; NaN when nothing is
    /// aimed.</summary>
    public float AimPitchDeg;

    /// <summary>The head's pitch, degrees, positive down.</summary>
    public float PitchDeg;

    /// <summary>World metres, level, from the eye to where the head ray meets terrain; +inf when nothing is hit within
    /// <see cref="LookDownLock.RayLength"/> or the ray was not cast.</summary>
    public float GroundDistance;

    /// <summary>World metres the hit lies below the ground plane under the feet (a walkable slope reads about 0, a hit
    /// above it is negative); +inf when nothing is hit or the ray was not cast.</summary>
    public float GroundDrop;
}

/// <summary>
/// Holds the chest's heading while the player looks down at the ground near their feet (#169): a look down is
/// usually at the belt, a leg or a hip slot, and the hands then move to uncover something there, which must not turn
/// the chest. Only the head ray is a gaze signal today, so a belt look is told from a look at a cliff, far down a
/// slope or down an aim by what the ray hits and by the body's state. It enters at <see cref="EnterPitch"/> and holds
/// until the head comes up past <see cref="ExitPitch"/>: hysteresis, no timer.
/// </summary>
public sealed class LookDownLock
{
    /// <summary>The head pitch that takes the lock, and the aim pitch that refuses or ends it.</summary>
    public const float EnterPitch = 35f;

    /// <summary>A held lock ends once the head pitch is under this.</summary>
    public const float ExitPitch = 25f;

    /// <summary>Farthest level distance to the ray's ground hit that counts as near the feet, world metres. PEAK's eye
    /// stands 1.17-1.48 m over the feet (rig run 1), so a 35 degree look over flat ground meets it 1.7-2.1 m ahead, but
    /// looks down the falling beach (vr.273, the vr.45c slope) took the lock at 2.31-2.49 m: keep the reach, do not
    /// scale it by the eye.</summary>
    public const float GroundReach = 2.5f;

    /// <summary>Deepest the hit may lie below the feet plane before it is a cliff or a ledge, world metres (a terrain
    /// step, not eye-relative).</summary>
    public const float CliffDrop = 0.5f;

    /// <summary>The plugin's head ray length, metres.</summary>
    public const float RayLength = 6f;

    public const string NotFree = "not free";
    public const string ItemInUse = "item in use";
    public const string Aiming = "aiming";
    public const string HeadUp = "head up";
    public const string Pitch = "pitch";
    public const string Drop = "no ground near the feet";
    public const string Far = "ground far ahead";

    /// <summary>The chest's heading holds (the hand axis is off).</summary>
    public bool Locked { get; private set; }

    /// <summary>Null while locked (or before any step), else the first refusal of the last step.</summary>
    public string Why { get; private set; }

    /// <summary>One physics step; returns <see cref="Locked"/>.</summary>
    public bool Update(in LookDownInputs i)
    {
        Why = Refusal(i, Locked);
        Locked = Why == null;
        return Locked;
    }

    /// <summary>Ends the lock: the model halted (climb, rope, carry, water, ragdoll).</summary>
    public void Reset()
    {
        Locked = false;
        Why = null;
    }

    private static string Refusal(in LookDownInputs i, bool locked)
    {
        if (!i.Free)
            return NotFree;
        if (i.ItemInUse)
            return ItemInUse;
        if (i.AimPitchDeg >= EnterPitch)
            return Aiming;
        // Once locked the gaze may wander anywhere: only the pitch (or the gates above) releases it.
        if (locked)
            return i.PitchDeg >= ExitPitch ? null : HeadUp;
        if (!(i.PitchDeg >= EnterPitch))
            return Pitch;
        if (!(i.GroundDrop <= CliffDrop))
            return Drop;
        if (!(i.GroundDistance <= GroundReach))
            return Far;
        return null;
    }
}
