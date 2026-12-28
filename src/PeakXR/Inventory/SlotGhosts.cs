using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Settings;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace PeakXR.Inventory;

/// <summary>
/// The hotbar drawn on the body, replacing the game's 2D hotbar in VR (<see cref="HotbarHider"/>). Each belt slot is
/// the game hotbar cell drawn from its measured shape (Core <see cref="SlotCell"/>) in the HUD cell's colours, or a
/// generated ring until a HUD exists, with its item's icon on top, tilted up toward the eyes so it reads at a glance
/// down. What a cell shows is decided in Core (<see cref="BeltCells"/>, #445), from the grips' and releases' own
/// decisions: no fill for an item put away, the game's white tile for one in a hand (grown 1.2x), grey with the icon it
/// will hold where a hand is about to act, a red frame where the held item is refused, and the held item's icon small
/// beside the pack it would go into. The white tile takes the frame's place; the grey lies on the backing, under the
/// frame. The pack's belt slot (#464) is a cell like the items'. The shoulder anchors show only while a hand comes near,
/// since you cannot see them. Children of
/// <see cref="VRRig.Origin"/>, placed at the tracking-space anchors of <see cref="BodyInventory"/>. Icons change only
/// when a slot's item does. An item with fuel or uses left (the value the flat hotbar's fuel bar shows,
/// A/InventoryItemUI.cs:159-181) gets a rimmed ring round its slot (<see cref="UsesRingView"/>) in place of the cell's
/// frame, its backing and selected tile a disc inside the ring's hole, redrawn only when the value moves. The cells skip
/// the depth test so the body never hides them, so a cell with a drawn arm or the held item in front of it fades out
/// (Core <see cref="SlotCover"/>, #313) rather than draw over the hand.
/// </summary>
internal sealed class SlotGhosts : MonoBehaviour
{
    private static readonly Color EmptyColor = new(0.85f, 0.85f, 0.85f, 1f);
    private static readonly Color FilledColor = new(1f, 0.95f, 0.75f, 1f);
    private static readonly Color SelectedColor = new(0.45f, 0.85f, 1f, 1f);
    private static readonly Color FullColor = new(1f, 0.25f, 0.2f, 1f);

    /// <summary>The generated ring where a hand is about to act: the game cell's grey, before its colours are read.</summary>
    private static readonly Color GreyRing = new(0.4f, 0.39f, 0.35f, 1f);

    /// <summary>Ring opacity at rest, and added while a hand is in the slot.</summary>
    private const float RingAlpha = 0.3f;
    private const float HoverAlpha = 0.45f;

    /// <summary>Icon size as a fraction of the slot's catch diameter, inside the cell (Core
    /// <see cref="SlotCell.RingSize"/>).</summary>
    private const float IconSize = 0.5f;

    /// <summary>The icon's opacity, selected or not: the game keeps a selected item's icon at full colour
    /// (InventoryItemUI.SetSelected, A/InventoryItemUI.cs:237-260).</summary>
    private const float IconAlpha = 0.95f;

    /// <summary>The badge (the item a release would stash) over the pack's icon: its place and size in the cell.</summary>
    private static readonly Vector3 BadgeAt = new(0.2f, -0.2f, -0.04f);
    private const float BadgeSize = 0.28f;

    /// <summary>Clearance between a ring cell's disc and the uses ring's hole, as a fraction of the catch diameter: the
    /// inner rim's soft edge stays clear of it.</summary>
    private const float DiscGap = 0.01f;

    /// <summary>A ring cell's disc side, as a fraction of the catch diameter: 0.518, its edge 0.01 inside the 0.269
    /// hole, still wider than the 0.5 icon, so the selected tile shows round it as the square tile did. The uses ring's
    /// hole (Core <see cref="UsesRing.Hole"/> of <see cref="SlotCell.UsesSize"/>) is narrower than the game cell's
    /// corners reach (0.396), and a cell shrunk to fit (Core <see cref="SlotCell.FitSide"/>, 0.441 a side) would be
    /// smaller than the icon, so a slot with a ring draws its backing and selected tile as this disc and no frame: its
    /// rims frame the slot. The generated ring (no HUD yet) is faint at rest (<see cref="RingAlpha"/>) over the uses
    /// ring's inner edge.</summary>
    private static readonly float DiscSide = SlotCell.FitDiscSide(
        UsesRing.Hole(SlotCell.UsesSize) - DiscGap,
        1f / CellTexels
    );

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

