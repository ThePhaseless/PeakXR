using System.Globalization;
using PeakXR.Core;
using PeakXR.UI.Common;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;

namespace PeakXR.UI.Settings;

/// <summary>
/// The number pad beside a number box: a value typed with the laser or a fingertip in a few presses. A component of the
/// settings window's root, which builds the pad on its first use. Whoever scrolls the list, goes to a section, hides or
/// shows the window calls <see cref="Close"/>; a row that goes away takes the pad with it.
/// </summary>
internal sealed class NumberPad : MonoBehaviour
{
    private const float KeyWidth = 64f;
    private const float KeyHeight = 52f;
    private const float Gap = 5f;
    private const float Pad = 18f;
    private const float Rim = 4f;
    private const float NumberHeight = 46f;
    private const float RangeHeight = 40f;
    private const float Width = 3f * KeyWidth + 2f * Gap + 2f * Pad;
    private const float Height = 2f * Pad + NumberHeight + RangeHeight + 5f * KeyHeight + 4f * Gap;
    private const float SignSize = 24f;

    // To the number box, and to the window's edge, whose plate is crooked.
    private const float Away = 10f;
    private const float Edge = 24f;

    private CutPlate pad;
    private TextMeshProUGUI number,
        range,
        point;
    private LookButton first,
        pointKey,
        signKey,
        cancel,
        accept;
    private LookIcon check;
    private NumberControl owner;
    private NumberEntry entry;

    internal bool IsOpen { get; private set; }

    /// <summary>A click on a number box: opens its pad, or closes it.</summary>
    internal void Toggle(NumberControl control)
    {
        bool same = IsOpen && owner == control;
        Close();
        if (!same)
            Open(control);
    }

    internal void Open(NumberControl control)
    {
        Close();
        owner = control;
        entry = new NumberEntry(control.Scale, control.Value);
        bool built = pad == null;
        if (built)
            Build(control.Font);
        pad.gameObject.SetActive(true);
        pad.transform.SetAsLastSibling();
        IsOpen = true;

        range.text = control.Scale.Range;
        LookKit.Enable(pointKey, control.Scale.Decimals > 0, point);
        LayLastRow(control.Scale.Min < 0f);
        Place((RectTransform)control.Box.transform);
        Write();
        control.SetPadOpen(true);
        if (built)
            LookKit.FollowWall(pad.transform);
        if (SettingsList.GamepadFocus)
            first.Select();
    }

