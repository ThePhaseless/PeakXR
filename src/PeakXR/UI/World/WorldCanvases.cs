using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Common;
using UnityEngine;
using UnityEngine.UI;
using Zorro.UI;
using Zorro.UI.Modal;

namespace PeakXR.UI.World;

internal sealed class TrackedCanvas
{
    public Canvas Canvas;
    public RectTransform Rect;
    public int Id;
    public CanvasKind Kind;
    public ICanvasPlacement Placement;
    public MenuWindow[] Windows;
    public Modal Modal;
    public UIPageHandler Pages;
    public Vector2 Size;

    public bool Converted;
    public RenderMode OriginalMode;
    public Camera OriginalCamera;
    public Vector3 OriginalScale;

    /// <summary>The root and its own-sorting sub-canvases with the orders they had before conversion.</summary>
    public readonly List<(Canvas Canvas, int Order)> OriginalOrders = new();

    /// <summary>Sorted as a page in a hand (<see cref="DrawOrder.HeldPage"/>).</summary>
    public bool Held;

    public bool IsOpen;
    public bool WasOpen;

    /// <summary>Menus: where the content centre sits. Other kinds: the canvas position.</summary>
    public Vector3 Position;

    /// <summary>Menus: size factor from a wall that pulled the panel nearer, so it keeps its angular size.</summary>
    public float Scale = 1f;
    public Vector2 ContentSize;
    public Vector2 ContentCenter;
    public float NextMeasure;
    public Quaternion Rotation;

    /// <summary>Menus: eye point, heading and stacking offset the panel was opened with; the wall test keeps them
    /// when the content changes, so the panel only slides along its sight lines.</summary>
    public Vector3 Eye;
    public float Yaw;
    public float Stack;

    /// <summary>Menus: opened, page changed or rows refilled; the walls are tested again until the page settles.
    /// Nothing else (a dropdown list opening) moves a placed panel, so it never shifts under the laser.</summary>
    public bool Retest;

    /// <summary>Menus: brought closer by a wall test since the last log line.</summary>
    public bool Moved;

    /// <summary>Drawn on top: a wall held the panel nearer than its margin (<see cref="PanelMath.FitBeforeWall"/>).</summary>
    public bool WallOnTop;

    /// <summary>Plate opacity <see cref="BackdropProbe"/> measured for the background behind this menu, and the
    /// opacity drawn now on its way there; negative until the first measure.</summary>
    public float PlateTarget = -1f;
    public float PlateAlpha = -1f;

    /// <summary>Menus lose their flat-screen backdrops in VR (<see cref="BackdropStrip"/>).</summary>
    public bool Strip;

    /// <summary>False while a page may still be scaling in: measured every frame until the size holds.</summary>
    public bool Settled = true;
    public float SettleUntil;
    public bool StripWasOpen;
    public UIPage LastPage;
    public bool Rescan;

    /// <summary>Rescan again from this frame on (-1: none): content refilled this frame is laid out next to the cells
    /// it replaces until their deferred Destroy, so only next frame's layout is the one drawn.</summary>
    public int RescanFrame = -1;

    /// <summary>A list scrolled: rescan <see cref="ScrollContent"/> at this time (-1: none), so rows that were off the
    /// canvas or outside the list's mask at the last scan lose their strips once they scroll into view.</summary>
    public float ScrollScanAt = -1f;
    public Transform ScrollContent;
    public readonly HashSet<ScrollRect> HookedScrolls = new();
    public int MeasuredFrame = -1;
    public readonly List<HiddenBackdrop> Hidden = new();

    /// <summary>Game panels left on show by <c>UI.MenuPanels</c> (<see cref="BackdropStrip"/>); the plate steps aside
    /// where one covers the content (<see cref="BackplateView"/>). Entries die with their page: test for null.</summary>
    public readonly List<Graphic> KeptPanels = new();

    /// <summary>Dimmers that were off at scan time: hidden once they switch on.</summary>
    public readonly List<Graphic> PendingDimmers = new();
    public readonly List<TMPro.TMP_Text> HaloTexts = new();
    public readonly List<Material> HaloOriginals = new();

    /// <summary>What <see cref="MenuTextFloor"/> grew on this menu, as the game had it.</summary>
    public readonly Dictionary<TMPro.TMP_Text, TextOriginal> TextOriginals = new();
    public PopupOriginal Popup;

    /// <summary>The dark plate behind the menu (<see cref="BackplateView"/>), null until first fitted.</summary>
    public Image Plate;

    /// <summary>What the plate was last fitted around, in canvas pixels about the pivot (self-test).</summary>
    public Vector2 PlateContentMin,
        PlateContentMax;

    /// <summary>How wide the plate looks from the eye, degrees, at the last fit (self-test).</summary>
    public float PlateSpanDegrees;

    /// <summary>Width of the menu plate's soft rim outside its fitted core, canvas pixels.</summary>
    public float PlateFringe;

    /// <summary>The content was too scattered for a plate at the last fit (<see cref="BackplateView"/>).</summary>
    public bool PlateScattered;

    /// <summary>A hidden opaque dimmer showing now, and the parts drawn before it that it covers
    /// (<see cref="BackdropStrip.UpdateCover"/>).</summary>
    public Graphic Cover;
    public readonly List<CoveredPart> Covered = new();

    /// <summary>Menus: lazy follow of the panel's heading (<c>UI.MenuFollow</c>).</summary>
    public readonly LazyFollow Follow = new();

    /// <summary>Menus: keeps <see cref="Eye"/> with the head when the view is carried away (<see cref="EyeFollow"/>).</summary>
    public readonly EyeFollow EyeFollow = new();

    /// <summary>Menus: distance from the eye while following, eased and held against a wall's edge
    /// (<see cref="FollowDistance"/>); synced with <see cref="Scale"/> whenever a wall test places the panel.</summary>
    public readonly FollowDistance Distance = new();

    /// <summary>Menus: next wall test while the panel glides after the head.</summary>
    public float FollowWallAt;
}

/// <summary>
/// Finds every screen-space canvas the game shows, converts it to a world-space panel while VR is
/// running and places it every frame by kind. Detection is generic: canvases are picked up when their
/// <see cref="CanvasScaler"/> enables, when a <see cref="MenuWindow"/> opens, on scene load and by a slow
/// rescan, so canvases added in future game versions convert too.
/// </summary>
internal static class WorldCanvases
{
    private static readonly List<TrackedCanvas> tracked = new();

    /// <summary>Every canvas seen, for <see cref="BackdropProbe"/>. Index it; do not hold on to it.</summary>
    internal static List<TrackedCanvas> Tracked => tracked;
    private static readonly HashSet<int> known = new();
    private static readonly List<Canvas> pending = new();
    private static readonly HashSet<int> convertedRoots = new();
    private static readonly List<Graphic> graphics = new();
    private static readonly List<ScrollRect> scrolls = new();
    private static bool converting;
    private static int forcedFrame = -1;