    /// <summary>The one badge, on the cell that shows it (<see cref="badgeOn"/>, -1 for none).</summary>
    private Renderer badge;
    private Material badgeMat;
    private Item badgeItem;
    private int badgeOn = -1;
    private readonly UsesRingView[] uses = new UsesRingView[Max];
    private bool menu;

    /// <summary>Each slot's cover fade this frame (1 = drawn), for the self-test.</summary>
    private readonly float[] covers = new float[Max];

    /// <summary>What may lie between the eye and a cell: the held item (first, so <see cref="ItemCover"/> can test it
    /// alone), then per side the hand, forearm and upper arm.</summary>
    private readonly Capsule[] occluders = new Capsule[7];
    private int occluderCount;
    private bool itemOccludes;
    private Vector3 eye;

    /// <summary>The local character's shoulder, elbow and wrist bodyparts, left then right, bound once per character.</summary>
    private readonly Transform[] armParts = new Transform[6];
    private Character boundTo;

    /// <summary>Self-test: slot <paramref name="i"/>'s last cover fade (1 = drawn, 0 = faded under a hand, arm or held
    /// item); 1 while it is hidden.</summary>
    internal static float Cover(int i) => Drawn(i) != null ? instance.covers[i] : 1f;

    /// <summary>Self-test: slot <paramref name="i"/>'s cover against the held item alone, without the hand holding it;
    /// 1 while nothing held is gathered or the slot is hidden.</summary>
    internal static float ItemCover(int i) =>
        Drawn(i) != null && instance.itemOccludes
            ? instance.CellCover(BodyInventory.Instance, i, 1, out _)
            : 1f;

    /// <summary>Self-test: which occluder covers slot <paramref name="i"/> most, as <see cref="GatherOccluders"/> laid
    /// them out.</summary>
    internal static string CoveredBy(int i)
    {
        if (Drawn(i) == null)
            return "nothing";
        instance.CellCover(BodyInventory.Instance, i, instance.occluderCount, out int by);
        int item = instance.itemOccludes ? 1 : 0;
        if (by < item)
            return by < 0 ? "nothing" : "the held item";
        // Hand, forearm and upper arm per side; the hand alone with vanilla's ghost body.
        int parts = (instance.occluderCount - item) / 2;
        string part = ((by - item) % parts) switch
        {
            0 => "hand",
            1 => "forearm",
            _ => "upper arm",
        };
        return $"the {(by - item < parts ? "left" : "right")} {part}";
    }

    /// <summary>Self-test: the held item's occluder last frame (its long axis ends and radius) and the eye it was
    /// tested from; false while none was gathered.</summary>
    internal static bool HeldOccluder(
        out Vector3 a,
        out Vector3 b,
        out float radius,
        out Vector3 eyeAt
    )
    {
        bool any = instance != null && instance.itemOccludes;
        var o = any ? instance.occluders[0] : default;
        a = o.A.U();
        b = o.B.U();
        radius = o.Radius;
        eyeAt = any ? instance.eye : default;
        return any;
    }

    /// <summary>Self-test: slot <paramref name="i"/>'s game cell is drawn white (its item is in a hand): the fill tile,
    /// or the fill on the backing under a red frame.</summary>
    internal static bool TileShown(int i) =>
        Drawn(i) != null
        && (
            (
                instance.rings[i].enabled
                && (
                    instance.ringMats[i].mainTexture == fillTexture
                    || instance.ringMats[i].mainTexture == discTexture
                )
            ) || BackingIs(i, fillColor)
        );

