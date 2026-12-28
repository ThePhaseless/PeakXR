using System;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Controllers;
using PeakXR.UI.Settings;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Guide;

/// <summary>
/// A board on the training island: at a station the lesson's steps with a bar, and its tips once they are done; at the
/// campfire the lessons, ticked when done. It stands in the world, sized by <c>UI.TextScale</c> when it is made, and keeps
/// that size: the room for the longest sentence and for the tips is there from the start, so no step changes its outline.
/// Its bottom edge and the edge toward the station's things stay put, so a larger one grows up and away from them, and
/// the touch orbs below it stay in reach. Under each orb stands a small plate with its word.
/// </summary>
internal sealed class LessonBoard
{
    /// <summary>Metres per unit at text size 1: the small text is 1.37 degrees tall from the standing spot.</summary>
    private const float Unit = 0.0024f;
    private const float Width = 330f;
    private const float Bottom = 0.92f;

    /// <summary>Between the crooked edge's deepest point and the content.</summary>
    private const float Pad = 15f;
    private const float Gap = 9f;
    private const float TitleSize = 23f;
    private const float TextSize = 16f;
    private const float Row = 23f;
    private const float Indent = Row + 10f;
    private const float BarHeight = 22f;

    private const float OrbDown = 0.08f;
    private const float OrbForward = 0.06f;
    private const float OrbsApart = 0.5f;
    private static readonly Vector2 WordPlate = new(92f, 34f);

    /// <summary>A finished step's name, and the ring of one to come.</summary>
    private static readonly Color FinishedText = new Color32(0xae, 0xbb, 0xda, 0xff);
    private static readonly Color DullRing = new Color32(0x53, 0x65, 0x8f, 0xff);

    private readonly string id;
    private readonly RectTransform root;
    private readonly TMP_FontAsset font;
    private readonly float inset;
    private readonly float reserved;
    private readonly string[] sentences;
    private readonly List<(StepRing Ring, LookIcon Tick, TextMeshProUGUI Name)> rows = new();

    /// <summary>Beside each step's name how often it was done; null for one that is done once.</summary>
    private readonly TextMeshProUGUI[] counts;
    private readonly float countWidth;
    private readonly List<TextMeshProUGUI> tips = new();
    private readonly TextMeshProUGUI sentence;
    private readonly float firstRow;
    private readonly GameObject skipWord;
    private float shown = -1f;
    private bool fromBehind;

    /// <summary>The chevron; null at the campfire.</summary>
    internal TouchOrb Skip { get; }

    /// <summary>The cross: ends the lesson, or leaves the island at the campfire.</summary>
    internal TouchOrb Cross { get; }

    internal CutPlate Plate { get; }

    /// <summary>Null at the campfire.</summary>
    internal LookBar Bar { get; }

    /// <summary>The small plates under the orbs.</summary>
    internal List<CutPlate> Words { get; } = new();

    /// <summary>The bar's value, for the self-test.</summary>
    internal float Shown => shown;

    internal bool TipsShown { get; private set; }

    internal float Scale => root.localScale.x / Unit;

    /// <summary>A lesson's board at its station. <paramref name="shortfall"/> leads its tips
    /// (<see cref="LessonStation.Shortfall"/>).</summary>
    internal LessonBoard(Lesson lesson, string shortfall, Transform parent)
        : this(
            lesson.Id.ToString(),
            TrainingIsland.Board(lesson.Id),
            parent,
            Loc.Text("PEAKXR_TRAINING_" + lesson.Id, lesson.Name),
            Names(lesson),
            Sentences(lesson),
            Tips(lesson, shortfall)
        )
    {
        Bar = UIBuild.Child<LookBar>(Plate.transform, "Bar");
        Bar.Seed = CutShape.Seed("training.bar." + id);
        SettingRow.Put(
            Bar.rectTransform,
            inset,
            root.sizeDelta.y - inset - BarHeight,
            Width - 2f * inset,
            BarHeight
        );
        Skip = Orb(cross: false, -OrbsApart / 2f, "SKIP", LessonTable.Skip);
        skipWord = Words[0].gameObject;
        Cross = Orb(cross: true, OrbsApart / 2f, "END", LessonTable.EndLesson);
        counts = new TextMeshProUGUI[lesson.Steps.Count];
        for (int i = 0; i < counts.Length; i++)
        {
            int times = lesson.Steps[i].Times;
            if (times <= 1)
                continue;
            counts[i] = Text("Count", TextSize, LookKit.Soft);
            counts[i].alignment = TextAlignmentOptions.Right;
            for (int done = times; done >= 0; done--)
            {
                Count(i, done, times);
                countWidth = Mathf.Max(countWidth, Mathf.Ceil(counts[i].preferredWidth));
            }
        }
        Show(0);
        Progress(0f);
    }

