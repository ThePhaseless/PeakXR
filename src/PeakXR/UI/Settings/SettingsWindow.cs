using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.Guide;
using PeakXR.UI.Menu;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Zorro.UI;
using Zorro.UI.Modal;

namespace PeakXR.UI.Settings;

/// <summary>
/// The settings as one window: the sections at the left, all their rows in one list, a search and Back. A component of the
/// game's settings menu. In a headset it stands in place of the whole page and lists the game's settings and the mod's;
/// the game's parts are switched off meanwhile, never moved. On the monitor, where the mod's settings show only after a
/// forced start or when VR has stopped, it fills the page of the "VR" tab with the mod's sections, and the rest of the
/// menu stays the game's own.
/// </summary>
internal sealed class SettingsWindow : MonoBehaviour
{
    // Around and in the section list, in the window's units.
    private const float SideLeft = 22f;
    private const float SideRight = 14f;
    private const float EntryPad = 12f;
    private const float IconSize = 28f;
    private const float IconGap = 12f;

    // Beside the caption of the ribbon, between its notches, and of the action.
    private const float CaptionPad = 14f;
    private const float ActionMin = 110f;
    private const float HeadGap = 14f;
    private const float SearchMax = 420f;
    private const float ClearIcon = 20f;

    // The title's window takes its scale from where the head is, which is never twice the same.
    private const float SameScale = 0.03f;

    private readonly SettingsSections sections = new();
    private readonly List<GameObject> taken = new();
    private readonly List<Entry> entries = new();

    private SharedSettingsMenu menu;
    private GameObject root;
    private ScrollRect side;
    private RowStack sideRows = new(0);
    private int[] sideRow = Array.Empty<int>();
    private SidePlate sidePlate;
    private RectTransform head;
    private GuideRow action;
    private SFX_PlayOneShot click;
    private Layout laid;
    private int laidRefits;
    private int builtTexts;

    // The sections with a row that matches what is typed; null with no search.
    private HashSet<string> found;
    private int shownFrame = -1;

    // The size of the game's page the window was laid out in.
    private Vector2 area;
    private int lit = -1;

    private static int refits;
    private static int texts;

    private sealed record Entry(Button Button, CutPlate Plate, LookIcon Icon, TextMeshProUGUI Name);

    /// <summary>Everything the parts of the window stand by. The same again means nothing has to be laid out.</summary>
    private readonly record struct Layout(
        Vector2 Size,
        float Scale,
        float RowsScale,
        float Side,
        float Line,
        RowStyle Style,
        string Names,
        string Back,
        string Action
    );

    /// <summary>Building the window failed in this launch: the game's own page stays, and the config file has every
    /// setting of the mod.</summary>
    internal static bool Broken { get; private set; }

    /// <summary>The form this one was built in: in the headset, else on the monitor.</summary>
    internal bool World { get; private set; }

    internal CutPlate Plate { get; private set; }

    internal SettingsList List { get; private set; }

    internal NumberPad Pad { get; private set; }

    internal IReadOnlyList<SettingsSection> Sections => sections.Sections;

    /// <summary>The section list's view (self-tests).</summary>
    internal RectTransform SideView => side.viewport;

    /// <summary>"Find a setting", over the rows. It stays the same object over every fill, or typing would lose the
    /// focus.</summary>
    internal TMP_InputField Search { get; private set; }

    /// <summary>Ends the search; on show only while there is one.</summary>
    internal Button ClearSearch { get; private set; }

    /// <summary>The red ribbon; null on the monitor, where the game's own button stands.</summary>
    internal Button Ribbon { get; private set; }

    internal TMP_Text RibbonText { get; private set; }

    /// <summary>The button of <see cref="VRTab.HeadAction"/>; null for none.</summary>
    internal Button ActionButton { get; private set; }

    internal GuideRow Action => ActionButton != null ? action : null;

    /// <summary>How long the last opening took (self-tests).</summary>
    internal double ShowMs { get; private set; }

    /// <summary>Whether ui.world shows the menu in the world, so the window can take the page over.</summary>
    internal static bool InWorld(SharedSettingsMenu menu) =>
        VRSession.Active && UIWorldFeature.Settings != null && Tracked(menu) != null;

    /// <summary>The window of an open menu while it is on show, else null (a real one).</summary>
    internal static SettingsWindow On(SharedSettingsMenu menu) =>
        menu != null
        && menu.TryGetComponent<SettingsWindow>(out var window)
        && window.root != null
        && window.root.activeInHierarchy
            ? window
            : null;

    /// <summary>The Back button of the settings page that holds <paramref name="part"/> (title or pause); null for
    /// none.</summary>
    internal static Button BackOf(Component part)
    {
        var title = part.GetComponentInParent<MainMenuSettingsPage>(true);
        if (title != null)
            return title.backButton;
        var pause = part.GetComponentInParent<PauseMenuSettingsMenuPage>(true);
        return pause != null ? pause.backButton : null;
    }

