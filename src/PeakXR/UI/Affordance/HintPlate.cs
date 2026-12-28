using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Common;
using TMPro;
using UnityEngine;
using NVector2 = System.Numerics.Vector2;

namespace PeakXR.UI.Affordances;

/// <summary>
/// One hint plate in the world: a crooked plate whose pointer is part of its outline, a title, and under it either up to
/// four how rows (a cream key cap and a text) or the progress bar. <see cref="HintLayout"/> sizes and places all of it;
/// <see cref="HintPlates"/> says what it reads and where it stands. Nothing is laid out while the text stays the same.
/// </summary>
internal sealed class HintPlate
{
    private static readonly Color HowColor = ToColor(HintLook.How);
    private static readonly Color RefusedHowColor = ToColor(HintLook.RefusedHow);
    private static readonly Color RefusedColor = ToColor(HintLook.Refused);

    private readonly RectTransform root;
    private readonly Canvas canvas;
    private readonly CanvasGroup group;
    private readonly CutPlate plate;
    private readonly TextMeshProUGUI title;
    private readonly CutPlate[] keys = new CutPlate[HintLine.MaxRows];
    private readonly TextMeshProUGUI[] keyTexts = new TextMeshProUGUI[HintLine.MaxRows];
    private readonly TextMeshProUGUI[] texts = new TextMeshProUGUI[HintLine.MaxRows];
    private readonly LookBar bar;

    private readonly HintLayout layout = new();
    private readonly HintLine[] lines = new HintLine[HintLine.MaxRows];
    private readonly NVector2[] keySizes = new NVector2[HintLine.MaxRows];
    private readonly NVector2[] textSizes = new NVector2[HintLine.MaxRows];
    private readonly Vector2[] middles = new Vector2[HintLine.MaxRows];
    private string text;
    private bool withBar;
    private int rows;
    private float alpha;
    private bool hidden;

    internal HintPlate(Transform parent, HintSlot slot, bool refused, TMP_FontAsset font)
    {
        var go = new GameObject($"PeakXR_Hint{slot}", typeof(RectTransform), typeof(Canvas));
        root = (RectTransform)go.transform;
        root.SetParent(parent, false);
        canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = refused ? DrawOrder.Refusal : DrawOrder.Hint;
        canvas.enabled = false;
        group = go.AddComponent<CanvasGroup>();

        plate = Cut(root, "Plate", refused ? RefusedColor : LookKit.Window, HintLook.PlatePart);
        // Cut smaller than drawn, or a wide plate would get a window's deep edge (HintLook.CutScale).
        plate.rectTransform.localScale = new Vector3(HintLook.CutScale, HintLook.CutScale, 1f);
        title = Text(root, "Title", HintLook.TitlePixels, LookKit.Cream);
        for (int i = 0; i < HintLine.MaxRows; i++)
        {
            keys[i] = Cut(root, "Key", LookKit.Cream, HintLook.KeyPart + i);
            keyTexts[i] = Text(keys[i].transform, "Text", HintLook.HowPixels, LookKit.Window);
            texts[i] = Text(root, "How", HintLook.HowPixels, refused ? RefusedHowColor : HowColor);
        }
        bar = UIBuild.Child<LookBar>(root, "Bar");
        bar.Seed = HintLook.Seed(slot, HintLook.BarPart);
        bar.Frame = HintLook.BarFrame;

        CutPlate Cut(Transform under, string name, Color color, int part)
        {
            var cut = UIBuild.Child<CutPlate>(under, name);
            cut.color = color;
            cut.Seed = HintLook.Seed(slot, part);
            return cut;
        }

        TextMeshProUGUI Text(Transform under, string name, float size, Color color)
        {
            var made = LookKit.Text(under, name, font, size, color, TextAlignmentOptions.Center);
            made.textWrappingMode = TextWrappingModes.Normal;
            return made;
        }
    }

    /// <summary>The plate without its pointer, in canvas pixels.</summary>
    internal Vector2 Size => U(layout.Size);
    internal Vector3 Centre => root.position;
    internal TMP_Text Title => title;
    internal string Text => text;

    /// <summary>Opacity as drawn; 0 while it is not.</summary>
    internal float Alpha
    {
        get => alpha;
        set
        {
            alpha = value;
            group.alpha = value;
            Draw();
        }
    }

    /// <summary>Kept out of the eyes while all else goes on (the self-test's pixel read).</summary>
    internal bool Hidden
    {
        get => hidden;
        set
        {
            hidden = value;
            Draw();
        }
    }