    // Re-measure an open menu this often, so a page switch (pause -> settings) resizes it.
    private const float MeasureSeconds = 0.5f;

    // Longest a page may take to scale in before its size counts as settled (ScaleOnEnable default 0.25 s).
    private const float SettleSeconds = 0.6f;

    // Wait after a popup covers or uncovers the page before the plate refits to what is left.
    private const float CoverMeasureSeconds = 0.05f;

    // A scrolled list is rescanned at most this often (a drag or fling reports every frame).
    private const float ScrollScanSeconds = 0.15f;

    public static bool IsConverted(Canvas root) => convertedRoots.Contains(root.GetInstanceID());

    /// <summary>A fingertip may poke this root canvas (<see cref="MenuPoke"/>): an open menu or interactive custom
    /// panel, never the HUD, wheels or loading looks.</summary>
    public static bool TakesPoke(Canvas root)
    {
        var id = root.GetInstanceID();
        foreach (var t in tracked)
            if (t.Id == id)
                return t.Converted
                    && t.IsOpen
                    && (
                        t.Kind == CanvasKind.Menu
                        || (
                            t.Kind == CanvasKind.Custom
                            && t.Placement != null
                            && t.Placement.Interactive
                        )
                    );
        return false;
    }

    /// <summary>How many backdrops are hidden on a converted root canvas, and how many of those GraphicRaycaster
    /// would now skip (self-test).</summary>
    public static int HiddenBackdrops(Canvas root, out int unraycastable)
    {
        unraycastable = 0;
        var id = root.GetInstanceID();
        foreach (var t in tracked)
            if (t.Id == id)
            {
                unraycastable = BackdropStrip.Unraycastable(t);
                // Graphics destroyed with their rows (a tab switch) stay listed until the next scan prunes them.
                int live = 0;
                foreach (var h in t.Hidden)
                    if (h.Graphic != null)
                        live++;
                return live;
            }
        return 0;
    }

    /// <summary>Where an open menu's content centre sits (self-test). False when the canvas is not a placed menu.</summary>
    public static bool TryMenuCentre(Canvas root, out Vector3 centre)
    {
        centre = default;
        var id = root.GetInstanceID();
        foreach (var t in tracked)
            if (t.Id == id && t.WasOpen)
            {
                centre = t.Position;
                return true;
            }
        return false;
    }

    public static void Track(Canvas canvas)
    {
        if (canvas != null)
            pending.Add(canvas);
    }

    /// <summary>A window opened on this canvas: place it in front of the head again.</summary>
    public static void Reopen(Canvas canvas)
    {
        if (canvas == null)
            return;
        Track(canvas);
        var id = canvas.rootCanvas.GetInstanceID();
        foreach (var t in tracked)
            if (t.Id == id)
            {
                t.WasOpen = false;
                t.Rescan = true;
            }
    }

    /// <summary>New content on an open menu without a change of page, built by code that does not mark itself: another
    /// mod's settings page, or the game's own when our window failed. Hides its backdrops and halos its text before it
    /// fades in. Scanned this frame and again the next: ShowSettings destroys the old rows with a deferred Destroy
    /// (SharedSettingsMenu.cs:46-49), so this frame the layout stacks the new rows below the old ones, partly off the
    /// canvas, where the scan cannot measure them.</summary>
    public static void Restrip(Component inside)
    {
        if (inside == null)
            return;
        var canvas = inside.GetComponentInParent<Canvas>();
        if (canvas == null)
            return;
        var id = canvas.rootCanvas.GetInstanceID();
        foreach (var t in tracked)
            if (t.Id == id && t.Strip)
            {
                t.Rescan = true;
                t.RescanFrame = Time.frameCount + 1;
            }
        MarkOnTop(inside);
    }

    /// <summary>New content built into a menu held in front of a wall draws on top at once, like the rest of it. A rail
    /// of the settings, built after the last mark, stayed depth tested behind the elevator wall (live run 3a1b2f9).
    /// Content of ours that is built later marks itself, <see cref="LookKit.FollowWall"/>.</summary>
    private static void MarkOnTop(Component inside)
    {
        var canvas = inside != null ? inside.GetComponentInParent<Canvas>() : null;
        if (canvas == null)
            return;
        var id = canvas.rootCanvas.GetInstanceID();
        foreach (var t in tracked)
            if (t.Id == id && t.WallOnTop)
                OnTop.SetWall(t.Rect, true);
    }

    /// <summary>The converted menu holding <paramref name="inside"/> is drawn on top now (a wall holds it). Content built
    /// later asks this (<see cref="LookKit.FollowWall"/>). <paramref name="inside"/> has to be active, or its canvas is
    /// not found.</summary>
    public static bool WallOnTopOf(Component inside)
    {
        var canvas = inside != null ? inside.GetComponentInParent<Canvas>() : null;
        if (canvas == null)
            return false;
        var id = canvas.rootCanvas.GetInstanceID();
        foreach (var t in tracked)
            if (t.Id == id)
                return t.WallOnTop;
        return false;
    }

    public static void Scan(bool includeInactive)
    {
        pending.AddRange(
            Object.FindObjectsByType<Canvas>(
                includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude,
                FindObjectsSortMode.None
            )
        );
    }

    /// <summary>Forget canvases that died with the old scene so their ids can be pruned.</summary>
    public static void OnSceneLoaded()
    {
        known.Clear();
        for (int i = tracked.Count - 1; i >= 0; i--)
        {
            if (tracked[i].Canvas == null)
            {
                convertedRoots.Remove(tracked[i].Id);
                tracked.RemoveAt(i);
            }
            else
                known.Add(tracked[i].Id);
        }
    }

    public static void ProcessPending()
    {
        for (int i = 0; i < pending.Count; i++)
        {
            var canvas = pending[i];
            if (canvas == null)
                continue;
            var root = canvas.isRootCanvas ? canvas : canvas.rootCanvas;
            // Only a placed canvas is remembered: one left alone (drawn into a texture, already world space) is
            // looked at again on every rescan, so a canvas that later draws to the screen still gets placed and no
            // game canvas can stay flat in the headset.
            if (known.Contains(root.GetInstanceID()) || !ShouldConvert(root))
                continue;
            known.Add(root.GetInstanceID());
            Add(root);
        }
        pending.Clear();
    }

