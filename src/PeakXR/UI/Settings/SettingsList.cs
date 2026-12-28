using System;
using System.Collections.Generic;
using System.Diagnostics;
using PeakXR.Core;
using PeakXR.UI.Common;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Zorro.ControllerSupport;
using Zorro.UI.Modal;

namespace PeakXR.UI.Settings;

/// <summary>
/// The rows of the settings window, all sections under each other. About 140 rows are open at once and only the ones
/// around the view are active, because every active graphic and control costs time each frame. What the view shows is
/// measured and built at once; the rest follows in small portions. Rows are kept over the menu's openings and each is
/// compared with its setting on every fill.
/// </summary>
internal sealed class SettingsList : MonoBehaviour
{
    private const double BudgetMs = 2.0;

    // Until a row is measured.
    private const float GuessedHeight = 90f;

    // In canvas pixels; less than the free room over a row's text.
    private const int EdgeFade = 14;

    // Of the track: a long list still leaves a thumb the laser can hit.
    private const float MinThumb = 0.12f;

    private readonly Dictionary<string, SettingItem> known = new(StringComparer.Ordinal);
    private readonly List<string> ids = new();
    private readonly List<Selectable> controls = new();
    private readonly Stopwatch watch = new();

    private SettingsWindow window;
    private ScrollRect scroll;
    private RectTransform content;
    private Scrollbar bar;
    private List<SettingItem> items = new();
    private RowStack stack = new(0);
    private RowStyle style;
    private float view;
    private float offset;

    // Where the list stands: the row at the top of the view and how far it is scrolled past. Heights above it change while
    // rows are measured or drawn again, and the offset follows from these two.
    private int top;
    private float past;
    private int lastHead;
    private bool moved;
    private string lit;

    // The place in a view that is not the whole list, or in what a search found. The player's own place waits meanwhile.
    private SettingsPlace viewPlace = new();
    private SettingsView shownView;
    private string shownSearch = "";

    private GameObject selected;
    private SettingItem held;
    private string refocus;
    private string refocusControl;
    private bool wasGamepad;

    /// <summary>The selection goes to the lit section once: the window has just come into view on a gamepad. Under the
    /// keyboard and mouse scheme it ends at once, or a gamepad picked up later would lose the place it has by then.
    /// </summary>
    internal bool Entering { get; set; }

    /// <summary>Unity's selection is a gamepad's focus. Under the keyboard and mouse scheme it is also what the laser
    /// clicked last, so there it means nothing.</summary>
    internal static bool GamepadFocus =>
        InputHandler.GetCurrentUsedInputScheme() == InputScheme.Gamepad;

    internal IReadOnlyList<SettingItem> Items => items;

    internal RowStyle Style => style;

    /// <summary>A text that is never drawn, to measure with.</summary>
    internal TextMeshProUGUI Ruler { get; private set; }

    internal RectTransform Viewport => scroll.viewport;

    internal Scrollbar Bar => bar;

    /// <summary>The section whose rows are at the top of the view.</summary>
    internal string Lit => lit;

    /// <summary>How far the list is scrolled, and how far it can be.</summary>
    internal float Offset => offset;
    internal float End => Mathf.Max(0f, stack.Total + Tail - view);

    /// <summary>Rows still to be measured or built.</summary>
    internal int Pending { get; private set; }

    /// <summary>A row of the Belt page is in view.</summary>
    internal bool BeltInView { get; private set; }

    /// <summary>The longest work in one of the frames after the window was shown, and how many seconds after it all rows
    /// were measured; negative until then (self-tests).</summary>
    internal double SlowestMs { get; private set; }
    internal float MeasuredAfter { get; private set; } = -1f;
    private float openedAt;

    private float Tail => items.Count > 0 ? stack.Tail(view, lastHead) : 0f;

    private static bool WholeList =>
        VRTab.Place.View == SettingsView.All && VRTab.Place.Search.Length == 0;

