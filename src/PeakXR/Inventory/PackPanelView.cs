using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.Inventory;

/// <summary>
/// Draws <see cref="PackPanel"/>'s panels and each hand's laser on them, posed in LateUpdate after the hands moved
/// (as the hand-held books are). It poses your carried pack's stand-in first (<see cref="PackHold.PoseStandIn"/>), so
/// the pack and its panel move in the same frame. Each panel is a world-space canvas drawn over everything at the
/// hand-UI order (<see cref="OnTop"/>): the shared dark hand-UI plate and one row per pocket (icon, name, uses ring), plus a jetpack's
/// Fuel row (its ring). Rows are rewritten only when a pocket's item, cook level, ring or the fuel moves; nothing
/// allocates per frame. No raycaster or collider: it never blocks the game's laser or interaction.
/// </summary>
internal sealed class PackPanelView : MonoBehaviour
{
    /// <summary>Canvas pixels per row; the canvas scale turns them into the panel's metres.</summary>
    private const float RowPixels = 100f;

    private const float IconPixels = 80f;
    private const float RingPixels = 70f;
    private const float InsetPixels = 12f;

    /// <summary>A pointed pack's pocket whose item has not spawned yet: it cannot be taken this moment.</summary>
    private const float DimAlpha = 0.4f;

    private static readonly Color EmptyFrameColor = new(1f, 1f, 1f, 0.18f);
    private static readonly Color HoverColor = new(1f, 1f, 1f, 0.16f);
    private static readonly Color IdleBeam = new(1f, 1f, 1f, 0.55f);
    private static readonly Color IdleDot = Color.white;

    private static PackPanelView instance;

    private sealed class Row
    {
        public RectTransform Rect;
        public Image Highlight;
        public Image Frame;
        public RawImage Icon;
        public TextMeshProUGUI Name;
        public UsesRingView Ring;
        public long Key = long.MinValue;
    }

    private sealed class PanelView
    {
        public GameObject Root;
        public RectTransform Rect;
        public readonly Row[] Rows = new Row[PackPanel.MaxRows];
        public int ShownRows = -1;
    }

    private readonly PanelView[] views = new PanelView[2];
    private readonly LineRenderer[] beams = new LineRenderer[2];
    private readonly Transform[] dots = new Transform[2];
    private readonly Material[] beamMats = new Material[2];
    private readonly Material[] dotMats = new Material[2];
    private TMP_FontAsset font;

    /// <summary>The panel root, for self-tests (legibility, draw order); null before the view exists.</summary>
    public static GameObject PanelRoot(int panel) =>
        instance != null ? instance.views[panel].Root : null;

    /// <summary>The uses ring drawn on <paramref name="row"/> of <paramref name="panel"/> (self-test).</summary>
    internal static UsesRingView RowRing(int panel, int row) =>
        instance != null ? instance.views[panel].Rows[row].Ring : null;

    /// <summary>Creates the view under the rig origin once it exists; cheap to call every frame.</summary>
    public static void Ensure()
    {
        if (instance != null)
            return;
        var rig = VRRig.Instance;
        if (rig == null || rig.Origin == null)
            return;
        var go = new GameObject("PeakXR.PackPanels");
        go.transform.SetParent(rig.Origin, false);
        instance = go.AddComponent<PackPanelView>();
    }

    private void Awake()
    {
        for (int i = 0; i < views.Length; i++)
            views[i] = BuildPanel(i == PackPanel.CarriedPanel ? "Carried" : "Pointed");
        for (int h = 0; h < 2; h++)
            BuildLaser(h);
    }

    private void OnDestroy()
    {
        for (int i = 0; i < views.Length; i++)
        {
            if (views[i] == null)
                continue;
            foreach (var row in views[i].Rows)
                row?.Ring.Destroy();
        }
        for (int h = 0; h < 2; h++)
        {
            if (beamMats[h] != null)
                Destroy(beamMats[h]);
            if (dotMats[h] != null)
                Destroy(dotMats[h]);
        }
        if (instance == this)
            instance = null;
    }

