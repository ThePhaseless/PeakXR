using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.Locomotion;
using PeakXR.UI.Common;
using PeakXR.UI.Status;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Zorro.UI;

namespace PeakXR.UI.Settings;

/// <summary>
/// Preview registry for the VR settings tab: which row is on screen for which entry, and what each entry
/// previews (<see cref="SettingPreviewTable"/>, by section and key). Feature code is never touched; values are
/// read back from <see cref="Plugin.Settings"/>. VR only: in flat play the rows behave as before.
/// </summary>
internal static class SettingPreviews
{
    private static readonly Dictionary<ConfigEntryBase, PreviewKind> kinds = new();
    private static readonly Dictionary<ConfigEntryBase, SettingsUICell> cells = new();

    /// <summary>A row was spawned for <paramref name="entry"/>: remember it and listen for the laser.</summary>
    public static void Track(ConfigEntryBase entry, SettingsUICell cell)
    {
        cells[entry] = cell;
        cell.gameObject.AddComponent<RowHover>().Entry = entry;
    }

    /// <summary>The live row of an entry, or null once the tab was switched or closed.</summary>
    public static SettingsUICell CellOf(ConfigEntryBase entry) =>
        entry != null && cells.TryGetValue(entry, out var cell) && cell != null ? cell : null;

    public static PreviewKind KindOf(ConfigEntryBase entry)
    {
        if (!kinds.TryGetValue(entry, out var kind))
            kinds[entry] = kind = SettingPreviewTable.KindFor(
                entry.Definition.Section,
                entry.Definition.Key
            );
        return kind;
    }

    /// <summary>A row wrote a new value (<see cref="ConfigWriter.Set"/>).</summary>
    public static void Changed(ConfigEntryBase entry)
    {
        if (VRSession.Active && PreviewStage.Instance != null)
            PreviewStage.Instance.Begin(entry, change: true);
    }

    /// <summary>Looks an entry up once and keeps it, so per-frame reads do not allocate.</summary>
    public static T Value<T>(ref ConfigEntry<T> slot, string section, string key, T fallback)
    {
        if (slot == null && !Plugin.Settings.TryGetEntry(section, key, out slot))
            return fallback;
        return slot.Value;
    }
}

/// <summary>Laser hover on a generated row; the stage starts the preview once the laser rests there.</summary>
internal sealed class RowHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public ConfigEntryBase Entry;

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (VRSession.Active && PreviewStage.Instance != null)
            PreviewStage.Instance.HoverEnter(Entry);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (PreviewStage.Instance != null)
            PreviewStage.Instance.HoverExit(Entry);
    }
}

/// <summary>
/// Shows what a settings row does for a moment after it is changed (or rested on with the laser): an info card
/// beside the row with its description, value and when it applies, plus a sample of the effect where it lives:
/// the vignette, the edge glow, a turn dial, a walk-direction arrow, the HUD or wrist outline, belt slot spheres,
/// a sample name tag, a controller pulse, a partial fade, or the menu re-placed at its new distance. Previews
/// never move the player, press game input or send anything over the network; everything is built on first use
/// and hidden afterwards.
/// </summary>
internal sealed class PreviewStage : MonoBehaviour
{
    /// <summary>Least card height; a longer description grows it (<see cref="cardHeight"/>).</summary>
    private const float CardHeight = 320f;

    /// <summary>Between the column (or the rail) and the card.</summary>
    private const float CardGap = 0.04f;

    /// <summary>Set per show by <see cref="FitWidth"/>: b52's fixed 760 units ran to about 51 deg beside the rail
    /// and column, past the left eye's view (#316).</summary>
    private float cardWidth;
    private float cardHeight = CardHeight;
    private PanelPlate cardPlate;

    /// <summary>Between the settings page's header and the card's plate, in the rows' area's units.</summary>
    private const float HeaderGap = 8f;

    /// <summary>The side, picked with the width once per show (<see cref="FitWidth"/>) and kept to its end: picked
    /// every frame, a 6 deg head turn moved it past the rail and over the header (#316 b53).</summary>
    private bool cardRight = true;

    /// <summary>The rows' area the header was measured in, and the highest the card may reach there
    /// (<see cref="VRTabColumn.CardCeiling"/>); both set once per show.</summary>
    private RectTransform cardSpace;
    private Transform cardWindow;
    private float cardCeiling = float.PositiveInfinity;
    private readonly List<Graphic> pageGraphics = new();
    private readonly List<(float Left, float Right, float Bottom, float Top)> header = new();

    /// <summary>The info card while one shows (self-test framing).</summary>
    internal Transform Card => card != null && card.activeSelf ? card.transform : null;

    /// <summary>Seconds the last change keeps its card up (self-test).</summary>
    internal float ChangeShowSeconds { get; private set; }

    /// <summary>A change's card is on show, not a hover's (self-test).</summary>
    internal bool ShowsChange => clock.Active && !clock.FromHover;
    private const float LineWidth = 0.004f;
    private const float SnapStepSeconds = 0.6f;
    private const float PreviewFade = 0.6f;
    private const float ReplaceDelay = 0.35f;
    private const float PulseInterval = 0.2f;
    private const float VignetteRamp = 0.15f;