    internal static SettingsList Create(SettingsWindow window, Transform root, TMP_FontAsset font)
    {
        var viewport = SettingsWindow.NewRect("Rows", root);
        var list = viewport.gameObject.AddComponent<SettingsList>();
        list.window = window;
        list.scroll = SettingsWindow.Scroller(viewport, out list.content);
        // A row at the edge fades out: a letter cut in half would stand well inside the window.
        viewport.GetComponent<RectMask2D>().softness = new Vector2Int(0, EdgeFade);
        list.Ruler = LookKit.Text(
            root,
            "Ruler",
            font,
            SettingsWindowLayout.Small,
            LookKit.Cream,
            TextAlignmentOptions.TopLeft
        );
        // Awake by now, which is all that measuring needs.
        list.Ruler.enabled = false;
        list.AddBar(root);
        return list;
    }

    /// <summary>The window lies again: where the rows and the bar go, in the window's units. <paramref name="scale"/> is
    /// that of the rows alone (<c>UI.TextScale</c>).</summary>
    internal void Place(Rect rows, Rect track, float scale)
    {
        SettingRow.Put(Viewport, rows.x, rows.y, rows.width / scale, rows.height / scale);
        Viewport.localScale = new Vector3(scale, scale, scale);
        SettingRow.Put((RectTransform)bar.transform, track.x, track.y, track.width, track.height);
        view = rows.height / scale;
        moved = true;
    }

    /// <summary>Forgets every height and view.</summary>
    internal void DropAll()
    {
        foreach (var item in known.Values)
            Drop(item);
    }

    /// <summary>The window was opened, or a tab was chosen: rows that failed get another try.
    /// <paramref name="entering"/> when it was not on show before.</summary>
    internal void Opened(bool entering)
    {
        foreach (var item in known.Values)
            item.Failure = null;
        SlowestMs = 0.0;
        MeasuredAfter = -1f;
        openedAt = Time.unscaledTime;
        Entering |= entering;
    }

    /// <summary>Takes the lines of a new fill. A line known by its id keeps its height and view when nothing it draws
    /// has changed. The list then stands at the place's target, or where it was. Lines that a search leaves out wait
    /// switched off, so its end finds them as they were.</summary>
    internal void Adopt(List<SettingItem> gathered, RowStyle now)
    {
        if (now != style)
            DropAll();
        style = now;
        var place = VRTab.Place;
        if (shownView != place.View || shownSearch != place.Search)
        {
            shownView = place.View;
            shownSearch = place.Search;
            viewPlace = new SettingsPlace();
        }

        var next = new List<SettingItem>(gathered.Count);
        ids.Clear();
        lastHead = 0;
        foreach (var fresh in gathered)
        {
            var item = Kept(fresh);
            if (item.Kind == ItemKind.Section)
                lastHead = next.Count;
            next.Add(item);
            ids.Add(item.Id);
        }
        var left = new HashSet<string>(ids, StringComparer.Ordinal);
        foreach (var old in new List<SettingItem>(known.Values))
        {
            if (left.Contains(old.Id))
                continue;
            if (place.Search.Length == 0)
            {
                Drop(old);
                known.Remove(old.Id);
            }
            else if (old.View != null)
                old.View.gameObject.SetActive(false);
        }
        items = next;
        stack = new RowStack(items.Count);
        for (int i = 0; i < items.Count; i++)
            Restack(i);

        lit = null;
        Stand(StartOffset());
        Work(GamepadFocus);
    }

    /// <summary>Goes to a section or page at once: a glide would pass, and build, up to a hundred rows.</summary>
    internal void GoTo(string target)
    {
        int row = RowOf(target);
        if (row < 0)
            return;
        Stand(stack.Offset(row));
        Work(GamepadFocus);
    }

    /// <summary>Puts a row at the top of the view, as far as the list goes (self-tests).</summary>
    internal void ScrollTo(SettingItem item)
    {
        Stand(stack.Offset(items.IndexOf(item)));
        Work(GamepadFocus);
    }