    internal void SetFont(TMP_FontAsset font)
    {
        title.font = font;
        for (int i = 0; i < HintLine.MaxRows; i++)
            keyTexts[i].font = texts[i].font = font;
        text = null;
    }

    /// <summary>What it reads; a bar of 0 or more stands in place of the how rows. Lays out only when the text is another
    /// instance or the bar comes or goes.</summary>
    internal void Set(string line, float progress)
    {
        bool barNow = progress >= 0f;
        if (!ReferenceEquals(line, text) || barNow != withBar)
        {
            text = line;
            withBar = barNow;
            LayOut();
        }
        if (barNow)
            bar.Set(progress);
    }

    /// <summary>Stands it at <paramref name="position"/>, its pointer on <paramref name="side"/>.</summary>
    internal void Pose(Vector3 position, Quaternion rotation, float metersPerPixel, HintSide side)
    {
        root.SetPositionAndRotation(position, rotation);
        root.localScale = new Vector3(metersPerPixel, metersPerPixel, metersPerPixel);
        if (side == HintSide.None)
            plate.NoPoint();
        else
            plate.Point(
                U(layout.Tip(side)) / HintLook.CutScale,
                HintLook.PointerWidth / HintLook.CutScale
            );
    }

    private void Draw()
    {
        bool on = alpha > 0.001f && !hidden;
        if (canvas.enabled != on)
            canvas.enabled = on;
    }

    private void LayOut()
    {
        // The game writes its prompts in small letters; the first line stands here beside our own titles.
        title.text = SettingText.Capital(
            HintLine.Split(text, lines, out int count),
            LocalizedText.CURRENT_LANGUAGE == LocalizedText.Language.Turkish
        );
        rows = withBar ? 0 : count;
        var titleSize = Measure(title, HintLook.MaxWidth, out var titleMiddle);
        for (int i = 0; i < HintLine.MaxRows; i++)
        {
            bool on = i < rows;
            bool key = on && lines[i].Key != null;
            bool how = on && lines[i].Text.Length > 0;
            keys[i].gameObject.SetActive(key);
            texts[i].gameObject.SetActive(how);
            keySizes[i] = textSizes[i] = NVector2.Zero;
            if (key)
            {
                keyTexts[i].text = lines[i].Key;
                // Here, not once: a new font (another scene's HUD) comes with its plain material.
                LookKit.Ink(keyTexts[i], LookKit.Window);
                keySizes[i] = Measure(keyTexts[i], HintLook.MaxWidth, out var keyMiddle);
                keyTexts[i].rectTransform.anchoredPosition = -keyMiddle;
            }
            if (how)
            {
                texts[i].text = lines[i].Text;
                textSizes[i] = Measure(
                    texts[i],
                    HintLayout.TextWidth(keySizes[i].X),
                    out middles[i]
                );
            }
        }
        if (withBar)
            layout.WithBar(titleSize);
        else
            layout.WithRows(titleSize, keySizes, textSizes, rows);

        plate.rectTransform.sizeDelta = Size / HintLook.CutScale;
        title.rectTransform.anchoredPosition = U(layout.Title) - titleMiddle;
        for (int i = 0; i < rows; i++)
        {
            keys[i].rectTransform.anchoredPosition = U(layout.Keys[i]);
            keys[i].rectTransform.sizeDelta = U(layout.KeySizes[i]);
            texts[i].rectTransform.anchoredPosition = U(layout.Texts[i]) - middles[i];
        }
        bar.gameObject.SetActive(withBar);
        if (withBar)
        {
            bar.rectTransform.anchoredPosition = U(layout.Bar);
            bar.rectTransform.sizeDelta = U(layout.BarSize);
        }
        // Again on every new text: a letter from a fallback font adds a graphic of its own.
        OnTop.Set(root, true);
    }

    /// <summary>Wraps <paramref name="t"/> at <paramref name="width"/> and measures the lines that came out; their
    /// <paramref name="middle"/> is off the rect's. Its rect keeps the full width, so the drawn text wraps as the
    /// measured one did.</summary>
    private static NVector2 Measure(TMP_Text t, float width, out Vector2 middle)
    {
        t.rectTransform.sizeDelta = new Vector2(width, HintLook.TitlePixels);
        t.ForceMeshUpdate(ignoreActiveState: true);
        var block = Block(t);
        middle = new Vector2(0f, block.center.y);
        return new NVector2(block.size.x, block.size.y);
    }

