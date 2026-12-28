using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace PeakXR.UI.Keyboard;

/// <summary>Marks the keyboard canvas so <see cref="CanvasRules"/> hands it to <see cref="KeyboardPlacement"/>.</summary>
internal sealed class VRKeyboardPanel : MonoBehaviour { }

/// <summary>Where the keyboard stands: set by <see cref="VRKeyboard"/> when it opens, then left in the world.</summary>
internal sealed class KeyboardPlacement : ICanvasPlacement
{
    public static readonly KeyboardPlacement Instance = new();

    public bool Interactive => true;

    public PlacementResult Place(
        Canvas canvas,
        out Vector3 position,
        out Quaternion rotation,
        out float widthMeters
    )
    {
        position = VRKeyboard.PanelPosition;
        rotation = VRKeyboard.PanelRotation;
        widthMeters = UIKeyboardFeature.Width.Value * VRKeyboard.PanelScale;
        return VRKeyboard.HasPose ? PlacementResult.Placed : PlacementResult.Hidden;
    }
}

/// <summary>
/// The in-headset keyboard. It watches the EventSystem selection: when a <see cref="TMP_InputField"/> gets
/// focus in VR, a world-space key panel opens in front of the player and types into that field through the
/// field's own key handling (<see cref="TMP_InputField.ProcessEvent"/>), so character limits, validation and
/// change events stay the game's. Keys are pressed with the menu laser (a uGUI canvas that ui.world converts
/// and raycasts) or by poking them with a controller tip. A platform text dialog can open it too
/// (<see cref="TryOpenDialog"/>); the typed text then goes back to the game's callback.
/// </summary>
[DefaultExecutionOrder(31200)]
internal sealed class VRKeyboard : MonoBehaviour
{
    private const float Unit = 70f;
    private const float Gap = 6f;

    /// <summary>Window plate around the keys and the heading, the same on all four sides; clears the plate's cut
    /// corners.</summary>
    private const float Pad = 30f;
    private const float HeaderHeight = 40f;
    private const float HeaderGap = 14f;
    private const float IconSize = 24f;
    private const float IconGap = 6f;

    // The game's own icons, both loaded with the title scene.
    private const string DoneSprite = "Check";
    private const string CancelSprite = "PipX";
    private const float FlashSeconds = 0.12f;
    private const int SortingOrder = DrawOrder.Keyboard;

    /// <summary>Degrees the keyboard leans back past square to the eye, so it lies like a desk.</summary>
    internal const float DeskTilt = 30f;

    // A pressed or shift-on key: cream with navy letters.
    private static readonly Color ShiftOnColor = LookKit.Cream;
    private static readonly Color PressedColor = LookKit.Cream;

    private static VRKeyboard instance;

    public static bool HasPose { get; private set; }
    public static Vector3 PanelPosition { get; private set; }
    public static Quaternion PanelRotation { get; private set; } = Quaternion.identity;

    /// <summary>How far a wall pulled the keyboard in, as a fraction of <c>KeyboardDistance</c> (1: not at all).</summary>
    public static float PanelScale { get; private set; } = 1f;

    private readonly PokeButton[] pokes = { new(), new() };
    private readonly TextEntry entry = new();
    private readonly Event keyEvent = new() { type = EventType.KeyDown };

    private Canvas canvas;
    private RectTransform canvasRect;
    private CutPlate plate;
    private TextMeshProUGUI title;
    private TextMeshProUGUI preview;
    private KeyDef[] keys;
    private Rect[] keyBounds;
    private CutPlate[] keyPlates;
    private LookButton[] keyButtons;
    private TextMeshProUGUI[] keyLabels;

    /// <summary>What turns navy on each key while its plate is light: the label and, if it has one, the icon.</summary>
    private Graphic[][] keyMarks;
    private readonly List<(LookIcon Icon, TextMeshProUGUI Label)> icons = [];
    private TMP_FontAsset font;
    private Color[] keyColors;