    /// <summary>Self-test: slot <paramref name="i"/>'s game cell is drawn grey (a hand is about to act there), a cell
    /// faded under a hand included.</summary>
    internal static bool GreyShown(int i) => Drawn(i) != null && BackingIs(i, Grey(fillColor));

    /// <summary>Self-test: slot <paramref name="i"/> is drawn with the red frame.</summary>
    internal static bool RedShown(int i) =>
        Drawn(i) != null
        && instance.rings[i].enabled
        && SameColor(instance.ringMats[i].color, FullColor);

    /// <summary>Self-test: the icon drawn on slot <paramref name="i"/>, or null.</summary>
    internal static Texture IconShown(int i) =>
        Drawn(i) != null && instance.icons[i].enabled ? instance.iconMats[i].mainTexture : null;

    /// <summary>Self-test: the badge's icon while it is drawn, with its slot; else null and -1.</summary>
    internal static Texture BadgeShown(out int i)
    {
        bool drawn = instance != null && instance.badgeOn >= 0 && instance.badge.enabled;
        i = drawn ? instance.badgeOn : -1;
        return drawn ? instance.badgeMat.mainTexture : null;
    }

    private static bool BackingIs(int i, Color fill) =>
        instance.backings[i].enabled && SameColor(instance.backingMats[i].color, fill);

