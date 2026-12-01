using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;

namespace PeakXR.Inventory;

/// <summary>
/// The hotbar drawn on the body, replacing the game's 2D hotbar in VR (<see cref="HotbarHider"/>). Each belt slot
/// is a ring with its item's icon on top, tilted up toward the eyes so it reads at a glance down; the ring lights
/// up while a hand is in the slot. The shoulder (backpack) anchors show only while a hand comes near, since you
/// cannot see them. Children of <see cref="VRRig.Origin"/>, placed at the tracking-space anchors of
/// <see cref="BodyInventory"/>. Icons change only when a slot's item does. An item with fuel or uses left (the value
/// the flat hotbar's fuel bar shows, A/InventoryItemUI.cs:159-181) gets a rimmed ring round its slot
/// (<see cref="UsesRingView"/>), redrawn only when the value moves. While letting go would stow the held item
/// (<see cref="BodyInventory.StowTarget"/>), a pale flat ghost of it stands in for the icon of the slot it will land in.
/// </summary>
internal sealed class SlotGhosts : MonoBehaviour
{
    private static readonly Color EmptyColor = new(0.85f, 0.85f, 0.85f, 1f);
    private static readonly Color FilledColor = new(1f, 0.95f, 0.75f, 1f);
    private static readonly Color SelectedColor = new(0.45f, 0.85f, 1f, 1f);
    private static readonly Color FullColor = new(1f, 0.25f, 0.2f, 1f);

    /// <summary>Ring opacity at rest, and added while a hand is in the slot.</summary>
    private const float RingAlpha = 0.3f;
    private const float HoverAlpha = 0.45f;

    /// <summary>Ring and icon size as a fraction of the slot's catch diameter: smaller than the catch area, so
    /// neighbours keep a clear gap between them.</summary>
    private const float RingSize = 0.65f;
    private const float IconSize = 0.5f;
    private const float HoverScale = 1.15f;

    /// <summary>The uses ring's outer diameter as a fraction of the catch diameter. Its inner edge (Core
    /// <see cref="UsesRing.Inner"/> of it) lies under the slot ring's outer half; the slot ring is drawn over it, but
    /// at rest that ring is faint (<see cref="RingAlpha"/>), so over the uses ring's dark rim it reads dimmer and its
    /// state colour shows mostly on its inner half. The outer edge stops short of the catch circle, so neighbours two
    /// radii apart keep a gap even with one of them hovered (<see cref="HoverScale"/>).</summary>
    internal const float UsesSize = 0.9f;

    /// <summary>The uses ring's opacity while its item is out in a hand, as the icon fades (0.35 of 0.95).</summary>
    private const float SelectedUsesAlpha = 0.4f;

    /// <summary>Faces tilt back from flat by this much (degrees), toward the eyes above and behind them.</summary>
    private const float Tilt = 60f;

    /// <summary>Shoulder markers fade in from this many slot radii away.</summary>
    private const float FadeRadii = 2.5f;

    private const int Max = BodyInventory.MaxSlots;
    private static SlotGhosts instance;
    private static Texture2D ringTexture;

    private readonly Transform[] roots = new Transform[Max];
    private readonly Renderer[] rings = new Renderer[Max];
    private readonly Renderer[] icons = new Renderer[Max];
    private readonly Material[] ringMats = new Material[Max];
    private readonly Material[] iconMats = new Material[Max];
    private readonly Item[] shown = new Item[Max];
    private readonly UsesRingView[] uses = new UsesRingView[Max];
    private bool menu;

    /// <summary>The stow ghost's tint: the controller ghosts' body (ControllerGhosts.cs:107, :295).</summary>
    private static readonly Color GhostTint = new(0.85f, 0.92f, 1f, 0.32f);

    /// <summary>Stow ghosts built so far, by item id: built once, rebuilt only when a part's mesh died.</summary>
    private readonly Dictionary<ushort, Ghost> ghosts = new();
    private readonly Dictionary<int, Material[]> matsBySubmeshes = new();
    private Material ghostMat;
    private Transform shownGhost;
    private int ghostAt = -1;