    /// <summary>The font of the window's rows; null when <paramref name="part"/> is in none.</summary>
    internal static TMP_FontAsset FontOf(Component part)
    {
        var window = part != null ? part.GetComponentInParent<SettingsWindow>(true) : null;
        return window != null ? window.List.Style.Font : null;
    }

    /// <summary>The middle of a panel's right edge and the direction away from it there. For a row that is the window's
    /// edge at the row's height: demos and samples stand beside the row they belong to.</summary>
    internal static void RowOuterEdge(
        RectTransform row,
        Vector3[] scratch,
        out Vector3 edge,
        out Vector3 outward
    )
    {
        row.GetWorldCorners(scratch);
        outward = (scratch[3] - scratch[0]).normalized;
        edge = (scratch[2] + scratch[3]) * 0.5f;
        var window = row.GetComponentInParent<SettingsWindow>(true);
        if (window == null || window.root == null)
            return;
        ((RectTransform)window.root.transform).GetWorldCorners(scratch);
        edge += outward * Vector3.Dot(scratch[3] - edge, outward);
    }

    /// <summary>The height in metres of the window <paramref name="row"/> is in.</summary>
    internal static float HeightOf(RectTransform row)
    {
        var window = row.GetComponentInParent<SettingsWindow>(true);
        var rect =
            window != null && window.root != null ? (RectTransform)window.root.transform : row;
        return rect.rect.height * Mathf.Abs(rect.lossyScale.y);
    }

    /// <summary>Lays an open window out again on the next frame with no press held, a closed one when it opens: the menu's
    /// size or the text scale changed. The rows stay unless their style comes out different, which on the monitor it
    /// never does: a mouse may be dragging one of them.</summary>
    internal static void RefitSoon() => refits++;

    /// <summary>As <see cref="RefitSoon"/>, and every row is built again: the language changed.</summary>
    internal static void RebuildSoon()
    {
        texts++;
        refits++;
    }

    /// <summary>Shows the window for a tab of the game's strip, in the form the menu needs now.</summary>
    internal static void Show(SharedSettingsMenu menu, SettingsCategory category)
    {
        var watch = Stopwatch.StartNew();
        bool world = InWorld(menu);
        if (menu.TryGetComponent<SettingsWindow>(out var window) && window.World != world)
        {
            Restore(menu);
            window = null;
        }
        if (window == null)
        {
            window = menu.gameObject.AddComponent<SettingsWindow>();
            window.menu = menu;
            window.World = world;
        }
        try
        {
            window.Show(category);
        }
        catch (Exception e)
        {
            window.GiveUp(e);
            return;
        }
        window.ShowMs = watch.Elapsed.TotalMilliseconds;
    }

    private void Show(SettingsCategory category)
    {
        bool opened = SettingsMenuEnablePatch.OpenedFrame == Time.frameCount;
        bool entering = opened || root == null || !root.activeSelf;
        if (root == null)
            Build();
        Pad.Close();
        if (World)
            TakeOver();
        root.SetActive(true);
        shownFrame = Time.frameCount;

        // A menu that opens comes back to where the player left it; a tab chosen in an open one leads to its section.
        var place = VRTab.Place;
        if (opened)
            place.Search = "";
        if (
            place.Target == null
            && place.View == SettingsView.All
            && category != VRTab.Category
            && !(opened && place.Row != null)
        )
            place.GoTo(SettingsSections.IdOf(category));
        List.Opened(entering);
        Fill();
    }

    /// <summary>Fills the window in place; it stays where it is unless <see cref="VRTab.Place"/> says otherwise.</summary>
    internal void Refill()
    {
        try
        {
            Pad.Close();
            Fill();
        }
        catch (Exception e)
        {
            GiveUp(e);
        }
    }

    /// <summary>The only way rows get into the list. The menu is noted first, because the gather reads it.</summary>
    private void Fill()
    {
        GuideRows.Menu = menu;
        Gather();
        action = World ? VRTab.HeadAction() : null;
        if (laidRefits != refits)
        {
            laidRefits = refits;
            laid = default;
        }
        if (builtTexts != texts)
        {
            builtTexts = texts;
            List.DropAll();
        }
        var style = Frame();
        ShowSearch();
        List.Adopt(sections.Items, style);
        VRTab.Filled(World);
    }

