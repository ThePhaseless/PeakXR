using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Aim;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// The plugin's half of <see cref="LookDownLock"/> (#169): what the body, the held item and one head ray say this
/// physics step. The lock only judges; this reads the game. Allocation-free, with at most one ray per step while the
/// lock is arming and none while it holds.
/// </summary>
internal static class LookDownSense
{
    private static Item aimedOf;
    private static bool aimed;

    /// <summary>The last cast's level distance to the ground hit (world metres; +inf for no hit), NaN before a cast.</summary>
    internal static float Ground { get; private set; } = float.NaN;

    /// <summary>The last cast's drop below the feet plane (world metres; +inf for no hit), NaN before a cast.</summary>
    internal static float Drop { get; private set; } = float.NaN;

    /// <summary>The eye's height over the feet plane (world metres) at the last read, for the log and the self-tests:
    /// <see cref="LookDownLock.GroundReach"/> and <see cref="LookDownLock.CliffDrop"/> assume about 1.6 m.</summary>
    internal static float Eye { get; private set; } = float.NaN;

    /// <summary>The aim pitch the last read saw (degrees down; NaN with nothing aimed), for the log.</summary>
    internal static float AimPitch { get; private set; } = float.NaN;

    /// <summary>Forgets the last cast: the model halted.</summary>
    internal static void Reset()
    {
        Ground = float.NaN;
        Drop = float.NaN;
    }

    /// <summary>This step's lock inputs. <paramref name="free"/> is <c>HoldGate.Free</c> as the torso model reads it;
    /// <paramref name="locked"/> the lock's state before this step, which needs no ray.</summary>
    internal static LookDownInputs Read(Character c, bool free, bool locked)
    {
        var d = c.data;
        var item = d.currentItem;
        var inputs = new LookDownInputs
        {
            Free = free && VRInput.HeadTracked,
            // The held item's use held or casting (Item.cs:301, :342, :344), or a piton hammered from the belt
            // (CharacterItems.cs:86-99; its cast UpdateClimbingSpikeUse, CharacterItems.cs:981-1027; Character.refs.items,
            // Character.cs:58).
            ItemInUse =
                (
                    item != null
                    && (item.isUsingPrimary || item.isUsingSecondary || item.castProgress > 0f)
                ) || (c.refs.items != null && c.refs.items.climbingSpikeCastProgress > 0f),
            AimPitchDeg = AimPitchDeg(item),
            PitchDeg = BodySlotLayout.HeadPitchDeg(VRInput.HeadRotation.N()),
            GroundDistance = float.PositiveInfinity,
            GroundDrop = float.PositiveInfinity,
        };
        AimPitch = inputs.AimPitchDeg;
        var rig = VRRig.Instance;
        if (rig == null || rig.Head == null)
        {
            Eye = float.NaN;
            return inputs;
        }
        var eye = rig.Head.position;
        // The ground plane under the feet: one ground contact (CharacterData.cs:64) and its normal, current while the
        // model is free, which needs the body grounded.
        var normal = d.groundNormal.normalized;
        Eye = Vector3.Dot(eye - d.groundPos, normal);
        // Cast only where the lock's rule reads the ray (LookDownLock.Update): arming, free, no use, no aim down.
        if (
            locked
            || !inputs.Free
            || inputs.ItemInUse
            || inputs.AimPitchDeg >= LookDownLock.EnterPitch
            || !(inputs.PitchDeg >= LookDownLock.EnterPitch)
        )
            return inputs;
        // Terrain and Map only (HelperFunctions.cs:27): the player's own colliders are not in it, so a deep look
        // meets the ground under the feet.
        if (
            Physics.Raycast(
                eye,
                rig.Head.forward,
                out var hit,
                LookDownLock.RayLength,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
        )
        {
            var level = hit.point - eye;
            level.y = 0f;
            inputs.GroundDistance = level.magnitude;
            inputs.GroundDrop = Vector3.Dot(d.groundPos - hit.point, normal);
        }
        Ground = inputs.GroundDistance;
        Drop = inputs.GroundDrop;
        return inputs;
    }

    /// <summary>Degrees below level of an aimed item's aim with a finger on its trigger, else NaN. Aimed means a
    /// launcher or a held piton's blade (<see cref="ItemHoldInfo.Aimed"/>/<see cref="ItemHoldInfo.Barrel"/>,
    /// ItemHoldInfo.cs:903-904) or the rope spool (<c>RopeTier</c>, as <c>AimReticle.Classify</c> treats it,
    /// AimReticle.cs:201-205); the finger is the aim line's own intent rule (AimReticle.cs:141-142). The game aims
    /// from the camera with <see cref="AimConfig.AimFromHand"/> off, so the head's pitch is the aim then.</summary>
    private static float AimPitchDeg(Item item)
    {
        if (item == null)
        {
            aimedOf = null;
            return float.NaN;
        }
        if (!ReferenceEquals(item, aimedOf))
        {
            aimedOf = item;
            // Info rebinds one shared instance: keep the flags, never the reference.
            var info = HeldItemPoints.Info(item);
            aimed =
                (info != null && (info.Aimed || info.Barrel))
                || item.TryGetComponent<RopeTier>(out _);
        }
        if (!aimed)
            return float.NaN;
        ref var hand = ref VRInput.Hand(LocalHold.ItemInLeftHand);
        if (!hand.TriggerTouch && hand.Trigger <= AimReticle.TriggerAimThreshold)
            return float.NaN;
        Quaternion rot;
        if (!AimConfig.Instance.AimFromHand)
        {
            var rig = VRRig.Instance;
            if (rig == null || rig.Head == null)
                return float.NaN;
            rot = rig.Head.rotation;
        }
        else if (!HandAim.TryHeld(out _, out rot))
            return float.NaN;
        return BodySlotLayout.HeadPitchDeg(rot.N());
    }
}
