using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.Inventory;

/// <summary>
/// Draws <see cref="PackPanel"/>'s wheels and each hand's laser on them, posed in LateUpdate after the hands moved (as
/// the hand-held books are). It poses your carried pack's stand-in first (<see cref="PackHold.PoseStandIn"/>), so the
/// pack and its wheel move in the same frame. Each wheel is one copy of the game's own <c>BackpackWheel</c> (#257, D4)
/// under a world-space canvas drawn over everything at the hand-UI order (<see cref="OnTop"/>), so every sprite, mask,
/// font, hover animation and sound is the game's. The copy's <c>BackpackWheel</c> and slice behaviours are off and it
/// has no raycaster: nothing runs the game's Update or Choose, nothing touches <c>usingBackpackWheel</c>, and it never
/// blocks the game's laser. This view writes into it what vanilla <c>InitWheel</c> and <c>Hover</c> would
/// (BackpackWheel.cs:29-72, :178-242). Every write is keyed and rewritten only on change, so nothing allocates per
/// frame; the keys reset on each activation, and so does <see cref="OnTop.Set"/>, because each deactivation lets the
/// masks free their stencil materials (as <c>WheelDriver.Open</c>).
/// </summary>
internal sealed class PackWheelView : MonoBehaviour
{
    /// <summary>The game wheel's Wear slice (<c>slices[0]</c>), shown for a ground pack.</summary>
    internal const int WearSlice = 0;

    /// <summary>The jetpack's Fuel slice (<c>jetpackSlice</c>). Pocket p is slice p + 1.</summary>
    internal const int FuelSlice = PackPanel.MaxPockets + 1;

    private const int SliceCount = FuelSlice + 1;

    /// <summary>Unset key: the next draw writes.</summary>
    private const long NoKey = long.MinValue;

    /// <summary>A dimmer's colour channels stay at or under this (the prefab's <c>BG</c> is black).</summary>
    private const float BackdropMaxChannel = 0.35f;

    private static readonly Color IdleBeam = new(1f, 1f, 1f, 0.55f);
    private static readonly Color IdleDot = Color.white;

    private static readonly float[] sliceUp = new float[SliceCount];

    private static PackWheelView instance;

    /// <summary>The slices' angles are measured on the game's wheel; <see cref="SliceUp"/> holds.</summary>
    internal static bool GeometryReady { get; private set; }

    /// <summary>Degrees CCW from the wheel's +Y to the up of <paramref name="slice"/>, as Core
    /// <see cref="PackWheelLayout.Pick"/> takes them.</summary>
    internal static float SliceUp(int slice) => sliceUp[slice];

    private sealed class WheelView
    {
        public GameObject Root;
        public BackpackWheel Wheel;

        /// <summary>The drawn ring's diameter in root units.</summary>
        public float Ring;

        public readonly BackpackWheelSlice[] Slices = new BackpackWheelSlice[SliceCount];
        public readonly Transform[] Glide = new Transform[SliceCount];
        public readonly Animator[] Animators = new Animator[SliceCount];
        public readonly long[] Content = new long[SliceCount];
        public readonly sbyte[] Active = new sbyte[SliceCount];
        public readonly sbyte[] Interactable = new sbyte[SliceCount];
        public readonly sbyte[] Hovered = new sbyte[SliceCount];
        public readonly int[] HandSlice = new int[2];
        public sbyte Gauge;
        public int TextHand;
        public int TextSlice;
        public long TextContent;
        public long TextFree;
        public long Held;
        public float Arrow;
    }

    private readonly WheelView[] views = new WheelView[2];
    private readonly LineRenderer[] beams = new LineRenderer[2];
    private readonly Transform[] dots = new Transform[2];
    private readonly Material[] beamMats = new Material[2];
    private readonly Material[] dotMats = new Material[2];
    private bool built;
    private bool failed;

    /// <summary>The wheel's root, for self-tests (legibility, draw order); null before the wheels exist.</summary>
    public static GameObject Root(int panel) =>
        instance != null && instance.views[panel] != null ? instance.views[panel].Root : null;

    /// <summary>The copy's <c>BackpackWheel</c> (disabled), for self-tests; null before the wheels exist.</summary>
    internal static BackpackWheel Wheel(int panel) =>
        instance != null && instance.views[panel] != null ? instance.views[panel].Wheel : null;

