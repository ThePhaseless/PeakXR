using PeakXR.Core;
using PeakXR.Social;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Interact;

/// <summary>
/// Tells the VR player why a gesture did nothing when PeakXR holds it to what a vanilla player could do (reach,
/// feed angle, piton time). A clamp must never fail silently. Forwards to the shared affordance service
/// (<see cref="Affordance"/>: denied haptic, red plate) with what would work instead: the end of the
/// real reach, or where to stand to feed. With ui.affordance not installed it falls back to a bare haptic, once per attempt, so a clamp never fails silently.
/// Callers may call it every frame while the refusal holds; the service rate-limits it.
/// </summary>
internal static class ParityFeedback
{
    /// <summary>The interaction point is farther from the head than vanilla's 2 m. Plate: "Too far".</summary>
    public const string TooFar = "too_far";

    /// <summary>The friend is outside the item's vanilla feed angle. Plate: "Wrong side".</summary>
    public const string WrongAngle = "wrong_angle";

    /// <summary>The fallback's own attempt gate: a refusal reported every frame buzzes once, a retry after a gap
    /// again.</summary>
    private static readonly DenyGate FallbackGate = new();

    /// <summary>A refusal at <paramref name="worldPos"/> for the hand that attempted it.</summary>
    public static void Denied(bool left, Vector3 worldPos, string reason)
    {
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
            Affordance.Deny(
                left,
                worldPos,
                DenyReason.WrongAngle,
                FeedHint(),
                null,
                SideText(HeldItem())
            );
    }

    /// <summary>The wrong-side text for feeding <paramref name="item"/>: which side of the friend it is given from.</summary>
    public static string SideText(Item item) => HintText.WrongSide(FeedAngle(item));

    /// <summary>The middle of the item's feed window, degrees off the friend's front; 0 with no window of its own.</summary>
    private static float FeedAngle(Item item) =>
        item != null && item.overrideFeedAngle
            ? (item.overrideFeedAngleMinMax.x + item.overrideFeedAngleMinMax.y) * 0.5f
            : 0f;

    private static Item HeldItem()
    {
        var c = Character.localCharacter;
        return c != null ? c.data.currentItem : null;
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
        var item = HeldItem();
        if (friend == null || friend.character == null || item == null)
            return default;
        var look = HelperFunctions.ZeroY(friend.character.data.lookDirection);
        if (look.sqrMagnitude < 1e-4f)
            return default;
        var stand =
            friend.character.Center
            + Quaternion.Euler(0f, FeedAngle(item), 0f) * look.normalized * 0.7f;
        return DenyHint.At(stand);
    }
}