    private static bool ShouldConvert(Canvas root)
    {
        switch (root.renderMode)
        {
            case RenderMode.ScreenSpaceOverlay:
                return true;
            case RenderMode.ScreenSpaceCamera:
                // Canvases drawn into a render texture (hero card, photobooth, guidebook) are already 3D. A canvas
                // whose own camera is off draws only on that camera's manual Render(): the guidebook pages'
                // Book/Camera (disabled in the prefab, rendered at Guidebook.cs:243) loses its shared target when a
                // page's OnDisable destroys it (Guidebook.cs:122) before OpenSinglePage copied it (Guidebook.cs:97),
                // and every page would otherwise float in the view at once.
                var cam = root.worldCamera;
                return cam == null || (cam.enabled && cam.targetTexture == null);
            default:
                return false;
        }
    }

    private static void Add(Canvas root)
    {
        var windows = new List<MenuWindow>(root.GetComponentsInChildren<MenuWindow>(true));
        windows.AddRange(root.GetComponentsInParent<MenuWindow>(true));
        var hasSelectables = root.GetComponentsInChildren<Selectable>(true).Length > 0;
        var kind = CanvasRules.Classify(root, hasSelectables, windows.Count > 0, out var placement);

        var rect = (RectTransform)root.transform;
        var scaler = root.GetComponent<CanvasScaler>();
        var size =
            scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize
                ? scaler.referenceResolution
                : rect.sizeDelta;
        if (size.x < 1f || size.y < 1f)
            size = new Vector2(1920f, 1080f);

        var modal = root.GetComponentInParent<Modal>(true);
        if (modal == null)
            modal = root.GetComponentInChildren<Modal>(true);
        var pages = root.GetComponentInParent<UIPageHandler>(true);
        if (pages == null)
            pages = root.GetComponentInChildren<UIPageHandler>(true);

        var t = new TrackedCanvas
        {
            Canvas = root,
            Rect = rect,
            Id = root.GetInstanceID(),
            Kind = kind,
            Placement = placement,
            Windows = windows.ToArray(),
            Modal = modal,
            Pages = pages,
            Size = size,
            Strip = kind == CanvasKind.Menu || CanvasRules.StripsBackdrops(placement),
        };
        tracked.Add(t);
        Plugin.Log.LogDebug(
            $"[ui.world] canvas '{root.name}' ({root.renderMode}, sort {root.sortingOrder}) -> {kind}"
        );
        if (converting)
            Convert(t);
    }

    public static void ConvertAll()
    {
        converting = true;
        foreach (var t in tracked)
            Convert(t);
    }

    public static void RevertAll()
    {
        converting = false;
        foreach (var t in tracked)
            Revert(t);
    }

    private static void Convert(TrackedCanvas t)
    {
        if (t.Converted || t.Canvas == null || t.Kind is CanvasKind.Hidden or CanvasKind.Fade)
            return;
        var canvas = t.Canvas;
        t.OriginalMode = canvas.renderMode;
        t.OriginalCamera = canvas.worldCamera;
        t.OriginalScale = t.Rect.localScale;
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = LaserPointer.EventCamera;
        SortOverWorld(t);
        t.Rect.sizeDelta = t.Size;
        t.Converted = true;
        t.WasOpen = false;
        convertedRoots.Add(t.Id);
        if (t.Strip)
        {
            t.StripWasOpen = false;
            Strip(t);
            t.NextMeasure = 0f;
        }
        if (t.Kind == CanvasKind.Names)
            Apply(t, Vector3.zero, Quaternion.identity, 0.001f * t.Size.x);
    }

    private static void Revert(TrackedCanvas t)
    {
        convertedRoots.Remove(t.Id);
        if (!t.Converted || t.Canvas == null)
            return;
        t.Canvas.renderMode = t.OriginalMode;
        t.Canvas.worldCamera = t.OriginalCamera;
        t.Rect.localScale = t.OriginalScale;
        foreach (var (c, order) in t.OriginalOrders)
            if (c != null)
                c.sortingOrder = order;
        t.OriginalOrders.Clear();
        // Unconditional: custom placements (end report, keyboard) mark their own canvas on top.
        t.WallOnTop = false;
        OnTop.SetWall(t.Rect, false);
        BackdropStrip.Restore(t, panelsOnly: false);
        MenuTextFloor.Restore(t);
        BackplateView.Remove(t);
        t.Converted = false;
        if (t.Kind == CanvasKind.Names)
            ResetNameTags(t.Canvas);
    }

    /// <summary>Lifts the canvas and its own-sorting sub-canvases above the world's transparents
    /// (<see cref="DrawOrder.WorldCanvas"/>), keeping their order among themselves. Popups at 10000 and up (a TMP
    /// dropdown list sorts at 30000) already draw over everything they belong to and keep their order.</summary>
    private static void SortOverWorld(TrackedCanvas t)
    {
        t.OriginalOrders.Clear();
        // shortcut: sub-canvases added after conversion keep their order; none of the game's do (no sortingOrder writes).
        foreach (var c in t.Canvas.GetComponentsInChildren<Canvas>(true))
        {
            if ((c != t.Canvas && !c.overrideSorting) || c.sortingOrder >= 10000)
                continue;
            t.OriginalOrders.Add((c, c.sortingOrder));
            c.sortingOrder = DrawOrder.WorldCanvas(c.sortingOrder);
        }
        t.Held = false;
    }

    /// <summary>A page in a hand sorts over the hand UI (<see cref="DrawOrder.HeldPage"/>), and back once it is put
    /// down.</summary>
    private static void SortHeld(TrackedCanvas t)
    {
        bool held = HeldPage.Is(t.Canvas);
        if (t.Held == held)
            return;
        t.Held = held;
        foreach (var (c, order) in t.OriginalOrders)
            if (c != null)
                c.sortingOrder = held ? DrawOrder.HeldPage(order) : DrawOrder.WorldCanvas(order);
    }

    /// <summary>PlayerNamePatch rotates and scales every tag; vanilla UpdateName writes only the position
    /// (A/UIPlayerNames.cs:57), so flat play would keep the VR pose.</summary>
    private static void ResetNameTags(Canvas canvas)
    {
        // shortcut: assumes the prefab tags use identity rotation and unit scale; save the originals if that changes.
        var names = canvas.GetComponentInParent<UIPlayerNames>(true);
        if (names == null)
            names = canvas.GetComponentInChildren<UIPlayerNames>(true);
        if (names == null)
            return;
        foreach (var tag in names.playerNameText)
            if (tag != null)
            {
                tag.transform.localRotation = Quaternion.identity;
                tag.transform.localScale = Vector3.one;
            }
    }