    /// <summary>The lines for the view on show; with something typed only the rows that match it, with their headings.
    /// </summary>
    private void Gather()
    {
        var place = VRTab.Place;
        // Sent to a section, to the setup or to a practice: that ends the search.
        if (place.Target != null || (World && place.View != SettingsView.All))
            place.Search = "";
        found = null;
        if (place.Search.Length == 0)
        {
            sections.Gather(menu, World);
            return;
        }
        // A search looks behind every page's button; what the player opened stays as it was.
        var closed = SettingCatalog.Pages.Where(page => !place.MoreOpen(page.Id)).ToList();
        foreach (var page in closed)
            place.ToggleMore(page.Id);
        try
        {
            sections.Gather(menu, World);
        }
        finally
        {
            foreach (var page in closed)
                place.ToggleMore(page.Id);
        }
        Filter(place.Search);
    }

    private void Filter(string typed)
    {
        var style = RowStyle.Of(menu, 1f);
        var keep = new HashSet<SettingItem>();
        found = new HashSet<string>(StringComparer.Ordinal);
        SettingItem section = null,
            page = null;
        foreach (var item in sections.Items)
        {
            if (item.Kind is ItemKind.Section or ItemKind.Page)
            {
                page = item.Kind == ItemKind.Page ? item : null;
                section = page == null ? item : section;
                // What it opens is searched already.
                item.Button = null;
                continue;
            }
            // A page without a heading of its own can follow one that has it.
            if (page != null && page.Page != item.Page)
                page = null;
            var face = SettingRow.Face(item, style);
            var key = SettingSearch.Key(
                string.Join("\n", face.Label, face.Note, page?.Title, section.Title)
            );
            if (!SettingSearch.Matches(typed, key))
                continue;
            found.Add(item.Section);
            item.First = keep.Add(section);
            if (page != null)
                item.First = keep.Add(page);
            keep.Add(item);
        }
        sections.Items.RemoveAll(item => !keep.Contains(item));
        if (sections.Items.Count == 0)
            sections.Items.Add(
                new SettingItem("search.none", ItemKind.Info, "", null)
                {
                    First = true,
                    Setting = new InfoRow(
                        Loc.Set("PEAKXR_SEARCH_NONE", "Nothing found"),
                        null,
                        LookKit.Soft
                    ),
                }
            );
    }

    /// <summary>The field as the place has it, and the sections without a match in a fainter ink.</summary>
    private void ShowSearch()
    {
        var place = VRTab.Place;
        Search.gameObject.SetActive(!World || place.View == SettingsView.All);
        if (Search.text != place.Search)
            Search.SetTextWithoutNotify(place.Search);
        ClearSearch.gameObject.SetActive(place.Search.Length > 0);
        for (int i = 0; i < entries.Count; i++)
            Paint(i, on: i == lit);
    }

    /// <summary>The menu closed, which ends the search. Not when only this form of the window goes: the other one
    /// shows the same.</summary>
    private void OnDisable()
    {
        if (!gameObject.activeInHierarchy)
            VRTab.Place.Search = "";
    }

    /// <summary>Another mod's page is on show, or a tab of the game's on the monitor. In the headset the window is kept
    /// for the next time.</summary>
    internal static void Hide(SharedSettingsMenu menu)
    {
        if (menu.TryGetComponent<SettingsWindow>(out var window))
            window.Hide();
    }

    private void Hide()
    {
        if (!World)
        {
            Discard();
            return;
        }
        if (taken.Count == 0 && (root == null || !root.activeSelf))
            return;
        // Null after a build that broke off.
        if (Pad != null)
            Pad.Close();
        root.SetActive(false);
        foreach (var part in taken)
            if (part != null)
                part.SetActive(true);
        taken.Clear();
        if (PageOf(menu) is { } page)
            CanvasRules.RemovePlatelessPage(page.GetType());
    }

    /// <summary>Gives the menu back to the game, a closed one too. Returns the strip's tab of the section that was lit;
    /// null when no window was on show.</summary>
    internal static SettingsTABSButton Restore(SharedSettingsMenu menu)
    {
        if (!menu.TryGetComponent<SettingsWindow>(out var window))
            return null;
        SettingsTABSButton tab = null;
        if (window.root != null && window.root.activeSelf)
        {
            // Everything of ours, the setup and the practice included, is under the VR tab.
            tab =
                window.lit >= 0 && window.lit < window.Sections.Count
                    ? window.Sections[window.lit].Tab
                    : null;
            if (tab == null)
                tab = SettingsSections.TabOf(menu, VRTab.Category);
        }
        window.Hide();
        // A window of the monitor's form is gone already.
        if (window != null)
            window.Discard();
        return tab;
    }

    private void Discard()
    {
        if (root != null)
        {
            root.SetActive(false);
            Destroy(root);
        }
        // At once: the menu may get a new window in this frame.
        DestroyImmediate(this);
    }

    /// <summary>The window itself failed, not a row: the game's own page comes back for the rest of the launch.</summary>
    internal void GiveUp(Exception e)
    {
        var strip = UISettingsFeature.TabsRef(menu);
        var tab = Restore(menu);
        Broken = true;
        Plugin.Log.LogWarning(
            $"[ui.settings] settings window failed, the game's own page is back (the config file has every PeakXR setting): {e}"
        );
        if (tab == null && strip != null)
            tab = strip.selectedButton;
        if (tab != null && menu.isActiveAndEnabled)
            strip.Select(tab);
    }