    /// <summary>The board at the campfire: which lessons there are, and which were done in this visit.</summary>
    internal LessonBoard(
        IReadOnlyList<LessonId> lessons,
        ICollection<LessonId> done,
        Transform parent
    )
        : this(
            "Campfire",
            IslandBuild.CampBoard,
            parent,
            Loc.Text("PEAKXR_TRAINING_ISLAND", LessonTable.Island),
            Names(lessons),
            new[] { Loc.Text("PEAKXR_TRAINING_NEW", LessonTable.NewHere) },
            Array.Empty<string>()
        )
    {
        Cross = Orb(cross: true, 0f, "LEAVE", LessonTable.Leave);
        // The sentence under the last name, and no name is the current one.
        Show(rows.Count - 1);
        for (int i = 0; i < rows.Count; i++)
            if (done.Contains(lessons[i]))
                Finish(i);
            else
                Paint(rows[i], DullRing, LookKit.Cream, tick: false);
    }

    private LessonBoard(
        string id,
        IslandSpot spot,
        Transform parent,
        string title,
        string[] names,
        string[] sentences,
        string[] tipTexts
    )
    {
        this.id = id;
        this.sentences = sentences;
        font = IslandBuild.Font();
        var go = new GameObject("PeakXR_TrainingBoard " + id, typeof(RectTransform));
        root = (RectTransform)go.transform;
        root.SetParent(parent, false);
        GuideStage.WorldSign(go);
        Plate = LookKit.Plate(root, "Plate", LookKit.Window, "training.board." + id);
        UIBuild.Stretch(Plate.rectTransform);

        // The margin is the same for every height a board can have.
        inset = CutShape.Margin(Width, Width) + Pad;
        float content = Width - 2f * inset;
        var heading = Text("Title", TitleSize, LookKit.Yellow);
        heading.text = title;
        float line = Tall(heading, title, content);
        SettingRow.Put(heading.rectTransform, inset, inset, content, line);
        firstRow = inset + line + Gap / 2f;

        sentence = Text("Sentence", TextSize, LookKit.Soft, wrap: true);
        reserved = sentence.GetPreferredValues("x\nx", content - Indent, float.PositiveInfinity).y;
        foreach (var words in sentences)
            reserved = Mathf.Max(reserved, Tall(sentence, words, content - Indent));
        foreach (var name in names)
        {
            var ring = UIBuild.Child<StepRing>(Plate.transform, "Ring");
            var tick = LookKit.Icon(ring.transform, "Check", null, LookKit.Cream, font);
            UIBuild.Stretch(tick.rectTransform, 5f);
            var step = Text("Step", TextSize, LookKit.Cream);
            step.text = name;
            rows.Add((ring, tick, step));
        }
        float steps = names.Length * (Row + Gap) + reserved;

        float tall = 0f;
        foreach (var words in tipTexts)
        {
            var tip = Text("Tip", TextSize, LookKit.Cream, wrap: true);
            tip.text = words;
            float height = Tall(tip, words, content);
            SettingRow.Put(tip.rectTransform, inset, firstRow + tall, content, height);
            tip.gameObject.SetActive(false);
            tips.Add(tip);
            tall += height + Gap;
        }

        // The campfire's board has no tips and no bar.
        float bar = tipTexts.Length > 0 ? Gap + BarHeight : 0f;
        float scale = Unit * ReadableText.Scale(UIWorldFeature.Settings?.TextScale.Value ?? 1f);
        root.pivot = Vector2.zero;
        root.sizeDelta = new Vector2(Width, firstRow + Mathf.Max(steps, tall - Gap) + bar + inset);
        root.localScale = Vector3.one * scale;
        var turn = Quaternion.Euler(0f, spot.Yaw + 180f, 0f);
        root.SetPositionAndRotation(
            IslandBuild.World(spot)
                + Vector3.up * Bottom
                + turn * Vector3.left * (Width * Unit / 2f),
            turn
        );
    }

    private static string[] Names(Lesson lesson)
    {
        var names = new string[lesson.Steps.Count];
        for (int i = 0; i < names.Length; i++)
            names[i] = Loc.Text(
                "PEAKXR_TRAINING_STEP_" + lesson.Steps[i].Id,
                lesson.Steps[i].Title
            );
        return names;
    }