    /// <summary>One cached stow ghost: its root and the parts whose meshes it borrows from the item.</summary>
    private readonly struct Ghost(Transform root, MeshFilter[] parts)
    {
        public readonly Transform Root = root;
        public readonly MeshFilter[] Parts = parts;
    }

    /// <summary>Self-test: the stow ghost while it is drawn, with its slot; else null and -1.</summary>
    internal static Transform StowGhostDrawn(out int slot)
    {
        slot = -1;
        if (
            instance == null
            || instance.shownGhost == null
            || !instance.shownGhost.gameObject.activeInHierarchy
        )
            return null;
        slot = instance.ghostAt;
        return instance.shownGhost;
    }

    /// <summary>Self-test: turns off only the stow ghost (from the next LateUpdate); the slot's icon stays hidden,
    /// so frames with and without it differ only by the ghost.</summary>
    internal static bool StowGhostHiddenForTest { get; set; }

    /// <summary>Self-test: slot <paramref name="i"/>'s uses ring while drawn, with its value; else null.</summary>
    internal static Transform UsesDrawn(int i, out float value)
    {
        value = -1f;
        if (instance == null || i < 0 || i >= Max || !instance.uses[i].Drawn)
            return null;
        value = instance.uses[i].Value;
        return instance.uses[i].Transform;
    }

    /// <summary>Creates the slots under the rig origin once it exists; cheap to call every frame.</summary>
    public static void Ensure()
    {
        if (instance != null)
            return;
        var rig = VRRig.Instance;
        if (rig == null || rig.Origin == null)
            return;
        var go = new GameObject("PeakXR.SlotGhosts");
        go.transform.SetParent(rig.Origin, false);
        instance = go.AddComponent<SlotGhosts>();
    }

    /// <summary>The body hotbar is drawn this frame (settings on, slots built, anchors tracked), so the 2D one can go.</summary>
    public static bool Showing =>
        InventoryConfig.Instance.BodySlots
        && InventoryConfig.Instance.Ghosts
        && instance != null
        && BodyInventory.Instance.Valid
        && VRSession.HasFocus;

    /// <summary>Self-test: slot <paramref name="i"/>'s ghost while it is drawn, else null.</summary>
    internal static Transform Drawn(int i) =>
        instance != null && i >= 0 && i < Max && instance.roots[i].gameObject.activeInHierarchy
            ? instance.roots[i]
            : null;

    /// <summary>Self-test: the rings skip the depth test, so no body mesh can hide them.</summary>
    internal static bool DrawnOnTop =>
        instance != null
        && instance.ringMats[0] != null
        && instance.ringMats[0].GetInt("unity_GUIZTestMode") == (int)CompareFunction.Always;

    private void Awake()
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var mesh = quad.GetComponent<MeshFilter>().sharedMesh;
        Destroy(quad);
        if (ringTexture == null)
            ringTexture = MakeRing(256);
        // As ControllerGhosts.NewMaterial (ControllerGhosts.cs:339-345).
        ghostMat = UIMaterials.Create(GhostTint, drawOnTop: true, renderQueue: 3002);
        ghostMat.SetInt("_Cull", (int)CullMode.Back); // far faces stay hidden under ZTest Always
        ghostMat.hideFlags = HideFlags.HideAndDontSave;
        for (int i = 0; i < Max; i++)
        {
            var root = new GameObject($"Slot{i}").transform;
            root.SetParent(transform, false);
            roots[i] = root;
            ringMats[i] = TexturedMaterial(ringTexture, 3000);
            iconMats[i] = TexturedMaterial(null, 3001);
            var ring = UIMaterials.MeshObject("Ring", mesh, ringMats[i], root);
            ring.transform.localScale = new Vector3(RingSize, RingSize, 1f);
            rings[i] = ring.GetComponent<Renderer>();
            var icon = UIMaterials.MeshObject("Icon", mesh, iconMats[i], root);
            // The viewer is on the quad's -Z side: lift the icon off the ring toward them.
            icon.transform.localPosition = new Vector3(0f, 0f, -0.02f);
            icon.transform.localScale = new Vector3(IconSize, IconSize, 1f);
            icons[i] = icon.GetComponent<Renderer>();
            // Hand-UI order (OnTop's rule): after smoke, under the comfort overlays.
            rings[i].sortingOrder = icons[i].sortingOrder = DrawOrder.HandUi;
            // One rank under the slot ring, so the ring's white band stays on top (the controller ghost's rank,
            // which never sits at the belt).
            uses[i] = new UsesRingView("Uses", root, DrawOrder.HandUi - 1);
            uses[i].Transform.localPosition = new Vector3(0f, 0f, -0.02f);
            uses[i].Transform.localScale = new Vector3(UsesSize, UsesSize, 1f);
            root.gameObject.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        for (int i = 0; i < Max; i++)
        {
            if (ringMats[i] != null)
                Destroy(ringMats[i]);
            if (iconMats[i] != null)
                Destroy(iconMats[i]);
            uses[i]?.Destroy();
        }
        foreach (var ghost in ghosts.Values)
        {
            if (ghost.Root != null)
                Destroy(ghost.Root.gameObject);
        }
        if (ghostMat != null)
            Destroy(ghostMat);
        if (instance == this)
            instance = null;
    }