    /// <summary>A hold began or ended: the row is compared on the next frame, not inside the write that did it.</summary>
    internal void HoldChanged(ChoiceRow row)
    {
        foreach (var item in items)
            if (
                ReferenceEquals(item.Setting, row)
                && item.Height > 0f
                && item.Drawn.Locked != row.Held
            )
                item.Stale = true;
    }

    /// <summary>The line whose view holds <paramref name="part"/>; null for none.</summary>
    internal SettingItem ItemOf(GameObject part)
    {
        int row = RowOf(part);
        return row < 0 ? null : items[row];
    }

    /// <summary>Brings the row, or the entry of the section list, that a gamepad moved to into view together with its
    /// neighbours, and says where up and down lead from there.</summary>
    internal void FollowFocus(GameObject focus)
    {
        int row = RowOf(focus);
        if (row < 0)
        {
            window.FollowEntry(focus);
            return;
        }
        // The open list of a dropdown steers itself.
        if (InOpenList(focus))
            return;
        MeasureToStop(row, -1);
        MeasureToStop(row, 1);
        Stand(stack.Follow(row, offset, view, Tail));
        Work(gamepad: true);
        Steer(focus);
    }

    /// <summary>Up and down go to the nearest control of the next row that has one. Unity picks by distance: past a run
    /// of locked rows an entry of the section list is as near as the next row that can be used.</summary>
    internal void Steer(GameObject focus)
    {
        int row = RowOf(focus);
        if (row < 0 || InOpenList(focus) || !focus.TryGetComponent<Selectable>(out var from))
            return;
        var turn = from.transform.rotation;
        from.navigation = new Navigation
        {
            mode = Navigation.Mode.Explicit,
            selectOnUp = Next(row, -1, from, turn * Vector3.up),
            selectOnDown = Next(row, 1, from, turn * Vector3.down),
            selectOnLeft = from.FindSelectable(turn * Vector3.left),
            selectOnRight = from.FindSelectable(turn * Vector3.right),
        };
    }

    /// <summary>A gamepad always has a place in the window: the lit section when it has just opened, or when what was
    /// selected is gone. The game looks for its first control among its own rows, finds none, and settles for its Back
    /// button, which is switched off.</summary>
    internal void KeepFocus()
    {
        var events = EventSystem.current;
        if (events == null || events.alreadySelecting)
            return;
        var now = events.currentSelectedGameObject;
        if (!Entering && now != null && now.activeInHierarchy)
            return;
        Entering = false;
        window.SelectLit();
    }

    private void LateUpdate()
    {
        try
        {
            Tick();
        }
        catch (Exception e)
        {
            window.GiveUp(e);
        }
    }

    private void Tick()
    {
        bool gamepad = GamepadFocus;
        for (int i = 0; i < items.Count; i++)
            if (items[i].Stale)
                Recheck(i);
        float now = content.anchoredPosition.y;
        if (!moved && Mathf.Abs(now - offset) > 0.01f)
        {
            Stand(now, keepMoving: true);
            window.Pad.Close();
        }
        if (moved || Pending > 0)
        {
            Work(gamepad);
            SlowestMs = Math.Max(SlowestMs, watch.Elapsed.TotalMilliseconds);
        }

        var events = EventSystem.current;
        var focus = events != null ? events.currentSelectedGameObject : null;
        if (focus != selected)
            Hold(focus);
        else if (!gamepad || wasGamepad)
            focus = null;
        // Once per move, so the stick can still scroll away.
        if (gamepad && focus != null)
            FollowFocus(focus);
        wasGamepad = gamepad;
        if (!gamepad)
            Entering = false;
        else if (!Modal.IsOpen)
            KeepFocus();
    }