    private static string[] Names(IReadOnlyList<LessonId> lessons)
    {
        var names = new string[lessons.Count];
        for (int i = 0; i < names.Length; i++)
            names[i] = Loc.Text("PEAKXR_TRAINING_" + lessons[i], LessonTable.Get(lessons[i]).Name);
        return names;
    }

    private static string[] Sentences(Lesson lesson)
    {
        var all = new string[lesson.Steps.Count];
        for (int i = 0; i < all.Length; i++)
            all[i] = Sentence(lesson.Steps[i]);
        return all;
    }

    /// <summary>What to do in a step, with the ping button as the controllers in hand print it.</summary>
    internal static string Sentence(LessonStep step) =>
        LessonTable.Fill(
            Loc.Text("PEAKXR_TRAINING_HOW_" + step.Id, step.Sentence),
            VRInput.OffHandLeft,
            ControllerGhosts.PrintedGlyph(VRControl.Secondary, VRInput.OffHandLeft)
        );

    private static string[] Tips(Lesson lesson, string shortfall)
    {
        var all = new List<string>();
        if (shortfall != null)
            all.Add(shortfall);
        for (int i = 0; i < lesson.Tips.Count; i++)
            all.Add(Loc.Text($"PEAKXR_TRAINING_TIP_{lesson.Id}_{i}", lesson.Tips[i]));
        return all.ToArray();
    }

    private TextMeshProUGUI Text(string name, float size, Color color, bool wrap = false)
    {
        var text = LookKit.Text(
            Plate.transform,
            name,
            font,
            size,
            color,
            wrap ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Left
        );
        if (wrap)
            text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }

    private static float Tall(TMP_Text text, string words, float width) =>
        text.GetPreferredValues(words, width, float.PositiveInfinity).y;

    /// <summary>Puts step <paramref name="index"/> on show, with its sentence under it.</summary>
    internal void Show(int index)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            float y = firstRow + i * (Row + Gap) + (i > index ? reserved : 0f);
            SettingRow.Put(row.Ring.rectTransform, inset, y, Row, Row);
            float words = Width - 2f * inset - Indent;
            if (counts?[i] is { } count)
            {
                SettingRow.Put(
                    count.rectTransform,
                    inset + Indent + words - countWidth,
                    y,
                    countWidth,
                    Row
                );
                words -= countWidth + Gap;
            }
            SettingRow.Put(row.Name.rectTransform, inset + Indent, y, words, Row);
            // A finished one keeps its tick; a skipped one stays as it was.
            if (!row.Ring.Filled)
                Paint(row, i == index ? LookKit.Yellow : DullRing, LookKit.Cream, tick: false);
        }
        sentence.text = sentences[Mathf.Min(index, sentences.Length - 1)];
        SettingRow.Put(
            sentence.rectTransform,
            inset + Indent,
            firstRow + index * (Row + Gap) + Row + Gap / 2f,
            Width - 2f * inset - Indent,
            reserved
        );
    }

    /// <summary>Step <paramref name="index"/> was done <paramref name="done"/> times, of <paramref name="times"/>.</summary>
    internal void Count(int index, int done, int times)
    {
        if (counts[index] is { } count)
            count.text = Counted(done, times);
    }

    /// <summary>What stands beside step <paramref name="index"/>, for the self-test.</summary>
    internal string CountShown(int index) => counts[index] != null ? counts[index].text : null;

    private static string Counted(int done, int times) =>
        LessonTable.Counted(Loc.Text("PEAKXR_TRAINING_COUNT", LessonTable.Count), done, times);

    /// <summary>Ticks step <paramref name="index"/> off.</summary>
    internal void Finish(int index) => Paint(rows[index], LookKit.Go, FinishedText, tick: true);

    private static void Paint(
        (StepRing Ring, LookIcon Tick, TextMeshProUGUI Name) row,
        Color ring,
        Color name,
        bool tick
    )
    {
        row.Ring.color = ring;
        row.Ring.Filled = tick;
        row.Tick.gameObject.SetActive(tick);
        row.Name.color = name;
    }

    /// <summary>After the last step: the tips in place of the steps, nothing left to skip.</summary>
    internal void ShowTips()
    {
        TipsShown = true;
        foreach (var row in rows)
        {
            row.Ring.gameObject.SetActive(false);
            row.Name.gameObject.SetActive(false);
        }
        foreach (var count in counts)
            if (count != null)
                count.gameObject.SetActive(false);
        sentence.gameObject.SetActive(false);
        foreach (var tip in tips)
            tip.gameObject.SetActive(true);
        Skip.SetActive(false);
        skipWord.SetActive(false);
    }

    /// <summary>From behind, only the plates: the texts would read mirrored.</summary>
    internal void SeenFrom(Vector3 eye)
    {
        bool behind = Vector3.Dot(eye - root.position, root.forward) > 0f;
        if (behind == fromBehind)
            return;
        fromBehind = behind;
        foreach (var graphic in root.GetComponentsInChildren<Graphic>(true))
            if (graphic is not CutPlate)
                graphic.canvasRenderer.SetAlpha(behind ? 0f : 1f);
    }

    internal void Progress(float value)
    {
        if (Mathf.Approximately(value, shown))
            return;
        shown = value;
        Bar.Set(value);
    }

    /// <summary>An orb below the plate, <paramref name="side"/> metres from its middle, and its word under it.</summary>
    private TouchOrb Orb(bool cross, float side, string key, string words)
    {
        float scale = root.localScale.x;
        var orb = new TouchOrb(
            "PeakXR_TrainingOrb " + id + " " + key,
            cross,
            seconds: cross ? 0.8f : 0.6f
        );
        orb.Place(
            root.TransformPoint(
                new Vector3(Width / 2f + side / scale, -OrbDown / scale, -OrbForward / scale)
            ),
            root.rotation
        );
        var plate = LookKit.Plate(root, "Word " + key, LookKit.Key, "training.word." + id + key);
        SettingRow.Put(
            plate.rectTransform,
            Width / 2f + side / scale - WordPlate.x / 2f,
            root.sizeDelta.y + (OrbDown + TouchOrb.Radius + 0.015f) / scale,
            WordPlate.x,
            WordPlate.y
        );
        var text = LookKit.Text(
            plate.transform,
            "Text",
            font,
            TextSize,
            LookKit.Cream,
            TextAlignmentOptions.Center
        );
        UIBuild.Stretch(text.rectTransform, plate.Margin);
        text.enableAutoSizing = true;
        text.fontSizeMin = 10f;
        text.fontSizeMax = TextSize;
        text.text = Loc.Text("PEAKXR_TRAINING_" + key, words);
        Words.Add(plate);
        return orb;
    }

    internal void Destroy()
    {
        Skip?.Destroy();
        Cross.Destroy();
        if (root != null)
            UnityEngine.Object.Destroy(root.gameObject);
    }

    /// <summary>What must lie inside the plate, for the self-test: every text, ring and the bar on show.</summary>
    internal IEnumerable<RectTransform> Content()
    {
        foreach (Transform child in Plate.transform)
            if (child.gameObject.activeSelf)
                yield return (RectTransform)child;
    }
}