    /// <summary>A hand's laser hovers <paramref name="slice"/> of <paramref name="panel"/> (self-test).</summary>
    internal static bool Hovered(int panel, int slice) =>
        instance != null
        && instance.views[panel] != null
        && instance.views[panel].Hovered[slice] == 1;

    /// <summary>Creates the view under the rig origin once it exists; cheap to call every frame.</summary>
    public static void Ensure()
    {
        if (instance != null)
            return;
        var rig = VRRig.Instance;
        if (rig == null || rig.Origin == null)
            return;
        var go = new GameObject("PeakXR.PackWheels");
        go.transform.SetParent(rig.Origin, false);
        instance = go.AddComponent<PackWheelView>();
    }

    private void Awake()
    {
        for (int h = 0; h < 2; h++)
            BuildLaser(h);
    }

    private void OnDestroy()
    {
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
        // The stand-in first: the carried wheel hangs from the same hand this frame. It stays in hand under a menu.
        PackHold.Instance.PoseStandIn(live ? c : null);
        if (!live || (gui != null && gui.windowBlockingInput))
        {
            PackPanel.Instance.ClearHands();
            Hide();
            return;
        }
        EnsureWheels(gui);
        var pp = PackPanel.Instance;
        pp.Pose(c);
        // Sizes are in world metres; the rig origin may carry a scale.
        float unit = 1f / Mathf.Max(transform.lossyScale.x, 1e-4f);
        // Vanilla's currentItem (BackpackWheel.cs:58-66, :180-215), but never the Held carry pack itself.
        var free = c.data.currentItem;
        if (free != null && PackHold.Instance.IsHeldCarry(free))
            free = null;
        if (built)
        {
            for (int i = 0; i < views.Length; i++)
                Draw(views[i], pp.Panel(i), i, unit, free, pp);
        }
        for (int h = 0; h < 2; h++)
            DrawLaser(h, pp, unit);
    }

    private void Hide()
    {
        if (built)
        {
            for (int i = 0; i < views.Length; i++)
            {
                if (views[i].Root.activeSelf)
                    views[i].Root.SetActive(false);
            }
        }
        for (int h = 0; h < 2; h++)
            ShowLaser(h, false, false);
    }

    // ------------------------------------------------------------------ wheels