    /// <summary>Measures, builds, places and switches the rows for the view at <see cref="offset"/>, and what the time
    /// allows of the rest.</summary>
    private void Work(bool gamepad)
    {
        watch.Restart();
        moved = false;
        FitView(gamepad);
        BuildRefocused();
        bool changed = Ahead(gamepad);
        if (changed)
            FitView(gamepad);

        offset = Standing();
        content.sizeDelta = new Vector2(0f, stack.Total + Tail);
        content.anchoredPosition = new Vector2(0f, offset);
        Switch();
        Mark();
        Refocus(gamepad);
    }

    /// <summary>The rows in view, now: a fill never shows a gap. With a gamepad also those up to the next stop on each
    /// side, which have to be there before the selection can move to them.</summary>
    private void FitView(bool gamepad)
    {
        for (bool again = items.Count > 0; again; )
        {
            again = false;
            offset = Standing();
            var (first, last) = stack.Shown(offset, view);
            if (!gamepad)
                (first, last) = (stack.At(offset), stack.At(offset + view));
            for (int i = first; i <= last; i++)
                if (items[i].Height <= 0f)
                {
                    Measure(i);
                    again = true;
                }
            for (int i = first; i <= last && !again; i++)
                if (items[i].View == null)
                    again = Build(i);
        }
    }

    /// <summary>The list stands at this offset, whatever happens to the rows above.</summary>
    private void Stand(float at, bool keepMoving = false)
    {
        if (!keepMoving)
            scroll.StopMovement();
        top = Mathf.Max(stack.At(at), 0);
        past = at - stack.Offset(top);
        offset = at;
        moved = true;
    }

    private float Standing() =>
        VRTabColumn.ClampScroll(stack.Offset(top) + past, stack.Total + Tail, view);

    /// <summary>Rows out of view, while the frame has time: first those next to the view, then every height, then every
    /// view. True when a height changed.</summary>
    private bool Ahead(bool gamepad)
    {
        bool changed = false;
        var (first, last) = stack.Shown(offset, view);
        int pending = 0;
        for (int pass = gamepad ? 1 : 0; pass < 3; pass++)
        {
            int from = pass == 0 ? first : 0,
                to = pass == 0 ? last : items.Count - 1;
            pending = 0;
            for (int i = from; i <= to; i++)
            {
                var item = items[i];
                if (item.Height > 0f && (pass == 1 || item.View != null))
                    continue;
                if (watch.Elapsed.TotalMilliseconds >= BudgetMs)
                {
                    pending++;
                    continue;
                }
                if (item.Height <= 0f)
                {
                    Measure(i);
                    changed = true;
                }
                if (pass != 1)
                    changed |= Build(i);
            }
            if (pass == 1 && pending == 0 && MeasuredAfter < 0f)
                MeasuredAfter = Time.unscaledTime - openedAt;
        }
        Pending = pending;
        return changed;
    }

    private void Measure(int row)
    {
        SettingRow.Measure(items[row], style, Ruler);
        Restack(row);
    }

    /// <summary>True when the row came out in another height: its control failed.</summary>
    private bool Build(int row)
    {
        var item = items[row];
        float height = item.Height;
        SettingRow.Build(item, content, style);
        Restack(row);
        return !Mathf.Approximately(height, item.Height);
    }

    private void Restack(int row)
    {
        var item = items[row];
        stack.SetHeight(row, item.Height > 0f ? item.Height : GuessedHeight);
        stack.SetStop(row, item.Stop);
    }