    private void LateUpdate()
    {
        var inv = BodyInventory.Instance;
        var c = Character.localCharacter;
        bool show = inv.Valid && Showing && VRSession.Active && c != null && c.data.fullyConscious;
        int count = show ? inv.Count : 0;
        menu = UsesRingView.MenuOpen;
        // The slot a release would stow into shows the ghost in place of its icon.
        int at = show ? inv.StowTarget : -1;
        if (at >= count)
            at = -1;
        for (int i = 0; i < Max; i++)
        {
            var look = i < count ? inv.Look(c, i) : SlotLook.Hidden;
            if (look == SlotLook.Hidden || !Pose(inv, c, i, look, at))
            {
                if (roots[i].gameObject.activeSelf)
                    roots[i].gameObject.SetActive(false);
                continue;
            }
            if (!roots[i].gameObject.activeSelf)
                roots[i].gameObject.SetActive(true);
        }
        // A shoulder anchor faded out (Pose false) has nothing to show the ghost on.
        if (at >= 0 && !roots[at].gameObject.activeSelf)
            at = -1;
        PoseGhost(at, at >= 0 ? c.data.currentItem : null);
    }

    /// <summary>Shows the held item's ghost on slot <paramref name="at"/> (none for -1); Unity calls only on a change.</summary>
    private void PoseGhost(int at, Item item)
    {
        Transform g = null;
        if (at >= 0 && item != null && !StowGhostHiddenForTest)
            g = GhostOf(item);
        if (g == shownGhost && at == ghostAt)
            return;
        if (shownGhost != null)
            shownGhost.gameObject.SetActive(false);
        if (g != null)
        {
            g.SetParent(roots[at], false);
            g.gameObject.SetActive(true);
        }
        shownGhost = g;
        ghostAt = g != null ? at : -1;
    }

    /// <summary>The cached ghost of <paramref name="item"/>'s id, built or rebuilt as needed; null when it has no shape.</summary>
    private Transform GhostOf(Item item)
    {
        if (ghosts.TryGetValue(item.itemID, out var ghost))
        {
            if (!Stale(ghost))
                return ghost.Root;
            if (ghost.Root != null)
            {
                if (shownGhost == ghost.Root)
                    shownGhost = null;
                Destroy(ghost.Root.gameObject);
            }
            ghosts.Remove(item.itemID);
        }
        var built = Build(item);
        if (built.Root == null)
            return null;
        ghosts[item.itemID] = built;
        return built.Root;
    }

    /// <summary>A part's mesh went with its item instance (a runtime mesh), so the ghost must be built again.</summary>
    private static bool Stale(Ghost ghost)
    {
        if (ghost.Root == null)
            return true;
        for (int i = 0; i < ghost.Parts.Length; i++)
        {
            if (ghost.Parts[i] == null || ghost.Parts[i].sharedMesh == null)
                return true;
        }
        return false;
    }

