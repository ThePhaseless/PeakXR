using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Common;
using UnityEngine;

namespace PeakXR.UI.Passport;

/// <summary>
/// The closed passport the airport puts in your hand is modelled 0.38 m long (its cover mesh, scaled 0.141), sized
/// for the flat camera that holds it up between two hands. Gripped by one VR hand it hovers in front of the face, so
/// the local holder's copy shrinks to palm size about the holding fist (ItemHoldInfo.FistPivot), which the edge grip
/// (GripMove) puts on the cover's edge: the edge stays in the fist instead of the cover crossing the palm (#286). Only
/// this client's visuals and
/// collider change (its body keeps game-size mass properties); peers keep their own vanilla copy, and the item is
/// restored the moment it leaves the hand. While its page is open at the hand (HandBook) the closed copy is not drawn
/// at all: the open booklet stands in for it, and the closed one in the same fist would lie over the page's corner
/// (#221).
/// </summary>
internal static class HeldPassport
{
    /// <summary>Longest side of the held passport in VR, metres: larger than a real passport's 0.125 m, so the fist
    /// on its edge hides less of the cover (#286, the owner's choice over 0.16 m).</summary>
    private const float LengthMeters = 0.22f;

    private static readonly List<Transform> parts = new();
    private static readonly List<Vector3> positions = new();
    private static readonly List<Vector3> scales = new();
    private static readonly List<MeshFilter> filters = new();
    private static Item current;
    private static bool currentLeft;
    private static bool currentIsPassport;

    // The renderers HideWhileOpen forced off (each was drawn by that flag before), to let exactly those draw again; the
    // scratch list they are found through.
    private static readonly List<Renderer> hidden = new();
    private static readonly List<Renderer> found = new();
    private static bool hiding;
    private static bool waitLogged;
    private static readonly ItemHoldInfo hold = new();
    private static Vector3 shrinkPivot;
    private static float shrinkScale = 1f;
    private static Rigidbody body;
    private static Vector3 centerOfMass;
    private static Vector3 inertia;
    private static Quaternion inertiaRotation;

    /// <summary>Per frame: shrink the local player's held passport in VR, restore anything else.</summary>
    public static void Update(bool active)
    {
        var c = Character.localCharacter;
        var item = active && c != null && c.data != null ? c.data.currentItem : null;
        bool left = LocalHold.ItemInLeftHand;
        if (ReferenceEquals(item, current) && left == currentLeft)
            return;
        Restore();
        current = item;
        currentLeft = left;
        currentIsPassport = false;
        // Action_Passport (A/Action_Passport.cs:1) marks the passport whatever the item is called; the game finds
        // item actions in children too (Item.cs:520).
        if (item == null || item.GetComponentInChildren<Action_Passport>() == null)
            return;
        currentIsPassport = true;
        // The pivot is the holding fist, which needs the grip fit (the moved grip's rotation), measured at game size:
        // wait for it while one can come. Without both hand rigs none will, and the game fist or grip (or its plain
        // mirror) stands in.
        if (
            !hold.Bind(item)
            || (!hold.FitReady && HandRig.Built(false) != null && HandRig.Built(true) != null)
        )
        {
            current = null;
            if (!waitLogged)
                Plugin.Log.LogDebug("[ui.passport] held passport waits for its grip fit");
            waitLogged = true;
            return;
        }
        waitLogged = false;
        Shrink(item, hold.FistPivot(left).ToNumerics());
    }

    /// <summary>
    /// Per frame, after <see cref="Update"/>: the local VR player's held passport is not drawn while
    /// <paramref name="open"/> (its page is open at the hand), and drawn again on every way out: the page closing, the
    /// item leaving the hand or changing (<see cref="Update"/>), VR stopping (Update with false). Only renderers'
    /// <c>forceRenderingOff</c> flags change, never <c>enabled</c>, which the game owns (Item.HideRenderers,
    /// Item.cs:789-795) and which the hold reads (the weld's <c>mainRenderer.bounds</c>, ItemGrabShape): colliders,
    /// bounds, the game's logic and peers are untouched.
    /// </summary>
    public static void HideWhileOpen(bool open)
    {
        bool want = open && currentIsPassport && current != null;
        if (want == hiding)
            return;
        if (!want)
        {
            Unhide();
            return;
        }
        hiding = true;
        current.GetComponentsInChildren(true, found);
        foreach (var r in found)
        {
            if (r != null && !r.forceRenderingOff)
            {
                r.forceRenderingOff = true;
                hidden.Add(r);
            }
        }
        found.Clear();
    }

