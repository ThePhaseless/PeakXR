namespace PeakXR.Core;

/// <summary>Reads an event off one of the game's "seconds since" clocks, which the event sets back to 0. A new owner's
/// clock can start at 0 too with nothing having happened: the character prefab saves <c>sincePalJump</c> as 0, so every
/// spawn read as a pal jump boost (#358). Only a reset seen on the same owner counts.</summary>
public sealed class FreshReset
{
    /// <summary>A clock under this (s) was just reset: longer than any one frame or physics step.</summary>
    public const float Window = 0.2f;

    private object owner;
    private bool was;

    /// <summary>Once per frame; true on the frame the reset shows.</summary>
    public bool Update(object clockOwner, float since)
    {
        bool fresh = since < Window;
        bool fire = fresh && !was && ReferenceEquals(owner, clockOwner);
        owner = clockOwner;
        was = fresh;
        return fire;
    }
}