    /// <summary>Puts every built row in its place and switches off those far from the view, except the one that holds
    /// the selection: an inactive selection is dropped.</summary>
    private void Switch()
    {
        var (first, last) = stack.Shown(offset, view);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].View == null)
                continue;
            var rect = (RectTransform)items[i].View.transform;
            var at = new Vector2(0f, -stack.Offset(i));
            if (rect.anchoredPosition != at)
                rect.anchoredPosition = at;
            bool on = (i >= first && i <= last) || items[i] == held || ids[i] == refocus;
            if (rect.gameObject.activeSelf != on)
                rect.gameObject.SetActive(on);
        }
    }

    /// <summary>The lit section, the thumb, the belt and the place to come back to.</summary>
    private void Mark()
    {
        if (items.Count == 0)
            return;
        int first = stack.At(offset),
            last = stack.At(offset + view);
        BeltInView = false;
        for (int i = first; i <= last; i++)
            BeltInView |=
                items[i].Kind == ItemKind.Setting && items[i].Page == SettingCatalog.ItemsBeltPage;

        float all = stack.Total + Tail;
        bar.gameObject.SetActive(End > 0f);
        bar.size = Mathf.Max(MinThumb, view / Mathf.Max(all, 1f));
        bar.SetValueWithoutNotify(End > 0f ? offset / End : 0f);

        (WholeList ? VRTab.Place : viewPlace).Keep(stack, ids, offset);
        if (items[first].Section == lit)
            return;
        lit = items[first].Section;
        window.Light(lit);
    }

    private float StartOffset()
    {
        var place = WholeList ? VRTab.Place : viewPlace;
        int row = place.Target != null ? RowOf(place.Target) : -1;
        return row >= 0 ? stack.Offset(row) : place.Scroll(stack, ids);
    }

    /// <summary>The first line of a section or page. A page that has no rows in this launch gives its section, and an
    /// unknown name -1.</summary>
    private int RowOf(string target)
    {
        for (int i = 0; i < items.Count; i++)
            if (
                items[i].Page == target
                || (items[i].Kind == ItemKind.Section && items[i].Section == target)
            )
                return i;
        var category = SettingCatalog.CategoryOf(target);
        return category == target ? -1 : RowOf(category);
    }

    private int RowOf(GameObject part)
    {
        var node = part != null ? part.transform : null;
        while (node != null && node.parent != content)
            node = node.parent;
        if (node != null)
            for (int i = 0; i < items.Count; i++)
                if (items[i].View != null && items[i].View.transform == node)
                    return i;
        return -1;
    }

    private SettingItem Kept(SettingItem fresh)
    {
        if (!known.TryGetValue(fresh.Id, out var item))
        {
            known[fresh.Id] = fresh;
            return fresh;
        }
        item.First = fresh.First;
        // The report's line of a feature that has failed since moves up out of them.
        item.Advanced = fresh.Advanced;
        item.Title = fresh.Title;
        item.Note = fresh.Note;
        item.Button = fresh.Button;
        item.ButtonOn = fresh.ButtonOn;
        item.Clicked = fresh.Clicked;
        if (item.Height <= 0f)
            item.Setting = fresh.Setting;
        else if (!SettingRow.Refresh(item, fresh.Setting, style))
            Drop(item);
        return item;
    }

    private void Recheck(int row)
    {
        var item = items[row];
        if (!SettingRow.Refresh(item, item.Setting, style))
            Drop(item);
        Restack(row);
        moved = true;
    }

    private void Drop(SettingItem item)
    {
        item.Height = 0f;
        item.Stale = false;
        if (item.View == null)
            return;
        // Asked now: a step button at its end has just handed the selection to the bar, and a closed number pad to its
        // box, whose row is not held yet.
        var events = EventSystem.current;
        var focus = events != null ? events.currentSelectedGameObject : null;
        if (item == held || (focus != null && focus.transform.IsChildOf(item.View.transform)))
        {
            refocus = item.Id;
            refocusControl = focus != null ? focus.name : null;
            held = null;
        }
        item.View.gameObject.SetActive(false);
        Destroy(item.View.gameObject);
        item.View = null;
    }

    /// <summary>The selection moved: the row it left may be switched off again.</summary>
    private void Hold(GameObject focus)
    {
        selected = focus;
        var item = ItemOf(focus);
        if (item == held)
            return;
        held = item;
        Switch();
    }

    /// <summary>The row that held the selection was built again: the same control takes it, else the row's first, or,
    /// when the row can no longer be used, the next row that can. The ways up and down may lead elsewhere now.</summary>
    private void Refocus(bool gamepad)
    {
        var id = refocus;
        refocus = null;
        if (!gamepad)
            return;
        if (id == null)
        {
            Steer(selected);
            return;
        }
        int row = ids.IndexOf(id);
        if (row < 0)
            return;
        var to = FirstControl(row, refocusControl);
        if (to == null)
            to = Stop(row, 1);
        if (to == null)
            to = Stop(row, -1);
        if (to == null || EventSystem.current == null)
            return;
        EventSystem.current.SetSelectedGameObject(to.gameObject);
    }

    private void BuildRefocused()
    {
        int row = refocus != null ? ids.IndexOf(refocus) : -1;
        if (row < 0)
            return;
        if (items[row].Height <= 0f)
            Measure(row);
        if (items[row].View == null)
            Build(row);
    }

    private Selectable Stop(int row, int direction)
    {
        int next = stack.NextStop(row, direction);
        return next < 0 ? null : FirstControl(next);
    }

    /// <summary>The usable control of this name, else the first one.</summary>
    private Selectable FirstControl(int row, string name = null)
    {
        Controls(row);
        foreach (var control in controls)
            if (control.name == name)
                return control;
        return controls.Count > 0 ? controls[0] : null;
    }

    private Selectable Next(int row, int direction, Selectable from, Vector3 way)
    {
        int next = stack.NextStop(row, direction);
        if (next < 0)
            return from.FindSelectable(way);
        Controls(next);
        float x = CentreX(from);
        Selectable nearest = null;
        foreach (var control in controls)
            if (
                nearest == null
                || Mathf.Abs(CentreX(control) - x) < Mathf.Abs(CentreX(nearest) - x)
            )
                nearest = control;
        return nearest != null ? nearest : from.FindSelectable(way);
    }

    /// <summary>The usable controls of a row, into the shared list.</summary>
    private void Controls(int row)
    {
        controls.Clear();
        if (items[row].View == null)
            return;
        items[row].View.GetComponentsInChildren(false, controls);
        controls.RemoveAll(control => !control.IsInteractable());
    }

    private float CentreX(Selectable control)
    {
        var rect = (RectTransform)control.transform;
        return content.InverseTransformPoint(rect.TransformPoint(rect.rect.center)).x;
    }

    /// <summary>Whether a row is a stop is known once it is measured.</summary>
    private void MeasureToStop(int row, int direction)
    {
        for (int i = row + direction; i >= 0 && i < items.Count; i += direction)
        {
            if (items[i].Height <= 0f)
                Measure(i);
            if (items[i].Stop)
                return;
        }
    }

    private static bool InOpenList(GameObject focus)
    {
        var dropdown = focus.GetComponentInParent<TMP_Dropdown>();
        return dropdown != null && dropdown.gameObject != focus;
    }

    /// <summary>A dark track and a yellow thumb. The <see cref="ScrollRect"/> does not own it: on a list this long it would
    /// make the thumb too short to hit.</summary>
    private void AddBar(Transform root)
    {
        var track = LookKit.Plate(root, "Scrollbar", LookKit.BarInside, "scrollbar");
        track.raycastTarget = true;
        var thumb = LookKit.Plate(track.transform, "Thumb", LookKit.Yellow, "scrollbar/thumb");
        thumb.raycastTarget = true;
        UIBuild.Stretch(thumb.rectTransform);
        bar = track.gameObject.AddComponent<Scrollbar>();
        bar.handleRect = thumb.rectTransform;
        bar.direction = Scrollbar.Direction.TopToBottom;
        // A gamepad scrolls by moving from row to row.
        bar.navigation = new Navigation { mode = Navigation.Mode.None };
        LookKit.Tint(bar, thumb, LookKit.Yellow);
        bar.onValueChanged.AddListener(value =>
        {
            scroll.StopMovement();
            content.anchoredPosition = new Vector2(0f, value * End);
        });
    }
}