    /// <summary>Walking speed (m/s) the vignette preview shows: vr.17 walked 2.7 m/s.</summary>
    private const float PreviewWalkSpeed = 2.7f;
    private const float HoverVignetteCap = 0.4f;
    private static readonly float CrouchEnter = new PhysicalCrouch().EnterFraction;

    // The settings menu's own accent (#EFBB39: a selected dropdown, the slider handle), so a preview reads as the menu's.
    private static readonly Color Accent = new(0.937f, 0.733f, 0.224f, 1f);
    private static readonly Color StatusSample = new(0.35f, 0.85f, 0.2f, 1f);
    private static readonly Color DyingSample = new(0.85f, 0.1f, 0.1f, 1f);

    public static PreviewStage Instance { get; private set; }

    private readonly PreviewClock clock = new();
    private readonly Vector3[] corners = new Vector3[4];
    private readonly Vector3[] railCorners = new Vector3[4];
    private RectTransform cardRow;
    private RectTransform cardRail;
    private readonly object fadeOwner = new FadeOwner("ui.settings preview");
    private readonly VignetteMesh vignette = new();
    private readonly Transform[] slots = new Transform[BodyInventory.MaxSlots];

    private ConfigEntryBase entry;
    private ConfigEntryBase hoverEntry;
    private PreviewKind kind;
    private bool visual;
    private bool shown;

    private float fadeUntil = -1f;
    private float lastPulse = -1f;
    private float lastFade = -10f;
    private ConfigEntryBase replaceEntry;
    private Canvas replaceCanvas;
    private float replaceAt = -1f;

    private GameObject card;
    private CanvasGroup cardGroup;
    private RectTransform cardText;
    private TextMeshProUGUI text;
    private GameObject sampleTag;
    private TextMeshProUGUI tagText;
    private PlayerName gameTag;
    private Material lineMaterial;
    private Material slotMaterial;
    private LineRenderer ring,
        startNeedle,
        needle,
        outline,
        arrow;
    private PeripheralRim rim;
    private VRRig rimRig;

    private static ConfigEntry<bool> vignetteOn;
    private static ConfigEntry<float> vignetteStrength,
        vignetteStart,
        vignetteFull,
        snapAngle,
        smoothSpeed,
        statusIntensity,
        nameTagScale,
        wristWidth;
    private static ConfigEntry<bool> physicalCrouch;
    private static ConfigEntry<string> turnMode,
        moveRelativeTo;
    private static ConfigEntry<StatusOverlayMode> statusMode;
    private static ConfigEntry<WristSide> wristHand;
    private static ConfigEntry<bool> dyingTint;

    private void Awake() => Instance = this;

    private void OnDisable() => HideAll();

    private void OnDestroy()
    {
        vignette.Destroy();
        rim?.Destroy();
        if (lineMaterial != null)
            Destroy(lineMaterial);
        if (slotMaterial != null)
            Destroy(slotMaterial);
        if (Instance == this)
            Instance = null;
    }

    public void HoverEnter(ConfigEntryBase target)
    {
        hoverEntry = target;
        clock.HoverEnter();
    }

    public void HoverExit(ConfigEntryBase target)
    {
        if (hoverEntry != target)
            return;
        hoverEntry = null;
        clock.HoverExit();
    }

    public void Begin(ConfigEntryBase target, bool change)
    {
        var cell = SettingPreviews.CellOf(target);
        if (cell == null)
        {
            if (!change)
                clock.Stop();
            return;
        }
        if (change)
            StartChange(target);
        // The width is fitted once per show: refitted on every slider tick, the text re-wrapped as the head moved.
        bool fresh = !shown || entry != target;
        if (entry != target || kind != SettingPreviews.KindOf(target))
            HideVisuals();
        entry = target;
        kind = SettingPreviews.KindOf(target);
        visual = change || SettingPreviewTable.VisualOnHover(kind);
        FillCard(cell, fresh);
        if (change)
            OnChange(cell);
    }

    /// <summary>A change that waits for a restart stays up until its card can be read through: at 1.8 s, one
    /// click flashed the note by unread (b52, #316).</summary>
    private void StartChange(ConfigEntryBase target)
    {
        var def = target.Definition;
        var note = SettingPreviewTable.ApplyNote(def.Section, def.Key);
        if (note == null)
        {
            clock.Change();
            ChangeShowSeconds = PreviewClock.ChangeSeconds;
            return;
        }
        ChangeShowSeconds = PreviewClock.ReadSeconds(
            $"{def.Key} {target.BoxedValue} {target.Description?.Description} {note}"
        );
        clock.Play(ChangeShowSeconds);
    }