    internal void Close()
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        var events = EventSystem.current;
        var selected = events != null ? events.currentSelectedGameObject : null;
        bool held = selected != null && selected.transform.IsChildOf(pad.transform);
        pad.gameObject.SetActive(false);
        // Destroyed with its row, perhaps.
        if (owner == null)
            return;
        owner.SetPadOpen(false);
        if (held && SettingsList.GamepadFocus)
            owner.Box.Select();
    }

    private void LateUpdate()
    {
        if (IsOpen && (owner == null || !owner.isActiveAndEnabled))
            Close();
    }

    private void Build(TMP_FontAsset font)
    {
        // It can lie over choice buttons of its own colour, so a darker plate shows its edge. That one takes the laser
        // and the fingertip, so the rows under the pad do not.
        pad = LookKit.Plate(transform, "Number pad", LookKit.Side, "pad/edge");
        pad.raycastTarget = true;
        var inside = LookKit.Plate(pad.transform, "Inside", LookKit.KeyDim, "pad");
        UIBuild.Stretch(inside.rectTransform, Rim);
        var parent = inside.transform;

        const float inner = Width - 2f * Pad;
        number = LookKit.Text(
            parent,
            "Number",
            font,
            32f,
            LookKit.Cream,
            TextAlignmentOptions.Left
        );
        SettingRow.Put(number.rectTransform, Pad, Pad, inner, NumberHeight);
        range = LookKit.Text(
            parent,
            "Range",
            font,
            SettingsWindowLayout.Small,
            LookKit.Soft,
            TextAlignmentOptions.Left
        );
        SettingRow.Put(range.rectTransform, Pad, Pad + NumberHeight, inner, RangeHeight);

        for (int i = 0; i < 9; i++)
        {
            int digit = i + 1;
            var (key, _) = TextKey(parent, font, digit, i / 3, i % 3);
            if (i == 0)
                first = key;
        }
        (pointKey, point) = Key(parent, font, ".", 3, 0, () => Press(entry.Point()));
        TextKey(parent, font, 0, 3, 1);
        var (delete, deletePlate) = RowControl.PlateButton(
            parent,
            "Delete",
            "pad/delete",
            () => Press(entry.Delete())
        );
        PutKey(deletePlate.rectTransform, 3, 2);
        SignOn(delete, deletePlate, SignKind.Delete);

        CutPlate plate;
        (signKey, plate) = RowControl.PlateButton(
            parent,
            "Sign",
            "pad/sign",
            () => Press(entry.Sign())
        );
        SignOn(signKey, plate, SignKind.PlusMinus);
        (cancel, plate) = RowControl.PlateButton(parent, "Cancel", "pad/cancel", Close);
        IconOn(cancel, plate, "PipX", LookKit.PadKey);
        (accept, plate) = RowControl.PlateButton(parent, "Accept", "pad/accept", Accept);
        check = IconOn(accept, plate, "Check", LookKit.Go);
    }

    private (LookButton Button, TextMeshProUGUI Caption) TextKey(
        Transform parent,
        TMP_FontAsset font,
        int digit,
        int row,
        int column
    ) =>
        Key(
            parent,
            font,
            digit.ToString(CultureInfo.InvariantCulture),
            row,
            column,
            () => Press(entry.Digit(digit))
        );

    private static (LookButton Button, TextMeshProUGUI Caption) Key(
        Transform parent,
        TMP_FontAsset font,
        string caption,
        int row,
        int column,
        UnityAction click
    )
    {
        var (button, plate) = RowControl.PlateButton(
            parent,
            "Key " + caption,
            "pad/" + caption,
            click
        );
        PutKey(plate.rectTransform, row, column);
        var text = LookKit.Text(
            plate.transform,
            "Caption",
            font,
            30f,
            LookKit.Cream,
            TextAlignmentOptions.Center
        );
        UIBuild.Stretch(text.rectTransform);
        text.text = caption;
        LookKit.Tint(button, plate, LookKit.PadKey, LookKit.Cream, text);
        return (button, text);
    }

    private static void SignOn(LookButton button, CutPlate plate, SignKind kind)
    {
        var sign = Sign.Add(plate.transform, kind, LookKit.Cream);
        sign.rectTransform.sizeDelta = new Vector2(SignSize, SignSize);
        LookKit.Tint(button, plate, LookKit.PadKey, LookKit.Cream, sign);
    }

    private static LookIcon IconOn(LookButton button, CutPlate plate, string sprite, Color box)
    {
        var icon = LookKit.Icon(plate.transform, sprite, null, LookKit.Cream, null);
        icon.rectTransform.sizeDelta = new Vector2(SignSize, SignSize);
        LookKit.Tint(button, plate, box, LookKit.Cream, icon.Image);
        return icon;
    }

    private static void PutKey(RectTransform rect, int row, int column) =>
        SettingRow.Put(rect, Pad + column * (KeyWidth + Gap), Top(row), KeyWidth, KeyHeight);

    private static float Top(int row) => Pad + NumberHeight + RangeHeight + row * (KeyHeight + Gap);

    /// <summary>Cancel and accept share the last row, with the sign key where the range goes under 0.</summary>
    private void LayLastRow(bool sign)
    {
        signKey.gameObject.SetActive(sign);
        if (sign)
            PutKey((RectTransform)signKey.transform, 4, 0);
        int keys = sign ? 3 : 2;
        const float inner = Width - 2f * Pad;
        float width = (inner - (keys - 1) * Gap) / keys;
        float x = Pad + (keys - 2) * (width + Gap);
        SettingRow.Put((RectTransform)cancel.transform, x, Top(4), width, KeyHeight);
        SettingRow.Put((RectTransform)accept.transform, x + width + Gap, Top(4), width, KeyHeight);
    }

    /// <summary>Left of the number box, its top a little over it, inside the window.</summary>
    private void Place(RectTransform box)
    {
        var window = ((RectTransform)transform).rect;
        var corner = transform.InverseTransformPoint(
            box.TransformPoint(new Vector3(box.rect.xMin, box.rect.yMax))
        );
        const float width = Width + 2f * Rim,
            height = Height + 2f * Rim;
        float x = Mathf.Max(corner.x - Away - width - window.xMin, Edge),
            y = Mathf.Clamp(
                window.yMax - corner.y - KeyHeight,
                Edge,
                Mathf.Max(Edge, window.height - Edge - height)
            );
        SettingRow.Put(pad.rectTransform, x, y, width, height);
    }

    /// <summary>A key that did not count is refused, never dropped in silence.</summary>
    private void Press(bool counted)
    {
        if (counted)
            Write();
        else
            RowControl.Refuse(pad.transform);
    }

    private void Write()
    {
        bool good = entry.TryValue(out _);
        number.text = entry.Text;
        number.color = good ? LookKit.Cream : LookKit.Warn;
        LookKit.Enable(accept, good, check.Image);
    }

    private void Accept()
    {
        if (!entry.TryValue(out float value))
            return;
        var control = owner;
        Close();
        if (control != null)
            control.Take(value);
    }
}