    /// <summary>An inactive ghost of <paramref name="item"/>'s active meshes (the set <see cref="ItemHoldInfo"/>'s bounds
    /// read), laid flat with its thinnest side toward the eye and its longest side at the ring's size (Core
    /// <see cref="SlotStow.Axes"/>, <see cref="SlotStow.FitScale"/>). Default when the item has no usable bounds.</summary>
    private Ghost Build(Item item)
    {
        var info = HeldItemPoints.Info(item);
        if (info == null)
            return default;
        var size = (info.BoundsMax - info.BoundsMin).N();
        float scale = SlotStow.FitScale(size, RingSize);
        if (scale <= 0f)
            return default;
        SlotStow.Axes(size, out int thin, out int mid);
        var root = new GameObject($"StowGhost{item.itemID}");
        root.SetActive(false);
        root.transform.SetParent(transform, false);
        var parts = new GameObject("Parts").transform;
        parts.SetParent(root.transform, false);
        var rot = Quaternion.Inverse(Quaternion.LookRotation(Axis(thin), Axis(mid)));
        var centre = (info.BoundsMin + info.BoundsMax) * 0.5f;
        // The bounds centre on the slot centre, lifted toward the viewer (-Z) above the ring, as the icon is.
        parts.SetLocalPositionAndRotation(
            new Vector3(0f, 0f, -0.03f) - rot * (centre * scale),
            rot
        );
        parts.localScale = new Vector3(scale, scale, scale);
        var toItem = item.transform.worldToLocalMatrix;
        var made = new List<MeshFilter>();
        foreach (var filter in item.GetComponentsInChildren<MeshFilter>())
        {
            if (filter.sharedMesh != null)
                made.Add(
                    AddPart(filter.sharedMesh, toItem * filter.transform.localToWorldMatrix, parts)
                );
        }
        // Skinned meshes in their bind pose, placed by their renderer.
        foreach (var skin in item.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (skin.sharedMesh != null)
                made.Add(
                    AddPart(skin.sharedMesh, toItem * skin.transform.localToWorldMatrix, parts)
                );
        }
        return new Ghost(root.transform, made.ToArray());
    }

    private MeshFilter AddPart(Mesh mesh, Matrix4x4 toItem, Transform parent)
    {
        var go = UIMaterials.MeshObject(mesh.name, mesh, ghostMat, parent);
        go.transform.SetLocalPositionAndRotation(toItem.GetPosition(), toItem.rotation);
        go.transform.localScale = toItem.lossyScale;
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterials = GhostMaterials(Mathf.Max(1, mesh.subMeshCount));
        renderer.sortingOrder = DrawOrder.HandUi;
        return go.GetComponent<MeshFilter>();
    }

    /// <summary>The ghost material once per submesh (as ReachGhost sizes its array), one shared array per count.</summary>
    private Material[] GhostMaterials(int submeshes)
    {
        if (!matsBySubmeshes.TryGetValue(submeshes, out var mats))
        {
            mats = new Material[submeshes];
            for (int i = 0; i < submeshes; i++)
                mats[i] = ghostMat;
            matsBySubmeshes[submeshes] = mats;
        }
        return mats;
    }

    private static Vector3 Axis(int i) =>
        i switch
        {
            0 => Vector3.right,
            1 => Vector3.up,
            _ => Vector3.forward,
        };

