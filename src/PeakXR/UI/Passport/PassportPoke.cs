using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.Passport;

/// <summary>
/// Try a cosmetic on by touch: the free hand points (index straight) and pokes a cell of the hand-held passport, which
/// presses it like a finger on a page. The press is the cell's own <c>PassportButton.Click</c> (A/PassportButton.cs:63,
/// equipping through PassportManager.SetOption :277), so a locked cell still refuses through
/// <see cref="PassportLockPatch"/>, at the poking hand. An equip ticks the hand once. A cell takes a pointing index
/// only; any other fingertip pushed straight through one is told how to press (#432).
/// </summary>
internal static class PassportPoke
{
    private static readonly PokeButton Poke = new();

    // The same bar for a fingertip that is not pointing: it presses nothing, it is told how to press (#432).
    private static readonly PokeButton Open = new();

    /// <summary>Seconds before a fingertip that is not pointing is told again.</summary>
    private const float TellAgain = 5f;
    private static Vector2 armedAt;
    private static float armedFront;
    private static bool tellDue;

    // A straight push reached a cell; it is told once the tip backs out without sliding (laid-on-and-slid is a swipe).
    private static bool pushed;
    private static Vector2 pushedAt;
    private static float slide;
    private static float toldAt = float.NegativeInfinity;

    /// <summary>True while a poke drives the click, so the lock refusal lands on the poking hand.</summary>
    public static bool Active { get; private set; }

    public static bool Left { get; private set; }

    /// <summary>Last tick's fingertip distance in front of the page (m), the cell under it and the pointing state,
    /// for self-test logs.</summary>
    public static float LastFront { get; private set; }

    public static PassportButton LastHit { get; private set; }

    public static bool LastPointing { get; private set; }

    /// <summary>Equips by poke since start, for the self-test.</summary>
    public static int Equips { get; private set; }

    /// <summary>Index straight, the other fingers closed: the hand presses instead of swiping a page.</summary>
    public static bool Pointing(bool left) =>
        VRInput.Hand(left).Tracked && GripIntent.IsPointing(LocalAvatar.ControllerCurls(left));

    public static void Reset()
    {
        Poke.Reset();
        Open.Reset();
        pushed = false;
        tellDue = false;
        toldAt = float.NegativeInfinity;
    }

    /// <summary>What a fingertip that is not pointing is told: the pose, or the laser for a hand that cannot make it
    /// (no trigger touch sensor and no finger tracking, LocalAvatar.ControllerCurls).</summary>
    internal static string PressHint(bool left)
    {
        ref var h = ref VRInput.Hand(left);
        return h.NoTriggerTouch && h.SkeletalCurls == null
            ? DenyText.AimToPress
            : DenyText.PointToPress;
    }

    /// <summary>Per frame while the passport is open at the other hand; <paramref name="canvas"/> is its placed canvas.</summary>
    public static void Tick(VRRig rig, PassportManager passport, Transform canvas, bool left)
    {
        var aim = rig.Aim(left);
        LastPointing = Pointing(left);
        LastHit = null;
        if (aim == null || !VRInput.Hand(left).Tracked)
        {
            Poke.Reset();
            Open.Reset();
            pushed = false;
            return;
        }
        // The drawn index fingertip, as the VR keyboard pokes with.
        var tip = Avatar.DrawnHands.PokeTip(rig, left);
        PassportButton hit = null;
        foreach (var b in passport.buttons)
        {
            if (b == null || !b.gameObject.activeInHierarchy)
                continue;
            var rect = (RectTransform)b.transform;
            var p = rect.InverseTransformPoint(tip);
            if (rect.rect.Contains(new Vector2(p.x, p.y)))
            {
                hit = b;
                break;
            }
        }
        // The page faces the eyes along its -Z, so "in front" is toward -Z (as the VR keyboard).
        var local = canvas.InverseTransformPoint(tip) * canvas.lossyScale.x;
        float front = -local.z;
        LastFront = front;
        LastHit = hit;
        if (LastPointing)
        {
            Open.Reset();
            pushed = false;
            if (Poke.Update(front, hit != null) && hit != null)
                Press(hit, left);
        }
        else
        {
            Poke.Reset();
            // #432: a fingertip that is not pointing presses nothing (the open hand turns pages). A push straight
            // through a cell and back out is told how to press; a hand stroking across the page, or laid on it and
            // slid, is a swipe.
            var at = new Vector2(local.x, local.y);
            if (pushed)
            {
                slide = Mathf.Max(slide, (at - pushedAt).magnitude);
                if (slide >= PokeRules.SlideTravel)
                    pushed = false;
                else if (PokeRules.Withdrew(slide, front, Open.ArmDistance))
                {
                    pushed = false;
                    tellDue |= Time.unscaledTime - toldAt >= TellAgain;
                }
            }
            if (front >= Open.ArmDistance)
            {
                armedAt = at;
                armedFront = front;
            }
            if (
                Open.Update(front, hit != null)
                && hit != null
                && PokeRules.MayPress(VRInput.Hand(left).Trigger, false)
                && PokeRules.Straight((at - armedAt).magnitude, armedFront - front)
            )
            {
                pushed = true;
                pushedAt = at;
                slide = 0f;
            }
        }
        // Asked until shown: a refusal just felt on this hand holds a notice back.
        if (
            tellDue
            && Affordance.Inform(
                left,
                tip,
                DenyReason.Coach,
                DenyHint.At(tip),
                PressHint(left),
                forceText: true
            )
        )
        {
            tellDue = false;
            toldAt = Time.unscaledTime;
            Plugin.Log.LogDebug("[ui.passport] told the free hand to point to press");
        }
    }

    private static void Press(PassportButton button, bool left)
    {
        bool locked = button.lockedIcon != null && button.lockedIcon.gameObject.activeSelf;
        Active = true;
        Left = left;
        try
        {
            button.Click();
        }
        finally
        {
            Active = false;
        }
        if (locked)
            return;
        Equips++;
        Affordance.Contact(left);
    }
}