    /// <summary>Metres along the ray to the nearest open menu's canvas rect it crosses, or -1. For the laser's beam where
    /// a panel has no raycast target (#137); runs only on frames with no hit.</summary>
    public static float PanelCrossing(Vector3 origin, Vector3 direction)
    {
        var nearest = -1f;
        var ray = new Ray(origin, direction);
        foreach (var t in tracked)
        {
            if (
                !t.IsOpen
                || t.Kind is not (CanvasKind.Menu or CanvasKind.Custom)
                || Mathf.Abs(t.Rect.lossyScale.x) < 1e-6f
                || !new Plane(t.Rect.forward, t.Rect.position).Raycast(ray, out var distance)
                || (nearest >= 0f && distance >= nearest)
            )
                continue;
            if (t.Rect.rect.Contains((Vector2)t.Rect.InverseTransformPoint(ray.GetPoint(distance))))
                nearest = distance;
        }
        return nearest;
    }

    /// <summary>Places every converted canvas for this frame. Returns whether an interactive panel is shown.</summary>
    public static bool Update(Transform head, HudLayout hud, UIWorldSettings cfg)
    {
        int openMenus = 0;
        for (int i = tracked.Count - 1; i >= 0; i--)
        {
            var t = tracked[i];
            if (t.Canvas == null)
            {
                convertedRoots.Remove(t.Id);
                tracked.RemoveAt(i);
                continue;
            }
            t.IsOpen = t.Converted && IsOpen(t);
            if (t.IsOpen && t.WasOpen && t.Kind is CanvasKind.Menu or CanvasKind.Custom)
                openMenus++;
        }

        bool interactive = false;
        foreach (var t in tracked)
        {
            if (!t.Converted)
                continue;
            if (t.Strip)
            {
                WatchPages(t);
                // A popup's opaque dimmer hides the page under it, so the plate refits to the popup alone, a few
                // frames on: the covered graphics' inherited alpha updates when the canvases next render.
                if (BackdropStrip.UpdateCover(t))
                    t.NextMeasure = Time.unscaledTime + CoverMeasureSeconds;
            }
            switch (t.Kind)
            {
                case CanvasKind.Hud:
                    Apply(t, hud.Position, hud.Rotation, hud.Scale * hud.MetersPerPixel * t.Size.x);
                    DrawOnTop(t, hud.OnTop, hud.Remark);
                    break;
                case CanvasKind.Info:
                    // A little closer than the HUD so the two never z-fight.
                    Apply(
                        t,
                        hud.Position - hud.Rotation * new Vector3(0f, 0f, 0.02f * hud.Scale),
                        hud.Rotation,
                        hud.Scale * hud.MetersPerPixel * t.Size.x
                    );
                    DrawOnTop(t, hud.OnTop, hud.Remark);
                    break;
                case CanvasKind.Custom:
                    var result = t.Placement.Place(
                        t.Canvas,
                        out var pos,
                        out var rot,
                        out var width
                    );
                    if (result == PlacementResult.Placed)
                    {
                        Apply(t, pos, rot, width);
                        interactive |= t.IsOpen && t.Placement.Interactive;
                    }
                    else if (result == PlacementResult.Hidden)
                        t.Rect.localScale = Vector3.zero;
                    else
                        interactive |=
                            PlaceMenu(t, head, cfg, ref openMenus) && t.Placement.Interactive;
                    break;
                case CanvasKind.Menu:
                    interactive |= PlaceMenu(t, head, cfg, ref openMenus);
                    break;
            }
            SortHeld(t);
            // Placed custom menus (title, boarding pass) are not measured by PlaceMenu.
            if (t.Strip && t.IsOpen)
            {
                MeasureIfDue(t);
                // On a fresh measure (twice a second on a settled menu), from the size and distance just drawn, so the
                // text follows a page switch, a live UI.MenuWidth and a glide. Not UI.MenuDistance: an open menu stays
                // where it is when that changes.
                if (t.Kind == CanvasKind.Menu && t.MeasuredFrame == Time.frameCount)
                    MenuTextFloor.Apply(
                        t,
                        Mathf.Abs(t.Rect.lossyScale.x),
                        Vector3.Distance(t.Position, t.Eye)
                    );
            }
            // A closed menu's plate hides, so the backdrop probe skips it; on reopen the first measure (PlaceMenu or
            // the line above, same frame) shows it again through BackplateView.Apply.
            else if (t.Strip && t.Plate != null && t.Plate.gameObject.activeSelf)
                t.Plate.gameObject.SetActive(false);
        }
        return interactive;
    }

    /// <summary>
    /// A menu opened, a window popped up or the page changed: hide any new backdrop before this frame renders
    /// and re-measure every frame until the page stops scaling in (ScaleOnEnable).
    /// </summary>
    private static void WatchPages(TrackedCanvas t)
    {
        var page = t.Pages != null ? t.Pages.currentPage : null;
        var opened = t.IsOpen && !t.StripWasOpen;
        t.StripWasOpen = t.IsOpen;
        if (t.RescanFrame >= 0 && Time.frameCount >= t.RescanFrame)
        {
            t.RescanFrame = -1;
            t.Rescan = true;
        }
        if (!opened && !t.Rescan && page == t.LastPage)
        {
            ScanScrolled(t);
            return;
        }
        t.LastPage = page;
        // Hidden placements scale the canvas to nothing: try again once it is placed.
        t.Rescan = Degenerate(t);
        if (!t.IsOpen || t.Rescan)
            return;
        Strip(t);
        t.NextMeasure = 0f;
        t.Retest = true;
        t.Settled = false;
        t.SettleUntil = Time.unscaledTime + SettleSeconds;
    }

    private static bool IsOpen(TrackedCanvas t)
    {
        if (!t.Canvas.isActiveAndEnabled)
            return false;
        if (t.Modal != null && !t.Modal.Visible)
            return false;
        // A page handler (pause menu) is shown while it is active; its windows are popups such as the
        // quit confirm (PauseMenuMainPage.cs:38), closed most of the time. Zorro OverlayUIHandler.IsOpen agrees.
        if (t.Pages != null)
            return t.Pages.isActiveAndEnabled;
        if (t.Windows.Length == 0)
            return true;
        foreach (var w in t.Windows)
            if (w != null && w.isOpen)
                return true;
        return false;
    }