    private void Update()
    {
        if (clock.Tick(Time.unscaledDeltaTime) && hoverEntry != null)
            Begin(hoverEntry, change: false);
        var now = Time.unscaledTime;
        // Never mid-drag: wait for both triggers to be up, and skip it if the menu closed meanwhile.
        if (replaceAt >= 0f && now >= replaceAt && !TriggerHeld())
        {
            replaceAt = -1f;
            var row = SettingPreviews.CellOf(replaceEntry);
            if (
                VRSession.Active
                && replaceCanvas != null
                && replaceCanvas.isActiveAndEnabled
                && row != null
                && row.gameObject.activeInHierarchy
            )
                WorldCanvases.Reopen(replaceCanvas);
        }
        if (fadeUntil >= 0f && now >= fadeUntil)
            EndFade();

        var rig = VRRig.Instance;
        var cell = SettingPreviews.CellOf(entry);
        if (
            !clock.Active
            || !VRSession.Active
            || rig == null
            || rig.Head == null
            || cell == null
            || !cell.gameObject.activeInHierarchy
        )
        {
            if (shown)
                HideAll();
            // A card its row cannot show ends, so a long restart note held off the page does not hold hovers back.
            if (clock.Active)
                clock.End();
            return;
        }
        shown = true;
        var alpha = clock.Alpha;
        PlaceCard((RectTransform)cell.transform, alpha);
        if (visual)
            DrawVisual(rig, alpha);
    }

    // ---- change side effects (once per change, never per frame) ----

    private void OnChange(SettingsUICell cell)
    {
        var now = Time.unscaledTime;
        switch (kind)
        {
            case PreviewKind.Haptic:
                if (now - lastPulse < PulseInterval)
                    break;
                lastPulse = now;
                // One TICK on the off hand at the strength now set, straight through Haptics.Play so UI.TickHaptics
                // off cannot mute the preview of another haptic setting. A switch turned off gives none.
                if (entry.BoxedValue is not false)
                    Interact.Haptics.Play(VRInput.OffHandLeft, HapticVocabulary.Tick);
                break;
            case PreviewKind.Wrist:
                if (now - lastPulse < PulseInterval)
                    break;
                lastPulse = now;
                var left = UIWorldSettings.IsLeft(
                    SettingPreviews.Value(ref wristHand, "UI.HUD", "WristHand", WristSide.OffHand)
                );
                Interact.Haptics.Play(left, HapticVocabulary.Tick);
                break;
            case PreviewKind.Fade:
                // A partial dip, not a black flash, at most once per preview so a slider drag does not pump it.
                if (now - lastFade < PreviewClock.ChangeSeconds)
                    break;
                lastFade = now;
                VRFade.Set(fadeOwner, PreviewFade);
                fadeUntil = now + (entry.BoxedValue is float seconds ? seconds : 0.3f) + 0.25f;
                break;
            case PreviewKind.MenuPlacement:
                // Re-placed once the slider rests, so the panel does not jump under the laser while dragging.
                var canvas = cell.GetComponentInParent<Canvas>();
                replaceCanvas = canvas != null ? canvas.rootCanvas : null;
                replaceEntry = entry;
                replaceAt = now + ReplaceDelay;
                break;
        }
    }

    private static bool TriggerHeld() =>
        VRInput.Left.Trigger > 0.2f || VRInput.Right.Trigger > 0.2f;

    private void EndFade()
    {
        fadeUntil = -1f;
        VRFade.Clear(fadeOwner);
    }

    // ---- info card ----

    private void FillCard(SettingsUICell cell, bool fit)
    {
        if (card == null)
            BuildCard();
        var label = cell.m_text;
        if (label != null && text.font != label.font)
        {
            text.font = label.font;
            tagText.font = label.font;
        }
        // The row label's size as drawn: the card is drawn at the row's scale (PlaceCard), but the label sits under
        // the row with its own scale, so its font size alone is in other units (runs 6 and 7: small print).
        if (label != null)
            text.fontSize = LabelSizeInRowUnits(label, cell.transform);
        TextHalo.Apply(text);
        var def = entry.Definition;
        var value = NoParse(TomlTypeConverter.ConvertToString(entry.BoxedValue, entry.SettingType));
        var note = SettingPreviewTable.ApplyNote(def.Section, def.Key);
        // The game's settings text: white throughout, the name upper case as its row labels, an apply note in its
        // warning red (#FF7575, "main menu only"). Its gold accent marks focus graphics only, never text.
        text.text =
            $"<uppercase>{SettingsRows.Prettify(def.Key)}</uppercase>   {value}\n"
            + $"<size=80%>{NoParse(entry.Description?.Description)}</size>"
            + (note != null ? $"\n<size=80%><color=#FF7575>{note}</color></size>" : "");
        // The turn dial takes the lower part of the card; the card grows to fit the text above it.
        float dial = kind == PreviewKind.Turn ? CardHeight * 0.5f : 20f;
        if (fit || cardWidth <= 0f)
        {
            var row = (RectTransform)cell.transform;
            MeasureHeader(cell);
            cardCeiling = float.PositiveInfinity;
            // The width fits the card's top and bottom (FitWidth), which hang on its height and ceiling, which hang on
            // its width: a few passes settle all three.
            for (int pass = 0; pass < 3; pass++)
            {
                cardWidth = FitWidth(row);
                FitCeiling(row);
                cardHeight = CardHeightFor(dial);
            }
        }
        cardHeight = CardHeightFor(dial);
        ((RectTransform)card.transform).sizeDelta = new Vector2(cardWidth, cardHeight);
        cardText.offsetMin = new Vector2(24f, dial);
    }

