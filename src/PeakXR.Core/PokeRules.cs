using System;

namespace PeakXR.Core;

/// <summary>
/// Which control a fingertip is over and whether a poke may press it, shared by every world-menu poke
/// (ui.world MenuPoke).
/// </summary>
public static class PokeRules
{
    /// <summary>
    /// Fingertip this far in front of a control (m) counts as over it: hover tick and press candidate. Wider than
    /// <see cref="PokeButton"/>'s 2.5 cm arm distance so a fast finger (2 m/s at 90 Hz) still arms in front.
    /// </summary>
    public const float HoverDepth = 0.08f;

    /// <summary>Trigger at or past the laser's release threshold (PointerHands' 0.35): that hand drives the laser.</summary>
    public const float TriggerHeld = 0.35f;

    /// <summary>Coplanar slack (m): candidates this close in depth are ranked by draw order instead.</summary>
    public const float SamePlane = 0.005f;

    /// <summary>Whether a fingertip <paramref name="front"/> metres in front of a control (negative behind) is over it.</summary>
    public static bool Over(float front, bool inside, float behindLimit) =>
        inside && front <= HoverDepth && front >= -behindLimit;

    /// <summary>
    /// One frame of a poke over the current target: no target resets the press, so a finger that left a control
    /// and comes back through the panel from behind never presses.
    /// </summary>
    public static bool Step(PokeButton poke, float front, bool hasTarget)
    {
        if (!hasTarget)
        {
            poke.Reset();
            return false;
        }
        return poke.Update(front, inside: true);
    }

    /// <summary>The laser owns the press: the poking hand's trigger is held, or a laser press is on this control.</summary>
    public static bool MayPress(float trigger, bool laserPressingSame) =>
        trigger < TriggerHeld && !laserPressingSame;

    /// <summary>The fingertip came in along the panel's normal more than across it: between the last sample at arming
    /// distance and the press it moved <paramref name="lateral"/> metres sideways and <paramref name="depth"/> metres
    /// toward the panel. A hand stroking across a page (a swipe) crosses the same depth while moving sideways.</summary>
    public static bool Straight(float lateral, float depth) => depth > 0f && lateral <= depth;

    /// <summary>Sideways travel (m) along the page after a press that makes it a stroke: fingertips laid on a page and
    /// slid to turn it, not a press attempt. Well under a page swipe's travel, well over a poke's wobble.</summary>
    public const float SlideTravel = 0.03f;

    /// <summary>A push that reached the panel has ended as a press attempt: the fingertip is back out at
    /// <paramref name="armDistance"/> having slid less than <see cref="SlideTravel"/> since the press.</summary>
    public static bool Withdrew(float slide, float front, float armDistance) =>
        front >= armDistance && slide < SlideTravel;

    /// <summary>
    /// Whether candidate (front, sortingOrder, depth) beats the best so far: nearer the fingertip in depth; within
    /// <see cref="SamePlane"/> of it, the one drawn on top (higher canvas sorting order, then higher Graphic.depth).
    /// </summary>
    public static bool Wins(
        float front,
        int order,
        int depth,
        float bestFront,
        int bestOrder,
        int bestDepth
    )
    {
        if (float.IsInfinity(bestFront))
            return true;
        float near = MathF.Abs(front),
            bestNear = MathF.Abs(bestFront);
        if (MathF.Abs(near - bestNear) > SamePlane)
            return near < bestNear;
        return order != bestOrder ? order > bestOrder : depth > bestDepth;
    }
}
