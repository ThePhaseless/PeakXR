using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace PeakXR.Inventory;

/// <summary>
/// The hotbar drawn on the body, replacing the game's 2D hotbar in VR (<see cref="HotbarHider"/>). Each belt slot is
/// the game hotbar cell drawn from its measured shape (Core <see cref="SlotCell"/>): its frame, its fill while the
/// slot's item is out, in the HUD cell's colours, or a generated ring until a HUD exists, with its item's icon on top,
/// tilted up toward the eyes so it reads at a glance down; the ring lights up while a hand is in the slot. The shoulder
/// (backpack) anchors show only while a hand comes near, since you cannot see them. Children of
/// <see cref="VRRig.Origin"/>, placed at the tracking-space anchors of <see cref="BodyInventory"/>. Icons change only
/// when a slot's item does. An item with fuel or uses left (the value the flat hotbar's fuel bar shows,
/// A/InventoryItemUI.cs:159-181) gets a rimmed ring round its slot (<see cref="UsesRingView"/>) in place of the cell's
/// frame, its backing and selected tile a disc inside the ring's hole, redrawn only when the value moves. While letting
/// go would stow the held item (<see cref="BodyInventory.StowTarget"/>), a flat ghost of it stands in for the icon of
/// the slot it will land in: a pale fill over a dark rim, two tones as the slot ring has, so one of them stands off
/// sand, snow, shadow or rock.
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

    /// <summary>The uses ring's outer diameter as a fraction of the catch diameter. Its hole (Core
    /// <see cref="UsesRing.Hole"/>, 0.269 of the catch diameter) is narrower than the game cell's corners reach (0.396),
    /// and a cell shrunk to fit (Core <see cref="SlotCell.FitSide"/>, 0.441 a side) would be smaller than the icon
    /// (<see cref="IconSize"/>), so a slot with a ring draws its backing and selected tile as a disc inside the hole
    /// (<see cref="DiscSide"/>) and no frame: its rims frame the slot. The generated ring (no HUD yet) is faint at rest
    /// (<see cref="RingAlpha"/>) over the uses ring's inner edge. The outer edge stops short of the catch circle, so neighbours two radii apart keep a
    /// gap even with one of them hovered (<see cref="HoverScale"/>).</summary>
    internal const float UsesSize = 0.9f;

    /// <summary>Clearance between a ring cell's disc and the uses ring's hole, as a fraction of the catch diameter: the
    /// inner rim's soft edge stays clear of it.</summary>
    private const float DiscGap = 0.01f;

    /// <summary>A ring cell's disc side, as a fraction of the catch diameter: 0.518, its edge 0.01 inside the 0.269
    /// hole, still wider than the 0.5 icon, so the selected tile shows round it as the square tile did.</summary>
    private static readonly float DiscSide = SlotCell.FitDiscSide(
        UsesRing.Hole(UsesSize) - DiscGap,
        1f / CellTexels
    );

    /// <summary>The uses ring's opacity while its item is out in a hand, as the icon fades (0.35 of 0.95).</summary>
    private const float SelectedUsesAlpha = 0.4f;

    /// <summary>Faces tilt back from flat by this much (degrees), toward the eyes above and behind them.</summary>
    private const float Tilt = 60f;

    /// <summary>Shoulder markers fade in from this many slot radii away.</summary>
    private const float FadeRadii = 2.5f;

    private const int Max = BodyInventory.MaxSlots;
    private static SlotGhosts instance;
    private static Texture2D ringTexture;

    /// <summary>The game hotbar cell's frame and selected fill, generated (<see cref="MakeCell"/>); their colours are
    /// the HUD cell's (<c>InventoryItemUI.outline</c>, <c>fill</c>, A/InventoryItemUI.cs:13-15), read once a HUD
    /// exists.</summary>
    private static Texture2D frameTexture;
    private static Texture2D fillTexture;
    private static Color frameColor;
    private static Color fillColor;

    /// <summary>The cell's dark backing (Core <see cref="SlotCell"/>): the game cell's <c>Shadow</c> colour at least at
    /// <see cref="SlotCell.BackingAlpha"/>, over a generated rounded square out to the stroke's outer edge.</summary>
    private static Color backingColor = new(0f, 0f, 0f, SlotCell.BackingAlpha);
    private static Texture2D backingTexture;

    /// <summary>A ring cell's layers (Core <see cref="SlotCell.DiscTexel"/>): the disc backs it and, in the fill colour,
    /// is its selected tile; the edge, as wide as the frame's stroke, lights it while hovered or full.</summary>
    private static Texture2D discTexture;
    private static Texture2D discEdgeTexture;
    private static bool cellRead;

    /// <summary>Side of the generated cell textures: a 0.156-0.179 m cell at 0.45-0.70 m and about 28 px per degree
    /// spans 360-640 px, so the one-texel edge stays near 1:1 up close and the mips take the rest.</summary>
    private const int CellTexels = 512;

    private readonly Transform[] roots = new Transform[Max];
    private readonly Renderer[] rings = new Renderer[Max];
    private readonly Renderer[] icons = new Renderer[Max];
    private readonly Material[] ringMats = new Material[Max];
    private readonly Renderer[] backings = new Renderer[Max];
    private readonly Material[] backingMats = new Material[Max];
    private readonly Material[] iconMats = new Material[Max];
    private readonly Item[] shown = new Item[Max];
    private readonly bool[] discs = new bool[Max];
    private readonly UsesRingView[] uses = new UsesRingView[Max];
    private bool menu;

    /// <summary>The stow ghost's fill: the controller ghosts' body tint (ControllerGhosts.cs:107, :295). Alone at 0.32 it
    /// vanished on beach sand (#271): the bright ground sits near the tonemap's top, where a pale layer adds nothing.
    /// Over the rim 18 % of the ground still shows through.</summary>
    private static readonly Color GhostTint = new(0.85f, 0.92f, 1f, 0.4f);

    /// <summary>The stow ghost's rim, drawn under the fill and <see cref="RimGrow"/> times its size, like the slot ring's
    /// dark band (Core <see cref="SlotRing"/>): darkening scales the ground, so it reads on bright ground where the
    /// fill cannot, and the fill reads on dark ground where the rim cannot.</summary>
    private static readonly Color GhostRim = new(0f, 0f, 0f, 0.7f);

    private const float RimGrow = 1.15f;

    /// <summary>Self-test: the colour that draws the stow ghost's whole silhouette.</summary>
    private static readonly Color GhostSolid = new(1f, 0f, 1f, 1f);

    /// <summary>Stow ghosts built so far, by item id: built once, rebuilt only when a part's mesh died.</summary>
    private readonly Dictionary<ushort, Ghost> ghosts = new();
    private readonly Dictionary<(Material, int), Material[]> matsBySubmeshes = new();
    private Material ghostMat;
    private Material rimMat;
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

    /// <summary>Self-test: draws the stow ghost's fill opaque, and its rim too or not at all (for the next render, no
    /// frame needed), so a probe finds its silhouette and the fill's part of it; false puts the colours back.</summary>
    internal static void StowGhostSolidForTest(bool solid, bool rim = true)
    {
        if (instance == null)
            return;
        instance.ghostMat.color = solid ? GhostSolid : GhostTint;
        instance.rimMat.color =
            !solid ? GhostRim
            : rim ? GhostSolid
            : Color.clear;
    }

    /// <summary>Self-test: slot <paramref name="i"/>'s uses ring while drawn, with its value; else null.</summary>
    internal static Transform UsesDrawn(int i, out float value)
    {
        value = -1f;
        if (instance == null || i < 0 || i >= Max || !instance.uses[i].Drawn)
            return null;
        value = instance.uses[i].Value;
        return instance.uses[i].Transform;
    }

    /// <summary>Self-test: the tint on ghost <paramref name="i"/>'s item icon while it is drawn, else clear.</summary>
    internal static Color IconTint(int i) =>
        instance != null && i >= 0 && i < Max && instance.icons[i].enabled
            ? instance.iconMats[i].color
            : Color.clear;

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

    /// <summary>Self-test: slot <paramref name="i"/>'s game cell as drawn now, its outline and backing colours read back
    /// from their materials; false while it shows the generated ring or is hidden.</summary>
    internal static bool CellDrawn(int i, out Color frame, out Color backing)
    {
        frame = backing = default;
        if (Drawn(i) == null || !instance.backings[i].enabled)
            return false;
        frame = instance.ringMats[i].color;
        backing = instance.backingMats[i].color;
        return true;
    }

    /// <summary>Self-test: slot <paramref name="i"/>'s game cell is drawn with its uses ring and a drawn layer (frame,
    /// tile, edge or backing) reaches past the ring's hole into its band (Core <see cref="SlotCell.Reach"/>,
    /// <see cref="SlotCell.DiscReach"/>, <see cref="UsesRing.Hole"/>), as lossy sizes.</summary>
    internal static bool CellCrossesUses(int i, out float reach, out float hole)
    {
        reach = hole = 0f;
        if (!cellRead || UsesDrawn(i, out _) == null || Drawn(i) == null)
            return false;
        hole = UsesRing.Hole(instance.uses[i].Transform.lossyScale.x);
        reach = Mathf.Max(
            LayerReach(instance.rings[i], instance.ringMats[i]),
            LayerReach(instance.backings[i], instance.backingMats[i])
        );
        return reach > hole;
    }

    private static float LayerReach(Renderer layer, Material mat)
    {
        if (!layer.enabled)
            return 0f;
        const float texel = 1f / CellTexels;
        bool disc = mat.mainTexture == discTexture || mat.mainTexture == discEdgeTexture;
        return (disc ? SlotCell.DiscReach(texel) : SlotCell.Reach(texel))
            * layer.transform.lossyScale.x;
    }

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
        if (frameTexture == null)
            frameTexture = MakeCell("PeakXR.SlotFrame", SlotCell.FrameTexel);
        if (fillTexture == null)
            fillTexture = MakeCell("PeakXR.SlotFill", SlotCell.FillTexel);
        if (backingTexture == null)
            backingTexture = MakeCell("PeakXR.SlotBacking", SlotCell.BackingTexel);
        if (discTexture == null)
            discTexture = MakeCell("PeakXR.SlotDisc", SlotCell.DiscTexel);
        if (discEdgeTexture == null)
        {
            // The frame's stroke width at the belt, in the disc's own units.
            float half = SlotCell.StrokeHalf * RingSize / DiscSide;
            discEdgeTexture = MakeCell(
                "PeakXR.SlotDiscEdge",
                (x, y, texel) => SlotCell.DiscEdgeTexel(x, y, texel, half)
            );
        }
        // The rim's queue draws it under the fill.
        rimMat = GhostMaterial(GhostRim, 3002);
        ghostMat = GhostMaterial(GhostTint, 3003);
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
            // The game cell's backing, under the uses ring and the frame.
            backingMats[i] = TexturedMaterial(backingTexture, 2999);
            var backing = UIMaterials.MeshObject("Backing", mesh, backingMats[i], root);
            backing.transform.localScale = new Vector3(RingSize, RingSize, 1f);
            backings[i] = backing.GetComponent<Renderer>();
            backings[i].sortingOrder = DrawOrder.HandUi - 2;
            backings[i].enabled = false;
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
            if (backingMats[i] != null)
                Destroy(backingMats[i]);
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
        if (rimMat != null)
            Destroy(rimMat);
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
        bool cell = show && GameCell(c);
        // The slot a release would stow into shows the ghost in place of its icon.
        int at = show ? inv.StowTarget : -1;
        if (at >= count)
            at = -1;
        for (int i = 0; i < Max; i++)
        {
            var look = i < count ? inv.Look(c, i) : SlotLook.Hidden;
            if (look == SlotLook.Hidden || !Pose(inv, c, i, look, at, cell))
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
    /// read), laid flat with its thinnest side toward the eye, twice: a dark rim whose longest side is the icon's size,
    /// and the pale fill inside it (Core <see cref="SlotStow.Axes"/>, <see cref="SlotStow.FitScale"/>). The icon's
    /// size keeps a round item inside the ring's white band, which the rim would otherwise cover. Default when the
    /// item has no usable bounds.</summary>
    private Ghost Build(Item item)
    {
        var info = HeldItemPoints.Info(item);
        if (info == null)
            return default;
        var size = (info.BoundsMax - info.BoundsMin).N();
        float scale = SlotStow.FitScale(size, IconSize / RimGrow);
        if (scale <= 0f)
            return default;
        SlotStow.Axes(size, out int thin, out int mid);
        var root = new GameObject($"StowGhost{item.itemID}");
        root.SetActive(false);
        root.transform.SetParent(transform, false);
        var rot = Quaternion.Inverse(Quaternion.LookRotation(Axis(thin), Axis(mid)));
        var centre = (info.BoundsMin + info.BoundsMax) * 0.5f;
        var toItem = item.transform.worldToLocalMatrix;
        var filters = item.GetComponentsInChildren<MeshFilter>();
        // Skinned meshes in their bind pose, placed by their renderer.
        var skins = item.GetComponentsInChildren<SkinnedMeshRenderer>();
        var made = new List<MeshFilter>();
        Layer("Rim", scale * RimGrow, rimMat);
        Layer("Fill", scale, ghostMat);
        return new Ghost(root.transform, made.ToArray());

        void Layer(string name, float s, Material material)
        {
            var layer = new GameObject(name).transform;
            layer.SetParent(root.transform, false);
            // The bounds centre on the slot centre, lifted toward the viewer (-Z) above the ring, as the icon is; both
            // layers grow about it.
            layer.SetLocalPositionAndRotation(
                new Vector3(0f, 0f, -0.03f) - rot * (centre * s),
                rot
            );
            layer.localScale = new Vector3(s, s, s);
            foreach (var filter in filters)
            {
                if (filter.sharedMesh != null)
                    made.Add(
                        AddPart(
                            filter.sharedMesh,
                            toItem * filter.transform.localToWorldMatrix,
                            layer,
                            material
                        )
                    );
            }
            foreach (var skin in skins)
            {
                if (skin.sharedMesh != null)
                    made.Add(
                        AddPart(
                            skin.sharedMesh,
                            toItem * skin.transform.localToWorldMatrix,
                            layer,
                            material
                        )
                    );
            }
        }
    }

    private MeshFilter AddPart(Mesh mesh, Matrix4x4 toItem, Transform parent, Material material)
    {
        var go = UIMaterials.MeshObject(mesh.name, mesh, material, parent);
        go.transform.SetLocalPositionAndRotation(toItem.GetPosition(), toItem.rotation);
        go.transform.localScale = toItem.lossyScale;
        var renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterials = GhostMaterials(material, Mathf.Max(1, mesh.subMeshCount));
        renderer.sortingOrder = DrawOrder.HandUi;
        return go.GetComponent<MeshFilter>();
    }

    /// <summary>A ghost material once per submesh (as ReachGhost sizes its array), one shared array per material and count.</summary>
    private Material[] GhostMaterials(Material material, int submeshes)
    {
        if (!matsBySubmeshes.TryGetValue((material, submeshes), out var mats))
        {
            mats = new Material[submeshes];
            for (int i = 0; i < submeshes; i++)
                mats[i] = material;
            matsBySubmeshes[(material, submeshes)] = mats;
        }
        return mats;
    }

    /// <summary>As ControllerGhosts.NewMaterial (ControllerGhosts.cs:339-345): drawn over the body, far faces culled.</summary>
    private static Material GhostMaterial(Color tint, int queue)
    {
        var material = UIMaterials.Create(tint, drawOnTop: true, renderQueue: queue);
        material.SetInt("_Cull", (int)CullMode.Back); // far faces stay hidden under ZTest Always
        material.hideFlags = HideFlags.HideAndDontSave;
        return material;
    }

    private static Vector3 Axis(int i) =>
        i switch
        {
            0 => Vector3.right,
            1 => Vector3.up,
            _ => Vector3.forward,
        };

    /// <summary>Places and colours one slot; false when it should not be drawn this frame. Slot <paramref name="at"/>
    /// hides its icon for the stow ghost; <paramref name="cell"/> draws the game cell in place of the ring.</summary>
    private bool Pose(BodyInventory inv, Character c, int i, SlotLook look, int at, bool cell)
    {
        var slot = inv.Slot(i);
        bool hovered = inv.Hovered(i);
        float alpha = RingAlpha + (hovered ? HoverAlpha : 0f);
        float fade = 1f;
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
            fade = alpha;
        }
        else
        {
            itemSlot = c.player.GetItemSlot(slot.GameSlot);
            item = itemSlot != null && !itemSlot.IsEmpty() ? itemSlot.prefab : null;
        }

        // As the hotbar's fuel bar (InventoryItemUI.TrySetFuel): the slot's own instance data, unless the item hides it.
        // Hidden under a menu or the laser.
        float usesLeft =
            item != null && itemSlot.data != null && !menu
                ? UsesRing.Shown(
                    itemSlot.data.TryGetDataEntry<FloatItemData>(
                        DataEntryKey.UseRemainingPercentage,
                        out var left
                    ),
                    item.UIData.hideFuel,
                    left != null ? left.Value : 0f
                )
                : -1f;
        // A uses ring's rims frame its slot: the cell's corners would cross its band, so its backing and tile become a
        // disc inside the hole (UsesSize). Rescaled only when that changes.
        bool disc = cell && usesLeft >= 0f;
        if (discs[i] != disc)
        {
            discs[i] = disc;
            float side = disc ? DiscSide : RingSize;
            rings[i].transform.localScale = backings[i].transform.localScale = new Vector3(
                side,
                side,
                1f
            );
            backingMats[i].mainTexture = disc ? discTexture : backingTexture;
        }
        // The disc's edge shows only to say something: the item out in a hand (the tile), a hand in the slot, a full
        // belt.
        bool framed = !disc || hovered || (look != SlotLook.Filled && look != SlotLook.Empty);
        if (rings[i].enabled != framed)
            rings[i].enabled = framed;

        // As the flat cell: one frame colour, the fill shown while selected; the red Full tint stays.
        var color = cell
            ? look switch
            {
                SlotLook.Selected => fillColor,
                SlotLook.Full => FullColor,
                _ => frameColor,
            }
            : look switch
            {
                SlotLook.Filled => FilledColor,
                SlotLook.Selected => SelectedColor,
                SlotLook.Full => FullColor,
                _ => EmptyColor,
            };
        // The game cell's outline reads over its dark backing: stronger at rest than the old ring, full with a hand in
        // the slot (Core SlotCell).
        color.a *= cell ? (hovered ? 1f : SlotCell.RestAlpha) * fade : Mathf.Min(1f, alpha);
        if (backings[i].enabled != cell)
            backings[i].enabled = cell;
        if (cell)
        {
            var back = backingColor;
            back.a *= fade;
            if (backingMats[i].color != back)
                backingMats[i].color = back;
        }
        bool tile = look == SlotLook.Selected;
        Texture face =
            !cell ? ringTexture
            : disc ? (tile ? discTexture : discEdgeTexture)
            : tile ? fillTexture
            : frameTexture;
        // A material colour write dirties its properties every frame; most frames nothing changed.
        if (ringMats[i].color != color)
            ringMats[i].color = color;
        if (ringMats[i].mainTexture != face)
            ringMats[i].mainTexture = face;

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
        // The item that is out in a hand leaves a faded icon behind: its slot is still taken. A cooked item takes the
        // flat cell's cook tint (InventoryItemUI.UpdateCookedAmount, A/InventoryItemUI.cs:61-75).
        if (hasIcon)
        {
            var tint =
                itemSlot.data != null
                && itemSlot.data.TryGetDataEntry<IntItemData>(
                    DataEntryKey.CookedAmount,
                    out var cooked
                )
                    ? ItemCooking.GetCookColor(cooked.Value)
                    : Color.white;
            tint.a = look == SlotLook.Selected ? 0.35f : 0.95f;
            if (iconMats[i].color != tint)
                iconMats[i].color = tint;
        }

        // Faded with the icon while the item is out in a hand.
        uses[i].Show(usesLeft, look == SlotLook.Selected ? SelectedUsesAlpha : 1f);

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

    /// <summary>The game cell's colours are read, from the HUD's first unpowered hotbar cell on the first call after a
    /// HUD exists; false keeps the generated ring.</summary>
    private static bool GameCell(Character c)
    {
        if (cellRead)
            return true;
        var gui = GUIManager.instance;
        if (gui == null || gui.items == null)
            return false;
        foreach (var cell in gui.items)
        {
            // A lit item's cell pulses its frame in the item's colour (InventoryItemUI.UpdatePowerColor, :213-224).
            var slot =
                cell != null ? c.player.GetItemSlot((byte)cell.transform.GetSiblingIndex()) : null;
            if (
                cell == null
                || cell.outline == null
                || cell.fill == null
                || (
                    slot != null
                    && slot.data != null
                    && slot.data.HasData(DataEntryKey.PowerEnabled)
                )
            )
                continue;
            frameColor = cell.outline.color;
            fillColor = cell.fill.color;
            // The cell's backing is a child no InventoryItemUI field names (UI_InventoryItem/Shadow, drawn first).
            var shadow = cell.transform.Find("Shadow");
            var graphic = shadow != null ? shadow.GetComponent<Graphic>() : null;
            if (graphic != null)
                backingColor = new Color(
                    graphic.color.r,
                    graphic.color.g,
                    graphic.color.b,
                    Mathf.Max(graphic.color.a, SlotCell.BackingAlpha)
                );
            else
                Plugin.Log.LogWarning(
                    "[inventory] the hotbar cell has no Shadow backing: belt slots use black at "
                        + SlotCell.BackingAlpha.ToString(
                            "0.00",
                            System.Globalization.CultureInfo.InvariantCulture
                        )
                );
            cellRead = true;
            return true;
        }
        return false;
    }

    /// <summary>One cell layer from Core <see cref="SlotCell"/>'s math, white with the shape in alpha so the material
    /// colour tints it; mipmapped, trilinear and anisotropic like the ring. Built once, not per frame.</summary>
    private static Texture2D MakeCell(string name, System.Func<float, float, float, float> texel)
    {
        const int n = CellTexels;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, mipChain: true)
        {
            name = name,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 4,
        };
        var pixels = new Color32[n * n];
        // The cell is symmetric about both centre lines: evaluate one quadrant and mirror it, a quarter of the
        // one-time cost, since this runs on the first VR gameplay frame.
        for (int y = 0; y < n / 2; y++)
        for (int x = 0; x < n / 2; x++)
        {
            var c = new Color32(
                255,
                255,
                255,
                (byte)(255 * texel((x + 0.5f) / n, (y + 0.5f) / n, 1f / n))
            );
            int mx = n - 1 - x,
                my = n - 1 - y;
            pixels[y * n + x] = pixels[y * n + mx] = pixels[my * n + x] = pixels[my * n + mx] = c;
        }
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        return tex;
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