    private void LateUpdate()
    {
        var c = Character.localCharacter;
        var gui = GUIManager.instance;
        bool live = PackHold.PanelOn && c != null && VRRig.Instance != null;
        // The stand-in first: the carried panel hangs from the same hand this frame. It stays in hand under a menu.
        PackHold.Instance.PoseStandIn(live ? c : null);
        if (!live || (gui != null && gui.windowBlockingInput))
        {
            PackPanel.Instance.ClearHands();
            Hide();
            return;
        }
        var panel = PackPanel.Instance;
        panel.Pose(c);
        EnsureFont();
        // Sizes are in world metres; the rig origin may carry a scale.
        float unit = 1f / Mathf.Max(transform.lossyScale.x, 1e-4f);
        for (int i = 0; i < views.Length; i++)
            Draw(views[i], panel.Panel(i), i, unit);
        for (int h = 0; h < 2; h++)
            DrawLaser(h, panel, unit);
    }

    private void Hide()
    {
        for (int i = 0; i < views.Length; i++)
        {
            if (views[i].Root.activeSelf)
                views[i].Root.SetActive(false);
        }
        for (int h = 0; h < 2; h++)
            ShowLaser(h, false, false);
    }

    // ------------------------------------------------------------------ panels

    private static void Draw(PanelView v, PackPanelState p, int index, float unit)
    {
        if (!p.Open || p.Rows <= 0 || p.Scale <= 0f)
        {
            if (v.Root.activeSelf)
                v.Root.SetActive(false);
            return;
        }
        int rows = p.Rows;
        if (v.ShownRows != rows)
        {
            v.ShownRows = rows;
            Layout(v, rows);
        }
        v.Root.transform.SetPositionAndRotation(p.Position, p.Rotation);
        v.Root.transform.localScale = Vector3.one * (p.Scale / RowPixels * unit);
        var data = p.Data;
        for (int r = 0; r < rows; r++)
            DrawRow(v.Rows[r], p, data, r, index);
        if (!v.Root.activeSelf)
            v.Root.SetActive(true);
    }

    /// <summary>Sizes the plate and places <paramref name="rows"/> rows top-down (Core
    /// <see cref="PackPanelLayout.RowCentre"/> in pixels); the rest hide. Only when the row count changes.</summary>
    private static void Layout(PanelView v, int rows)
    {
        var size = PackPanelLayout.Size(rows, RowPixels);
        v.Rect.sizeDelta = new Vector2(size.X, size.Y);
        for (int r = 0; r < v.Rows.Length; r++)
        {
            var row = v.Rows[r];
            bool used = r < rows;
            if (row.Rect.gameObject.activeSelf != used)
                row.Rect.gameObject.SetActive(used);
            if (!used)
                continue;
            var centre = PackPanelLayout.RowCentre(r, rows, RowPixels);
            row.Rect.anchoredPosition = new Vector2(centre.X, centre.Y);
            row.Rect.sizeDelta = new Vector2(size.X - (2f * InsetPixels), RowPixels);
            row.Key = long.MinValue;
        }
    }

    private static void DrawRow(Row row, PackPanelState p, BackpackData data, int r, int panel)
    {
        bool fuel = p.IsFuelRow(r);
        var slot = !fuel && data != null && r < data.itemSlots.Length ? data.itemSlots[r] : null;
        bool filled = slot != null && !slot.IsEmpty();
        float ring = -1f;
        int cooked = 0;
        ushort id = 0;
        if (fuel)
            ring = Mathf.Clamp01(p.FuelValue);
        else if (filled)
        {
            id = slot.prefab.itemID;
            if (slot.data != null)
            {
                bool has = slot.data.TryGetDataEntry(
                    DataEntryKey.UseRemainingPercentage,
                    out FloatItemData left
                );
                ring = UsesRing.Shown(
                    has,
                    slot.prefab.UIData.hideFuel,
                    left != null ? left.Value : 0f
                );
                if (slot.data.TryGetDataEntry(DataEntryKey.CookedAmount, out IntItemData cook))
                    cooked = cook.Value;
            }
        }
        bool dim =
            filled
            && !p.Carried
            && (p.Visuals == null || !p.Visuals.TryGetSpawnedItem((byte)r, out _));
        // 1% steps: what the ring can show.
        int pct = ring < 0f ? 101 : Mathf.RoundToInt(ring * 100f);
        long key =
            ((long)(fuel ? 0x1_0000 : id) << 24)
            | ((long)(cooked & 0xFFF) << 12)
            | ((long)pct << 1)
            | (dim ? 1L : 0L);
        if (key != row.Key)
        {
            row.Key = key;
            Fill(row, p, slot, fuel, filled, dim);
            row.Ring.Show(ring, dim ? DimAlpha : 1f);
        }
        Highlight(row, panel, r);
    }