    /// <summary>World-locked menu: spawned in front of the head when it opens, re-spawned if the
    /// player ends up far away from it (teleport, respawn), and tested against walls again whenever what it draws
    /// changes size (pause page to settings, a longer settings tab).</summary>
    private static bool PlaceMenu(
        TrackedCanvas t,
        Transform head,
        UIWorldSettings cfg,
        ref int openMenus
    )
    {
        if (!t.IsOpen)
        {
            t.WasOpen = false;
            return false;
        }

        // 2.2 m past where it opens (4 m at the default 1.8 m), scaled like the menu distance, so a far or rescaled
        // menu is not re-spawned every frame.
        var respawn = cfg.MenuDistanceWorld + Rig.RealScale.World(2.2f);
        if (!t.WasOpen || (t.Position - head.position).sqrMagnitude > respawn * respawn)
        {
            // The walls are tested against what the menu draws, so measure it first, even when WatchPages already
            // measured this frame (MeasureIfDue runs once a frame).
            if (!Degenerate(t))
            {
                // Still at its old pose: the plate keeps its last spread verdict until the placed measure.
                MeasureContent(t, placed: false);
                t.MeasuredFrame = Time.frameCount;
            }
            t.Eye = head.position;
            // Stack newer menus slightly closer, after the wall clamp, so two menus pulled to one wall never z-fight.
            t.Stack = 0.04f * openMenus;
            openMenus++;
            var yaw = PanelMath.YawOf(head.forward.ToNumerics(), head.up.ToNumerics());
            var turn = OpenTurn(t, t.Eye, yaw, cfg);
            t.Yaw = yaw + turn;
            ClearWalls(t, cfg, turn);
            t.Follow.Snap(t.Yaw, 0f, turn);
            t.Retest = true;
            t.WasOpen = true;
            t.NextMeasure = 0f;
        }

        MeasureIfDue(t);
        // A page that just opened, switched or refilled is tested while it scales in, and once more when it settles.
        if (t.Retest)
        {
            t.Retest = !t.Settled;
            ClearWalls(t, cfg, null);
        }
        if (cfg.MenuFollow.Value == MenuFollowMode.LazyFollow)
            FollowHead(t, head, cfg);

        // Sized by what the menu draws, not the whole 1920x1080 canvas: a small menu (pause) grows to a
        // readable size, full-screen ones keep MenuWidth. Its content centre stays where it spawned.
        var mpp = t.Scale * MenuMpp(t, cfg);
        var position = t.Position - t.Rotation * (Vector3)(t.ContentCenter * mpp);
        Apply(t, position, t.Rotation, mpp * t.Size.x);
        return true;
    }

    // Seconds between wall tests while a menu glides after the head (the 15 rays need not run every frame).
    private const float FollowWallSeconds = 0.1f;

    /// <summary>
    /// With a wall at your face, the turn (degrees off <paramref name="yaw"/>) toward the first heading within 45
    /// degrees that has room for the menu (<see cref="PanelMath.PickOpenYaw"/>); 0 when straight ahead has room. Up
    /// to 7 headings of 15 rays each: on open and when a glide starts or ends at a wall, never per frame.
    /// </summary>
    private static float OpenTurn(TrackedCanvas t, Vector3 eye, float yaw, UIWorldSettings cfg)
    {
        for (int i = 0; i < OpenYawSteps.Length; i++)
        {
            openDepths[i] = PanelDepth(t, eye, yaw + OpenYawSteps[i], cfg);
            if (!PanelMath.HasRoom(openDepths[i]))
                continue;
            for (int j = i + 1; j < OpenYawSteps.Length; j++)
                openDepths[j] = 0f;
            break;
        }
        return OpenYawSteps[PanelMath.PickOpenYaw(openDepths)];
    }

    /// <summary>
    /// <c>UI.MenuFollow</c> LazyFollow: the menu stays put while the head looks around it; once the head has been
    /// past <c>UI.MenuFollowAngle</c> (or a wide menu's edge) for a moment it glides back in front along its sight
    /// lines (<see cref="LazyFollow"/>), its eye point easing to the head's, tested against walls as it goes; a view
    /// carried more than half a metre from where it was placed takes the eye point along (<see cref="EyeFollow"/>). Its
    /// distance eases and holds at a wall's edge (<see cref="FollowDistance"/>). When the glide starts, or ends with a
    /// wall at the face, it heads for open space the way a menu opens (<see cref="OpenTurn"/>) instead of being pulled
    /// in to the 0.6 m minimum. Never while a trigger is held, a fingertip is on a control or the
    /// keyboard is up (<see cref="LaserPointer.HoldsPanels"/>), so nothing moves under a press; a laser that only rests
    /// on a panel is no hold (#8).
    /// </summary>
    private static void FollowHead(TrackedCanvas t, Transform head, UIWorldSettings cfg)
    {
        var dt = Time.unscaledDeltaTime;
        var wanted = cfg.MenuDistanceWorld;
        float halfSpan =
            Mathf.Atan(0.5f * t.ContentSize.x * MenuMpp(t, cfg) / wanted) * Mathf.Rad2Deg;
        t.Follow.Threshold = LazyFollow.ThresholdFor(cfg.MenuFollowAngle.Value, halfSpan);
        var yaw = PanelMath.YawOf(head.forward.ToNumerics(), head.up.ToNumerics());
        bool hold = LaserPointer.HoldsPanels;
        bool glided = t.Follow.Update(yaw, 0f, hold, dt);
        if (t.Follow.Started)
            t.Follow.Offset = OpenTurn(t, head.position, yaw, cfg);
        // A view carried off (spectating, a sliding body) takes the eye point along: never left behind the player.
        var carried = t
            .EyeFollow.Update(t.Eye.ToNumerics(), head.position.ToNumerics(), hold, dt)
            .ToUnity();
        bool moved = carried != t.Eye;
        bool settled = false;
        if (glided || moved)
        {
            t.Yaw = t.Follow.Yaw;
            t.Eye = glided
                ? Vector3.Lerp(
                    carried,
                    head.position,
                    ExpSmooth.Factor(1f / t.Follow.SmoothTime, dt)
                )
                : carried;
            settled = !t.Follow.Gliding && !t.EyeFollow.Gliding;
            var now = Time.unscaledTime;
            if (settled || now >= t.FollowWallAt)
            {
                t.FollowWallAt = now + FollowWallSeconds;
                var depth = PanelDepth(t, t.Eye, t.Yaw, cfg);
                t.Distance.Test(wanted, depth, FollowWallSeconds, settled);
                if (settled && !PanelMath.HasRoom(depth))
                {
                    // The head turned into a wall during the glide: go on to open space if a turn finds some.
                    var turn = OpenTurn(t, head.position, yaw, cfg);
                    if (Mathf.Abs(Mathf.DeltaAngle(turn, t.Follow.Offset)) > t.Follow.Settle)
                    {
                        t.Follow.Turn(turn);
                        settled = false;
                    }
                }
            }
        }
        else if (hold || !t.Distance.Easing)
            return;
        if (!hold)
            t.Distance.Step(dt);
        t.Scale = t.Distance.Distance / wanted;
        DrawOnTop(t, t.Distance.OnTop, remark: settled);
        var offset = PanelMath
            .InFront(
                t.Yaw,
                Mathf.Max(PanelMath.ComfortFloor, t.Distance.Distance - t.Stack),
                cfg.MenuTilt.Value
            )
            .ToUnity();
        t.Position = t.Eye + offset;
        t.Rotation = Quaternion.LookRotation(offset, Vector3.up);
        if (settled)
            Plugin.Log.LogInfo(
                $"[ui.world] menu '{t.Canvas.name}' followed the head to {t.Distance.Target:0.00} m"
                    + (
                        t.Follow.Offset != 0f
                            ? $", turned {t.Follow.Offset:0} deg toward open space"
                            : ""
                    )
                    + (t.Distance.OnTop ? ", drawn on top" : "")
            );
    }

