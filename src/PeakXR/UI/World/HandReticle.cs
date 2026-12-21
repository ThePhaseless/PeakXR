using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Aim;
using PeakXR.Interact.Ping;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.World;

/// <summary>
/// Where <c>UI.HUD.Reticle</c> Hand puts the game's reticle: the point the aiming hand's ray meets the world. The flat
/// game's crosshair is hidden in VR, and testers missed what it told them (the default aim point, spike, rope, vine,
/// ladder, reach, grasp, boost, kick, climb jump, a shootable item's aim). The aiming hand is the one that uses: the
/// held item's (along its barrel or two-hand axis, <see cref="HandAim.TryHeld"/>), else the primary use hand
/// (<see cref="PhysicalInteraction.UseHandLeft"/>). An aimed tool's line, a throw arc and the ping preview feed it
/// their end point (<see cref="Feed"/>), so the game's own reticle marks where they end instead of a PeakXR dot. It
/// stands aside for the menu laser, for a refused aim, whose red end dot says "can't", and while the runtime has focus
/// away. Around a miss its depth is held, then eased, so it does not jump at an edge (<see cref="ReticleDepth"/>, #430).
/// </summary>
internal static class HandReticle
{
    /// <summary>As far as an aimed tool's default reach (AimReticle); past it the dot holds its depth a
    /// moment, then eases out to this distance.</summary>
    private const float Range = 40f;

    private static readonly RaycastHit[] hits = new RaycastHit[16];

    private static Vector3 fed;
    private static int fedFrame = -10;

    private static readonly ReticleDepth depth = new();
    private static int rayFrame = -10;

    /// <summary>The menu laser or a refused aim's red end dot is drawn now.</summary>
    public static bool OtherCue => LaserPointer.Showing || AimReticle.Red || PingPreview.DotRed;

    /// <summary>The game reticle stands at the hand (UI.HUD.Reticle Hand, applied to a HUD), so an aim cue feeds it its
    /// end point and leaves out its own dot.</summary>
    public static bool Takes =>
        HudSplit.ReticleRoot != null && UIWorldFeature.Settings.Reticle.Value == ReticleMode.Hand;

    /// <summary>An aim cue's end point this frame. The cues and the reticle all pose in LateUpdate in no set order,
    /// so a point fed last frame still counts.</summary>
    public static void Feed(Vector3 end)
    {
        fed = end;
        fedFrame = Time.frameCount;
    }

    /// <summary>The aimed point this frame: a fed aim end, else the aiming hand's ray. False with no local character,
    /// an untracked aiming hand, another aim cue on show, or the runtime has focus away. Allocation-free.</summary>
    public static bool TryPoint(out Vector3 point)
    {
        point = default;
        var c = Character.localCharacter;
        // Without focus the runtime's own pointer is up (#430).
        if (c == null || OtherCue || !VRSession.HasFocus)
            return false;
        if (Time.frameCount - fedFrame <= 1)
        {
            point = fed;
            return true;
        }
        var held = c.data.currentItem;
        Vector3 origin;
        Quaternion rotation;
        bool aimed =
            held != null
                ? HandAim.TryHeld(out origin, out rotation)
                : HandAim.TryHand(
                    PhysicalInteraction.UseHandLeft(c, secondary: false),
                    out origin,
                    out rotation
                );
        if (!aimed)
            return false;
        var dir = rotation * Vector3.forward;
        int n = Physics.RaycastNonAlloc(
            origin,
            dir,
            hits,
            Range,
            HelperFunctions.AllPhysical,
            QueryTriggerInteraction.Ignore
        );
        float nearest = Range;
        var body = c.transform;
        var item = held != null ? held.transform : null;
        for (int i = 0; i < n; i++)
        {
            var h = hits[i];
            // The ray leaves from inside the player's own hand and held item.
            var t = h.collider.transform;
            if (h.distance < nearest && !t.IsChildOf(body) && (item == null || !t.IsChildOf(item)))
                nearest = h.distance;
        }
        int frame = Time.frameCount;
        // Hidden or fed since the last ray frame: start at this depth, no glide in from a stale one.
        if (frame - rayFrame > 1)
            depth.Reset();
        // PoseReticle runs late and again before rendering: time passes only on the first call of a frame.
        float dt = frame == rayFrame ? 0f : Time.unscaledDeltaTime;
        rayFrame = frame;
        point = origin + dir * depth.Update(nearest < Range, nearest, dt);
        return true;
    }
}
