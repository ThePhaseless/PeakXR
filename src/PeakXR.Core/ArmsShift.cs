using System.Numerics;

namespace PeakXR.Core;

/// <summary>
/// How far the arms and a held item have moved the view root (the ragdoll's mass centre) since the view was placed. The
/// view leaves it out: the trunk and its eyes stay where they are under a reach, which moves the root by up to 0.07 m, so a
/// view that rode it stood off the eyes, and the stance owed or hid the difference (#318, #368). Read from the pose as it
/// is, never added up, so nothing drifts.
/// </summary>
public sealed class ArmsShift
{
    Vector2 _placed;
    float _heading;
    bool _have;

    /// <summary>The shift now (level world m).</summary>
    public Vector2 Off { get; private set; }

    /// <summary>How much of this step's change the turn alone made (level world m): the body turning about its whole mass
    /// centre swings the trunk round it. The caller shifts the view's anchors by it, so a turn moves no view.</summary>
    public Vector2 Turned { get; private set; }

    /// <summary>The view is being placed, or rides a root the arms do not move: the next step starts from the arms as they
    /// are then.</summary>
    public void Drop()
    {
        _have = false;
        Off = Turned = Vector2.Zero;
    }

    /// <param name="reach">The root off the trunk's mass centre (level world m).</param>
    /// <param name="heading">The hips' heading the reach was read at (degrees): arms that turn with the body are no
    /// shift.</param>
    public Vector2 Step(Vector2 reach, float heading)
    {
        var now = YawMath.Rotate(reach, -heading);
        if (!_have)
            _placed = now;
        Turned = _have ? YawMath.Rotate(Off, heading - _heading) - Off : Vector2.Zero;
        _have = true;
        _heading = heading;
        Off = YawMath.Rotate(now - _placed, heading);
        return Off;
    }
}