    private static float MenuMpp(TrackedCanvas t, UIWorldSettings cfg) =>
        PanelMath.MenuMetersPerPixel(
            t.ContentSize.x,
            t.ContentSize.y,
            cfg.MenuWidthWorld,
            cfg.MenuDistanceWorld
        );

    /// <summary>
    /// Places the menu along <see cref="TrackedCanvas.Yaw"/> as far as <c>UI.MenuDistance</c> allows: when a wall,
    /// floor or prop is nearer than any part of the panel, or stands between that part and the eye, the panel comes
    /// toward the eye along the same sight lines (same angular size) to just in front of it. A retest after opening
    /// (<paramref name="turned"/> null) only ever brings it closer, never back out. Logs each opening and, once the
    /// page settles, any later move, with what limited it.
    /// </summary>
    private static void ClearWalls(TrackedCanvas t, UIWorldSettings cfg, float? turned)
    {
        var wanted = cfg.MenuDistanceWorld;
        var depth = PanelDepth(t, t.Eye, t.Yaw, cfg);
        var (clear, onTop) = PanelMath.FitBeforeWall(wanted, depth, PanelMath.NearestMenuDistance);
        if (turned == null)
        {
            clear = Mathf.Min(clear, t.Scale * wanted);
            // Held nearer than the fit (an earlier, tighter test): on top only if it still stands past the wall.
            onTop = clear > depth - PanelMath.WallGap;
        }
        var scale = clear / wanted;
        bool moved = turned != null || (t.Scale - scale) * wanted >= 0.005f;
        t.Moved = turned == null && (t.Moved || moved);
        if (moved)
        {
            t.Scale = scale;
            var offset = PanelMath
                .InFront(
                    t.Yaw,
                    Mathf.Max(PanelMath.ComfortFloor, clear - t.Stack),
                    cfg.MenuTilt.Value
                )
                .ToUnity();
            t.Position = t.Eye + offset;
            t.Rotation = Quaternion.LookRotation(offset, Vector3.up);
            t.Distance.Snap(clear, onTop);
        }
        else
            t.Distance.SetOnTop(onTop);
        // Re-marked on every test: a new page brings graphics the last mark never saw.
        DrawOnTop(t, onTop, remark: true);
        if (turned != null || (!t.Retest && t.Moved))
        {
            t.Moved = false;
            LogPlacement(t, cfg, depth, clear, turned);
        }
    }

    /// <summary>
    /// Walls a menu must stay in front of. The Airport scene puts its hall on Map, doors, stairs and the photo
    /// booth on MirrorHidden, mirrors on MIrror and desks, seats and fences on Default; the beach plane wreck is
    /// non-convex Map mesh colliders (all read from the scenes with UnityPy). Character is left out, and a hit with a
    /// rigidbody (held or dropped items, bodies) is skipped. Back faces count: in the wreck's cabin every ray starts
    /// inside its collider tube, and a default raycast passes through faces turned away from it.
    /// </summary>
    private static readonly int WallMask = LayerMask.GetMask(
        "Terrain",
        "Map",
        "Default",
        "MirrorHidden",
        "MIrror"
    );
    private static readonly RaycastHit[] wallHits = new RaycastHit[16];

    // Headings a menu may open toward when a wall is at your face, in order of preference.
    private static readonly float[] OpenYawSteps = { 0f, 15f, -15f, 30f, -30f, 45f, -45f };
    private static readonly float[] openDepths = new float[OpenYawSteps.Length];
    private static readonly string[] SampleColumn =
    {
        "left edge",
        "left",
        "middle",
        "right",
        "right edge",
    };
    private static readonly string[] SampleRow = { "bottom", "middle", "top" };
    private static Collider limit;
    private static int limitSample;

    /// <summary>
    /// How far ahead along <paramref name="yaw"/> the nearest wall stands in front of any part of the menu, as a
    /// depth on its centre line (infinity for none), with the panel as drawn at <c>UI.MenuDistance</c>.
    /// </summary>
    private static float PanelDepth(TrackedCanvas t, Vector3 eye, float yaw, UIWorldSettings cfg)
    {
        var wanted = cfg.MenuDistanceWorld;
        var size = t.ContentSize.x >= 1f && t.ContentSize.y >= 1f ? t.ContentSize : t.Size;
        var half =
            0.5f * PanelMath.MenuMetersPerPixel(size.x, size.y, cfg.MenuWidthWorld, wanted) * size;
        var offset = PanelMath.InFront(yaw, wanted, cfg.MenuTilt.Value).ToUnity();
        return WallDepth(eye, offset, Quaternion.LookRotation(offset, Vector3.up), half);
    }

    /// <summary>
    /// The wall test every world panel shares (menus, HUD, end report, cinema screen, keyboard, banners): how far
    /// ahead the nearest wall stands in front of any part of a panel centred at <paramref name="eye"/> +
    /// <paramref name="offset"/>, turned <paramref name="rotation"/>, <paramref name="half"/> metres half extents, as
    /// a depth on its centre line (infinity for none). <see cref="PanelMath.PanelSamples"/> rays from the eye to
    /// points across the panel; feed the result to <see cref="PanelMath.FitBeforeWall"/>. Placement only, never
    /// per frame at full rate.
    /// </summary>
    internal static float WallDepth(Vector3 eye, Vector3 offset, Quaternion rotation, Vector2 half)
    {
        var distance = offset.magnitude;
        float depth = float.PositiveInfinity;
        limit = null;
        var backfaces = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        try
        {
            for (int i = 0; i < PanelMath.PanelSamples; i++)
            {
                var s = PanelMath.PanelSample(i, half.x, half.y);
                var toPoint = offset + rotation * new Vector3(s.X, s.Y, 0f);
                var hit = WallAlong(eye, toPoint, out var c);
                var d = PanelMath.DepthAlong(hit, distance, toPoint.magnitude);
                if (d < depth)
                {
                    depth = d;
                    limit = c;
                    limitSample = i;
                }
            }
        }
        finally
        {
            Physics.queriesHitBackfaces = backfaces;
        }
        return depth;
    }

    /// <summary>Draws <paramref name="t"/> on top while a wall holds it nearer than its margin, depth tested again
    /// once the wall clears. Walks the canvas only on a change, or with <paramref name="remark"/> while on top.</summary>
    private static void DrawOnTop(TrackedCanvas t, bool on, bool remark = false)
    {
        if (t.WallOnTop == on && !(on && remark))
            return;
        t.WallOnTop = on;
        OnTop.SetWall(t.Rect, on);
    }