    /// <summary>Icon and name for a changed row: the pocket item's (as the wheel's hover, BackpackWheel.cs:221-232),
    /// the pack's own icon on the Fuel row, an empty frame for an empty pocket.</summary>
    private static void Fill(
        Row row,
        PackPanelState p,
        ItemSlot slot,
        bool fuel,
        bool filled,
        bool dim
    )
    {
        Texture icon = null;
        string label = "";
        if (filled)
        {
            icon = slot.prefab.UIData.GetIcon();
            label = slot.prefab.GetItemName(slot.data);
        }
        else if (fuel)
        {
            var pack =
                p.Ground != null ? p.Ground
                : p.Wearer != null ? p.Wearer.player.backpackSlot.prefab
                : null;
            icon = pack != null ? pack.UIData.GetIcon() : null;
        }
        row.Icon.texture = icon;
        row.Icon.enabled = icon != null;
        row.Icon.color = new Color(1f, 1f, 1f, dim ? DimAlpha : 1f);
        row.Name.text = label;
        row.Name.alpha = dim ? DimAlpha : 1f;
        row.Frame.enabled = !filled && !fuel;
    }

    /// <summary>The row under a hand's laser lights; a would-act row shows in the hint colour. A refusing row lights
    /// as a plain hover: only the dot turns red (decision 10).</summary>
    private static void Highlight(Row row, int panel, int r)
    {
        var pp = PackPanel.Instance;
        var color = Color.clear;
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            if (pp.HandPanel(left) != panel || pp.HandRow(left) != r)
                continue;
            color =
                pp.HandVerdict(left) == DenyReason.None
                    ? RowColor(pp, left, HoverColor, 0.3f)
                    : HoverColor;
        }
        if (row.Highlight.color != color)
            row.Highlight.color = color;
        bool on = color.a > 0f;
        if (row.Highlight.enabled != on)
            row.Highlight.enabled = on;
    }

    /// <summary>The cue colour of what this hand's row would do: hint to act, deny to refuse, else
    /// <paramref name="idle"/>.</summary>
    private static Color RowColor(PackPanel pp, bool left, Color idle, float alpha)
    {
        if (pp.HandRow(left) < 0 || pp.HandAct(left) == RowAct.None)
            return idle;
        var c =
            pp.HandVerdict(left) == DenyReason.None ? Affordance.HintColor : Affordance.DenyColor;
        c.a = alpha;
        return c;
    }

    // ------------------------------------------------------------------ lasers

    private void DrawLaser(int h, PackPanel pp, float unit)
    {
        bool left = h == 0;
        var rig = VRRig.Instance;
        var aim = rig.Aim(left);
        if (!pp.LaserShown(left) || aim == null || rig.Head == null)
        {
            ShowLaser(h, false, false);
            return;
        }
        var from = aim.position;
        var end = from + (aim.forward * pp.HandDistance(left));
        var eye = rig.Head.position;
        bool row = pp.HandRow(left) >= 0;
        var tint = RowColor(pp, left, IdleDot, 1f);
        if (dotMats[h].color != tint)
            dotMats[h].color = tint;
        // The beam takes the hint colour only: a refusing row turns the dot red, nothing else.
        var beam =
            row && pp.HandAct(left) != RowAct.None && pp.HandVerdict(left) == DenyReason.None
                ? new Color(tint.r, tint.g, tint.b, 0.7f)
                : IdleBeam;
        if (beamMats[h].color != beam)
            beamMats[h].color = beam;
        dots[h].position = end;
        dots[h].localScale =
            Vector3.one * (unit * LaserLook.CursorDiameter(Vector3.Distance(eye, end), row));
        bool beamOn = !LaserLook.CrossesFace(from.N(), end.N(), eye.N());
        if (beamOn)
        {
            beams[h].SetPosition(0, from);
            beams[h].SetPosition(1, end);
        }
        ShowLaser(h, beamOn, true);
    }

    private void ShowLaser(int h, bool beam, bool dot)
    {
        if (beams[h] != null && beams[h].enabled != beam)
            beams[h].enabled = beam;
        if (dots[h] != null && dots[h].gameObject.activeSelf != dot)
            dots[h].gameObject.SetActive(dot);
    }

    private void BuildLaser(int h)
    {
        var go = new GameObject(h == 0 ? "PeakXR_PackLaserL" : "PeakXR_PackLaserR");
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = 0.004f;
        line.endWidth = 0.0015f;
        line.numCapVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        beamMats[h] = UIMaterials.Create(IdleBeam, drawOnTop: false, renderQueue: 3100);
        line.sharedMaterial = beamMats[h];
        line.sortingOrder = DrawOrder.LaserBeam;
        line.enabled = false;
        beams[h] = line;
        dotMats[h] = UIMaterials.Create(IdleDot, drawOnTop: true, renderQueue: 3200);
        var dot = UIMaterials.MeshObject(
            "PeakXR_PackDot",
            UIMaterials.SphereMesh(),
            dotMats[h],
            transform
        );
        dot.GetComponent<MeshRenderer>().sortingOrder = DrawOrder.LaserCursor;
        dot.SetActive(false);
        dots[h] = dot.transform;
    }

    // ------------------------------------------------------------------ build

    private PanelView BuildPanel(string name)
    {
        var v = new PanelView
        {
            Root = new GameObject("PeakXR_PackPanel" + name, typeof(RectTransform)),
        };
        v.Root.transform.SetParent(transform, false);
        var canvas = v.Root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = DrawOrder.HandUi;
        v.Rect = (RectTransform)v.Root.transform;
        // The hand-UI plate (button labels, held gauges): dense enough for white text and the hint colour on snow.
        var plate = UIBuild.Child<Image>(v.Root.transform, "Plate");
        plate.sprite = UI.World.BackplateView.PlateSprite();
        plate.type = Image.Type.Sliced;
        var c = MenuBackplate.Color;
        plate.color = new Color(c.X, c.Y, c.Z, ButtonLabelStyle.PlateOpacity);
        UIBuild.Stretch(plate.rectTransform);
        for (int r = 0; r < v.Rows.Length; r++)
            v.Rows[r] = BuildRow(v.Root.transform, r);
        OnTop.Set(v.Root.transform, true);
        v.Root.SetActive(false);
        return v;
    }

    private static Row BuildRow(Transform parent, int r)
    {
        var go = new GameObject("Row" + r, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var row = new Row { Rect = (RectTransform)go.transform };
        row.Rect.anchorMin = row.Rect.anchorMax = new Vector2(0.5f, 0.5f);
        row.Highlight = UIBuild.Child<Image>(go.transform, "Highlight");
        UIBuild.Stretch(row.Highlight.rectTransform, 4f);
        row.Highlight.enabled = false;
        float left = -(PackPanelLayout.WidthRows * RowPixels * 0.5f) + InsetPixels;
        row.Frame = UIBuild.Child<Image>(go.transform, "Frame");
        Place(row.Frame.rectTransform, left + (IconPixels * 0.5f), IconPixels);
        row.Frame.color = EmptyFrameColor;
        row.Icon = UIBuild.Child<RawImage>(go.transform, "Icon");
        Place(row.Icon.rectTransform, left + (IconPixels * 0.5f), IconPixels);
        row.Name = UIBuild.Child<TextMeshProUGUI>(go.transform, "Name");
        var text = row.Name.rectTransform;
        text.anchorMin = new Vector2(0f, 0f);
        text.anchorMax = new Vector2(1f, 1f);
        text.offsetMin = new Vector2(IconPixels + (2f * InsetPixels), 0f);
        text.offsetMax = new Vector2(-(RingPixels + (2f * InsetPixels)), 0f);
        row.Name.fontSize = PackPanelLayout.EmFraction * RowPixels;
        row.Name.color = Color.white;
        row.Name.alignment = TextAlignmentOptions.MidlineLeft;
        row.Name.textWrappingMode = TextWrappingModes.NoWrap;
        row.Name.overflowMode = TextOverflowModes.Ellipsis;
        row.Ring = new UsesRingView("PackRowUses", go.transform, DrawOrder.HandUi + 1);
        row.Ring.Transform.localPosition = new Vector3(-left - (RingPixels * 0.5f), 0f, -1f);
        row.Ring.Transform.localScale = new Vector3(RingPixels, RingPixels, 1f);
        return row;
    }

    private static void Place(RectTransform rect, float x, float size)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, 0f);
        rect.sizeDelta = new Vector2(size, size);
    }

    /// <summary>The game's prompt font (as the deny label), once a HUD exists.</summary>
    private void EnsureFont()
    {
        if (font != null)
            return;
        var gui = GUIManager.instance;
        var source =
            gui != null && gui.interactName != null
                ? gui.interactName.GetComponentInChildren<TMP_Text>(true)
                : null;
        if (source == null || source.font == null)
            return;
        font = source.font;
        for (int i = 0; i < views.Length; i++)
        {
            foreach (var row in views[i].Rows)
                row.Name.font = font;
        }
    }
}
