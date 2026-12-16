namespace PeakXR.Core;

/// <summary>What the game's hold-progress ring is currently showing (UI_UseItemProgress priority order).</summary>
public enum ProgressSource
{
    None,
    ClimbingSpike,
    Item,
    Interactable,
}

public enum ProgressPulse
{
    None,

    /// <summary>The fill crossed a step boundary (a quarter by default).</summary>
    Step,

    /// <summary>The hold finished.</summary>
    Complete,
}

/// <summary>
/// Picks the hand that carries the progress ring: the hand doing the action, so the ring sits where the
/// player is looking anyway instead of at the centre of the view.
/// </summary>
public static class ProgressHand
{
    /// <param name="aimHand">Hand whose ray drives interaction: -1 none, 0 left, 1 right.</param>
    /// <param name="gripHand">Hand whose grip presses interact: -1 none, 0 left, 1 right.</param>
    /// <param name="leftHanded">The dominant hand is the left.</param>
    /// <param name="pitonHand">The climbing hand setting a pocketed piton (Tools.HandPiton): -1 none, 0 left,
    /// 1 right. With no item in hand, a piton cast's ring is that hand's.</param>
    public static bool PickLeft(
        ProgressSource source,
        bool hasItem,
        bool itemInLeft,
        int aimHand,
        int gripHand = -1,
        bool leftHanded = false,
        int pitonHand = -1
    )
    {
        if (source == ProgressSource.ClimbingSpike && !hasItem && pitonHand >= 0)
            return pitonHand == 0;
        if (source is ProgressSource.Item or ProgressSource.ClimbingSpike)
            return itemInLeft;
        if (aimHand >= 0)
            return aimHand == 0;
        // A grip pressing interact without a ray: that hand is the one holding on.
        if (gripHand >= 0)
            return gripHand == 0;
        // Interact button without a hand ray: the free hand is the one reaching out, else the dominant one.
        return hasItem ? !itemInLeft : leftHanded;
    }
}

/// <summary>
/// Haptic cues for a hold-to-use fill: a light tick at each step and a stronger one on completion, so
/// a long hold can be timed without looking at the ring. When the caller cannot tell whether the cast
/// finished, a hide right after the fill was nearly full counts as completion, because the game resets
/// progress in the frame the cast finishes.
/// </summary>
public sealed class ProgressPulseTracker
{
    public int Steps = 4;
    public float CompleteAt = 0.95f;

    private float last;
    private bool visible;
    private bool completed;

    /// <param name="finished">On a hide: whether the cast finished (an item's <c>finishedCast</c>, Item.cs:909; a let-go
    /// clears it, :926), or null when the source cannot say (an interactable), to judge by the fill.</param>
    public ProgressPulse Update(bool shown, float progress, bool? finished = null)
    {
        if (!shown)
        {
            var done = visible && !completed && (finished ?? last >= CompleteAt);
            visible = false;
            completed = false;
            last = 0f;
            return done ? ProgressPulse.Complete : ProgressPulse.None;
        }

        if (!visible || progress < last)
        {
            // Fresh cast (first frame shown, or the fill restarted).
            visible = true;
            completed = false;
            last = 0f;
        }

        var previous = last;
        last = progress;
        if (completed)
            return ProgressPulse.None;
        if (progress >= 1f)
        {
            completed = true;
            return ProgressPulse.Complete;
        }
        var steps = Steps < 1 ? 1 : Steps;
        return (int)(progress * steps) > (int)(previous * steps)
            ? ProgressPulse.Step
            : ProgressPulse.None;
    }
}