    /// <summary>Places and colours one slot; false when it should not be drawn this frame. Slot <paramref name="at"/>
    /// hides its icon for the stow ghost.</summary>
    private bool Pose(BodyInventory inv, Character c, int i, SlotLook look, int at)
    {
        var slot = inv.Slot(i);
        bool hovered = inv.Hovered(i);
        float alpha = RingAlpha + (hovered ? HoverAlpha : 0f);
        Item item = null;
        ItemSlot itemSlot = null;
        if (slot.GameSlot == BodySlotLayout.MaxHotbar)
        {
            // Shoulder anchor: behind you, so only a fading hint while a hand is near.
            alpha = BodySlotLayout.GhostAlpha(
                inv.NearestHandDistance(i),
                slot.Radius,
                slot.Radius * FadeRadii
            );
            if (alpha <= 0f)
                return false;
        }
        else
        {
            itemSlot = c.player.GetItemSlot(slot.GameSlot);
            item = itemSlot != null && !itemSlot.IsEmpty() ? itemSlot.prefab : null;
        }

        var color = look switch
        {
            SlotLook.Filled => FilledColor,
            SlotLook.Selected => SelectedColor,
            SlotLook.Full => FullColor,
            _ => EmptyColor,
        };
        color.a = Mathf.Min(1f, alpha);
        // A material colour write dirties its properties every frame; most frames nothing changed.
        if (ringMats[i].color != color)
            ringMats[i].color = color;

        // GetIcon reads GUIManager settings (Item.cs:83); without a HUD, retry next frame.
        if (shown[i] != item && (item == null || GUIManager.instance != null))
        {
            shown[i] = item;
            iconMats[i].mainTexture = item != null ? item.UIData.GetIcon() : null;
        }
        // The stow ghost stands in for the icon of the slot it shows on.
        bool hasIcon = item != null && i != at && iconMats[i].mainTexture != null;
        if (icons[i].enabled != hasIcon)
            icons[i].enabled = hasIcon;
        // The item that is out in a hand leaves a faded icon behind: its slot is still taken.
        if (hasIcon)
        {
            var tint = new Color(1f, 1f, 1f, look == SlotLook.Selected ? 0.35f : 0.95f);
            if (iconMats[i].color != tint)
                iconMats[i].color = tint;
        }

        // As the hotbar's fuel bar (InventoryItemUI.TrySetFuel): the slot's own instance data, unless the item hides it.
        // Faded with the icon while the item is out in a hand; hidden under a menu or the laser.
        uses[i]
            .Show(
                item != null && itemSlot.data != null && !menu
                    ? UsesRing.Shown(
                        itemSlot.data.TryGetDataEntry<FloatItemData>(
                            DataEntryKey.UseRemainingPercentage,
                            out var left
                        ),
                        item.UIData.hideFuel,
                        left != null ? left.Value : 0f
                    )
                    : -1f,
                look == SlotLook.Selected ? SelectedUsesAlpha : 1f
            );

        float size = slot.Radius * 2f * (hovered ? HoverScale : 1f);
        roots[i]
            .SetLocalPositionAndRotation(
                inv.Anchor(i),
                inv.Facing(i) * Quaternion.Euler(Tilt, 0f, 0f)
            );
        roots[i].localScale = new Vector3(size, size, size);
        return true;
    }

    /// <summary>Alpha-blended textured material on a shader every player build ships (as <c>CinemaScreen</c>). Drawn on
    /// top: the belt rides in front of the belly, and the visible VR body (round torso, straps, backpack) would
    /// otherwise hide the rings from the eyes, as it did in the headset.</summary>
    private static Material TexturedMaterial(Texture texture, int queue)
    {
        var shader = Shader.Find("UI/Default");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        var material = new Material(shader) { mainTexture = texture, renderQueue = queue };
        material.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
        return material;
    }

    /// <summary>White ring with a faint filled middle and a dark band outside (Core <see cref="SlotRing"/>), alpha in
    /// the texture so the material colour tints it. 256 px with mipmaps and trilinear filtering: at 64 px without
    /// mips the 2-texel outline was magnified about four times at the belt and shimmered when small (tester: "very
    /// low resolution").</summary>
    private static Texture2D MakeRing(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
        {
            name = "PeakXR.SlotRing",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        var pixels = new Color32[size * size];
        float half = size / 2f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = new Vector2(x + 0.5f - half, y + 0.5f - half).magnitude / half;
                SlotRing.Texel(d, out float value, out float alpha);
                byte v = (byte)(255 * value);
                pixels[y * size + x] = new Color32(v, v, v, (byte)(255 * alpha));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        return tex;
    }
}
