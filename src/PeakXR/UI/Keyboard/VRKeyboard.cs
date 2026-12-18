using System;
using Peak.UI.SettingsMenu;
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

    /// <summary>Corner radius of the game's settings boxes (their ProceduralImage <c>UniformModifier</c>), canvas px.</summary>
    private const float GameBoxCorner = 10f;
    private const float Pad = 24f;
    private const float HeaderHeight = 96f;
    private const float FlashSeconds = 0.12f;
    private const int SortingOrder = DrawOrder.Keyboard;

    /// <summary>Degrees the keyboard leans back past square to the eye, so it lies like a desk.</summary>
    internal const float DeskTilt = 30f;

    // The game's settings palette (SettingsColors): navy keys with cream labels, darker navy for the special keys,
    // and a pressed or shift-on key inverted to cream with a navy label, as the game draws a selected row.
    private static readonly Color KeyColor = Opaque(SettingsColors.BoxColor);
    private static readonly Color SpecialColor = Opaque(SettingsColors.BoxColor * 0.75f);
    private static readonly Color DoneColor = new(0.17f, 0.4f, 0.26f, 1f);
    private static readonly Color ShiftOnColor = SettingsColors.TextDefaultColor;
    private static readonly Color PressedColor = SettingsColors.TextDefaultColor;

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
    private TextMeshProUGUI title;
    private TextMeshProUGUI preview;
    private KeyDef[] keys;
    private Rect[] keyBounds;
    private Image[] keyImages;
    private TextMeshProUGUI[] keyLabels;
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
                world = instance.keyImages[i].transform.position;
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
        float widest = 0f;
        foreach (var row in def)
        {
            float w = 0f;
            foreach (var k in row)
                w += k.Width;
            widest = Mathf.Max(widest, w);
        }
        var size = new Vector2(
            widest * Unit + Pad * 2f,
            def.Length * Unit + HeaderHeight + Pad * 2f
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

        // Invisible: the keys float on their own, but a ray between two keys still lands on the keyboard
        // instead of clicking the menu behind it and dropping the input focus. Its mesh stays batched (no
        // transparent culling) so GraphicRaycaster still sees it (depth != -1).
        var background = Panel(canvasRect, "Background", Vector2.zero, size, Color.clear);
        background.canvasRenderer.cullTransparentMesh = false;
        title = Label(
            canvasRect,
            "Title",
            26,
            TextAlignmentOptions.TopLeft,
            new Color(1f, 1f, 1f, 0.6f)
        );
        Place(
            title.rectTransform,
            new Vector2(0f, size.y * 0.5f - Pad - 18f),
            new Vector2(size.x - Pad * 2f, 36f)
        );
        preview = Label(canvasRect, "Preview", 34, TextAlignmentOptions.Left, Color.white);
        Place(
            preview.rectTransform,
            new Vector2(0f, size.y * 0.5f - Pad - 62f),
            new Vector2(size.x - Pad * 2f, 48f)
        );
        // The input line itself: a thin rule under the typed text, so even an empty field shows where text goes.
        var rule = Panel(
            canvasRect,
            "InputLine",
            new Vector2(0f, size.y * 0.5f - Pad - 88f),
            new Vector2(size.x - Pad * 2f, 3f),
            new Color(1f, 1f, 1f, 0.5f)
        );
        rule.raycastTarget = false;

        var count = 0;
        foreach (var row in def)
            count += row.Length;
        keys = new KeyDef[count];
        keyBounds = new Rect[count];
        keyImages = new Image[count];
        keyLabels = new TextMeshProUGUI[count];
        keyColors = new Color[count];

        int index = 0;
        float top = size.y * 0.5f - Pad - HeaderHeight;
        for (int r = 0; r < def.Length; r++)
        {
            float rowWidth = 0f;
            foreach (var k in def[r])
                rowWidth += k.Width;
            float x = -rowWidth * Unit * 0.5f;
            float y = top - Unit * (r + 0.5f);
            foreach (var key in def[r])
            {
                var w = key.Width * Unit;
                var center = new Vector2(x + w * 0.5f, y);
                var keySize = new Vector2(w - Gap, Unit - Gap);
                int i = index++;
                keys[i] = key;
                keyBounds[i] = new Rect(center - keySize * 0.5f, keySize);
                keyColors[i] =
                    key.Kind == KeyKind.Character || key.Kind == KeyKind.Space ? KeyColor
                    : key.Kind == KeyKind.Done ? DoneColor
                    : SpecialColor;

                var image = Panel(canvasRect, "Key", center, keySize, keyColors[i]);
                // Rounded like the game's settings boxes (ProceduralImage radius 10), not a hard square.
                image.sprite = BackplateView.PlateSprite();
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = MenuBackplate.CornerPixels / GameBoxCorner;
                var button = image.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                // No navigation, so pressing a key never moves the EventSystem selection off the input field.
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                var colors = button.colors;
                colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
                colors.pressedColor = new Color(1.6f, 1.6f, 1.8f, 1f);
                button.colors = colors;
                button.onClick.AddListener(() => Press(i, LaserPointer.PressLeft));

                var label = Label(
                    image.rectTransform,
                    "Label",
                    30,
                    TextAlignmentOptions.Center,
                    SettingsColors.TextDefaultColor
                );
                label.raycastTarget = false;
                Place(label.rectTransform, Vector2.zero, keySize);
                keyImages[i] = image;
                keyLabels[i] = label;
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
        // Heading and typed text sit on nothing: an outline keeps them readable against the world.
        TextHalo.Apply(title);
        TextHalo.Apply(preview);
    }

    private static Image Panel(
        RectTransform parent,
        string name,
        Vector2 center,
        Vector2 size,
        Color color
    )
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        Place(rect, center, size);
        var image = go.GetComponent<Image>();
        image.color = color;
        return image;
    }

    private static TextMeshProUGUI Label(
        RectTransform parent,
        string name,
        float fontSize,
        TextAlignmentOptions alignment,
        Color color
    )
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var text = go.AddComponent<TextMeshProUGUI>();
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = color;
        // Typed text is shown as typed: a '<' is not a tag.
        text.richText = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Overflow;
        text.raycastTarget = false;
        return text;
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
        Affordance.DenyKept(left, keyImages[index].transform.position, reason);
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

    /// <summary>Done: what Enter does in the field (submit, then leave it), or the dialog's answer.</summary>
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

    /// <summary>Close: leave the field, keeping what was typed, or abort the dialog.</summary>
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

    /// <summary>Colours key <paramref name="index"/> and its label together, so the label always reads on it.</summary>
    private void Paint(int index, Color key)
    {
        keyImages[index].color = key;
        keyLabels[index].color = LabelColorFor(key);
    }

    /// <summary>Navy on the cream pressed and shift-on keys, cream on the navy ones.</summary>
    private static Color LabelColorFor(Color key) =>
        key == PressedColor || key == ShiftOnColor
            ? SettingsColors.TextSelectedColor
            : SettingsColors.TextDefaultColor;

    private static Color Opaque(Color c) => new(c.r, c.g, c.b, 1f);

    /// <summary>The colours the first <paramref name="kind"/> key is drawn in now, for the self-test's contrast
    /// check.</summary>
    internal static bool TryKeyLook(KeyKind kind, out Color key, out Color label)
    {
        key = label = default;
        if (instance == null || instance.keys == null)
            return false;
        for (int i = 0; i < instance.keys.Length; i++)
            if (instance.keys[i].Kind == kind)
            {
                key = instance.keyImages[i].color;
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
