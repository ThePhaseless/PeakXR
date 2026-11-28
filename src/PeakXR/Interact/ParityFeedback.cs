using PeakXR.Core;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact;

/// <summary>
/// Tells the VR player why a gesture did nothing when PeakXR holds it to what a vanilla player could do (reach,
/// feed angle, piton time). A clamp must never fail silently. Forwards to the shared affordance service
/// (<see cref="Affordance"/>: denied haptic, red ring, reason label) with what would work instead: the end of the
/// real reach, or where to stand to feed. With ui.affordance not installed it falls back to a bare haptic, once per attempt, so a clamp never fails silently.
/// The hammer's hold (<see cref="KeepHolding"/>) is no refusal: a silent white ring while reported, nothing else.
/// Callers may call it every frame while the refusal holds; the service rate-limits it.
/// </summary>
internal static class ParityFeedback
{
    /// <summary>The interaction point is farther from the head than vanilla's 2 m. Label: "Too far".</summary>
    public const string TooFar = "too_far";

    /// <summary>The friend is outside the item's vanilla feed angle. Label: "Wrong angle".</summary>
    public const string WrongAngle = "wrong_angle";

    /// <summary>Every hammer strike is in, but the vanilla cast time has not run yet: a hover ring while reported, no
    /// sound or haptic. Label: "Keep holding".</summary>
    public const string KeepHolding = "keep_holding";

    /// <summary>The fallback's own attempt gate: a refusal reported every frame buzzes once, a retry after a gap
    /// again.</summary>
    private static readonly DenyGate FallbackGate = new();

    /// <summary>A refusal at <paramref name="worldPos"/> for the hand that attempted it.</summary>
    public static void Denied(bool left, Vector3 worldPos, string reason)
    {
        if (reason == KeepHolding)
        {
            Affordance.Hover(left, worldPos, DenyReason.KeepHolding);
            return;
        }
        if (!Affordance.Enabled)
        {
            var why = reason == TooFar ? DenyReason.OutOfReach : DenyReason.WrongAngle;
            if (!FallbackGate.NewAttempt(why, left, Time.unscaledTime))
                return;
            // No pattern runtime without ui.affordance, so one long pulse stands in for the DENY triple.
            Haptics.Play(left, HapticVocabulary.Rumble(0.5f, 0.18f), HapticPriority.Alert);
            Plugin.Log.LogDebug($"[parity] denied {reason} at {worldPos}");
            return;
        }
        if (reason == TooFar)
            Affordance.Deny(left, worldPos, DenyReason.OutOfReach, ReachHint(left, worldPos));
        else
            Affordance.Deny(left, worldPos, DenyReason.WrongAngle, FeedHint());
    }

    /// <summary>The hand ray's real reach (InteractPatches.Raycasts: <c>Interaction.distance</c> minus the hand's
    /// offset from the camera) ends here on the way to the target.</summary>
    private static DenyHint ReachHint(bool left, Vector3 target)
    {
        var rig = VRRig.Instance;
        var aim = rig != null ? rig.Aim(left) : null;
        var cam = MainCamera.instance;
        var interaction = Interaction.instance;
        if (aim == null || cam == null || interaction == null)
            return default;
        float reach = Mathf.Max(
            0f,
            interaction.distance - Vector3.Distance(cam.transform.position, aim.position)
        );
        return DenyHint.Range(aim.position, target, reach);
    }

    /// <summary>
    /// Where to stand to feed: vanilla compares the friend's flat look with the reverse of yours
    /// (CharacterInteractible.cs:164-176) against the item's <c>overrideFeedAngleMinMax</c>. Standing 0.7 m from
    /// them on the line of the window's middle angle, facing them, satisfies it.
    /// </summary>
    private static DenyHint FeedHint()
    {
        var friend = SocialHands.Instance.FeedTarget;
        var c = Character.localCharacter;
        var item = c != null ? c.data.currentItem : null;
        if (friend == null || friend.character == null || item == null)
            return default;
        var look = HelperFunctions.ZeroY(friend.character.data.lookDirection);
        if (look.sqrMagnitude < 1e-4f)
            return default;
        float mid = item.overrideFeedAngle
            ? (item.overrideFeedAngleMinMax.x + item.overrideFeedAngleMinMax.y) * 0.5f
            : 0f;
        var stand =
            friend.character.Center + Quaternion.Euler(0f, mid, 0f) * look.normalized * 0.7f;
        return DenyHint.At(stand);
    }
}