    /// <summary>The same colour at any opacity.</summary>
    private static bool SameColor(Color a, Color b)
    {
        a.a = b.a;
        return a == b;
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
    public static bool Showing => InventoryConfig.Instance.Ghosts && CanShow;

    private static bool CanShow =>
        InventoryConfig.Instance.BodySlots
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
            float half = SlotCell.StrokeHalf * SlotCell.RingSize / DiscSide;
            discEdgeTexture = MakeCell(
                "PeakXR.SlotDiscEdge",
                (x, y, texel) => SlotCell.DiscEdgeTexel(x, y, texel, half)
            );
        }
        for (int i = 0; i < Max; i++)
        {
            var root = new GameObject($"Slot{i}").transform;
            root.SetParent(transform, false);
            roots[i] = root;
            ringMats[i] = TexturedMaterial(ringTexture, 3000);
            iconMats[i] = TexturedMaterial(null, 3001);
            var ring = UIMaterials.MeshObject("Ring", mesh, ringMats[i], root);
            ring.transform.localScale = new Vector3(SlotCell.RingSize, SlotCell.RingSize, 1f);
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
            backing.transform.localScale = new Vector3(SlotCell.RingSize, SlotCell.RingSize, 1f);
            backings[i] = backing.GetComponent<Renderer>();
            backings[i].sortingOrder = DrawOrder.HandUi - 2;
            backings[i].enabled = false;
            // One rank under the slot ring, so the ring's white band stays on top (the controller ghost's rank,
            // which never sits at the belt).
            uses[i] = new UsesRingView("Uses", root, DrawOrder.HandUi - 1);
            uses[i].Transform.localPosition = new Vector3(0f, 0f, -0.02f);
            uses[i].Transform.localScale = new Vector3(SlotCell.UsesSize, SlotCell.UsesSize, 1f);
            root.gameObject.SetActive(false);
        }
        badgeMat = TexturedMaterial(null, 3002);
        badge = UIMaterials.MeshObject("Badge", mesh, badgeMat, transform).GetComponent<Renderer>();
        badge.transform.localScale = new Vector3(BadgeSize, BadgeSize, 1f);
        badge.sortingOrder = DrawOrder.HandUi;
        badge.enabled = false;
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
        if (badgeMat != null)
            Destroy(badgeMat);
        if (instance == this)
            instance = null;
    }

    private void LateUpdate()
    {
        var inv = BodyInventory.Instance;
        var c = Character.localCharacter;
        // The belt's settings always show the slots it moves, at the title and with Inventory.SlotGhosts off (#462).
        bool show =
            inv.Preview
            || (
                CanShow
                && (InventoryConfig.Instance.Ghosts || VRTab.BeltOnShow)
                && VRSession.Active
                && c != null
                && c.data.fullyConscious
            );
        int count = show ? inv.Count : 0;
        menu = UsesRingView.MenuOpen;
        bool cell = show && (c != null ? GameCell(c) : cellRead);
        // An arm in front fades a slot, but not the slots the belt's settings are moving: they must stay in sight.
        if (show && c != null && !VRTab.BeltOnShow)
            GatherOccluders(c);
        else
        {
            occluderCount = 0;
            itemOccludes = false;
        }
        badgeOn = -1;
        for (int i = 0; i < Max; i++)
        {
            if (i >= count || inv.Look(c, i) == SlotLook.Hidden || !Pose(inv, c, i, cell))
            {
                if (roots[i].gameObject.activeSelf)
                    roots[i].gameObject.SetActive(false);
                continue;
            }
            if (!roots[i].gameObject.activeSelf)
                roots[i].gameObject.SetActive(true);
        }
        if (badge.enabled != badgeOn >= 0)
            badge.enabled = badgeOn >= 0;
    }

    /// <summary>Gathers what may lie between the eye and a cell this frame: the held item's long axis and the drawn arms
    /// (fingertip to wrist to elbow to shoulder). The proxies are posed after this LateUpdate (DrawnHands runs last), so
    /// this reads last frame's arm, a few ms behind. None when the rig or the arm bodyparts are missing.</summary>
    private void GatherOccluders(Character c)
    {
        occluderCount = 0;
        itemOccludes = false;
        var rig = VRRig.Instance;
        if (rig == null || rig.HeadCamera == null || !BindArms(c))
            return;
        eye = rig.HeadCamera.transform.position;
        itemOccludes = HeldItemOccluder(c.data.currentItem);
        if (itemOccludes)
            occluderCount = 1;
        // Vanilla's first-person ghost leaves only the hands drawn (BodyGhost): an arm nobody sees fades nothing.
        bool arms = !string.Equals(
            AvatarConfig.Instance.OwnBody,
            AvatarConfig.ShowVanilla,
            System.StringComparison.Ordinal
        );
        for (int side = 0; side < 2; side++)
        {
            var wrist = DrawnHands.DrawnBone(armParts[side * 3 + 2]).position;
            var tip = DrawnHands.PokeTip(rig, side == 0);
            occluders[occluderCount++] = new Capsule(wrist.N(), tip.N(), 0.05f);
            if (!arms)
                continue;
            var shoulder = DrawnHands.DrawnBone(armParts[side * 3]).position;
            var elbow = DrawnHands.DrawnBone(armParts[side * 3 + 1]).position;
            occluders[occluderCount++] = new Capsule(elbow.N(), wrist.N(), 0.05f);
            occluders[occluderCount++] = new Capsule(shoulder.N(), elbow.N(), 0.06f);
        }
    }

    /// <summary>Puts the held item's long axis in <see cref="occluders"/>[0], its ends pulled in by the middle
    /// half-width, which becomes the capsule's radius; false while nothing with bounds is held. Taken where the eye sees
    /// the item: its own transform, drawn smaller about its grip (<see cref="HeldItemScale.ToVisual"/>), which leaves the
    /// controller's hold pose while the world holds the item back (AvatarPoseDriver.HeldBackReach).</summary>
    private bool HeldItemOccluder(Item item)
    {
        var info = item != null ? HeldItemPoints.Info(item) : null;
        if (info == null || info.BoundsMax == info.BoundsMin)
            return false;
        var size = info.BoundsMax - info.BoundsMin;
        SlotStow.Axes(size.N(), out int thin, out int mid);
        int longest = 3 - thin - mid;
        float halfMid = size[mid] * 0.5f;
        var reach = Axis(longest) * Mathf.Max(0f, size[longest] * 0.5f - halfMid);
        var centre = (info.BoundsMin + info.BoundsMax) * 0.5f;
        var t = item.transform;
        var a = HeldItemScale.ToVisual(item, t.TransformPoint(centre - reach));
        var b = HeldItemScale.ToVisual(item, t.TransformPoint(centre + reach));
        occluders[0] = new Capsule(
            a.N(),
            b.N(),
            halfMid * t.lossyScale.x * HeldItemScale.Factor(item)
        );
        return true;
    }

    /// <summary>Slot <paramref name="i"/>'s cover (Core <see cref="SlotCover"/>) against the first
    /// <paramref name="count"/> occluders: its ring-sized face, with a catch radius of depth margin.
    /// <paramref name="by"/> is the occluder that hides most, -1 for none.</summary>
    private float CellCover(BodyInventory inv, int i, int count, out int by)
    {
        float r = inv.Slot(i).Radius * transform.lossyScale.x;
        return SlotCover.Visible(
            eye.N(),
            transform.TransformPoint(inv.Anchor(i)).N(),
            r * SlotCell.RingSize,
            r,
            occluders,
            count,
            out by
        );
    }

    /// <summary>Binds <see cref="armParts"/> to <paramref name="c"/>'s arm bodyparts (as DrawnHands.cs:296-299) on a
    /// new character; false while any is missing, retried next frame.</summary>
    private bool BindArms(Character c)
    {
        if (c == boundTo && armParts[0] != null && armParts[5] != null)
            return true;
        boundTo = null;
        var parts = c.refs?.ragdoll != null ? c.refs.ragdoll.partDict : null;
        if (
            parts == null
            || !Part(parts, BodypartType.Arm_L, 0)
            || !Part(parts, BodypartType.Elbow_L, 1)
            || !Part(parts, BodypartType.Hand_L, 2)
            || !Part(parts, BodypartType.Arm_R, 3)
            || !Part(parts, BodypartType.Elbow_R, 4)
            || !Part(parts, BodypartType.Hand_R, 5)
        )
            return false;
        boundTo = c;
        return true;
    }

    private bool Part(Dictionary<BodypartType, Bodypart> parts, BodypartType type, int index)
    {
        armParts[index] =
            parts.TryGetValue(type, out var part) && part != null ? part.transform : null;
        return armParts[index] != null;
    }

    private static Vector3 Axis(int i) =>
        i switch
        {
            0 => Vector3.right,
            1 => Vector3.up,
            _ => Vector3.forward,
        };

    /// <summary>Places and colours one slot from its <see cref="BodyInventory.Cell"/>; false when it should not be drawn
    /// this frame. <paramref name="cell"/> draws the game cell in place of the ring.</summary>
    private bool Pose(BodyInventory inv, Character c, int i, bool cell)
    {
        var slot = inv.Slot(i);
        var view = inv.Cell(i);
        bool acts = view.Fill == CellFill.Acts;
        // The game's selected tile, which takes the frame's place; a red frame needs its own layer, so white then lies on
        // the backing, as grey does.
        bool tile = view.Fill == CellFill.Out && !view.Red;
        bool hovered = inv.Hovered(i);
        // At the title there is only the ring, bright enough to read on the beach.
        float alpha = RingAlpha + (hovered || acts || inv.Preview ? HoverAlpha : 0f);
        float fade = 1f;
        // Shoulder anchors sit behind you, out of any hand's way.
        float cover = 1f;
        if (slot.Back)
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
            // Faded where a drawn arm or the held item is in front, since the cell skips the depth test. Not the slot a
            // hand is in or puts something into (OnTop's hand-UI rule): those cues are about that hand. A hand reaching
            // into a neighbour sits within the depth margin of a catch radius, so it fades nothing either.
            cover = hovered || inv.Lands(i) ? 1f : CellCover(inv, i, occluderCount, out _);
        }
        covers[i] = cover;
        // The item the cell will hold while a hand is about to change that, else its own.
        var itemSlot = c != null ? c.player.GetItemSlot(view.Shows) : null;
        var item = itemSlot != null && !itemSlot.IsEmpty() ? itemSlot.prefab : null;

        // As the hotbar's fuel bar (InventoryItemUI.TrySetFuel): the slot's own instance data, unless the item hides it.
        // Hidden under a menu or the laser. A worn Jetpack's ring sits by the stamina bar (#256).
        float usesLeft =
            item != null && itemSlot.data != null && !menu && view.Shows != BodySlotLayout.MaxHotbar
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
            float side = disc ? DiscSide : SlotCell.RingSize;
            rings[i].transform.localScale = backings[i].transform.localScale = new Vector3(
                side,
                side,
                1f
            );
            backingMats[i].mainTexture = disc ? discTexture : backingTexture;
        }
        // The disc's edge shows only to say something: the tile, a hand in the slot or about to act, a refusal.
        bool framed = !disc || hovered || tile || acts || view.Red;
        if (rings[i].enabled != framed)
            rings[i].enabled = framed;

        Color color;
        if (view.Red)
            color = FullColor;
        else if (cell)
            // As the flat cell: one frame colour, the fill shown while selected.
            color = tile ? fillColor : frameColor;
        else
            color =
                acts ? GreyRing
                : view.Out ? SelectedColor
                : item != null ? FilledColor
                : EmptyColor;
        // The game cell's outline reads over its dark backing: stronger at rest than the old ring, full with a hand in
        // the slot (Core SlotCell).
        color.a *=
            (cell ? (hovered || acts ? 1f : SlotCell.RestAlpha) * fade : Mathf.Min(1f, alpha))
            * cover;
        if (backings[i].enabled != cell)
            backings[i].enabled = cell;
        if (cell)
        {
            var back = backingColor;
            if (acts)
                back = Grey(fillColor);
            else if (view.Fill == CellFill.Out && view.Red)
                back = Opaque(fillColor);
            back.a *= fade * cover;
            if (backingMats[i].color != back)
                backingMats[i].color = back;
        }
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
        bool hasIcon = item != null && iconMats[i].mainTexture != null;
        if (icons[i].enabled != hasIcon)
            icons[i].enabled = hasIcon;
        if (hasIcon)
            TintIcon(iconMats[i], itemSlot.data, fade * cover);
        if (view.Badge)
            PoseBadge(i, c != null ? c.data.currentItem : null, fade * cover);

        uses[i].Show(usesLeft, cover);

        // Grown 1.2x while its item is out, as the game's selected cell (Core SlotCell.Grow); not inside a uses ring,
        // which frames it.
        float size = slot.Radius * 2f * SlotCell.Grow(hovered, view.Out, usesLeft >= 0f);
        roots[i]
            .SetLocalPositionAndRotation(
                inv.Anchor(i),
                inv.Facing(i) * Quaternion.Euler(Tilt, 0f, 0f)
            );
        roots[i].localScale = new Vector3(size, size, size);
        return true;
    }

    /// <summary>The fill of a cell a hand is about to act on: the game's own, darker and opaque
    /// (<see cref="SlotCell.GreyShade"/>).</summary>
    private static Color Grey(Color fill) => Opaque(fill * SlotCell.GreyShade);

    private static Color Opaque(Color c) => new(c.r, c.g, c.b, 1f);

    /// <summary>A cooked item takes the flat cell's cook tint (InventoryItemUI.UpdateCookedAmount,
    /// A/InventoryItemUI.cs:61-75).</summary>
    private static void TintIcon(Material icon, ItemInstanceData data, float opacity)
    {
        var tint =
            data != null
            && data.TryGetDataEntry<IntItemData>(DataEntryKey.CookedAmount, out var cooked)
                ? ItemCooking.GetCookColor(cooked.Value)
                : Color.white;
        tint.a = IconAlpha * opacity;
        if (icon.color != tint)
            icon.color = tint;
    }

    /// <summary>Puts <paramref name="held"/>'s icon, small, on the pack's cell <paramref name="i"/>.</summary>
    private void PoseBadge(int i, Item held, float opacity)
    {
        if (held == null || GUIManager.instance == null)
            return;
        if (badgeItem != held)
        {
            badgeItem = held;
            badgeMat.mainTexture = held.UIData.GetIcon();
        }
        if (badge.transform.parent != roots[i])
        {
            badge.transform.SetParent(roots[i], false);
            badge.transform.localPosition = BadgeAt;
        }
        TintIcon(badgeMat, held.data, opacity);
        badgeOn = i;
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