    /// <summary>True while HandBook keeps the held passport's closed copy out of sight (self-test vr.70).</summary>
    internal static bool Hidden => hiding;

    /// <summary>The local player holds the passport (fresh after <see cref="Update"/>), for the closed-passport hint.</summary>
    internal static bool Held => currentIsPassport;

    private static void Unhide()
    {
        // A despawned item (scene load, drop into the void) takes its renderers with it.
        foreach (var r in hidden)
        {
            if (r != null)
                r.forceRenderingOff = false;
        }
        hidden.Clear();
        hiding = false;
    }

    /// <summary>True while <paramref name="item"/> is the held passport drawn smaller: its colliders are shrunk then,
    /// so nothing should measure it at game size.</summary>
    internal static bool Shrunk(Item item) => parts.Count > 0 && ReferenceEquals(item, current);

    /// <summary>The pivot (item frame) and scale the held passport <paramref name="item"/> is drawn smaller by, so
    /// self-test vr.504 can read its hold at game size; false (pivot zero, scale 1) while it is not.</summary>
    internal static bool ShrinkOf(Item item, out Vector3 pivot, out float scale)
    {
        bool shrunk = Shrunk(item);
        pivot = shrunk ? shrinkPivot : Vector3.zero;
        scale = shrunk ? shrinkScale : 1f;
        return shrunk;
    }

    private static void Shrink(Item item, System.Numerics.Vector3 pivot)
    {
        var root = item.transform;
        var scale = HeldBookSize.FitScale(Longest(root), LengthMeters);
        if (scale >= 1f)
            return;
        shrinkPivot = pivot.ToUnity();
        shrinkScale = scale;
        // The scaled collider would move the body's automatic centre of mass and inertia, which the hand weld
        // (CharacterItems.cs:646) and the drop (Item.cs:756 reads rig.centerOfMass) feel: pin the game-size values.
        body = item.rig;
        if (body != null)
        {
            centerOfMass = body.centerOfMass;
            inertia = body.inertiaTensor;
            inertiaRotation = body.inertiaTensorRotation;
        }
        for (int i = 0; i < root.childCount; i++)
        {
            var part = root.GetChild(i);
            // The grips stay: they are where the avatar's hand holds the item (ItemInController).
            if (part.name is "Hand_R" or "Hand_L")
                continue;
            parts.Add(part);
            positions.Add(part.localPosition);
            scales.Add(part.localScale);
            part.localScale *= scale;
            part.localPosition = HeldBookSize
                .ScaleAbout(part.localPosition.ToNumerics(), pivot, scale)
                .ToUnity();
        }
        PinBody();
        Plugin.Log.LogDebug($"[ui.passport] held passport at {scale:0.00} of its game size");
    }

    private static void PinBody()
    {
        if (body == null)
            return;
        body.centerOfMass = centerOfMass;
        body.inertiaTensor = inertia;
        body.inertiaTensorRotation = inertiaRotation;
    }

    /// <summary>Longest side of the item's drawn meshes, metres (the grip hands are inactive, HandVisual.cs:9).</summary>
    private static float Longest(Transform root)
    {
        root.GetComponentsInChildren(false, filters);
        float longest = 0f;
        foreach (var f in filters)
        {
            if (f.sharedMesh == null)
                continue;
            var size = Vector3.Scale(f.sharedMesh.bounds.size, f.transform.lossyScale);
            longest = Mathf.Max(
                longest,
                Mathf.Max(Mathf.Abs(size.x), Mathf.Max(Mathf.Abs(size.y), Mathf.Abs(size.z)))
            );
        }
        filters.Clear();
        return longest;
    }

    private static void Restore()
    {
        Unhide();
        for (int i = 0; i < parts.Count; i++)
        {
            // A despawned item takes its parts with it.
            if (parts[i] == null)
                continue;
            parts[i].localScale = scales[i];
            parts[i].localPosition = positions[i];
        }
        // Back at game size the pinned values equal the automatic ones again.
        PinBody();
        body = null;
        shrinkPivot = Vector3.zero;
        shrinkScale = 1f;
        parts.Clear();
        positions.Clear();
        scales.Clear();
    }
}