    /// <summary>Notes and switches off what the game draws in the menu, and its Back. Closing the page does not bring it
    /// back, so a reopened menu finds it off already; whatever the game or a mod switched on meanwhile is added.</summary>
    private void TakeOver()
    {
        foreach (Transform child in menu.transform)
            if (child.gameObject != root)
                Take(child.gameObject);
        if (BackOf(menu) is { } back && back != null)
            Take(back.gameObject);
        if (PageOf(menu) is { } page)
            CanvasRules.AddPlatelessPage(page.GetType());
        var strip = UISettingsFeature.TabsRef(menu);
        // The strip's own OnEnable does this, but the strip may never have been on.
        if (strip != null)
        {
            Enable(strip.LeftAction);
            Enable(strip.RightAction);
        }

        void Take(GameObject part)
        {
            if (!part.activeSelf)
                return;
            taken.Add(part);
            part.SetActive(false);
        }

        static void Enable(InputActionReference button)
        {
            if (button != null && button.action != null)
                button.action.Enable();
        }
    }

    /// <summary>The page the menu is on; null (a real one) for none.</summary>
    private static UIPage PageOf(SharedSettingsMenu menu)
    {
        var page = menu.GetComponentInParent<UIPage>(true);
        return page != null ? page : null;
    }

    private void Build()
    {
        var parent = World ? menu.transform : menu.m_settingsContentParent;
        // The root carries the window's plate itself: only an ancestor plate spares a text the halo.
        Plate = LookKit.Plate(parent, "PeakXR_Settings", LookKit.Window, "settings");
        // The laser ends on the window, also in its margins, and never on what lies behind.
        Plate.raycastTarget = true;
        root = Plate.gameObject;
        root.AddComponent<LayoutElement>().ignoreLayout = true;
        root.transform.SetAsLastSibling();
        Pad = root.AddComponent<NumberPad>();

        sidePlate = UIBuild.Child<SidePlate>(root.transform, "Side");
        sidePlate.color = LookKit.Side;
        sidePlate.Seed = Plate.Seed;
        side = Scroller(NewRect("Sections", root.transform), out _);
        head = NewRect("Head", root.transform);
        AddSearch(RowStyle.Of(menu, 1f).Font);
        List = SettingsList.Create(this, root.transform, RowStyle.Of(menu, 1f).Font);
        click = ClickSound();
    }

    private void AddSearch(TMP_FontAsset font)
    {
        const float size = SettingsWindowLayout.Control;
        Search = LookKit.Input(root.transform, "Search", font, "Find a setting", "settings/search");
        Search.textViewport.offsetMax = new Vector2(-size, 0f);
        // A gamepad moves across it and opens it with its button.
        Search.shouldActivateOnSelect = false;
        Search.onValueChanged.AddListener(typed =>
        {
            VRTab.Place.Search = typed;
            Refill();
        });

        var clear = NewRect("Clear", Search.transform);
        clear.anchorMin = new Vector2(1f, 0f);
        clear.anchorMax = clear.pivot = Vector2.one;
        clear.sizeDelta = new Vector2(size, 0f);
        LookKit.HitArea(clear.gameObject);
        var button = clear.gameObject.AddComponent<LookButton>();
        button.onClick.AddListener(() => Search.text = "");
        var plate = LookKit.Plate(clear, "Plate", Color.clear, "settings/search/clear");
        UIBuild.Stretch(plate.rectTransform);
        var icon = LookKit.Icon(clear, "PipX", "X", LookKit.Soft, font);
        icon.rectTransform.sizeDelta = new Vector2(ClearIcon, ClearIcon);
        LookKit.Tint(button, plate, Color.clear, LookKit.Soft, icon.Image);
        ClearSearch = button;
    }

