namespace PeakXR.Core;

/// <summary>
/// Where the VR sprint control goes in the game's input, so Locomotion.SprintMode behaves the same under either game
/// Sprint input setting (3.1.0, CharacterMovement.cs:257-279) and on 3.0.1. On the ground PeakXR flips the game's
/// toggle latch itself and writes no press edge (the game would flip it again under its Toggle setting); off the
/// ground a press edge only arms the climb jump (CharacterClimbing.cs:124-128).
/// </summary>
public readonly struct SprintRoute
{
    /// <summary>Flip the game's sprintToggleEnabled latch this frame.</summary>
    public readonly bool FlipToggle;

    /// <summary>Write sprintToggleWasPressed (the climb jump's edge).</summary>
    public readonly bool TogglePress;

    /// <summary>Write sprintToggleIsPressed (held while climbing, as 3.0.1's toggle mode did).</summary>
    public readonly bool ToggleHeld;

    /// <summary>Write sprintIsPressed (hold mode).</summary>
    public readonly bool Held;

    public SprintRoute(bool flipToggle, bool togglePress, bool toggleHeld, bool held)
    {
        FlipToggle = flipToggle;
        TogglePress = togglePress;
        ToggleHeld = toggleHeld;
        Held = held;
    }
}

/// <summary>The decision table behind <see cref="SprintRoute"/>.</summary>
public static class SprintInput
{
    public static SprintRoute Route(
        bool toggleMode,
        bool grounded,
        bool climbing,
        bool pressed,
        bool held
    ) =>
        new(
            flipToggle: toggleMode && grounded && pressed,
            togglePress: !grounded && pressed,
            toggleHeld: toggleMode && climbing && held,
            held: !toggleMode && held
        );
}