    private static readonly List<float> emDegrees = new();

    /// <summary>Median em height (TMP font size) of the menu's visible text, in degrees from the eye at the panel
    /// centre, so a menu size decision can come from numbers (P2-3). Wall pulls keep angular size, so this is the
    /// size at <c>UI.MenuDistance</c>. Placement only: it walks the canvas.</summary>
    private static string MedianEm(TrackedCanvas t, UIWorldSettings cfg)
    {
        if (t.Canvas == null)
            return "no text";
        var mpp = MenuMpp(t, cfg);
        emDegrees.Clear();
        foreach (var text in t.Canvas.GetComponentsInChildren<TMPro.TMP_Text>())
        {
            if (string.IsNullOrWhiteSpace(text.text) || text.color.a < 0.1f)
                continue;
            float px = text.fontSize * ScaleInCanvas(text.transform, t.Rect);
            emDegrees.Add(ReadableText.Degrees(px * mpp, cfg.MenuDistanceWorld));
        }
        if (emDegrees.Count == 0)
            return "no text";
        emDegrees.Sort();
        return $"text em median {emDegrees[emDegrees.Count / 2]:0.00} deg of {emDegrees.Count}";
    }

    /// <summary>Vertical scale of <paramref name="node"/> in canvas pixels, as the page settles. A page that just
    /// opened is still scaling in from zero (ScaleOnEnable.cs:14, <c>localScale = Vector3.zero</c> then a 0.25 s
    /// tween to one), so its own scale is taken as that end value: lossyScale read at the opening log gave every
    /// text 0 px ("text em median 0.00 deg"). An animated node (a menu button at 1, 1.1 while hovered; the badge popup)
    /// counts as 1 too, its value at rest, so <see cref="MenuTextFloor"/> never resizes a caption under the
    /// laser.</summary>
    internal static float ScaleInCanvas(Transform node, Transform canvas)
    {
        float scale = 1f;
        for (var p = node; p != null && p != canvas; p = p.parent)
            if (!p.TryGetComponent<ScaleOnEnable>(out _) && !p.TryGetComponent<Animator>(out _))
                scale *= p.localScale.y;
        return scale;
    }

    private static void LogPlacement(
        TrackedCanvas t,
        UIWorldSettings cfg,
        float depth,
        float clear,
        float? turned
    )
    {
        var name = t.Canvas != null ? t.Canvas.name : "?";
        var why =
            limit != null
                ? $"'{limit.name}' (layer {LayerMask.LayerToName(limit.gameObject.layer)}) {depth:0.00} m ahead at its "
                    + $"{SampleRow[limitSample / 5]} {SampleColumn[limitSample % 5]}"
                : "nothing in the way";
        var turn = turned is { } deg && deg != 0f ? $", turned {deg:0} deg toward open space" : "";
        var line =
            $"[ui.world] menu '{name}' {(turned != null ? "opened" : "resized")} at {clear:0.00} m{turn}: {why}; "
            + MedianEm(t, cfg);
        if (t.WallOnTop)
            Plugin.Log.LogWarning(
                line
                    + $"; held at the {PanelMath.NearestMenuDistance:0.0} m minimum and drawn on top"
            );
        else
            Plugin.Log.LogInfo(line);
    }

    /// <summary>Distance to the first wall on the way from <paramref name="origin"/> to
    /// <paramref name="origin"/> + <paramref name="toPoint"/>, or infinity. Placement only, never per frame (also
    /// player.look's spawn facing).</summary>
    internal static float WallAlong(Vector3 origin, Vector3 toPoint, out Collider hitCollider)
    {
        var length = toPoint.magnitude;
        int count = Physics.RaycastNonAlloc(
            origin,
            toPoint / length,
            wallHits,
            length,
            WallMask,
            QueryTriggerInteraction.Ignore
        );
        float nearest = float.PositiveInfinity;
        hitCollider = null;
        for (int i = 0; i < count; i++)
        {
            var h = wallHits[i];
            if (h.rigidbody == null && h.distance < nearest)
            {
                nearest = h.distance;
                hitCollider = h.collider;
            }
        }
        return nearest;
    }

    private static void MeasureIfDue(TrackedCanvas t)
    {
        // Once per frame: a second measure in the same frame would always look settled.
        if (
            Time.unscaledTime < t.NextMeasure
            || t.MeasuredFrame == Time.frameCount
            || Degenerate(t)
        )
            return;
        t.MeasuredFrame = Time.frameCount;
        var size = t.ContentSize;
        var center = t.ContentCenter;
        MeasureContent(t);
        if (t.Strip)
            BackdropStrip.Reassert(t);
        if (!t.Settled)
            t.Settled =
                Time.unscaledTime >= t.SettleUntil
                || (
                    (t.ContentSize - size).sqrMagnitude < 1f
                    && (t.ContentCenter - center).sqrMagnitude < 1f
                );
        t.NextMeasure = t.Settled ? Time.unscaledTime + MeasureSeconds : 0f;
    }

    /// <summary>A canvas scaled to nothing (Hidden placement) cannot map world corners back to pixels.</summary>
    private static bool Degenerate(TrackedCanvas t) => Mathf.Abs(t.Rect.lossyScale.x) < 1e-6f;

    /// <summary>
    /// Bounds of the drawn graphics in canvas pixels (relative to the canvas pivot), clipped to the canvas and
    /// skipping full-canvas ones (dimmers, vignettes). Nothing drawn means the whole canvas.
    /// </summary>
    private static void MeasureContent(TrackedCanvas t, bool placed = true)
    {
        var bounds = t.Rect.rect;
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        // The plate's own bounds: only what still draws (hidden backdrops are out), open dropdown lists included.
        var plateMin = min;
        var plateMax = max;
        t.Canvas.GetComponentsInChildren(false, graphics);
        foreach (var g in graphics)
        {
            if (!g.isActiveAndEnabled || g.color.a < 0.01f || g == t.Plate)
                continue;
            if (!Clip(t, g, bounds, out var lo, out var hi) || CoversCanvas(bounds, lo, hi))
                continue;
            if (BackplateView.Counts(t, g))
            {
                plateMin = Vector2.Min(plateMin, lo);
                plateMax = Vector2.Max(plateMax, hi);
            }
            if (IsPopup(t, g))
                continue;
            min = Vector2.Min(min, lo);
            max = Vector2.Max(max, hi);
        }
        graphics.Clear();
        if (t.Strip)
            BackplateView.Apply(t, plateMin, plateMax, placed);
        if (max.x <= min.x)
        {
            t.ContentSize = bounds.size;
            t.ContentCenter = bounds.center;
            return;
        }
        t.ContentSize = max - min;
        t.ContentCenter = (min + max) * 0.5f;
    }