    /// <summary>Sizes the window from what was gathered and returns the rows' style. Does nothing more when all of it is
    /// as it was laid out last. It never touches a kept row unless the style changed.</summary>
    private RowStyle Frame()
    {
        var tracked = World ? Tracked(menu) : null;
        // The rig is lost while VR runs: the window stays as it is until it is back.
        if (World && tracked == null && laid.Style.Font != null)
            return laid.Style;
        area = PageSize;
        var size = tracked != null ? WindowSize(tracked) : Vector2.Max(area, Vector2.one);
        float metersPerPixel = 0f,
            far = 0f,
            scale = SettingsWindowLayout.MonitorScale(size.x);
        if (tracked != null)
        {
            (metersPerPixel, far) = Sight(tracked, size);
            scale = SettingsWindowLayout.Scale(size.x, metersPerPixel, far);
            if (Mathf.Abs(scale - laid.Scale) < SameScale * scale && size == laid.Size * laid.Scale)
                scale = laid.Scale;
        }
        var page = size / scale;

        float line = 0f,
            widest = 0f;
        var names = "";
        foreach (var section in Sections)
        {
            var needs = OneLine(section.Title);
            line = Mathf.Max(line, needs.y);
            widest = Mathf.Max(widest, needs.x);
            names += section.Id + "=" + section.Title + "\n";
        }
        float wide = Mathf.Min(
            SideLeft + EntryPad + IconSize + IconGap + Mathf.Ceil(widest) + EntryPad + SideRight,
            SettingsWindowLayout.SideMax
        );
        float rows = SettingsWindowLayout.RowsWidth(page.x, wide);
        var cfg = UIWorldFeature.Settings;
        float rowsScale =
            tracked != null ? SettingsWindowLayout.RowsScale(cfg.TextScale.Value, rows) : 1f;
        var style = RowStyle.Of(menu, rows / rowsScale);
        var now = new Layout(
            page,
            scale,
            rowsScale,
            wide,
            line,
            style,
            names,
            World ? BackCaption(style.KeepCapitals) : null,
            action?.GetButtonText()
        );
        if (now == laid)
        {
            if (ActionButton != null)
                action.Spot = ActionButton.transform;
            return style;
        }
        laid = now;

        var rect = (RectTransform)root.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = page;
        rect.localScale = new Vector3(scale, scale, scale);
        SettingRow.Put(sidePlate.rectTransform, 0f, 0f, wide, page.y);
        sidePlate.Cut(page);
        LayEntries(now);
        LayHead(now);
        const float edge = SettingsWindowLayout.Edge,
            bar = SettingsWindowLayout.ScrollBar;
        const float top = edge + SettingsWindowLayout.Head;
        List.Place(
            new Rect(wide + edge, top, rows, page.y - top - edge),
            new Rect(page.x - edge - bar, top, bar, page.y - top - edge),
            rowsScale
        );
        // The number pad stays in front of everything else.
        LookKit.FollowWall(root.transform);
        Log(now, metersPerPixel, far);
        return style;
    }

    /// <summary>The game's content area, which the window fills on the monitor.</summary>
    private Vector2 PageSize => ((RectTransform)menu.m_settingsContentParent).rect.size;

    /// <summary>The menu's canvas, less a margin: the pause menu is sized by its width in metres, so a narrower and higher
    /// window gets larger text; the title's canvas has one size.</summary>
    private static Vector2 WindowSize(TrackedCanvas tracked)
    {
        var (width, height) = SettingsWindowLayout.Window(
            tracked.Size.x,
            tracked.Size.y,
            sizedByWidth: !OnTitle(tracked)
        );
        return new Vector2(width, height);
    }

    private static bool OnTitle(TrackedCanvas tracked) =>
        tracked.Placement is TitleStage { Active: true };

    /// <summary>Metres per canvas pixel, and how far the window's corner is from the eye. The title's stage sizes the
    /// canvas whole. Any other menu is sized from what it draws, and its live scale is not to be trusted here: opened
    /// cold, it is still that of the page before (#463). A wall that pulls the menu in keeps the angles.</summary>
    private static (float MetersPerPixel, float Far) Sight(TrackedCanvas tracked, Vector2 size)
    {
        var cfg = UIWorldFeature.Settings;
        float mpp = 0f,
            distance = cfg.MenuDistanceWorld;
        if (OnTitle(tracked))
        {
            mpp = Mathf.Abs(tracked.Rect.lossyScale.x);
            var eye = VRRig.Instance != null ? VRRig.Instance.Head : null;
            if (eye != null && mpp > 1e-6f)
                distance = Vector3.Distance(
                    eye.position,
                    tracked.Rect.TransformPoint(tracked.Rect.rect.center)
                );
        }
        if (mpp < 1e-6f)
            mpp = PanelMath.MenuMetersPerPixel(size.x, size.y, cfg.MenuWidthWorld, distance);
        return (mpp, VRTabColumn.FarDistance(distance, size.x * mpp, size.y * mpp));
    }

    /// <summary>The menu's canvas as ui.world placed it in the world; null while it is not there.</summary>
    private static TrackedCanvas Tracked(SharedSettingsMenu menu)
    {
        var canvas = menu.GetComponentInParent<Canvas>(true);
        if (canvas == null)
            return null;
        int id = canvas.rootCanvas.GetInstanceID();
        foreach (var t in WorldCanvases.Tracked)
            if (t.Id == id && t.Converted)
                return t;
        return null;
    }

    private string BackCaption(bool capitals)
    {
        var back = BackOf(menu);
        var text = back != null ? back.GetComponentInChildren<TMP_Text>(true) : null;
        return text != null ? SettingText.Sentence(LookKit.GameText(text), capitals) : "Back";
    }