    private float CardHeightFor(float dial) =>
        Mathf.Max(
            CardHeight,
            text.GetPreferredValues(text.text, cardWidth - 48f, 0f).y + dial + 20f
        );

    /// <summary>The label's font size in <paramref name="row"/>'s units: what makes the card text, drawn at the row's
    /// scale, read at the label's angular size.</summary>
    internal static float LabelSizeInRowUnits(TMP_Text label, Transform row) =>
        label.fontSize
        * Mathf.Abs(label.transform.lossyScale.y)
        / Mathf.Max(Mathf.Abs(row.lossyScale.y), 1e-6f);

    /// <summary>The info card's text (self-test).</summary>
    internal TMP_Text CardLabel => text;

    /// <summary>Config text is shown as typed: a '&lt;' in a value or description is not a TMP tag.</summary>
    private static string NoParse(string s) =>
        string.IsNullOrEmpty(s) ? s : "<noparse>" + s.Replace("</noparse>", "") + "</noparse>";

    private void BuildCard()
    {
        card = new GameObject("PeakXR_SettingPreviewCard", typeof(RectTransform));
        card.transform.SetParent(transform, false);
        var canvas = card.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        // Over the converted settings menu it sits beside (DrawOrder.WorldCanvas) and the world's transparents.
        canvas.sortingOrder = DrawOrder.HandUi;
        ((RectTransform)card.transform).sizeDelta = new Vector2(cardWidth, CardHeight);
        cardGroup = card.AddComponent<CanvasGroup>();
        cardGroup.interactable = false;
        cardGroup.blocksRaycasts = false;
        var textGo = new GameObject("Text", typeof(RectTransform));
        textGo.transform.SetParent(card.transform, false);
        cardText = (RectTransform)textGo.transform;
        cardText.anchorMin = Vector2.zero;
        cardText.anchorMax = Vector2.one;
        cardText.offsetMin = new Vector2(24f, 20f);
        cardText.offsetMax = new Vector2(-24f, -20f);
        text = textGo.AddComponent<TextMeshProUGUI>();
        text.fontSize = 28f;
        text.color = Color.white;
        text.alignment = TextAlignmentOptions.TopLeft;
        // Set outright: a new text takes the game's TMP defaults, and run 7's card ran its lines past its right edge.
        // The card grows to fit (FillCard), so nothing overflows.
        text.enableAutoSizing = false;
        text.textWrappingMode = TextWrappingModes.Normal;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;

        sampleTag = new GameObject("PeakXR_SettingPreviewTag", typeof(RectTransform));
        sampleTag.transform.SetParent(transform, false);
        var tagCanvas = sampleTag.AddComponent<Canvas>();
        tagCanvas.renderMode = RenderMode.WorldSpace;
        tagCanvas.sortingOrder = DrawOrder.HandUi;
        ((RectTransform)sampleTag.transform).sizeDelta = new Vector2(400f, 80f);
        tagText = sampleTag.AddComponent<TextMeshProUGUI>();
        tagText.text = "Scout";
        // shortcut: the game's tag font size lives in its prefab; 36 is a guess, tune in headset.
        tagText.fontSize = 36f;
        tagText.alignment = TextAlignmentOptions.Center;
        tagText.raycastTarget = false;

        lineMaterial = UIMaterials.Create(Accent, drawOnTop: false, renderQueue: 3100);
        slotMaterial = UIMaterials.Create(Accent, drawOnTop: false, renderQueue: 3050);
        ring = Line("Ring", 32, loop: true);
        startNeedle = Line("Start", 2, loop: false);
        needle = Line("Needle", 2, loop: false);
        outline = Line("Outline", 4, loop: true);
        arrow = Line("Arrow", 5, loop: false);
        var sphere = UIMaterials.SphereMesh();
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i] = UIMaterials
                .MeshObject($"Slot{i}", sphere, slotMaterial, transform)
                .transform;
            slots[i].gameObject.SetActive(false);
        }
        HideAll();
    }

    private LineRenderer Line(string name, int points, bool loop)
    {
        var go = new GameObject("PeakXR_Preview" + name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = points;
        line.loop = loop;
        line.startWidth = line.endWidth = LineWidth;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = lineMaterial;
        go.SetActive(false);
        return line;
    }

    /// <summary>The rail beside <paramref name="row"/>'s column, looked up once per row.</summary>
    private RectTransform RailOf(RectTransform row)
    {
        if (!ReferenceEquals(row, cardRow))
        {
            cardRow = row;
            var layout = row.GetComponentInParent<VRTabLayout>();
            cardRail =
                layout != null && layout.Rail != null
                    ? layout.Rail.transform as RectTransform
                    : null;
        }
        return cardRail;
    }

    /// <summary>Picks the card's side (<see cref="cardRight"/>, <see cref="VRTabColumn.CardSide"/>) and returns its
    /// width: as wide as the row, narrowed to the room that side leaves within
    /// <see cref="VRTabColumn.CardComfortDegrees"/> both of where the head looks and of the menu (a card picked with
    /// the head turned 20 deg left ran 0.04 past the right eye once the head came back, #316 b54), never under half
    /// the row. Once per show, not per frame, so the text does not re-wrap and the card does not jump as the head
    /// moves.</summary>
    private float FitWidth(RectTransform row)
    {
        float rowWidth = row.rect.width;
        cardRight = true;
        var head = VRRig.Instance != null ? VRRig.Instance.Head : null;
        if (head == null)
            return rowWidth;
        VRTabGrid.RowOuterEdge(row, corners, out var edge, out var outward);
        var eye = head.position.N();
        var forward = head.forward.N();
        var home = cardWindow is RectTransform window
            ? (window.TransformPoint(window.rect.center) - head.position).N()
            : forward;
        CardSpan(row, edge, out var up, out float below, out float above);
        float right = VRTabColumn.CardRoom(
            eye,
            forward,
            home,
            (edge + outward * CardGap).N(),
            outward.N(),
            up.N(),
            below,
            above
        );
        float left = 0f;
        var rail = RailOf(row);
        if (rail != null)
        {
            rail.GetWorldCorners(railCorners);
            var railLeft = (railCorners[0] + railCorners[1]) * 0.5f;
            left = VRTabColumn.CardRoom(
                eye,
                forward,
                home,
                (railLeft - outward * CardGap).N(),
                (-outward).N(),
                up.N(),
                below,
                above
            );
        }
        float scale = Mathf.Max(row.lossyScale.x, 1e-6f);
        // The plate runs this far past the card's far edge: counted, it held b55's card 2 deg past the limit.
        float plate = MenuBackplate.MarginPixels * WindowScale(scale);
        cardRight = VRTabColumn.CardSide(right - plate, left - plate, rowWidth * scale);
        float width = ((cardRight ? right : left) - plate) / scale;
        FitNote = System.FormattableString.Invariant(
            $"room right {right / scale:0} left {left / scale:0}, plate {plate / scale:0}, row {rowWidth:0} units{(width < rowWidth * 0.5f ? ", floor" : "")}"
        );
        return Mathf.Clamp(width, rowWidth * 0.5f, rowWidth);
    }

    /// <summary>The plate's bottom and top, in metres along the menu's <paramref name="up"/> from the row's line at
    /// <paramref name="edge"/>, where <see cref="PlaceCard"/> puts them at the current height and ceiling.</summary>
    private void CardSpan(
        RectTransform row,
        Vector3 edge,
        out Vector3 up,
        out float below,
        out float above
    )
    {
        float mpp = row.lossyScale.x;
        float reach = cardHeight * 0.5f * mpp + MenuBackplate.MarginPixels * WindowScale(mpp);
        up = row.up;
        below = -reach;
        above = reach;
        if (cardSpace == null || float.IsPositiveInfinity(cardCeiling))
            return;
        float unit = Mathf.Max(Mathf.Abs(cardSpace.lossyScale.y), 1e-6f);
        float y = cardSpace.InverseTransformPoint(edge).y;
        float lift = (VRTabColumn.CardCentre(y, reach / unit, cardCeiling) - y) * unit;
        up = cardSpace.up;
        below = lift - reach;
        above = lift + reach;
    }

    /// <summary>The rooms and plate the last <see cref="FitWidth"/> saw, in the row's units (self-test).</summary>
    internal string FitNote { get; private set; } = "";

    /// <summary>The highest the card may reach on its side (<see cref="VRTabColumn.CardCeiling"/>): under only the
    /// header items above its span, plate included. After <see cref="FitWidth"/>, once per show.</summary>
    private void FitCeiling(RectTransform row)
    {
        cardCeiling = float.PositiveInfinity;
        if (cardSpace == null)
            return;
        VRTabGrid.RowOuterEdge(row, corners, out var edge, out var outward);
        var inner = edge + outward * CardGap;
        var rail = RailOf(row);
        if (!cardRight && rail != null)
        {
            rail.GetWorldCorners(railCorners);
            inner = (railCorners[0] + railCorners[1]) * 0.5f - outward * CardGap;
            outward = -outward;
        }
        float margin = MenuBackplate.MarginPixels * WindowScale(row.lossyScale.x);
        float a = cardSpace.InverseTransformPoint(inner - outward * margin).x,
            b =
                cardSpace
                    .InverseTransformPoint(
                        inner + outward * (cardWidth * row.lossyScale.x + margin)
                    )
                    .x;
        cardCeiling = VRTabColumn.CardCeiling(
            cardSpace.rect.yMax,
            header,
            Mathf.Min(a, b),
            Mathf.Max(a, b),
            HeaderGap
        );
    }

    private float WindowScale(float fallback) =>
        cardWindow != null ? cardWindow.lossyScale.x : fallback;

    /// <summary>The settings page's header in its rows' area: every button and text on the page outside that area
    /// that rises above its top (Back, the tabs, the title). Once per show.</summary>
    private void MeasureHeader(SettingsUICell cell)
    {
        cardSpace = null;
        cardCeiling = float.PositiveInfinity;
        var inside = cell.GetComponentInParent<Canvas>();
        cardWindow = inside != null ? inside.rootCanvas.transform : null;
        var menu = cell.GetComponentInParent<SharedSettingsMenu>();
        var space = menu != null ? menu.m_settingsContentParent as RectTransform : null;
        var page = menu != null ? menu.GetComponentInParent<UIPage>() : null;
        if (space == null || page == null)
            return;
        header.Clear();
        page.GetComponentsInChildren(false, pageGraphics);
        foreach (var g in pageGraphics)
        {
            if (!g.enabled || g.color.a < 0.01f || g.transform.IsChildOf(space))
                continue;
            if (
                g is TMP_Text label
                    ? string.IsNullOrWhiteSpace(label.text)
                    : g.GetComponentInParent<Selectable>() == null
            )
                continue;
            var r = ControlsNote.LocalRect(space, g.rectTransform);
            header.Add((r.xMin, r.xMax, r.yMin, r.yMax));
        }
        pageGraphics.Clear();
        cardSpace = space;
    }

    /// <summary>Beside the row's outer edge (<see cref="VRTabGrid.RowOuterEdge"/>), in the menu's plane and pixel scale,
    /// so it reads like the menu; past the rail on the left instead when the show picked that side
    /// (<see cref="FitWidth"/>). Level with the row, but never up over the page's header above its side
    /// (<see cref="VRTabColumn.CardCentre"/>).</summary>
    private void PlaceCard(RectTransform row, float alpha)
    {
        VRTabGrid.RowOuterEdge(row, corners, out var edge, out var outward);
        var mpp = row.lossyScale.x;
        float half = cardWidth * 0.5f * mpp;
        var at = edge + outward * (CardGap + half);
        var rail = RailOf(row);
        if (!cardRight && rail != null)
        {
            rail.GetWorldCorners(railCorners);
            var railLeft = (railCorners[0] + railCorners[1]) * 0.5f;
            railLeft.y = edge.y;
            at = railLeft - outward * (CardGap + half);
        }
        // Under the header: the first row's card, centred on it, reached up over the tab names or Back and the title.
        float windowScale = WindowScale(mpp);
        if (cardSpace != null && !float.IsPositiveInfinity(cardCeiling))
        {
            var local = cardSpace.InverseTransformPoint(at);
            float unit = Mathf.Max(Mathf.Abs(cardSpace.lossyScale.y), 1e-6f);
            float reach =
                (cardHeight * 0.5f * mpp + MenuBackplate.MarginPixels * windowScale) / unit;
            local.y = VRTabColumn.CardCentre(local.y, reach, cardCeiling);
            at = cardSpace.TransformPoint(local);
        }
        var t = card.transform;
        t.SetPositionAndRotation(at - row.forward * 0.002f, row.rotation);
        // The VR tab's own panel plate (as its column and rail), at the column's scale within the window so its
        // margin and corners match theirs.
        if (cardPlate == null)
        {
            cardPlate = PanelPlate.Add(
                (RectTransform)card.transform,
                mpp / Mathf.Max(windowScale, 1e-6f)
            );
        }
        t.localScale = new Vector3(mpp, mpp, mpp);
        cardGroup.alpha = alpha;
        if (!card.activeSelf)
            card.SetActive(true);
    }

    // ---- per-frame samples ----

    private void DrawVisual(VRRig rig, float alpha)
    {
        var c = Accent;
        c.a = 0.9f * alpha;
        lineMaterial.color = c;
        var head = rig.Head;
        switch (kind)
        {
            case PreviewKind.Vignette:
                var on = SettingPreviews.Value(ref vignetteOn, "Comfort", "Vignette", true);
                var strength = SettingPreviews.Value(
                    ref vignetteStrength,
                    "Comfort",
                    "VignetteStrength",
                    0.5f
                );
                // As it would close while walking (2.7 m/s, vr.17's walk) on the speed curve, so the start and full
                // speed settings preview too.
                strength *= ComfortVignette.Drive(
                    PreviewWalkSpeed,
                    SettingPreviews.Value(ref vignetteStart, "Comfort", "VignetteStartSpeed", 0.2f),
                    SettingPreviews.Value(ref vignetteFull, "Comfort", "VignetteFullSpeed", 2.5f)
                );
                // Eased in, and a hover never tunnels the view further than a medium vignette.
                if (clock.FromHover)
                    strength = Mathf.Min(strength, HoverVignetteCap);
                vignette.Show(head, on ? strength * alpha * clock.RampIn(VignetteRamp) : 0f);
                break;
            case PreviewKind.StatusGlow:
                DrawStatus(rig, alpha);
                break;
            case PreviewKind.Turn:
                DrawTurnDial();
                break;
            case PreviewKind.MoveDirection:
                DrawArrow(rig);
                break;
            case PreviewKind.Crouch:
                DrawCrouchLine(rig);
                break;
            case PreviewKind.Hud:
                DrawHudOutline();
                break;
            case PreviewKind.Wrist:
                DrawWristOutline(rig);
                break;
            case PreviewKind.NameTag:
                DrawTag(head, alpha);
                break;
            case PreviewKind.BeltSlots:
                DrawSlots(rig, alpha);
                break;
        }
    }

    private void DrawStatus(VRRig rig, float alpha)
    {
        if (rim == null || !rim.Alive || rimRig != rig)
        {
            rim?.Destroy();
            rim = new PeripheralRim(
                rig.Head,
                rig.HeadCamera != null ? rig.HeadCamera.nearClipPlane : 0.05f
            );
            rimRig = rig;
        }
        var mode = SettingPreviews.Value(
            ref statusMode,
            "UI",
            "StatusOverlays",
            StatusOverlayMode.Peripheral
        );
        var dying = entry.Definition.Key == "DyingTint";
        var show =
            mode == StatusOverlayMode.Peripheral
            && (!dying || SettingPreviews.Value(ref dyingTint, "UI.Status", "DyingTint", true));
        var color = dying ? DyingSample : StatusSample;
        color.a = show
            ? Mathf.Clamp01(
                SettingPreviews.Value(ref statusIntensity, "UI.Status", "PeripheralIntensity", 0.5f)
            ) * alpha
            : 0f;
        rim.Show(color);
    }

    /// <summary>Top-down dial on the card: the needle turns as your view would, the player never does.</summary>
    private void DrawTurnDial()
    {
        var t = card.transform;
        var mpp = t.localScale.x;
        var up = t.up;
        var side = t.right;
        var center =
            t.position - up * ((cardHeight * 0.5f - CardHeight * 0.28f) * mpp) - t.forward * 0.004f;
        var radius = CardHeight * 0.2f * mpp;
        for (int i = 0; i < 32; i++)
        {
            var a = i * Mathf.PI * 2f / 32f;
            ring.SetPosition(i, center + (up * Mathf.Cos(a) + side * Mathf.Sin(a)) * radius);
        }
        startNeedle.SetPosition(0, center);
        startNeedle.SetPosition(1, center + up * (radius * 0.6f));

        float degrees;
        if (SettingPreviews.Value(ref turnMode, "Comfort", "TurnMode", "Snap") == "Smooth")
            degrees =
                clock.Elapsed
                * SettingPreviews.Value(ref smoothSpeed, "Comfort", "SmoothTurnSpeed", 120f);
        else
            degrees =
                Mathf.Floor(clock.Elapsed / SnapStepSeconds + 1f)
                * SettingPreviews.Value(ref snapAngle, "Comfort", "SnapTurnAngle", 30f);
        var r = degrees * Mathf.Deg2Rad;
        needle.SetPosition(0, center);
        needle.SetPosition(1, center + (up * Mathf.Cos(r) + side * Mathf.Sin(r)) * radius);
        Show(ring);
        Show(startNeedle);
        Show(needle);
    }

    /// <summary>
    /// Ring around you at the head height where physical crouch starts (same rule as Core
    /// <see cref="PhysicalCrouch"/>): dip your head below it to crouch. Hidden when the setting is off or seated.
    /// </summary>
    private void DrawCrouchLine(VRRig rig)
    {
        if (
            !SettingPreviews.Value(ref physicalCrouch, "Locomotion", "PhysicalCrouch", true)
            || rig.SeatedMode
            || rig.Origin == null
        )
        {
            Hide(ring);
            return;
        }
        float eye = RigMath.TrackedEyeHeight(rig.HeightOffset);
        float standing = XRRuntimeInfo.FloorTracking
            ? eye
            : HeightCalibration.DefaultStandingEyeHeight;
        var center = VRInput.HeadPosition;
        center.y = eye - CrouchEnter * standing;
        for (int i = 0; i < 32; i++)
        {
            var a = i * Mathf.PI * 2f / 32f;
            ring.SetPosition(
                i,
                rig.Origin.TransformPoint(
                    center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.35f
                )
            );
        }
        Show(ring);
    }

    /// <summary>Waist-high arrow where pushing the stick forward would walk you.</summary>
    private void DrawArrow(VRRig rig)
    {
        var head = rig.Head;
        var dir = head.forward;
        if (
            SettingPreviews.Value(ref moveRelativeTo, "Locomotion", "MoveRelativeTo", "Head")
            == "Hand"
        )
        {
            // The move stick is on the off hand.
            var aim = rig.Aim(VRInput.OffHandLeft);
            if (aim != null)
                dir = aim.forward;
        }
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f)
            dir = Vector3.ProjectOnPlane(head.up, Vector3.up);
        dir.Normalize();
        var sideways = Vector3.Cross(Vector3.up, dir);
        var tail = head.position + dir * 0.5f + Vector3.down * 0.5f;
        var tip = tail + dir * 0.4f;
        arrow.SetPosition(0, tail);
        arrow.SetPosition(1, tip);
        arrow.SetPosition(2, tip - dir * 0.1f + sideways * 0.06f);
        arrow.SetPosition(3, tip);
        arrow.SetPosition(4, tip - dir * 0.1f - sideways * 0.06f);
        Show(arrow);
    }

    private void DrawHudOutline()
    {
        var gui = GUIManager.instance;
        var hud = gui != null ? gui.hudCanvas : null;
        if (hud == null || hud.renderMode != RenderMode.WorldSpace)
        {
            Hide(outline);
            return;
        }
        ((RectTransform)hud.transform).GetWorldCorners(corners);
        for (int i = 0; i < 4; i++)
            outline.SetPosition(i, corners[i]);
        Show(outline);
    }

    /// <summary>Where the wrist HUD sits (same pose as ui.world's wrist box).</summary>
    private void DrawWristOutline(VRRig rig)
    {
        var left = UIWorldSettings.IsLeft(
            SettingPreviews.Value(ref wristHand, "UI.HUD", "WristHand", WristSide.OffHand)
        );
        var hand = rig.Hand(left);
        if (hand == null)
        {
            Hide(outline);
            return;
        }
        // The watch-face pose ui.world's wrist box rests in (before it turns toward the eye).
        var rotation = WristHud.Rest(hand.rotation.N(), left).U();
        var anchor = WristHud.Anchor(hand.position.N(), hand.rotation.N(), left).U();
        var w = SettingPreviews.Value(ref wristWidth, "UI.HUD", "WristWidth", 0.16f) * 0.5f;
        var h = w * 0.4f;
        outline.SetPosition(0, anchor + rotation * new Vector3(-w, -h, 0f));
        outline.SetPosition(1, anchor + rotation * new Vector3(-w, h, 0f));
        outline.SetPosition(2, anchor + rotation * new Vector3(w, h, 0f));
        outline.SetPosition(3, anchor + rotation * new Vector3(w, -h, 0f));
        Show(outline);
    }

    /// <summary>A tag above the card, sized like ui.world sizes player tags at that distance.</summary>
    private void DrawTag(Transform head, float alpha)
    {
        var t = card.transform;
        var position = t.position + t.up * (cardHeight * 0.5f * t.localScale.x + 0.08f);
        var toTag = position - head.position;
        var distance = Mathf.Max(0.01f, toTag.magnitude);
        var size =
            SettingPreviews.Value(ref nameTagScale, "UI", "NameTagScale", 1f)
            * 0.0006f
            * Mathf.Max(1f, distance);
        sampleTag.transform.SetPositionAndRotation(
            position,
            Quaternion.LookRotation(toTag, Vector3.up)
        );
        sampleTag.transform.localScale = new Vector3(size, size, size);
        if (gameTag == null)
            CloneGameTag();
        if (gameTag != null)
            gameTag.group.alpha = alpha;
        else
            tagText.alpha = alpha;
        if (!sampleTag.activeSelf)
            sampleTag.SetActive(true);
    }

    /// <summary>In game, the sample becomes a copy of the game's own name tag (its font, size and backing), drawn at the
    /// canvas scale ui.world gives the real tags; at the title, with no <see cref="GUIManager"/>, the plain text
    /// stays.</summary>
    private void CloneGameTag()
    {
        var names = GUIManager.instance != null ? GUIManager.instance.playerNames : null;
        var source = names != null && names.playerNameText is { Length: > 0 } tags ? tags[0] : null;
        if (source == null || source.group == null)
            return;
        gameTag = Instantiate(source, sampleTag.transform, false);
        gameTag.name = "PeakXR_SettingPreviewGameTag";
        var rect = (RectTransform)gameTag.transform;
        rect.localPosition = Vector3.zero;
        rect.localRotation = Quaternion.identity;
        rect.localScale = Vector3.one;
        if (gameTag.text != null)
            gameTag.text.text = "Scout";
        if (gameTag.audioImage != null)
            gameTag.audioImage.enabled = false;
        if (gameTag.hostStar != null)
            gameTag.hostStar.SetActive(false);
        gameTag.gameObject.SetActive(true);
        tagText.enabled = false;
    }

    /// <summary>Spheres the size of each belt slot's catch area, on the live anchors.</summary>
    private void DrawSlots(VRRig rig, float alpha)
    {
        var inv = BodyInventory.Instance;
        var c = Accent;
        c.a = 0.3f * alpha;
        slotMaterial.color = c;
        var count = inv.Valid && rig.Origin != null ? inv.Count : 0;
        for (int i = 0; i < slots.Length; i++)
        {
            var show = i < count && inv.Slot(i).GameSlot != BodySlotLayout.MaxHotbar;
            if (show)
            {
                slots[i].position = rig.Origin.TransformPoint(inv.Anchor(i));
                var d = inv.Slot(i).Radius * 2f;
                slots[i].localScale = new Vector3(d, d, d);
            }
            if (slots[i].gameObject.activeSelf != show)
                slots[i].gameObject.SetActive(show);
        }
    }

    // ---- hiding ----

    private static void Show(LineRenderer line)
    {
        if (!line.gameObject.activeSelf)
            line.gameObject.SetActive(true);
    }

    private static void Hide(LineRenderer line)
    {
        if (line != null && line.gameObject.activeSelf)
            line.gameObject.SetActive(false);
    }

    private void HideVisuals()
    {
        vignette.Show(null, 0f);
        if (rim != null && rim.Alive)
            rim.Show(Color.clear);
        Hide(ring);
        Hide(startNeedle);
        Hide(needle);
        Hide(outline);
        Hide(arrow);
        if (sampleTag != null && sampleTag.activeSelf)
            sampleTag.SetActive(false);
        foreach (var s in slots)
            if (s != null && s.gameObject.activeSelf)
                s.gameObject.SetActive(false);
    }

    private void HideAll()
    {
        shown = false;
        HideVisuals();
        if (card != null && card.activeSelf)
            card.SetActive(false);
        if (fadeUntil >= 0f)
            EndFade();
    }
}