    private static void Draw(
        WheelView v,
        PackPanelState p,
        int panel,
        float unit,
        Item free,
        PackPanel pp
    )
    {
        if (!p.Open || p.Rows <= 0 || p.Diameter <= 0f)
        {
            if (v.Root.activeSelf)
                v.Root.SetActive(false);
            return;
        }
        if (!v.Root.activeSelf)
        {
            v.Root.SetActive(true);
            OnTop.Set(v.Root.transform, true);
            ResetKeys(v);
        }
        v.Root.transform.SetPositionAndRotation(p.Position, p.Rotation);
        v.Root.transform.localScale = Vector3.one * (p.Diameter / v.Ring * unit);
        var w = v.Wheel;
        var data = p.Data;

        // Active objects as InitWheel (BackpackWheel.cs:36-49).
        for (int k = 0; k < SliceCount; k++)
        {
            bool on =
                k == WearSlice ? p.Wear
                : k == FuelSlice ? p.Fuel
                : k - 1 < p.Pockets;
            SetActive(v.Slices[k].gameObject, on, ref v.Active[k]);
            // Selectable.OnDisable dropped its hover: the next laser on it must enter again.
            if (!on)
                v.Hovered[k] = 0;
        }
        SetActive(w.fuelGauge, p.Fuel, ref v.Gauge);

        bool canStash = free != null && free.UIData.canBackpack;
        for (int k = 0; k < SliceCount; k++)
        {
            if (v.Active[k] != 1)
                continue;
            var slice = v.Slices[k];
            bool interact = true;
            if (k == WearSlice)
            {
                long key = p.Ground != null ? p.Ground.GetInstanceID() : 0;
                if (key != v.Content[k])
                {
                    v.Content[k] = key;
                    var icon = p.Ground != null ? p.Ground.UIData.GetIcon() : null;
                    slice.image.enabled = icon != null;
                    slice.image.texture = icon;
                    slice.image.color = Color.white;
                }
            }
            else if (k != FuelSlice)
            {
                var slot = PocketSlot(data, k - 1);
                long key = ContentKey(slot, out int cooked);
                if (key != v.Content[k])
                {
                    v.Content[k] = key;
                    // BackpackWheelSlice.SetItemIcon and UpdateCookedAmount (BackpackWheelSlice.cs:156-185).
                    slice.image.enabled = slot != null;
                    if (slot != null)
                    {
                        slice.image.texture = slot.prefab.UIData.GetIcon();
                        slice.image.color =
                            cooked >= 0 ? ItemCooking.GetCookColor(cooked) : Color.white;
                    }
                }
                // canInteract (BackpackWheelSlice.cs:63-88): a filled pocket, or a held item that fits a pack.
                interact = slot != null || canStash;
            }
            sbyte want = interact ? (sbyte)1 : (sbyte)0;
            if (v.Interactable[k] != want)
            {
                v.Interactable[k] = want;
                slice.button.interactable = interact;
            }
        }

        // The game's hover look: the slice's own Button pointer enter/exit drives its Animator.
        int textSlice = TextSlice(v, p, panel, pp);
        for (int k = 0; k < SliceCount; k++)
        {
            bool hovered = v.Active[k] == 1 && (v.HandSlice[0] == k || v.HandSlice[1] == k);
            sbyte want = hovered ? (sbyte)1 : (sbyte)0;
            if (v.Hovered[k] == want)
                continue;
            // Selectable.TriggerAnimation drops a trigger until the Animator is bound (just activated): retry then.
            var animator = v.Animators[k];
            if (animator != null && !(animator.isActiveAndEnabled && animator.hasBoundPlayables))
                continue;
            v.Hovered[k] = want;
            if (hovered)
                v.Slices[k].button.OnPointerEnter(null);
            else
                v.Slices[k].button.OnPointerExit(null);
        }

        DrawText(v, p, data, textSlice, free, canStash);
        DrawHeld(v, data, textSlice, free, canStash);

        if (p.Fuel)
        {
            // BackpackWheel.cs:50-53; FuelValue is Fuel / 100, vanilla's UseRemainingPercentage (JetpackItem.cs:17-18).
            float z = 50f - (p.FuelValue * 100f);
            if (float.IsNaN(v.Arrow) || Mathf.Abs(Mathf.DeltaAngle(z, v.Arrow)) > 0.1f)
            {
                v.Arrow = z;
                w.fuelGaugeArrow.localRotation = Quaternion.Euler(0f, 0f, z);
            }
        }
    }

