using System;
using System.Reflection;
using HarmonyLib;
using PeakXR.Framework;
using Photon.Pun;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.590 (#257): <c>CharacterItems.DropAllItems(bool)</c> (decomp Assembly-CSharp/CharacterItems.cs:309), as a pass-out
/// drops (includeBackpack false, Character.cs:1060-1063). After the whole call and before any physics step: how deep the
/// pass-out pack sits in the other items that call dropped (<c>CharacterItems.droppedItems</c>, :37: cleared at pass-out
/// on the master, Character.cs:1048-1051; the pack and the belt :363, the held item :421), and a contact logger on the
/// pack from its first step. A pack spawned in the held Apple was thrown out at 4.2 m/s. Master only.
/// </summary>
[HarmonyPatch]
static class SelfTestPassOutDrop
{
    internal sealed class Spawn
    {
        public float Overlap;
        public string With = "";
        public int Items;
        public bool Pack;
    }

    /// <summary>The last local pass-out drop's reading; null before one (vr.590 resets it).</summary>
    internal static Spawn Reading;

    static MethodBase TargetMethod() =>
        GameMember.Method(typeof(CharacterItems), "DropAllItems", new[] { typeof(bool) });

    static void Postfix(CharacterItems __instance, bool includeBackpack)
    {
        try
        {
            var c = Character.localCharacter;
            if (
                includeBackpack
                || !PhotonNetwork.IsMasterClient
                || c == null
                || __instance != c.refs.items
            )
                return;
            Physics.SyncTransforms();
            Backpack pack = null;
            foreach (var v in __instance.droppedItems)
                if (v != null && v.TryGetComponent<Backpack>(out var b))
                    pack = b;
            var reading = new Spawn { Pack = pack != null };
            foreach (var v in __instance.droppedItems)
            {
                if (v == null || (pack != null && v.gameObject == pack.gameObject))
                    continue;
                reading.Items++;
                if (pack != null)
                    Deepest(pack, v.gameObject, reading);
            }
            Reading = reading;
            if (pack != null)
                pack.gameObject.AddComponent<PackFirstContact>().Born = Time.fixedTime;
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"[selftest] pass-out drop reading failed: {e}");
        }
    }

    /// <summary>The deepest overlap of <paramref name="pack"/>'s solid colliders with <paramref name="item"/>'s, into
    /// <paramref name="r"/>; the same depth DropOverlaps reads.</summary>
    static void Deepest(Backpack pack, GameObject item, Spawn r)
    {
        foreach (var own in pack.GetComponentsInChildren<Collider>())
        {
            if (own.isTrigger || !own.enabled)
                continue;
            foreach (var other in item.GetComponentsInChildren<Collider>())
            {
                if (
                    other.isTrigger
                    || !other.enabled
                    || !Physics.ComputePenetration(
                        own,
                        own.transform.position,
                        own.transform.rotation,
                        other,
                        other.transform.position,
                        other.transform.rotation,
                        out _,
                        out float depth
                    )
                    || depth <= r.Overlap
                )
                    continue;
                r.Overlap = depth;
                r.With = other.name + "<" + other.transform.root.name + ">";
            }
        }
    }
}

/// <summary>vr.590 (#257): the pass-out pack's first contact, and its first with a body part or an item, from its
/// first physics step: what moved a pack that slid after a clean spawn.</summary>
internal sealed class PackFirstContact : MonoBehaviour
{
    public float Born;

    public string First { get; private set; } = "";
    public string FirstMoving { get; private set; } = "";

    void OnCollisionEnter(Collision k)
    {
        if (FirstMoving.Length > 0)
            return;
        var col = k.collider;
        var part = col.GetComponentInParent<Bodypart>();
        string kind =
            part != null ? part.partType.ToString()
            : col.attachedRigidbody != null ? col.attachedRigidbody.name
            : "static";
        int step = Mathf.RoundToInt((Time.fixedTime - Born) / Time.fixedDeltaTime);
        var text = FormattableString.Invariant(
            $"{col.name}<{col.transform.root.name}> {kind} step {step} impulse {k.impulse.magnitude:0.0}"
        );
        if (First.Length == 0)
            First = text;
        if (col.attachedRigidbody != null)
            FirstMoving = text;
    }
}