    private GameObject lastSelected;
    private TMP_InputField candidate;
    private bool wasFocused;
    private bool open;
    private bool shift;
    private TMP_InputField field;
    private Action<string, bool> dialogDone;
    private string shown;
    private int flashKey = -1;
    private float flashUntil;

    public static void Create()
    {
        var go = new GameObject("PeakXR_KeyboardManager");
        DontDestroyOnLoad(go);
        go.AddComponent<VRKeyboard>();
    }

    /// <summary>
    /// Shows the keyboard for a platform text dialog that has no input field behind it. The result goes to
    /// <paramref name="done"/> (text, submitted). False when the keyboard cannot be shown, so the game's own
    /// dialog should run.
    /// </summary>
    public static bool TryOpenDialog(string heading, int limit, Action<string, bool> done)
    {
        if (instance == null || !UIWorldRuntime.Ready || VRRig.Instance == null)
            return false;
        instance.CloseDialogOnly();
        instance.entry.Clear();
        instance.entry.Limit = limit;
        instance.dialogDone = done;
        instance.Open(null, heading);
        return true;
    }

    /// <summary>Cancels a dialog opened by <see cref="TryOpenDialog"/>; its callback gets "not submitted". The
    /// self-test closes the keyboard it opened for its screenshot this way.</summary>
    internal static void CancelDialog()
    {
        if (instance != null)
            instance.CloseDialogOnly();
    }

    /// <summary>The open dialog's text so far, for the self-test.</summary>
    internal static string DialogText => instance != null ? instance.entry.Text : string.Empty;

    /// <summary>The keyboard is showing (a field or a dialog).</summary>
    internal static bool IsOpen => instance != null && instance.open;

    /// <summary>The window plate behind the keys, which covers the whole canvas; for the self-test.</summary>
    internal static RectTransform Plate => instance != null ? instance.plate.rectTransform : null;

    /// <summary>Enter and Cancel both show their icon; for the self-test.</summary>
    internal static bool IconsReady =>
        instance != null && instance.icons.TrueForAll(i => i.Icon.HasSprite);

    /// <summary>World centre of the first key that types <paramref name="c"/> (unshifted) or, with
    /// <paramref name="c"/> '\0', of the <paramref name="kind"/> key; for the self-test's poke.</summary>
    internal static bool TryKey(char c, KeyKind kind, out Vector3 world)
    {
        world = default;
        if (instance == null || instance.keys == null)
            return false;
        for (int i = 0; i < instance.keys.Length; i++)
        {
            var k = instance.keys[i];
            if (c != '\0' ? k.Kind == KeyKind.Character && k.Lower == c : k.Kind == kind)
            {
                world = instance.keyPlates[i].transform.position;
                return true;
            }
        }
        return false;
    }

    private void Awake()
    {
        instance = this;
        Build();
    }

    private void OnDestroy()
    {
        if (instance == this)
            instance = null;
        if (canvas != null)
            Destroy(canvas.gameObject);
    }

    private void Build()
    {
        var def = KeyboardLayout.Rows;
        var size = new Vector2(
            KeyboardLayout.Width * Unit - Gap + Pad * 2f,
            def.Length * Unit - Gap + HeaderHeight + HeaderGap + Pad * 2f
        );

        var go = new GameObject(
            "PeakXR_Keyboard",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster),
            typeof(VRKeyboardPanel)
        );
        DontDestroyOnLoad(go);
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // Above the menu it types into: GraphicRaycaster results sort by canvas order before distance.
        canvas.sortingOrder = SortingOrder;
        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = size;
        canvasRect = (RectTransform)go.transform;

        // Takes the laser over the whole canvas: a ray between two keys or in the margin lands on the keyboard instead
        // of clicking the menu behind it and dropping the input focus. First under the canvas, so every key is in front.
        plate = LookKit.Plate(canvasRect, "Window", LookKit.Window, "keyboard");
        plate.raycastTarget = true;
        UIBuild.Stretch(plate.rectTransform);

