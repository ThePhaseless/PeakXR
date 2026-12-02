using System.Collections.Generic;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Avatar;

/// <summary>
/// Draws the local VR player's held item smaller (<c>Interaction.HeldItemScale</c>) about the grip the hand holds,
/// so the game's oversized props stop filling the view (tester: "shrink items while they are held"). Render time
/// only: the item's parts are scaled when the headset's render context begins and put back when it ends, so
/// physics, colliders, the network and every peer keep the game's size. Gestures that test a point on the item map
/// it through <see cref="ToVisual"/> so they trigger where the item is drawn.
/// Left out: items another feature presents at a set size (passport and guidebook books, binocular lenses, a
/// parasol's canopy and a glider overhead) and held lights, whose flame lights fuses and fires.
/// </summary>
internal static class HeldItemScale
{
    private static readonly List<Transform> parts = new();
    private static readonly List<Vector3> positions = new();
    private static readonly List<Vector3> scales = new();
    private static Item bound;
    private static bool eligible;
    private static readonly ItemHoldInfo hold = new();
    private static bool applied;

    public static void Install()
    {
        RenderPipelineManager.beginContextRendering -= Begin;
        RenderPipelineManager.endContextRendering -= End;
        RenderPipelineManager.beginContextRendering += Begin;
        RenderPipelineManager.endContextRendering += End;
    }

    /// <summary>How much smaller <paramref name="item"/> is drawn: 1 unless it is the local VR player's held item
    /// and may be scaled. Only that item is bound: a peer's held item never rebinds the cache.</summary>
    public static float Factor(Item item)
    {
        if (!VRSession.Active || item == null)
            return 1f;
        var c = Character.localCharacter;
        if (c == null || !ReferenceEquals(c.data.currentItem, item))
            return 1f;
        return Bind(item) && eligible ? AvatarConfig.Instance.HeldItemScale : 1f;
    }

    /// <summary>True while <paramref name="item"/>'s parts are drawn smaller (between the headset render's begin and
    /// end): its parts (colliders and drawn surface) are scaled then, so nothing should measure it.</summary>
    internal static bool Scaled(Item item) => applied && ReferenceEquals(item, bound);

    /// <summary>Where a world point on <paramref name="item"/> is drawn: pulled toward its grip by
    /// <see cref="Factor"/>.</summary>
    public static Vector3 ToVisual(Item item, Vector3 world)
    {
        float f = Factor(item);
        if (f >= 1f)
            return world;
        var grip = item.transform.TransformPoint(Pivot(item));
        return grip + (world - grip) * f;
    }

    /// <summary>The inverse of <see cref="ToVisual"/>: where on the item at game size a point by its drawn shape
    /// lies, so a test against the drawn surface at game size matches what is drawn.</summary>
    public static Vector3 FromVisual(Item item, Vector3 world)
    {
        float f = Factor(item);
        if (f >= 1f)
            return world;
        var grip = item.transform.TransformPoint(Pivot(item));
        return grip + (world - grip) / f;
    }

    /// <summary>The point the drawn shrink pivots on, which stays put: <c>Hand_R</c>, or where the left hold puts it
    /// (ItemHoldInfo.HoldPivot). The hand bone sits there except on a front item, which turns about the controller
    /// origin, the fist (AvatarPoseDriver.ItemInController), and leaves the hand up to about 0.09 m off it.</summary>
    private static Vector3 Pivot(Item item) =>
        hold.Bind(item) ? hold.HoldPivot(LocalHold.ItemInLeftHand) : Vector3.zero;

    private static bool Bind(Item item)
    {
        if (ReferenceEquals(item, bound) && item != null)
            return true;
        Restore();
        bound = item;
        parts.Clear();
        positions.Clear();
        scales.Clear();
        if (item == null)
            return false;
        eligible =
            !item.gliderHold
            && item.GetComponentInChildren<Action_Passport>() == null
            && item.GetComponentInChildren<Action_Guidebook>() == null
            && item is not Guidebook
            // A pack in a hand and its stand-ins (PackStrap) draw at game size, so they match.
            && item is not Backpack
            && item.GetComponentInChildren<Action_ShowBinocularOverlay>() == null
            && item.GetComponent<Parasol>() == null
            // Held lights keep their size: their flame is where fuses and fires are lit (FireGestures, HandLights)
            // and where their light shines from.
            && item.GetComponent<Lantern>() == null
            && item.GetComponent<Candle>() == null
            && item.GetComponent<Flare>() == null
            && item.GetComponentInChildren<Action_Torch>() == null;
        var root = item.transform;
        for (int i = 0; i < root.childCount; i++)
        {
            var part = root.GetChild(i);
            if (part.name is not ("Hand_R" or "Hand_L"))
                parts.Add(part);
        }
        return true;
    }

    private static void Begin(ScriptableRenderContext context, List<Camera> cameras)
    {
        // Once a frame, for the headset render only; manual camera renders (guidebook, title card) keep game size.
        if (applied || !HeadsetContext.Renders(cameras))
            return;
        var c = Character.localCharacter;
        var item = c != null && c.data != null ? c.data.currentItem : null;
        float f = Factor(item);
        if (f >= 1f)
            return;
        positions.Clear();
        scales.Clear();
        var pivot = Pivot(item);
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            if (part == null)
            {
                positions.Add(default);
                scales.Add(default);
                continue;
            }
            positions.Add(part.localPosition);
            scales.Add(part.localScale);
            part.localScale *= f;
            part.localPosition = pivot + (part.localPosition - pivot) * f;
        }
        applied = true;
    }

    private static void End(ScriptableRenderContext context, List<Camera> cameras)
    {
        if (HeadsetContext.Renders(cameras))
            Restore();
    }

    private static void Restore()
    {
        if (!applied)
            return;
        applied = false;
        for (int i = 0; i < parts.Count && i < positions.Count; i++)
        {
            // A despawned item takes its parts with it.
            if (parts[i] == null)
                continue;
            parts[i].localScale = scales[i];
            parts[i].localPosition = positions[i];
        }
    }
}
