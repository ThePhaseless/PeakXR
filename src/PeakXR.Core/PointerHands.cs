namespace PeakXR.Core;

public enum PointerHandMode
{
    LastUsed,
    Left,
    Right,
}

/// <summary>
/// Picks which controller drives the UI laser and exposes its trigger as a click button.
/// In <see cref="PointerHandMode.LastUsed"/> the laser moves to whichever hand last pulled its
/// trigger, but never while the active hand is still holding (mid-drag). While a hand holds the open window the other
/// one has the laser (#432), and closing gives it back to the hand that had it before the opening pull.
/// </summary>
public sealed class PointerHands
{
    public PointerHandMode Mode = PointerHandMode.LastUsed;

    /// <summary>The hand that holds the open window (left true), null when none does: its laser cannot reach its own
    /// page, so the other hand has it, whatever <see cref="Mode"/> says.</summary>
    public bool? HoldingLeft;

    public readonly AnalogButton Left = new AnalogButton(0.55f, 0.35f);
    public readonly AnalogButton Right = new AnalogButton(0.55f, 0.35f);

    bool _lastLeft;
    bool _beforePull;
    bool? _heldBy;

    public bool ActiveLeft { get; private set; }

    AnalogButton Active => ActiveLeft ? Left : Right;

    public bool Pressed => Active.Pressed;
    public bool Released => Active.Released;
    public bool Held => Active.Held;

    public void Update(float leftTrigger, float rightTrigger, float dt)
    {
        bool wasHeld = Active.Held;
        Left.Update(leftTrigger, dt);
        Right.Update(rightTrigger, dt);

        // A pull that opens or closes a held window is the window's, not the laser's.
        if (Left.Pressed || Right.Pressed)
            _beforePull = _lastLeft;
        if (HoldingLeft is bool opener)
        {
            if (_heldBy is null && (opener ? Left : Right).Held)
                _lastLeft = _beforePull;
        }
        else if (_heldBy is null && !wasHeld)
        {
            if (Left.Pressed && !Right.Held)
                _lastLeft = true;
            else if (Right.Pressed && !Left.Held)
                _lastLeft = false;
        }
        _heldBy = HoldingLeft;

        ActiveLeft = HoldingLeft is bool held
            ? !held
            : Mode switch
            {
                PointerHandMode.Left => true,
                PointerHandMode.Right => false,
                _ => _lastLeft,
            };
    }
}