    private Vector2 OneLine(string text)
    {
        var ruler = List.Ruler;
        ruler.fontSize = SettingsWindowLayout.Small;
        ruler.textWrappingMode = TextWrappingModes.NoWrap;
        return ruler.GetPreferredValues(text);
    }

    // ---- the section list ----

    private void LayEntries(in Layout now)
    {
        foreach (Transform old in side.content)
        {
            old.gameObject.SetActive(false);
            Destroy(old.gameObject);
        }
        entries.Clear();
        lit = -1;
        // The mod's own stand under a heading of their own; on the monitor there is nothing else.
        int first = sections.Sections.FindIndex(s => s.Tab == null);
        bool heading = World && first >= 0;
        var sizes = SettingsWindowLayout.Sections(Sections.Count, now.Size.y, now.Line, heading);
        const float edge = SettingsWindowLayout.Edge;
        SettingRow.Put(
            side.viewport,
            SideLeft,
            edge,
            now.Side - SideLeft - SideRight,
            now.Size.y - 2f * edge
        );
        side.enabled = sizes.Scrolls;
        sideRows = new RowStack(Sections.Count + (heading ? 1 : 0));
        sideRow = new int[Sections.Count];
        int row = 0;
        for (int i = 0; i < Sections.Count; i++)
        {
            if (heading && i == first)
            {
                var vr = LookKit.Text(
                    side.content,
                    "VR",
                    now.Style.Font,
                    SettingsWindowLayout.Small,
                    LookKit.Muted,
                    TextAlignmentOptions.Left
                );
                SettingRow.Put(
                    vr.rectTransform,
                    EntryPad,
                    sideRows.Offset(row),
                    now.Side - SideLeft - SideRight - EntryPad,
                    sizes.Heading
                );
                vr.text = "VR";
                sideRows.SetHeight(row++, sizes.Heading);
            }
            entries.Add(AddEntry(i, now, sideRows.Offset(row), sizes.Entry));
            Paint(i, on: false);
            sideRow[i] = row;
            sideRows.SetStop(row, true);
            sideRows.SetHeight(row++, sizes.Entry + sizes.Gap);
        }
        side.content.sizeDelta = new Vector2(0f, sideRows.Total);
        side.content.anchoredPosition = Vector2.zero;
    }

    /// <summary>One object with an unseen area that takes the laser over its whole rect. Its plate shows only when it is
    /// lit or under the laser, but stays in the batch, or a fingertip could not press the entry.</summary>
    private Entry AddEntry(int index, in Layout now, float y, float height)
    {
        var section = Sections[index];
        var rect = NewRect(section.Id, side.content);
        SettingRow.Put(rect, 0f, y, now.Side - SideLeft - SideRight, height);
        LookKit.HitArea(rect.gameObject);
        var button = rect.gameObject.AddComponent<Button>();
        button.onClick.AddListener(() => Click(index));
        var plate = LookKit.Plate(rect, "Plate", Color.clear, section.Id);
        UIBuild.Stretch(plate.rectTransform);
        var icon = LookKit.Icon(rect, section.Icon, section.Title, LookKit.Soft, now.Style.Font);
        SettingRow.Put(icon.rectTransform, EntryPad, (height - IconSize) / 2f, IconSize, IconSize);
        var title = LookKit.Text(
            rect,
            "Name",
            now.Style.Font,
            SettingsWindowLayout.Small,
            LookKit.Soft,
            TextAlignmentOptions.Left
        );
        title.overflowMode = TextOverflowModes.Ellipsis;
        UIBuild.Stretch(title.rectTransform);
        title.rectTransform.offsetMin = new Vector2(EntryPad + IconSize + IconGap, 0f);
        title.rectTransform.offsetMax = new Vector2(-EntryPad / 2f, 0f);
        title.text = section.Title;
        return new Entry(button, plate, icon, title);
    }

    private void Paint(int index, bool on)
    {
        var entry = entries[index];
        LookKit.Tint(entry.Button, entry.Plate, on ? LookKit.Yellow : Color.clear);
        var ink =
            on ? LookKit.Window
            : found == null || found.Contains(Sections[index].Id) ? LookKit.Soft
            : LookKit.Muted;
        entry.Icon.color = ink;
        LookKit.Ink(entry.Name, ink);
    }

    /// <summary>The rows at the top of the view belong to this section now.</summary>
    internal void Light(string section)
    {
        int now = sections.Sections.FindIndex(s => s.Id == section);
        if (now == lit || now >= entries.Count)
            return;
        if (lit >= 0)
            Paint(lit, on: false);
        lit = now;
        if (lit < 0)
            return;
        Paint(lit, on: true);
        ShowEntry(lit);
    }