        // Heading left, typed text right, half of the line each.
        var half = new Vector2((size.x - Pad * 2f - HeaderGap) * 0.5f, HeaderHeight);
        var side = new Vector2(
            (half.x + HeaderGap) * 0.5f,
            size.y * 0.5f - Pad - HeaderHeight * 0.5f
        );
        title = LookKit.Text(
            plate.transform,
            "Title",
            null,
            26f,
            LookKit.Soft,
            TextAlignmentOptions.Left
        );
        title.overflowMode = TextOverflowModes.Ellipsis;
        Place(title.rectTransform, new Vector2(-side.x, side.y), half);
        // Text longer than its half runs out to the left and is cut there, so the caret always shows.
        var line = new GameObject("InputLine", typeof(RectTransform), typeof(RectMask2D));
        line.transform.SetParent(plate.transform, false);
        Place((RectTransform)line.transform, side, half);
        preview = LookKit.Text(
            line.transform,
            "Preview",
            null,
            32f,
            LookKit.Cream,
            TextAlignmentOptions.Right
        );
        UIBuild.Stretch(preview.rectTransform);

        // Both names wanted before the first icon searches for its own.
        GameSprites.Want(CancelSprite, DoneSprite);
        var count = 0;
        foreach (var row in def)
            count += row.Length;
        keys = new KeyDef[count];
        keyBounds = new Rect[count];
        keyPlates = new CutPlate[count];
        keyButtons = new LookButton[count];
        keyLabels = new TextMeshProUGUI[count];
        keyMarks = new Graphic[count][];
        keyColors = new Color[count];

        int index = 0;
        float top = size.y * 0.5f - Pad - HeaderHeight - HeaderGap;
        for (int r = 0; r < def.Length; r++)
        {
            float x = Pad - size.x * 0.5f;
            float y = top - Unit * r - (Unit - Gap) * 0.5f;
            foreach (var key in def[r])
            {
                var w = key.Width * Unit;
                var keySize = new Vector2(w - Gap, Unit - Gap);
                AddKey(index++, key, new Vector2(x + keySize.x * 0.5f, y), keySize);
                x += w;
            }
        }

