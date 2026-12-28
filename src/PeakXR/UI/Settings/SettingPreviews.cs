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

namespace PeakXR.UI.Settings;

/// <summary>
/// Preview registry for the VR settings tab: which row stands for which entry, and what each entry
/// previews (<see cref="SettingPreviewTable"/>, by section and key). Feature code is never touched; values are
/// read back from <see cref="Plugin.Settings"/>. VR only: in flat play the rows behave as before.
/// </summary>
internal static class SettingPreviews
{
    private static readonly Dictionary<ConfigEntryBase, PreviewKind> kinds = new();
    private static readonly Dictionary<ConfigEntryBase, RectTransform> cells = new();

    /// <summary><paramref name="cell"/> is <paramref name="entry"/>'s row: remember it and listen for the laser.</summary>
    public static void Track(ConfigEntryBase entry, RectTransform cell)
    {
        if (!cell.TryGetComponent<RowHover>(out var hover))
            hover = cell.gameObject.AddComponent<RowHover>();
        hover.Entry = entry;
        cells[entry] = cell;
    }

    /// <summary>The row of an entry that came into view last; null when it is gone.</summary>
    public static RectTransform CellOf(ConfigEntryBase entry) =>
        entry != null && cells.TryGetValue(entry, out var cell) && cell != null ? cell : null;

    /// <summary>A row was switched on: an entry can have one in each menu's window, and the one in view counts.</summary>
    internal static void Shown(ConfigEntryBase entry, RectTransform cell) => cells[entry] = cell;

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

    public void OnPointerExit(PointerEventData eventData) => Leave();

    private void OnEnable()
    {
        // Null while the component is being added.
        if (Entry != null)
            SettingPreviews.Shown(Entry, (RectTransform)transform);
    }

    // A row scrolled out of view is switched off under the laser, and an inactive object gets no exit event.
    private void OnDisable() => Leave();

    private void Leave()
    {
        if (PreviewStage.Instance != null)
            PreviewStage.Instance.HoverExit(Entry);
    }
}

/// <summary>
/// Shows what a settings row does for a moment after it is changed (or rested on with the laser), where it lives:
/// the vignette, the edge glow, a turn dial, a walk-direction arrow, the HUD or wrist outline, belt slot spheres,
/// a sample name tag, a controller pulse, a partial fade, or the menu re-placed at its new distance. Previews
/// never move the player, press game input or send anything over the network; everything is built on first use
/// and hidden afterwards.
/// </summary>
internal sealed class PreviewStage : MonoBehaviour
{
    /// <summary>The entry whose preview is on show; null for none (self-test).</summary>
    internal ConfigEntryBase Showing => shown ? entry : null;

    /// <summary>The turn dial is drawn (self-test).</summary>
    internal bool DialShown => ring != null && ring.gameObject.activeSelf;

    private const float LineWidth = 0.004f;

    /// <summary>The turn dial's radius as a share of the window's height.</summary>
    private const float DialShare = 0.045f;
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

    /// <summary>The menu panel the previewed row is on, picked once per show: the sample name tag stands above it.</summary>
    private RectTransform sampleWindow;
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
            clock.Change();
        // Before shown is set: a second show of the same entry is not fresh, so the tag keeps its panel.
        bool fresh = !shown || entry != target;
        if (entry != target || kind != SettingPreviews.KindOf(target))
            HideVisuals();
        entry = target;
        kind = SettingPreviews.KindOf(target);
        visual = change || SettingPreviewTable.VisualOnHover(kind);
        shown = true;
        if (sampleTag == null)
            BuildSamples();
        var font = SettingsWindow.FontOf(cell);
        if (font != null && tagText.font != font)
            tagText.font = font;
        if (fresh)
        {
            var canvas = cell.GetComponentInParent<Canvas>();
            sampleWindow = canvas != null ? (RectTransform)canvas.rootCanvas.transform : null;
        }
        if (change)
            OnChange(cell);
    }

    private void Update()
    {
        // First, and whatever else shows: it also takes the title's belt away when the page or VR goes.
        BodyInventory.Instance.TickPreview(
            Character.localCharacter == null && VRTab.BeltOnShow,
            Time.unscaledDeltaTime
        );
        if (BodyInventory.Instance.Preview)
            SlotGhosts.Ensure();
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
            // A preview its row cannot show ends, so it does not hold back a hover on the next.
            if (clock.Active)
                clock.End();
            return;
        }
        shown = true;
        var alpha = clock.Alpha;
        if (visual)
            DrawVisual(rig, alpha);
    }

    // ---- change side effects (once per change, never per frame) ----

    private void OnChange(RectTransform cell)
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

    /// <summary>The 3D samples, built on the first show: the name tag, the lines and the slot spheres.</summary>
    private void BuildSamples()
    {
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
        HideVisuals();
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
        // Over every converted menu (DrawOrder.WorldCanvas): URP sorts transparents by sorting order
        // first, so at 0 the menu would be blended over a sample that touches it.
        line.sortingOrder = DrawOrder.HandUi;
        go.SetActive(false);
        return line;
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
                // As it would close while walking (2.7 m/s, vr.17's walk) on the speed curve.
                strength *= ComfortVignette.Drive(
                    PreviewWalkSpeed,
                    ComfortConfig.VignetteStartSpeed,
                    ComfortConfig.VignetteFullSpeed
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

    /// <summary>Top-down dial just outside the window beside the row: the needle turns as your view would, the player
    /// never does.</summary>
    private void DrawTurnDial()
    {
        var row = SettingPreviews.CellOf(entry);
        SettingsWindow.RowOuterEdge(row, corners, out var edge, out var side);
        var up = row.up;
        float radius = DialShare * SettingsWindow.HeightOf(row);
        // A little toward the viewer.
        var center = edge + side * (1.4f * radius) - row.forward * 0.004f;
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

    /// <summary>A tag above the middle of the menu panel's top edge, sized like ui.world sizes player tags at that
    /// distance. Hidden when the panel is gone.</summary>
    private void DrawTag(Transform head, float alpha)
    {
        if (sampleWindow == null)
        {
            if (sampleTag.activeSelf)
                sampleTag.SetActive(false);
            return;
        }
        sampleWindow.GetWorldCorners(corners);
        var position = (corners[1] + corners[2]) * 0.5f + sampleWindow.up * 0.08f;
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
        var count = (inv.Valid || inv.Preview) && rig.Origin != null ? inv.Count : 0;
        for (int i = 0; i < slots.Length; i++)
        {
            var show = i < count && !inv.Slot(i).Back;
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
        if (fadeUntil >= 0f)
            EndFade();
    }
}