    /// <summary>Brings an entry and its neighbours into view, so a fingertip can walk to the end by poking the last one
    /// it sees.</summary>
    private void ShowEntry(int index)
    {
        if (!side.enabled)
            return;
        side.StopMovement();
        var content = side.content;
        content.anchoredPosition = new Vector2(
            0f,
            sideRows.Follow(sideRow[index], content.anchoredPosition.y, side.viewport.rect.height)
        );
    }

    /// <summary>The button of a section's entry; null when it is not listed.</summary>
    internal Button EntryOf(string section)
    {
        int index = sections.Sections.FindIndex(s => s.Id == section);
        return index >= 0 && index < entries.Count ? entries[index].Button : null;
    }

    internal bool IsLit(string section) => lit >= 0 && Sections[lit].Id == section;

    internal (CutPlate Plate, LookIcon Icon, TMP_Text Name) EntryParts(string section)
    {
        var entry = entries[sections.Sections.FindIndex(s => s.Id == section)];
        return (entry.Plate, entry.Icon, entry.Name);
    }

    /// <summary>A gamepad moved to something that is no row: an entry comes into view.</summary>
    internal void FollowEntry(GameObject focus)
    {
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].Button.gameObject == focus)
                ShowEntry(i);
    }

    internal void SelectLit()
    {
        if (entries.Count > 0)
            EventSystem.current.SetSelectedGameObject(entries[Mathf.Max(lit, 0)].Button.gameObject);
    }

    private void Click(int index)
    {
        var section = Sections[index];
        if (click != null)
            click.Play();
        Pad.Close();
        var place = VRTab.Place;
        if (section.OwnPage)
        {
            // Off first: the mod's code finds the strip and its page switched on.
            place.View = SettingsView.All;
            place.Search = "";
            Hide();
            UISettingsFeature.TabsRef(menu).Select(section.Tab);
            return;
        }
        bool elsewhere = place.View != SettingsView.All || place.Search.Length > 0;
        place.Open(section.Id);
        if (elsewhere)
            Refill();
        else
            List.GoTo(section.Id);
    }

    // ---- the row over the list ----

    private void LayHead(in Layout now)
    {
        foreach (Transform old in head)
        {
            old.gameObject.SetActive(false);
            Destroy(old.gameObject);
        }
        Ribbon = ActionButton = null;
        RibbonText = null;
        const float edge = SettingsWindowLayout.Edge,
            tall = SettingsWindowLayout.Control;
        float width = now.Size.x - now.Side - 2f * edge;
        SettingRow.Put(head, now.Side + edge, edge, width, tall);
        if (!World)
        {
            LaySearch(now, width);
            return;
        }
        var (back, plate, caption) = RowControl.TextButton(
            head,
            "Back",
            "settings/back",
            now.Back,
            now.Style,
            GoBack
        );
        plate.Kind = CutKind.Ribbon;
        float ribbon =
            (Mathf.Ceil(caption.preferredWidth) + 2f * CaptionPad) / (1f - 2f * CutShape.Notch);
        SettingRow.Put(plate.rectTransform, width - ribbon, 0f, ribbon, tall);
        LookKit.Tint(back, plate, LookKit.Ribbon, Color.white, caption);
        LaySearch(now, width - ribbon - HeadGap);
        Ribbon = back;
        RibbonText = caption;
        if (now.Action == null)
            return;
        var (go, box, text) = RowControl.TextButton(
            head,
            "Action",
            "settings/action",
            now.Action,
            now.Style,
            () => GuideRows.Click(action)
        );
        float wide = Mathf.Max(ActionMin, Mathf.Ceil(text.preferredWidth) + 4f * CaptionPad);
        SettingRow.Put(box.rectTransform, width - ribbon - HeadGap - wide, 0f, wide, tall);
        LookKit.Tint(go, box, LookKit.Go, LookKit.Cream, text);
        ActionButton = go;
        action.Spot = go.transform;
    }

    /// <summary>At the head's left. The action has no room beside it and needs none: the two are never on show
    /// together.</summary>
    private void LaySearch(in Layout now, float room) =>
        SettingRow.Put(
            (RectTransform)Search.transform,
            now.Side + SettingsWindowLayout.Edge,
            SettingsWindowLayout.Edge,
            Mathf.Min(room, SearchMax),
            SettingsWindowLayout.Control
        );

    private void GoBack()
    {
        var back = BackOf(menu);
        if (back != null)
            back.onClick.Invoke();
    }

    /// <summary>The sound of the game's own tabs, on an object that stays on.</summary>
    private SFX_PlayOneShot ClickSound()
    {
        SFX_PlayOneShot source = null;
        foreach (var tab in SettingsSections.TabsOf(menu))
            if (
                source == null
                && tab.SelectedGraphic != null
                && tab.SelectedGraphic.TryGetComponent<SFX_PlayOneShot>(out var sound)
            )
                source = sound;
        if (source == null)
            return null;
        var copy = new GameObject("Click");
        copy.transform.SetParent(root.transform, false);
        var made = copy.AddComponent<SFX_PlayOneShot>();
        made.sfx = source.sfx;
        made.sfxs = source.sfxs;
        // The click may switch the window off under it.
        made.followTransform = false;
        return made;
    }

    // ---- every frame ----

    /// <summary>The shoulder buttons of a gamepad go to the next section, as they change the tab in the game's strip,
    /// which reads them itself while it is on.</summary>
    private void Update()
    {
        if (!World || root == null || !root.activeSelf || Modal.IsOpen || Sections.Count == 0)
            return;
        var strip = UISettingsFeature.TabsRef(menu);
        if (strip == null)
            return;
        if (Pressed(strip.RightAction))
            Click((lit + 1) % Sections.Count);
        else if (Pressed(strip.LeftAction))
            Click((Mathf.Max(lit, 0) + Sections.Count - 1) % Sections.Count);

        static bool Pressed(InputActionReference button) =>
            button != null && button.action != null && button.action.WasPressedThisFrame();
    }

    private void LateUpdate()
    {
        if (root == null || !root.activeSelf)
            return;
        // Never under a press: the row the laser drags would move away from it.
        if (laidRefits != refits && !LaserPointer.HoldsPanels)
        {
            Refill();
            return;
        }
        // On the monitor the page follows the game's own window, which settles a few frames after VR stops and which the
        // player can drag to another size.
        bool resized = !World && PageSize != area;
        // Once more on the next frame: a menu opened cold is filled before its parts have woken.
        if (!resized && (shownFrame < 0 || Time.frameCount <= shownFrame))
            return;
        shownFrame = -1;
        try
        {
            var before = laid;
            var style = Frame();
            if (laid != before)
                List.Adopt(sections.Items, style);
        }
        catch (Exception e)
        {
            GiveUp(e);
        }
    }

    // ---- parts ----

    internal static RectTransform NewRect(string name, Transform parent)
    {
        var made = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        made.SetParent(parent, false);
        return made;
    }

    /// <summary>Makes <paramref name="viewport"/> a masked view on <paramref name="content"/> that scrolls up and down.
    /// It takes the laser between the controls, so a drag or the stick scrolls there too.</summary>
    internal static ScrollRect Scroller(RectTransform viewport, out RectTransform content)
    {
        LookKit.HitArea(viewport.gameObject);
        viewport.gameObject.AddComponent<RectMask2D>();
        content = NewRect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = content.anchoredPosition = Vector2.zero;
        var scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        return scroll;
    }

    private void Log(in Layout now, float metersPerPixel, float far)
    {
        var rect = ((RectTransform)menu.transform).rect;
        float degrees = ReadableText.Degrees(
            SettingsWindowLayout.Small * now.Scale * metersPerPixel,
            far
        );
        Plugin.Log.LogInfo(
            $"[ui.settings] window {(World ? "in the world" : "on the monitor")}: {now.Size.x:0}x{now.Size.y:0} units at x{now.Scale:0.00} "
                + $"in a menu of {rect.width:0}x{rect.height:0} px, {Sections.Count} sections, rows {now.Style.Width:0} wide"
                + (
                    metersPerPixel <= 0f ? ""
                    : degrees >= ReadableText.MinDegrees - 0.01f
                        ? $", smallest text {degrees:0.00} deg at the far corner"
                    : $", smallest text only {degrees:0.00} deg at the far corner: the window's width is at its limit"
                )
        );
    }
}

/// <summary>The plate under the section list: the left part of the window's own shape, so it never sticks out of the
/// window's crooked edge. No backing of its own; the window's plate is.</summary>
internal sealed class SidePlate : MaskableGraphic
{
    private const float Rim = 1.5f;

    private static readonly System.Numerics.Vector2[] Whole = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];
    private static readonly System.Numerics.Vector2[] Part = new System.Numerics.Vector2[
        CutShape.MaxPoints
    ];

    private Vector2 window;

    internal int Seed { get; set; }

    /// <summary>Takes the window's size; this graphic's rect is its left part, as high.</summary>
    internal void Cut(Vector2 whole)
    {
        window = whole;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        var rect = rectTransform.rect;
        int count = CutShape.Plate(Seed, window.x, window.y, Whole);
        // CutRight counts from a bar's inset.
        float reach =
            (rect.width - CutShape.BarInset) / Mathf.Max(window.x - 2f * CutShape.BarInset, 1f);
        int cut = CutShape.CutRight(Whole, count, window.x, window.y, reach, Part);
        CutPlate.Fill(vh, Part, cut, rect.size / 2f, rect.min, color, Rim);
    }
}