    /// <summary>What the eye takes as the text (<see cref="HintLayout.TextHeight"/>), in its own space.</summary>
    private static Bounds Block(TMP_Text t)
    {
        var bounds = t.textBounds;
        var info = t.textInfo;
        if (info.lineCount == 0)
            return bounds;
        var face = t.font.faceInfo;
        float height = HintLayout.TextHeight(
            info.lineInfo[0].baseline,
            info.lineInfo[info.lineCount - 1].baseline,
            face.capLine * face.scale * t.fontSize / face.pointSize,
            out float middle
        );
        return new Bounds(new Vector3(bounds.center.x, middle), new Vector3(bounds.size.x, height));
    }

    // ------------------------------------------------ self-test

    /// <summary>Em heights and width in degrees of the view, and the room between the content and the plate's drawn edge
    /// in canvas pixels.</summary>
    internal void Look(
        Vector3 eye,
        out float titleDegrees,
        out float howDegrees,
        out Vector2 degrees,
        out HintMargins margins
    )
    {
        float perPixel = root.lossyScale.y;
        float distance = Vector3.Distance(eye, root.position);
        titleDegrees = ReadableText.Degrees(title.fontSize * perPixel, distance);
        howDegrees = rows > 0 ? ReadableText.Degrees(texts[0].fontSize * perPixel, distance) : 0f;
        degrees = new Vector2(
            ReadableText.Degrees(Size.x * perPixel, distance),
            ReadableText.Degrees(Size.y * perPixel, distance)
        );
        margins = Margins();
    }

    /// <summary>Every key cap in use has the heavier letters of <see cref="LookKit.Ink"/>.</summary>
    internal bool KeysInked
    {
        get
        {
            for (int i = 0; i < rows; i++)
                if (
                    keys[i].gameObject.activeSelf
                    && keyTexts[i].fontSharedMaterial == keyTexts[i].font.material
                )
                    return false;
            return true;
        }
    }

    internal int Builds => plate.Builds;
    internal int Seed => plate.Seed;

    /// <summary>Measured from what is drawn, not from the layout's own numbers.</summary>
    private HintMargins Margins()
    {
        var low = new Vector2(float.MaxValue, float.MaxValue);
        var high = -low;
        Add(title.rectTransform, Block(title));
        for (int i = 0; i < rows; i++)
        {
            if (keys[i].gameObject.activeSelf)
                Add(
                    keys[i].rectTransform,
                    new Bounds(Vector3.zero, keys[i].rectTransform.rect.size)
                );
            if (texts[i].gameObject.activeSelf)
                Add(texts[i].rectTransform, Block(texts[i]));
        }
        if (withBar)
            Add(bar.rectTransform, new Bounds(Vector3.zero, bar.rectTransform.rect.size));
        var found = new HintMargins
        {
            Left = float.MaxValue,
            Right = float.MaxValue,
            Top = float.MaxValue,
            Bottom = float.MaxValue,
        };
        var outline = new List<Vector2>();
        plate.Outline(outline);
        foreach (var point in outline)
        {
            var p = point * HintLook.CutScale;
            if (p.y > low.y && p.y < high.y)
            {
                if (p.x < 0f)
                    found.Left = Mathf.Min(found.Left, low.x - p.x);
                else
                    found.Right = Mathf.Min(found.Right, p.x - high.x);
            }
            if (p.x > low.x && p.x < high.x)
            {
                if (p.y < 0f)
                    found.Bottom = Mathf.Min(found.Bottom, low.y - p.y);
                else
                    found.Top = Mathf.Min(found.Top, p.y - high.y);
            }
        }
        return found;

        void Add(RectTransform rect, Bounds bounds)
        {
            var at = rect.anchoredPosition;
            low = Vector2.Min(low, at + (Vector2)bounds.min);
            high = Vector2.Max(high, at + (Vector2)bounds.max);
        }
    }

    private static Vector2 U(NVector2 v) => new(v.X, v.Y);

    private static Color ToColor(System.Numerics.Vector3 c) => new(c.X, c.Y, c.Z, 1f);
}

/// <summary>Room between a plate's content and its drawn edge, canvas pixels.</summary>
internal struct HintMargins
{
    public float Left,
        Right,
        Top,
        Bottom;

    public readonly float Least => Mathf.Min(Mathf.Min(Left, Right), Mathf.Min(Top, Bottom));

    /// <summary>The larger difference between two opposite sides.</summary>
    public readonly float Uneven => Mathf.Max(Mathf.Abs(Left - Right), Mathf.Abs(Top - Bottom));
}
