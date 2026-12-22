using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Aim;
using PeakXR.Interact.Climb;
using PeakXR.Interact.Ping;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.World;

/// <summary>
/// Where <c>UI.HUD.Reticle</c> Hand puts the game's reticle, and whether it shows at all (<see cref="ReticleGate"/>,
/// #431): only over what a hand can act on. That is the thing its grip would take
/// (<see cref="PhysicalInteraction.GripPreview"/>) where its ray meets it, or its centre when the aim picked it beside
/// the ray, and the rock by a hold in reach (<see cref="ClimbHover"/>). The use hand comes first
/// (<see cref="PhysicalInteraction.UseHandLeft"/>), then the other. The game still picks the picture, so its reach,
/// kick, boost, grasp, climb jump, rope, vine, spike and out-of-stamina marks show only while a hand has such a target.
/// What only the head looks at gets none: no hand aims there and its glow marks it. A held launcher, and any item the
/// game shows its shoot reticle for, keeps it wherever it points, open sky too, because you aim with it (along its
/// barrel or two-hand axis, <see cref="HandAim.TryHeld"/>). An aimed tool's line, a throw arc and the ping preview feed it their end point
/// (<see cref="Feed"/>), so the game's own reticle marks where they end instead of a PeakXR dot. It stands aside for the
/// menu laser, for a refused aim, whose red end dot says "can't", and while the runtime has focus away. Around a
/// tool's miss its depth is held, then eased, so it does not jump at an edge (<see cref="ReticleDepth"/>, #430).
/// </summary>
internal static class HandReticle
{
    /// <summary>As far as an aimed tool's default reach (AimReticle); past it the dot holds its depth a
    /// moment, then eases out to this distance.</summary>
    private const float Range = 40f;

    private static readonly RaycastHit[] hits = new RaycastHit[16];

    private static Vector3 fed;
    private static int fedFrame = -10;

    private static Item launcherOf;
    private static bool launcher;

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

    /// <summary>The point the reticle marks this frame. False with nothing to mark (<see cref="ReticleGate.Decide"/>),
    /// no local character, an untracked hand, another aim cue on show, or the runtime has focus away.
    /// Allocation-free.</summary>
    public static bool TryPoint(out Vector3 point)
    {
        point = default;
        var c = Character.localCharacter;
        // Without focus the runtime's own pointer is up (#430).
        if (c == null || OtherCue || !VRSession.HasFocus)
            return false;
        bool isFed = Time.frameCount - fedFrame <= 1;
        var held = c.data.currentItem;
        // When the game shows its shoot reticle (GUIManager.cs:751), and for a launcher always: over a miss the rope,
        // vine and hook launchers are unusable (RopeShooter.cs:69, VineShooter.cs:33, RescueHook.cs:114) and a spawner
        // can stop being shootable (Peak/Action_RaycastSpawnSomething.cs:31), where the sight is needed most.
        bool tool =
            held != null && (IsLauncher(held) || (held.UIData.isShootable && held.CanUsePrimary()));
        bool useLeft = PhysicalInteraction.UseHandLeft(c, secondary: false);
        return TryStand(c, held, useLeft, isFed, tool, out point)
            || (!isFed && !tool && TryStand(c, held, !useLeft, false, false, out point));
    }

    /// <summary>Looked up once per held item.</summary>
    private static bool IsLauncher(Item held)
    {
        if (!ReferenceEquals(held, launcherOf))
        {
            launcherOf = held;
            launcher = HeldItemPoints.Info(held) is { Aimed: true };
        }
        return launcher;
    }

    /// <summary>One hand's stand. The hand that holds the item has no target and no ring of its own.</summary>
    private static bool TryStand(
        Character c,
        Item held,
        bool left,
        bool isFed,
        bool tool,
        out Vector3 point
    )
    {
        point = default;
        var target = PhysicalInteraction.GripPreview(left);
        bool climb = ClimbHover.Drawn(left);
        Vector3 origin = default,
            dir = default;
        RaycastHit hit = default;
        bool met = false;
        if (!isFed)
        {
            if (!tool && target == null && !climb)
                return false;
            if (
                !(
                    tool
                        ? HandAim.TryHeld(out origin, out var rotation)
                        : HandAim.TryHand(left, out origin, out rotation)
                )
            )
                return false;
            dir = rotation * Vector3.forward;
            met = Cast(c, held, origin, dir, out hit);
        }
        switch (
            ReticleGate.Decide(
                isFed,
                tool,
                target != null,
                PhysicalInteraction.PreviewPointed(left),
                met
                    && target != null
                    && ReferenceEquals(hit.collider.GetComponentInParent<IInteractible>(), target),
                climb,
                met
                    ? Vector3.Distance(hit.point, ClimbHover.Position(left))
                    : float.PositiveInfinity
            )
        )
        {
            case ReticleStand.Fed:
                point = fed;
                return true;
            case ReticleStand.Ray:
                point = tool ? origin + dir * ToolDepth(met, hit.distance) : hit.point;
                return true;
            case ReticleStand.Target:
                point = target.Center();
                return true;
            default:
                return false;
        }
    }

    /// <summary>The nearest thing the ray meets that is not the player's own body or held item: it leaves from inside
    /// both.</summary>
    private static bool Cast(
        Character c,
        Item held,
        Vector3 origin,
        Vector3 dir,
        out RaycastHit nearest
    )
    {
        nearest = default;
        int n = Physics.RaycastNonAlloc(
            origin,
            dir,
            hits,
            Range,
            HelperFunctions.AllPhysical,
            QueryTriggerInteraction.Ignore
        );
        var body = c.transform;
        var item = held != null ? held.transform : null;
        bool met = false;
        for (int i = 0; i < n; i++)
        {
            var h = hits[i];
            var t = h.collider.transform;
            if (
                (!met || h.distance < nearest.distance)
                && !t.IsChildOf(body)
                && (item == null || !t.IsChildOf(item))
            )
            {
                nearest = h;
                met = true;
            }
        }
        return met;
    }

    private static float ToolDepth(bool met, float distance)
    {
        int frame = Time.frameCount;
        // Hidden, fed or at a hand's target since the last ray frame: start at this depth, no glide in from a stale one.
        if (frame - rayFrame > 1)
            depth.Reset();
        // PoseReticle runs late and again before rendering: time passes only on the first call of a frame.
        float dt = frame == rayFrame ? 0f : Time.unscaledDeltaTime;
        rayFrame = frame;
        return depth.Update(met, met ? distance : Range, dt);
    }
}
