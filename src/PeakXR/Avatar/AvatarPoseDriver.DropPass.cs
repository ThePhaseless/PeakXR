using System.Collections.Generic;
using UnityEngine;

namespace PeakXR.Avatar;

/// <summary>
/// A dropped item and its VR dropper pass through each other until the item is out of the body (#354). Vanilla's
/// master turns their collisions off for a fixed 0.5 s (CharacterItems.cs:416, GameUtils.cs:121-135), enough for a pack
/// held 1.25 m ahead. In VR it hangs from the hand and can be laid over into the legs, so collisions came back with the
/// pack inside the body and the physics threw both: the pack landed up to 6 m off and the player's hip jumped 0.1-0.6 m.
/// A vanilla master still simulates the pack its own way; there only the dropper's own body is spared.
/// </summary>
public partial class AvatarPoseDriver
{
    private sealed class DropPass
    {
        public Item Item;
        public Collider[] Own;
        public Collider[] Body;
        public float Until;
        public bool Logged;
    }

    /// <summary>The least pass, seconds: past vanilla's 0.5 s, whose end turns the collisions on once.</summary>
    private const float DropPassSeconds = 0.6f;

    private static readonly List<DropPass> dropPasses = new();

    /// <summary>Self-test readout (vr.29): <paramref name="item"/> still passes its dropper's body.</summary>
    internal static bool DropPassing(Item item)
    {
        foreach (var p in dropPasses)
        {
            if (ReferenceEquals(p.Item, item))
                return true;
        }
        return false;
    }

    /// <summary><paramref name="item"/> was just dropped by <paramref name="dropper"/>. On every client: each simulates
    /// its own player's body, and the master the pack. A dropper without tracked hands keeps vanilla's drop.</summary>
    internal static void BeginDropPass(Item item, Character dropper)
    {
        var d = Of(dropper);
        if (d == null || !d.HasFreshPose)
            return;
        d.bodyColliders ??= BodyColliders(dropper);
        var pass = new DropPass
        {
            Item = item,
            Own = item.GetComponentsInChildren<Collider>(),
            Body = d.bodyColliders,
            Until = Time.fixedTime + DropPassSeconds,
        };
        Ignore(pass, true);
        dropPasses.Add(pass);
    }

    /// <summary>Each physics tick, after vanilla's own timer ran.</summary>
    internal static void KeepDropPasses()
    {
        for (int i = dropPasses.Count - 1; i >= 0; i--)
        {
            var pass = dropPasses[i];
            // Picked up again (the pickup destroys it) or gone with its scene.
            if (pass.Item == null)
            {
                dropPasses.RemoveAt(i);
                continue;
            }
            if (Time.fixedTime < pass.Until)
            {
                Ignore(pass, true);
                continue;
            }
            var part = PartInside(pass);
            if (part == null)
            {
                Ignore(pass, false);
                dropPasses.RemoveAt(i);
            }
            else if (!pass.Logged)
            {
                pass.Logged = true;
                Plugin.Log.LogInfo(
                    $"[avatar.local] {pass.Item.name} dropped into its holder's {part.transform.parent.name}: passes the body until it is out"
                );
            }
        }
    }

    private static void Ignore(DropPass pass, bool ignore)
    {
        foreach (var a in pass.Own)
        {
            if (a == null || a.isTrigger)
                continue;
            foreach (var b in pass.Body)
            {
                if (b != null)
                    Physics.IgnoreCollision(a, b, ignore);
            }
        }
    }

    /// <summary>The first body collider the item sits in, or null. Allocation-free.</summary>
    private static Collider PartInside(DropPass pass)
    {
        foreach (var a in pass.Own)
        {
            if (a == null || a.isTrigger || !a.enabled || !a.gameObject.activeInHierarchy)
                continue;
            var at = a.transform;
            foreach (var b in pass.Body)
            {
                if (b == null || !b.enabled || !b.gameObject.activeInHierarchy)
                    continue;
                var bt = b.transform;
                if (
                    Physics.ComputePenetration(
                        a,
                        at.position,
                        at.rotation,
                        b,
                        bt.position,
                        bt.rotation,
                        out _,
                        out _
                    )
                )
                    return b;
            }
        }
        return null;
    }
}