        RefreshLabels();
        LaserPointer.KeepSelectionRoot = canvasRect;
        CanvasRules.AddCustom(typeof(VRKeyboardPanel).FullName, KeyboardPlacement.Instance);
        go.SetActive(false);
        WorldCanvases.Track(canvas);
        MenuPoke.OwnPoke(canvas);
    }

    private void AddKey(int i, KeyDef key, Vector2 center, Vector2 size)
    {
        keys[i] = key;
        keyBounds[i] = new Rect(center - size * 0.5f, size);
        keyColors[i] = key.Kind == KeyKind.Done ? LookKit.Go : LookKit.Key;

        var face = LookKit.Plate(plate.transform, "Key", keyColors[i], key.Label(false));
        face.raycastTarget = true;
        Place(face.rectTransform, center, size);
        var button = face.gameObject.AddComponent<LookButton>();
        // No navigation, so pressing a key never moves the EventSystem selection off the input field.
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => Press(i, LaserPointer.PressLeft));

        var label = LookKit.Text(
            face.transform,
            "Label",
            null,
            key.Kind == KeyKind.Character ? 30f : 26f,
            LookKit.Cream,
            TextAlignmentOptions.Center
        );
        Place(label.rectTransform, Vector2.zero, size);
        keyPlates[i] = face;
        keyButtons[i] = button;
        keyLabels[i] = label;

        var sprite =
            key.Kind == KeyKind.Done ? DoneSprite
            : key.Kind == KeyKind.Cancel ? CancelSprite
            : null;
        if (sprite == null)
        {
            keyMarks[i] = [label];
            return;
        }
        var icon = LookKit.Icon(face.transform, sprite, null, LookKit.Cream, null);
        Place(icon.rectTransform, Vector2.zero, new Vector2(IconSize, IconSize));
        icons.Add((icon, label));
        keyMarks[i] = [label, icon.Image];
    }

    /// <summary>Icon and caption side by side in the middle of the key, or the caption alone there while the game has
    /// not loaded the sprite: the keyboard is built before the first scene.</summary>
    private void PlaceIcons()
    {
        foreach (var (icon, label) in icons)
        {
            icon.rectTransform.anchoredPosition = new Vector2(
                -(IconGap + label.preferredWidth) * 0.5f,
                0f
            );
            label.rectTransform.anchoredPosition = new Vector2(
                icon.HasSprite ? (IconSize + IconGap) * 0.5f : 0f,
                0f
            );
        }
    }

    /// <summary>
    /// The game's own font, so the keys match its menus: the focused field's, else the HUD prompt's. The keyboard is
    /// built at startup before any game UI exists, so the font is picked when it opens.
    /// </summary>
    private void UseGameFont(TMP_InputField input)
    {
        var source = input != null ? input.textComponent : null;
        var gui = GUIManager.instance;
        if (source == null && gui != null && gui.interactName != null)
            source = gui.interactName.GetComponentInChildren<TMP_Text>(true);
        var game = source != null ? source.font : null;
        if (game == null || game == font)
            return;
        font = game;
        title.font = game;
        preview.font = game;
        foreach (var label in keyLabels)
            label.font = game;
    }

    private static void Place(RectTransform rect, Vector2 center, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = center;
        rect.sizeDelta = size;
    }

    private void Update()
    {
        var rig = VRRig.Instance;
        if (!VRSession.Active || !UIWorldRuntime.Ready || rig == null || rig.Head == null)
        {
            if (open)
                Close(submitted: false);
            return;
        }

        WatchFocus(dialogDone == null);
        if (!open)
            return;

        if (title != null && flashKey >= 0 && Time.unscaledTime >= flashUntil)
        {
            Paint(flashKey, KeyColorFor(flashKey));
            flashKey = -1;
        }
        RefreshPreview();
        if (UIKeyboardFeature.Poke.Value)
        {
            Poke(rig, true);
            Poke(rig, false);
        }
    }

    /// <summary>Opens when an input field gains focus, closes when it loses it. The selection is looked up
    /// only when it changes. While a platform dialog owns the keyboard (<paramref name="act"/> false) the focus is
    /// still tracked, so the field that opened the dialog does not reopen the keyboard when it closes.</summary>
    private void WatchFocus(bool act)
    {
        var system = EventSystem.current;
        var selected = system != null ? system.currentSelectedGameObject : null;
        if (selected != lastSelected)
        {
            lastSelected = selected;
            candidate = selected != null ? selected.GetComponent<TMP_InputField>() : null;
        }

        var focused =
            candidate != null
            && candidate.isFocused
            && candidate.interactable
            && !candidate.readOnly
            && candidate.isActiveAndEnabled;
        if (act && !open)
        {
            if (focused && !wasFocused)
                Open(candidate, FieldTitle(candidate));
        }
        else if (act && (field == null || !field.isActiveAndEnabled || !field.isFocused))
            Close(submitted: false);
        wasFocused = focused;
    }

    private static string FieldTitle(TMP_InputField input)
    {
        var placeholder =
            input.placeholder != null ? input.placeholder.GetComponent<TMP_Text>() : null;
        return placeholder != null ? placeholder.text : string.Empty;
    }

    private void Open(TMP_InputField input, string heading)
    {
        var rig = VRRig.Instance;
        var head = rig.Head;
        var yaw = PanelMath.YawOf(head.forward.ToNumerics(), head.up.ToNumerics());
        var tilt = UIKeyboardFeature.Tilt.Value;
        var wanted = UIKeyboardFeature.Distance.Value;
        var offset = PanelMath.InFront(yaw, wanted, tilt).ToUnity();
        // Square to the sight line, then leaned back like a desk: hands resting below the sight line reach the
        // near rows without covering them, and the typed line on the far edge stays in view.
        PanelRotation = Quaternion.Euler(tilt + DeskTilt, yaw, 0f);
        // Rock nearer than that (a wall at your face) pulls it in along its sight lines, drawn on top at the floor.
        var size = canvasRect.sizeDelta;
        var half =
            0.5f
            * UIKeyboardFeature.Width.Value
            * new Vector2(1f, size.x >= 1f ? size.y / size.x : 0.5f);
        var depth = WorldCanvases.WallDepth(head.position, offset, PanelRotation, half);
        var (clear, onTop) = PanelMath.FitBeforeWall(wanted, depth);
        PanelScale = clear / wanted;
        PanelPosition = head.position + offset * PanelScale;
        OnTop.SetWall(canvasRect, onTop);
        HasPose = true;

        field = input;
        UseGameFont(input);
        shift = false;
        shown = null;
        open = true;
        title.text = heading ?? string.Empty;
        RefreshLabels();
        pokes[0].Reset();
        pokes[1].Reset();
        canvas.gameObject.SetActive(true);
        PlaceIcons();
        RefreshPreview();
    }

    private void Close(bool submitted)
    {
        if (!open)
            return;
        open = false;
        canvas.gameObject.SetActive(false);
        var done = dialogDone;
        var text = entry.Text;
        dialogDone = null;
        field = null;
        done?.Invoke(text, submitted);
    }

    /// <summary>A second dialog replaces the first, which the game then hears as aborted.</summary>
    private void CloseDialogOnly()
    {
        if (open && dialogDone != null)
            Close(submitted: false);
    }

    /// <summary>Presses key <paramref name="index"/>; false when it did nothing (closed, or a refused character).</summary>
    private bool Press(int index, bool left)
    {
        if (!open)
            return false;
        var key = keys[index];
        switch (key.Kind)
        {
            case KeyKind.Character:
                if (!Type(index, key.Output(shift), left))
                    return false;
                if (shift)
                {
                    shift = false;
                    RefreshLabels();
                }
                break;
            case KeyKind.Space:
                if (!Type(index, ' ', left))
                    return false;
                break;
            case KeyKind.Backspace:
                Erase();
                break;
            case KeyKind.Shift:
                shift = !shift;
                RefreshLabels();
                break;
            case KeyKind.Done:
                Finish();
                break;
            case KeyKind.Cancel:
                Dismiss();
                break;
        }
        Flash(index);
        return true;
    }

    /// <summary>Types <paramref name="c"/>; a key whose character the field rejects (full, or its own validation)
    /// refuses with the usual cue at that key instead of flashing as if it typed.</summary>
    private bool Type(int index, char c, bool left)
    {
        var before = field != null ? field.text : entry.Text;
        Insert(c);
        var after = field != null ? field.text : entry.Text;
        var reason = KeyRefusal.For(
            !string.Equals(before, after, StringComparison.Ordinal),
            after.Length,
            field != null ? field.characterLimit : entry.Limit
        );
        if (reason == DenyReason.None)
            return true;
        Affordance.DenyKept(
            left,
            keyPlates[index].transform.position,
            reason,
            default,
            reason == DenyReason.PackFull ? HintText.KeyFieldFull : HintText.KeyRejected
        );
        return false;
    }

    private void Insert(char c)
    {
        if (field == null)
        {
            entry.Insert(c);
            return;
        }
        keyEvent.keyCode = KeyCode.None;
        keyEvent.character = c;
        field.ProcessEvent(keyEvent);
        field.ForceLabelUpdate();
    }

    private void Erase()
    {
        if (field == null)
        {
            entry.Backspace();
            return;
        }
        keyEvent.keyCode = KeyCode.Backspace;
        keyEvent.character = '\0';
        field.ProcessEvent(keyEvent);
        field.ForceLabelUpdate();
    }

    /// <summary>Enter: what it does in the field (submit, then leave it), or the dialog's answer.</summary>
    private void Finish()
    {
        var input = field;
        if (input != null)
        {
            input.onSubmit?.Invoke(input.text);
            input.DeactivateInputField();
        }
        Close(submitted: true);
    }

    /// <summary>Cancel: leave the field, keeping what was typed, or abort the dialog.</summary>
    private void Dismiss()
    {
        if (field != null)
            field.DeactivateInputField();
        Close(submitted: false);
    }

    private void Poke(VRRig rig, bool left)
    {
        var aim = rig.Aim(left);
        var poke = pokes[left ? 0 : 1];
        if (aim == null || !VRInput.Hand(left).Tracked)
        {
            poke.Reset();
            return;
        }
        var local = canvasRect.InverseTransformPoint(Avatar.DrawnHands.PokeTip(rig, left));
        var scale = canvasRect.lossyScale.x;
        int hit = -1;
        for (int i = 0; i < keyBounds.Length; i++)
            if (keyBounds[i].Contains(new Vector2(local.x, local.y)))
            {
                hit = i;
                break;
            }
        // The panel faces away from the player, so "in front" is toward -Z. A refused key has its own deny buzz;
        // the TICK is for a key that took.
        if (
            poke.Update(-local.z * scale, hit >= 0)
            && hit >= 0
            && Press(hit, left)
            && UIKeyboardFeature.Haptics.Value > 0f
        )
            UIHaptics.Play(left, HapticVocabulary.Tick);
    }

    private void Flash(int index)
    {
        if (flashKey >= 0 && flashKey != index)
            Paint(flashKey, KeyColorFor(flashKey));
        flashKey = index;
        flashUntil = Time.unscaledTime + FlashSeconds;
        Paint(index, PressedColor);
    }

    /// <summary>Colours key <paramref name="index"/> with its label and icon, so they always read on it.</summary>
    private void Paint(int index, Color key) =>
        LookKit.Tint(keyButtons[index], keyPlates[index], key, LabelColorFor(key), keyMarks[index]);

    /// <summary>Navy on the cream pressed and shift-on keys, cream on the others.</summary>
    private static Color LabelColorFor(Color key) =>
        key == PressedColor || key == ShiftOnColor ? LookKit.Window : LookKit.Cream;

    /// <summary>The colours the first <paramref name="kind"/> key rests in now, for the self-test's contrast
    /// check.</summary>
    internal static bool TryKeyLook(KeyKind kind, out Color key, out Color label)
    {
        key = label = default;
        if (instance == null || instance.keys == null)
            return false;
        for (int i = 0; i < instance.keys.Length; i++)
            if (instance.keys[i].Kind == kind)
            {
                key = instance.keyButtons[i].colors.normalColor;
                label = instance.keyLabels[i].color;
                return true;
            }
        return false;
    }

    private Color KeyColorFor(int index) =>
        keys[index].Kind == KeyKind.Shift && shift ? ShiftOnColor : keyColors[index];

    private void RefreshLabels()
    {
        for (int i = 0; i < keys.Length; i++)
        {
            var label = keys[i].Label(shift);
            if (keyLabels[i].text != label)
                keyLabels[i].text = label;
            if (i != flashKey)
                Paint(i, KeyColorFor(i));
        }
    }

    private void RefreshPreview()
    {
        var text = field != null ? field.text : entry.Text;
        if (ReferenceEquals(text, shown))
            return;
        shown = text;
        preview.text = InputLine.Show(
            text,
            field != null && field.inputType == TMP_InputField.InputType.Password
        );
    }
}