    /// <summary>A popup drawn over the menu in its own sorting canvas (a dropdown's open list): transient, so it never
    /// resizes or moves the panel.</summary>
    private static bool IsPopup(TrackedCanvas t, Graphic g)
    {
        var c = g.canvas;
        return c != null && c != t.Canvas && c.overrideSorting;
    }

    /// <summary>Hides backdrops on the canvas, closed pages included, so they never flash before the next measure.
    /// Transparent ones too: a dimmer faded in later (color.a rising from 0) stays hidden.</summary>
    private static void Strip(TrackedCanvas t)
    {
        if (Degenerate(t))
            t.Rescan = true;
        else
        {
            // Rows spawned this frame (a settings tab) sit unlaid-out until the canvases rebuild; the rules judge
            // each graphic by its rect. Only on open, page change or rescan, never per frame.
            if (forcedFrame != Time.frameCount)
            {
                forcedFrame = Time.frameCount;
                Canvas.ForceUpdateCanvases();
            }
            BackdropStrip.Scan(t, !UIWorldFeature.Settings.MenuPanels.Value);
            HookScrolls(t);
        }
    }

    /// <summary>Listens to every scroll list on the canvas, once each. Runs with <see cref="Strip"/>, not per
    /// frame.</summary>
    private static void HookScrolls(TrackedCanvas t)
    {
        // Lists destroyed since the last scan would pile up here.
        t.HookedScrolls.RemoveWhere(s => s == null);
        t.Canvas.GetComponentsInChildren(true, scrolls);
        foreach (var sr in scrolls)
            // Our own lists bring nothing to hide or halo, and every scroll would scan all their rows.
            if (!sr.TryGetComponent<PanelPart>(out _) && t.HookedScrolls.Add(sr))
            {
                var list = sr;
                list.onValueChanged.AddListener(_ => Scrolled(t, list));
            }
        scrolls.Clear();
    }

    private static void Scrolled(TrackedCanvas t, ScrollRect list)
    {
        if (!t.Converted || !t.Strip)
            return;
        var content = list.content != null ? list.content : list.transform;
        if (t.ScrollScanAt < 0f)
            t.ScrollScanAt = Time.unscaledTime + ScrollScanSeconds;
        // Two lists scrolled within one wait: scan the whole canvas.
        else if (t.ScrollContent != content)
            content = null;
        t.ScrollContent = content;
    }

    /// <summary>Throttled rescan of a scrolled list: graphics already hidden are skipped, so only rows that came into
    /// view are judged. No layout pass and no wall retest: scrolling moves rows, it does not resize the menu.</summary>
    private static void ScanScrolled(TrackedCanvas t)
    {
        if (t.ScrollScanAt < 0f || Time.unscaledTime < t.ScrollScanAt || !t.IsOpen || Degenerate(t))
            return;
        t.ScrollScanAt = -1f;
        var content = t.ScrollContent;
        t.ScrollContent = null;
        BackdropStrip.Scan(t, !UIWorldFeature.Settings.MenuPanels.Value, content);
    }

    /// <summary>UI.MenuBackplate or its opacity changed: refit every open menu's plate next frame.</summary>
    public static void OnBackplateChanged()
    {
        foreach (var t in tracked)
            t.NextMeasure = 0f;
    }

    /// <summary>A menu's plate core (without its soft rim) and what it was fitted around, in canvas pixels about the pivot (self-test). False when
    /// the canvas has no plate on show.</summary>
    public static bool TryBackplate(
        Canvas root,
        out Rect plate,
        out Vector2 contentMin,
        out Vector2 contentMax,
        out Vector2 canvasSize,
        out bool raycastTarget,
        out float spanDegrees
    )
    {
        plate = default;
        contentMin = contentMax = canvasSize = default;
        raycastTarget = false;
        spanDegrees = 0f;
        var id = root.GetInstanceID();
        foreach (var t in tracked)
            if (t.Id == id && t.Plate != null && t.Plate.isActiveAndEnabled)
            {
                var rt = t.Plate.rectTransform;
                // The fitted core: the soft rim around it is drawn, but carries no text.
                var core = rt.sizeDelta - new Vector2(2f * t.PlateFringe, 2f * t.PlateFringe);
                plate = new Rect(rt.anchoredPosition - core * 0.5f, core);
                contentMin = t.PlateContentMin;
                contentMax = t.PlateContentMax;
                canvasSize = t.Rect.rect.size;
                raycastTarget = t.Plate.raycastTarget;
                spanDegrees = t.PlateSpanDegrees;
                return true;
            }
        return false;
    }

    /// <summary>UI.MenuPanels changed: show or hide the panels on every converted menu at once.</summary>
    public static void OnMenuPanelsChanged()
    {
        foreach (var t in tracked)
            if (t.Converted && t.Strip)
            {
                BackdropStrip.Restore(t, panelsOnly: true);
                t.Rescan = true;
            }
    }

    /// <summary>A graphic's rect in canvas pixels, cut to every Mask and RectMask2D above it (the HUD plate's rule,
    /// <see cref="HudPlate.Visible"/>) and to the canvas. Rows scrolled out of a list's viewport draw nothing, yet
    /// counted whole they grew the plate and moved the panel. False when nothing is left.</summary>
    internal static bool Clip(
        TrackedCanvas t,
        Graphic g,
        Rect bounds,
        out Vector2 lo,
        out Vector2 hi
    )
    {
        bool shown = HudPlate.Visible(t.Rect, g, out var min, out var max);
        shown = shown && MenuBackplate.ClipTo(ref min, ref max, bounds.min.N(), bounds.max.N());
        lo = new Vector2(min.X, min.Y);
        hi = new Vector2(max.X, max.Y);
        return shown;
    }

    /// <summary>Full-canvas graphics (dimmers, vignettes) span most of the canvas both ways.</summary>
    private static bool CoversCanvas(Rect bounds, Vector2 lo, Vector2 hi) =>
        hi.x - lo.x >= bounds.width * BackdropRules.FullCanvas
        && hi.y - lo.y >= bounds.height * BackdropRules.FullCanvas;

    private static void Apply(
        TrackedCanvas t,
        Vector3 position,
        Quaternion rotation,
        float widthMeters
    )
    {
        var rect = t.Rect;
        rect.SetPositionAndRotation(position, rotation);
        var parentScale = rect.parent != null ? rect.parent.lossyScale.x : 1f;
        if (Mathf.Abs(parentScale) < 1e-6f)
            parentScale = 1f;
        var scale = PanelMath.MetersPerPixel(widthMeters, t.Size.x) / parentScale;
        if (rect.localScale.x != scale || rect.localScale.y != scale)
            rect.localScale = new Vector3(scale, scale, scale);
        if (rect.sizeDelta != t.Size)
            rect.sizeDelta = t.Size;
    }
}