/// <summary>The mark before a step: a ring, or a disc once the step is done.</summary>
internal sealed class StepRing : MaskableGraphic
{
    private const int Count = 28;
    private const float Thick = 3f;
    private const float Rim = 1f;

    private static readonly System.Numerics.Vector2[] Outer = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];
    private static readonly System.Numerics.Vector2[] Inner = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];

    private bool filled;

    internal bool Filled
    {
        get => filled;
        set
        {
            if (filled == value)
                return;
            filled = value;
            SetVerticesDirty();
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        var rect = rectTransform.rect;
        float radius = Mathf.Min(rect.width, rect.height) / 2f - Rim;
        // Counter-clockwise, as CutShape has its outlines.
        for (int i = 0; i < Count; i++)
        {
            float way = i * 2f * Mathf.PI / Count;
            Outer[i] = new System.Numerics.Vector2(
                rect.width / 2f + radius * Mathf.Cos(way),
                rect.height / 2f + radius * Mathf.Sin(way)
            );
        }
        if (filled)
        {
            CutPlate.Fill(vh, Outer, Count, rect.size / 2f, rect.min, color, Rim);
            return;
        }
        int first = vh.currentVertCount;
        for (int i = 0; i < Count; i++)
            vh.AddVert(rect.min + new Vector2(Outer[i].X, Outer[i].Y), color, Vector4.zero);
        CutShape.Inset(Outer, Count, Thick, Inner);
        CutPlate.Ring(vh, first, Inner, Count, rect.min, color);
        var clear = color;
        clear.a = 0f;
        CutShape.Inset(Outer, Count, -Rim, Inner);
        CutPlate.Ring(vh, first, Inner, Count, rect.min, clear);
        CutShape.Inset(Outer, Count, Thick + Rim, Inner);
        int inside = first + Count;
        CutPlate.Ring(vh, inside, Inner, Count, rect.min, clear);
    }
}
