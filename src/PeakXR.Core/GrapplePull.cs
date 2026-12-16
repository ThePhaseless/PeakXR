namespace PeakXR.Core;

/// <summary>
/// The local player's own rescue-hook pull (RescueHook.RPCA_RescueWall, RescueHook.cs:398): the game drops the body
/// into a short fall for it (<c>Fall(selfFallSeconds)</c>, :407), so its ragdoll control reads 0 until the pull lets
/// go (:362-395) and climbs back at 0.5/s after (Character.cs:1143). The pull is the player's own aimed move, so the
/// view and the hands stay on the body through it and its recovery: a detached tumble view there left the hands
/// metres from the wall the hook pulled them to.
/// </summary>
public sealed class GrapplePull
{
    /// <summary>Slack past the hook's own <c>maxWallHookTime</c>: the game lets go on the first fixed step with
    /// <c>sinceFire &gt; maxWallHookTime</c> (RescueHook.cs:201), while the shot is stamped at frame time.</summary>
    public const float LetGoSlackSeconds = 0.5f;

    /// <summary>Seconds after the let-go: ragdoll control climbs from 0 to 0.5 at the game's 0.5/s in 1 s
    /// (Character.cs:1143), plus a margin.</summary>
    public const float RecoverSeconds = 1.5f;

    bool _pulling;
    bool _released;
    float _start;
    float _letGo;
    float _maxPull;

    /// <param name="hookSeconds">The hook's <c>maxWallHookTime</c> (RescueHook.cs:61): the game's longest wall or air
    /// pull. The prefab sets 2 s, not the field's default 1 s.</param>
    public void Shot(float now, float hookSeconds)
    {
        _pulling = true;
        _released = false;
        _start = now;
        _maxPull = hookSeconds + LetGoSlackSeconds;
    }

    /// <summary>The hook let go. True when that ended this player's own wall pull (not a friend pull). A pull older
    /// than the hook's longest pull lost its hook without a let-go (RescueHook.OnDestroy sends none), so this let-go
    /// is a later friend pull's.</summary>
    public bool LetGo(float now)
    {
        if (!_pulling || now - _start > _maxPull)
        {
            _pulling = false;
            return false;
        }
        _pulling = false;
        _released = true;
        _letGo = now;
        return true;
    }

    /// <param name="falling">The body's fall timer runs (<c>fallSeconds &gt; 0</c>): after the let-go that is a new
    /// tumble, not the hook's.</param>
    public bool Covers(float now, bool falling) =>
        _pulling
            ? now - _start <= _maxPull
            : _released && !falling && now - _letGo <= RecoverSeconds;
}