    /// <summary>The slice under each hand's laser on this wheel, and the slice whose text shows: the one the hand that
    /// entered an interactable slice last points at, else the other hand's, else -1. As vanilla, a slice that cannot
    /// be used never takes the text (BackpackWheelSlice.Hover, BackpackWheelSlice.cs:188-200), so the resting hand's
    /// laser on an empty pocket leaves the other hand's text alone (#257).</summary>
    private static int TextSlice(WheelView v, PackPanelState p, int panel, PackPanel pp)
    {
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 0;
            int row = pp.HandPanel(left) == panel ? pp.HandRow(left) : -1;
            int s = row >= 0 && row < p.Rows ? p.Slice(row) : -1;
            if (s != v.HandSlice[h] && Usable(v, s))
                v.TextHand = h;
            v.HandSlice[h] = s;
        }
        if (v.TextHand < 0 || !Usable(v, v.HandSlice[v.TextHand]))
            v.TextHand =
                Usable(v, v.HandSlice[0]) ? 0
                : Usable(v, v.HandSlice[1]) ? 1
                : -1;
        return v.TextHand >= 0 ? v.HandSlice[v.TextHand] : -1;
    }

    /// <summary><paramref name="slice"/> is drawn and interactable (vanilla's <c>canInteract</c>).</summary>
    private static bool Usable(WheelView v, int slice) =>
        slice >= 0 && v.Active[slice] == 1 && v.Interactable[slice] == 1;

    /// <summary>Vanilla's centre text for <paramref name="slice"/> (BackpackWheel.Hover, BackpackWheel.cs:178-242,
    /// reached only through an interactable slice, BackpackWheelSlice.cs:188-200), rebuilt when the slice, its content
    /// or the free item changes.</summary>
    private static void DrawText(
        WheelView v,
        PackPanelState p,
        BackpackData data,
        int slice,
        Item free,
        bool canStash
    )
    {
        long content = slice >= 0 ? v.Content[slice] : NoKey;
        long freeKey = FreeKey(free);
        if (slice == v.TextSlice && content == v.TextContent && freeKey == v.TextFree)
            return;
        v.TextSlice = slice;
        v.TextContent = content;
        v.TextFree = freeKey;
        string text = "";
        if (slice == WearSlice)
        {
            if (p.Ground != null)
                text = LocalizedText
                    .GetText("WEAR")
                    .Replace(
                        "#",
                        LocalizedText.GetText(
                            "NAME_" + p.Ground.backpackType.ToString().ToUpperInvariant()
                        )
                    );
        }
        else if (slice == FuelSlice)
            text =
                free != null
                    ? LocalizedText.GetText("CONVERTITEM").Replace("#", free.GetItemName())
                    : LocalizedText.GetText("ADDFUEL_NOITEM");
        else if (slice > 0)
        {
            var slot = PocketSlot(data, slice - 1);
            if (slot != null)
                text = LocalizedText
                    .GetText("TAKEITEM")
                    .Replace("#", slot.prefab.GetItemName(slot.data));
            else if (canStash)
                text = LocalizedText.GetText("STASHITEM").Replace("#", free.GetItemName());
        }
        v.Wheel.chosenItemText.text = text;
    }

    /// <summary>The held item's icon (InitWheel, BackpackWheel.cs:58-66) for the free item, gliding as vanilla's
    /// (:107-118): toward the Fuel slice or an empty pocket that would take it, else back to the centre.</summary>
    private static void DrawHeld(
        WheelView v,
        BackpackData data,
        int slice,
        Item free,
        bool canStash
    )
    {
        var held = v.Wheel.currentlyHeldItem;
        int cooked = -1;
        if (
            free != null
            && free.data != null
            && free.data.TryGetDataEntry(DataEntryKey.CookedAmount, out IntItemData cook)
        )
            cooked = cook.Value;
        long key = free != null ? (FreeKey(free) << 16) ^ (cooked & 0xFFFF) : 0;
        if (key != v.Held)
        {
            v.Held = key;
            held.enabled = free != null;
            if (free != null)
            {
                held.texture = free.UIData.GetIcon();
                held.color = cooked >= 0 ? ItemCooking.GetCookColor(cooked) : Color.white;
            }
        }
        Transform target = null;
        if (slice == FuelSlice && free != null)
            target = v.Glide[FuelSlice];
        else if (slice > 0 && slice < FuelSlice && canStash && PocketSlot(data, slice - 1) == null)
            target = v.Glide[slice];
        float t = Time.deltaTime * 20f;
        var tr = held.transform;
        if (target != null)
            tr.position = Vector3.Lerp(tr.position, target.position, t);
        else
            tr.localPosition = Vector3.Lerp(tr.localPosition, Vector3.zero, t);
    }

    /// <summary>Pocket <paramref name="pocket"/>'s slot, or null when it is empty or missing.</summary>
    private static ItemSlot PocketSlot(BackpackData data, int pocket)
    {
        if (data == null || pocket < 0 || pocket >= data.itemSlots.Length)
            return null;
        var slot = data.itemSlots[pocket];
        return slot != null && !slot.IsEmpty() && slot.prefab != null ? slot : null;
    }

    /// <summary>A pocket's content key (item id and cook level), and its cook level (-1 none).</summary>
    private static long ContentKey(ItemSlot slot, out int cooked)
    {
        cooked = -1;
        if (slot == null)
            return -1;
        if (
            slot.data != null
            && slot.data.TryGetDataEntry(DataEntryKey.CookedAmount, out IntItemData cook)
        )
            cooked = cook.Value;
        return ((long)slot.prefab.itemID << 32) | (uint)cooked;
    }

    private static long FreeKey(Item free) => free != null ? free.GetInstanceID() : 0;

    private static void SetActive(GameObject go, bool on, ref sbyte cache)
    {
        sbyte want = on ? (sbyte)1 : (sbyte)0;
        if (cache == want)
            return;
        cache = want;
        if (go.activeSelf != on)
            go.SetActive(on);
    }

    /// <summary>Every write key to its sentinel, so the next draw writes everything; the held icon back to the
    /// centre. On build and on each activation.</summary>
    private static void ResetKeys(WheelView v)
    {
        for (int k = 0; k < SliceCount; k++)
        {
            v.Content[k] = NoKey;
            v.Active[k] = -1;
            v.Interactable[k] = -1;
            v.Hovered[k] = -1;
        }
        v.HandSlice[0] = v.HandSlice[1] = -1;
        v.Gauge = -1;
        v.TextHand = -1;
        v.TextSlice = -2;
        v.TextContent = NoKey;
        v.TextFree = NoKey;
        v.Held = NoKey;
        v.Arrow = float.NaN;
        if (v.Wheel.currentlyHeldItem != null)
            v.Wheel.currentlyHeldItem.transform.localPosition = Vector3.zero;
    }

    // ------------------------------------------------------------------ build

    /// <summary>Copies the HUD's backpack wheel once per VR wheel, once the HUD exists.</summary>
    private void EnsureWheels(GUIManager gui)
    {
        if (built || failed || gui == null || gui.backpackWheel == null)
            return;
        // Rule 2: a changed prefab leaves the wheels off (GeometryReady false, nothing picked), checked once.
        if (!SourceUsable(gui.backpackWheel))
        {
            failed = true;
            Plugin.Log.LogWarning(
                "[inventory.vr] the game's backpack wheel lacks a slice or part PeakXR draws; VR pack wheels off"
            );
            return;
        }
        for (int i = 0; i < views.Length; i++)
            views[i] = BuildWheel(
                gui.backpackWheel,
                i == PackPanel.CarriedPanel ? "Carried" : "Pointed"
            );
        built = true;
        GeometryReady = true;
    }

    /// <summary>Every reference <see cref="BuildWheel"/> and <see cref="Draw"/> read is set on the HUD wheel.</summary>
    private static bool SourceUsable(BackpackWheel w)
    {
        if (
            w.slices == null
            || w.slices.Length <= PackPanel.MaxPockets
            || w.jetpackSlice == null
            || w.chosenItemText == null
            || w.currentlyHeldItem == null
            || w.fuelGauge == null
            || w.fuelGaugeArrow == null
        )
            return false;
        for (int k = 0; k < SliceCount; k++)
        {
            var s = k == FuelSlice ? w.jetpackSlice : w.slices[k];
            if (s == null || s.button == null || s.image == null)
                return false;
        }
        return true;
    }

    private WheelView BuildWheel(BackpackWheel source, string name)
    {
        var root = new GameObject("PeakXR_PackWheel" + name, typeof(RectTransform));
        root.transform.SetParent(transform, false);
        var rootRect = (RectTransform)root.transform;
        rootRect.pivot = new Vector2(0.5f, 0.5f);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = DrawOrder.HandUi;

        var copy = Instantiate(source.gameObject, root.transform, false);
        var w = copy.GetComponent<BackpackWheel>();
        w.enabled = false;
        foreach (var s in copy.GetComponentsInChildren<BackpackWheelSlice>(true))
        {
            s.enabled = false;
            if (s.button != null)
                s.button.navigation = new Navigation { mode = Navigation.Mode.None };
        }
        // A guard: the prefab has none, but one would let the HUD EventSystem drive the copy.
        foreach (var r in copy.GetComponentsInChildren<GraphicRaycaster>(true))
            r.enabled = false;
        var copyRect = (RectTransform)copy.transform;
        copyRect.anchorMin = Vector2.zero;
        copyRect.anchorMax = Vector2.one;
        copyRect.offsetMin = copyRect.offsetMax = Vector2.zero;
        copyRect.anchoredPosition3D = Vector3.zero;
        copyRect.localScale = Vector3.one;
        copyRect.localRotation = Quaternion.identity;
        HideBackdrop(copy.transform);
        // The copy may come from a HUD wheel opened with the panel off.
        w.chosenItemText.text = "";

        var v = new WheelView { Root = root, Wheel = w };
        for (int k = 0; k < SliceCount; k++)
        {
            var s =
                k == FuelSlice ? w.jetpackSlice
                : k < w.slices.Length ? w.slices[k]
                : null;
            v.Slices[k] = s;
            v.Animators[k] = s.button != null ? s.button.animator : null;
            // Vanilla's glide target (BackpackWheel.cs:109, :113).
            var t = s.transform;
            if (t.childCount > 0 && t.GetChild(0).childCount > 0)
                v.Glide[k] = t.GetChild(0).GetChild(0);
            else
            {
                v.Glide[k] = s.image.transform;
                Plugin.Log.LogWarning(
                    $"[inventory.vr] backpack wheel slice '{s.name}' has no glide target; using its icon"
                );
            }
        }
        copy.SetActive(true);

        // The drawn ring from the slice rects alone (as WheelDriver.Open): each is centred on the wheel and draws its
        // wedge out to WheelSegment.OuterFraction of its width.
        float rootScale = Mathf.Max(1e-9f, Mathf.Abs(rootRect.lossyScale.x));
        float width = 0f;
        for (int k = 0; k < SliceCount; k++)
        {
            var rt = (RectTransform)v.Slices[k].transform;
            width = Mathf.Max(width, rt.rect.width * Mathf.Abs(rt.lossyScale.x) / rootScale);
        }
        v.Ring = width > 0f ? 2f * WheelSegment.OuterFraction * width : 500f;
        rootRect.sizeDelta = new Vector2(v.Ring, v.Ring);
        // The ring's centre on the root's: the laser pick and the slice centres are taken about it.
        var sum = Vector3.zero;
        for (int k = 0; k < SliceCount; k++)
            sum += rootRect.InverseTransformPoint(v.Slices[k].transform.position);
        copyRect.anchoredPosition -= (Vector2)(sum / SliceCount);

        // The centre text's font floor: the game's 18 pt autosize minimum would read near 0.8 degrees.
        var text = w.chosenItemText;
        float rel = Mathf.Abs(text.transform.lossyScale.y / rootRect.lossyScale.y);
        text.fontSizeMin = Mathf.Max(text.fontSizeMin, PackWheelLayout.TextFloor(v.Ring / rel));
        text.fontSizeMax = Mathf.Max(text.fontSizeMax, text.fontSizeMin);

        OnTop.Set(root.transform, true);
        if (!GeometryReady)
        {
            for (int k = 0; k < SliceCount; k++)
            {
                var up = rootRect.InverseTransformDirection(v.Slices[k].transform.up);
                sliceUp[k] = Mathf.Atan2(-up.x, up.y) * Mathf.Rad2Deg;
            }
        }
        ResetKeys(v);
        // Drawn from its first open: Draw's activation edge sets OnTop and the keys again.
        root.SetActive(false);
        return v;
    }

    /// <summary>The prefab's full-screen dimmer (<c>BG</c>, a black 69 % Image with no sprite, stretched over the
    /// wheel, which <c>BackpackWheel</c> keeps no reference to) would float as a dark slab: found by shape among the
    /// copy's direct children and turned off.</summary>
    private static void HideBackdrop(Transform copy)
    {
        for (int i = 0; i < copy.childCount; i++)
        {
            var child = copy.GetChild(i);
            if (IsBackdrop(child))
                child.gameObject.SetActive(false);
        }
    }

    /// <summary>A direct child of the wheel shaped as its dimmer: a sprite-less, fully stretched, dark Image.</summary>
    internal static bool IsBackdrop(Transform child)
    {
        if (
            !child.TryGetComponent<Image>(out var image)
            || image.sprite != null
            || image.rectTransform.anchorMin != Vector2.zero
            || image.rectTransform.anchorMax != Vector2.one
        )
            return false;
        var c = image.color;
        return Mathf.Max(c.r, Mathf.Max(c.g, c.b)) <= BackdropMaxChannel;
    }

    // ------------------------------------------------------------------ lasers

    /// <summary>The cue colour of what this hand's slice would do: hint to act, deny to refuse, else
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
        // The beam takes the hint colour only: a refusing slice turns the dot red, nothing else.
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
}
