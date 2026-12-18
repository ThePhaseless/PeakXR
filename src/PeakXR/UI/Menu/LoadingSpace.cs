using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.World;
using PeakXR.VR;
using PeakXR.XR;
using Photon.Pun;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Zorro.Core;

namespace PeakXR.UI.Menu;

/// <summary>
/// A void holding the game's own loading screen, shown while a level loads, during the boot splash and on the
/// frame before a leave freezes on its scene load. The screen's flat backing card is hidden
/// (<see cref="ScreenBacking"/>) so its art floats in layers at different depths, and each screen gets its own
/// look (<see cref="LoadingLook"/>): the plain screens over a floor that fades into a void coloured from their
/// backing (<see cref="LoadingPalette"/>), the white warp in a capped white void with motes, the flight as a
/// planetarium (<see cref="LoadingPlanetarium"/>), the splash in place of its camera with its particles live
/// (<see cref="LoadingSplash"/>), and a black void reading the game's "LOADING...". It has its own head-tracked
/// camera, on top of every other camera, so tracking stays alive even while the old scene is torn down and the new
/// one has no camera yet. Only the game's own visuals and runtime-built UI graphics are used (no new assets, no URP
/// shaders that might be stripped).
/// </summary>
[DefaultExecutionOrder(30500)]
internal sealed class LoadingSpace : MonoBehaviour, ICanvasPlacement
{
    private static readonly Vector3 Center = new(0f, -10000f, 0f);
    private const float PanelDistance = 3f;
    private const float PanelWidth = 2.4f;
    private const float EyeHeight = 1.6f;

    // Floor cells relative to the line colour (cells come out at about the horizon colour).
    private const float GridCell = 0.23f;

    private const float BlendSeconds = 1.2f;

    // Floor half size: the radial fade melts its rim into the void long before the edge.
    private const float FloorHalf = 30f;

    // World-space UI sorts by order, then by distance: the floor's centre is nearer the eye than anything on it,
    // so without a lower order it is drawn over the progress and skip rings.
    private const int RoomOrder = DrawOrder.LoadingRoom;

    // Gap between the screen's top-level layers, back to front, and the most a screen spreads, per look.
    private const float LayerStep = 0.06f;
    private const float MaxLayerSpread = 0.36f;
    private const float PlaneLayerStep = 0.12f;
    private const float PlaneLayerSpread = 0.6f;
    private const float SplashLayerStep = 0.15f;
    private const float SplashLayerSpread = 0.9f;

    // White void motes: count, size range (m), colour (share of the void) and alpha.
    private const int MoteCount = 24;
    private const float MoteTint = 0.6f;
    private const float MoteAlpha = 0.5f;

    // The flight screen's star sphere round the player: count; it hangs as far out as the grid sky.
    private const int StarCount = 160;

    // The leaving label: canvas pixels and metres per pixel.
    private const float LabelScale = 0.002f;

    // Progress and skip rings: the skip ring is faint while the splash can be skipped, filling while a button is held.
    // They stand a little in front of the art, LoadingLayout.RingDegrees across from the eye.
    private const float RingDistance = PanelDistance - 0.05f;
    private static readonly float RingSize = VoiceIndicator.WorldSize(
        RingDistance,
        LoadingLayout.RingDegrees
    );

    // Most a loading screen's text may grow: past this it would cover the art it labels.
    private const float MaxTextGrowth = 3f;

    private GameObject space;
    private Transform origin;
    private Camera cam;
    private Transform progressRing;
    private Image progressBack;
    private Image progressImage;
    private Transform skipRing;
    private Image skipBack;
    private Image skipFill;
    private GameObject floor;
    private RawImage grid;
    private RawImage horizonFade;
    private Quaternion facing = Quaternion.identity;

    // The head's floor point when the room opened: the panel is centred on the player, wherever they stand.
    private Vector3 anchor;
    private MainCamera hiddenMain;
    private Camera hiddenCam;
    private int hiddenMask;
    private UniversalAdditionalCameraData hiddenData;
    private bool hiddenPost;
    private Camera splashCam;
    private int splashMask;
    private FadeSphere fadeSphere;
    private GameObject leaving;
    private TextMeshProUGUI leavingText;
    private bool leavingFont;
    private GameObject motes;
    private readonly Image[] moteImages = new Image[MoteCount];
    private readonly Vector3[] moteBase = new Vector3[MoteCount];
    private bool moteSprite;
    private bool moteSpriteTried;
    private bool ringSpriteSet;
    private static Sprite gameRing;
    private static bool gameRingTried;
    private static Sprite generatedRing;
    private GameObject starSphere;
    private readonly Image[] starImages = new Image[StarCount];
    private static bool lookNamesLogged;

    private LoadingLook look = LoadingLook.Simple;
    private LoadingSplash splash;
    private readonly LoadingPlanetarium planetarium = new();
    private Color whiteVoid = Color.white;

    // A moment after adoption, one line on whether the offsets written then still hold (an Animator may undo them).
    private float adoptTime;
    private bool holdLogged;

    // The current screen: hidden backing, inked dark art, lifted layers. Undone in Release.
    private readonly ScreenBacking backing = new();
    private readonly List<Rgba> fills = new();
    private readonly List<Graphic> kept = new();
    private readonly List<Graphic> inked = new();
    private readonly List<Color> inkedColors = new();
    private readonly List<Transform> layers = new();
    private readonly List<float> layerZ = new();
    private readonly List<float> layerSet = new();
    private readonly List<Transform> grown = new();
    private readonly List<Vector3> grownScale = new();
    private readonly HashSet<int> seen = new();
    private static readonly Vector3[] Corners = new Vector3[4];

    // Where the screen floats: scaled and lifted so its art fits the view and stays above the floor.
    private LoadingLayout layout = new(PanelWidth / 1920f, EyeHeight, EyeHeight);

    // How far out the rings stand: the panel's distance, or nearer under the splash logo.
    private float ringDistance = RingDistance;

    // Eye height over the room's floor (anchor.y) the current screen is laid out for: the head's at adoption.
    private float eyeHeight = EyeHeight;
    private float canvasWidth = 1920f;
    private Rgba? destination;
    private Rgba? airportKey;

    private LoadingPalette fromPalette = LoadingPalette.Default;
    private LoadingPalette toPalette = LoadingPalette.Default;
    private LoadingPalette palette = LoadingPalette.Default;
    private float blendStart;
    private bool blending;

    public bool Interactive => false;

    public bool Shown { get; private set; }

    /// <summary>A loading room is up: ui.runflow holds its beach wake-up fade until it is gone.</summary>
    public static bool RoomUp { get; private set; }

    /// <summary>The look in use (self-test).</summary>
    internal LoadingLook Look => look;

    /// <summary>The head-tracked loading camera (self-test).</summary>
    internal Camera Camera => cam;

    internal bool FloorShown => floor.activeInHierarchy;

    internal bool MotesShown => motes.activeInHierarchy;

    /// <summary>The point the flight screen is laid out from: the head at adoption over where it stood (self-test).</summary>
    internal Vector3 EyePoint => origin.TransformPoint(anchor + Vector3.up * eyeHeight);

    /// <summary>The way the room faces (self-test).</summary>
    internal Vector3 Ahead => origin.rotation * facing * Vector3.forward;

    /// <summary>How far the screen's art reaches from the eye now, in degrees up, down and to the side, measured on
    /// the drawn rects of the shown kept graphics, and the smallest text's height in degrees at the panel distance,
    /// the measure GrowText grows it to (self-test).</summary>
    internal (float Up, float Down, float Side, float Text) ArtAngles()
    {
        var eye = EyePoint;
        var rotation = origin.rotation * facing;
        float up = 0f,
            down = 0f,
            side = 0f,
            text = float.MaxValue;
        foreach (var g in kept)
        {
            if (g == null || !g.isActiveAndEnabled)
                continue;
            var rt = g.rectTransform;
            if (g is TMPro.TMP_Text tmp)
            {
                // As GrowText measures it: the font's height in metres at the panel distance.
                var rootScale = Mathf.Abs(tmp.canvas.rootCanvas.transform.lossyScale.y);
                if (rootScale > 1e-9f)
                {
                    var h =
                        tmp.fontSize
                        * Mathf.Abs(rt.lossyScale.y)
                        / rootScale
                        * layout.MetersPerUnit;
                    text = Mathf.Min(
                        text,
                        2f * Mathf.Atan(h * 0.5f / PanelDistance) * Mathf.Rad2Deg
                    );
                }
            }
            var r = Drawn(g, rt.rect, rt.pivot);
            Corners[0] = new Vector3(r.xMin, r.yMin);
            Corners[1] = new Vector3(r.xMin, r.yMax);
            Corners[2] = new Vector3(r.xMax, r.yMin);
            Corners[3] = new Vector3(r.xMax, r.yMax);
            for (int i = 0; i < 4; i++)
            {
                var v = Quaternion.Inverse(rotation) * (rt.TransformPoint(Corners[i]) - eye);
                if (v.z < 1e-3f)
                    continue;
                var a = Mathf.Atan2(v.y, v.z) * Mathf.Rad2Deg;
                up = Mathf.Max(up, a);
                down = Mathf.Max(down, -a);
                side = Mathf.Max(side, Mathf.Abs(Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg));
            }
        }
        return (up, down, side, text == float.MaxValue ? 0f : text);
    }

    /// <summary>Stars of the flight screen's sphere shown more than 30 degrees under the eye and behind it, and the
    /// least width (cm) and alpha of any shown star (self-test); all 0 while hidden.</summary>
    internal (int Below, int Behind, float MinWidth, float MinAlpha) StarSpread()
    {
        if (!starSphere.activeInHierarchy)
            return (0, 0, 0f, 0f);
        float minWidth = float.MaxValue,
            minAlpha = float.MaxValue;
        var eye = EyePoint;
        var forward = origin.rotation * facing * Vector3.forward;
        var cut = 0.5f * LoadingPlanetarium.SkyMeters;
        int below = 0,
            behind = 0;
        foreach (var star in starImages)
        {
            if (!star.enabled)
                continue;
            minWidth = Mathf.Min(minWidth, star.rectTransform.rect.width);
            minAlpha = Mathf.Min(minAlpha, star.color.a * star.canvasRenderer.GetAlpha());
            var d = star.transform.position - eye;
            if (d.y < -cut)
                below++;
            if (Vector3.Dot(d, forward) < -cut)
                behind++;
        }
        return minWidth == float.MaxValue ? (0, 0, 0f, 0f) : (below, behind, minWidth, minAlpha);
    }

    /// <summary>The leaving void is up (scene cut).</summary>
    internal bool Leaving => look == LoadingLook.Leaving && Shown;

    internal LoadingPlanetarium Planetarium => planetarium;

    internal LoadingSplash Splash => splash;

    /// <summary>Graphics of the current screen drawn in the void's ink instead of their own colour (self-test).</summary>
    internal int InkedCount => inked.Count;

    /// <summary>Frame the leaving void last came up, -1 before (self-test).</summary>
    internal static int LeavingFrame { get; private set; } = -1;

    /// <summary>Raised in the frame the leaving void comes up, the only frame it renders before the load blocks
    /// (self-test: its shot must be queued in that frame).</summary>
    internal static event System.Action LeavingShown;

    public static LoadingSpace Create()
    {
        var go = new GameObject("PeakXR_LoadingSpace");
        DontDestroyOnLoad(go);
        var loading = go.AddComponent<LoadingSpace>();
        loading.Build();
        return loading;
    }

    /// <summary>Shows the room. <paramref name="sceneCamera"/>: a scene camera that is not the game's
    /// <see cref="MainCamera"/> (the splash camera) to cull while the room covers it.</summary>
    public void Show(Camera sceneCamera = null)
    {
        if (look == LoadingLook.Leaving)
            look = LoadingLook.Simple;
        if (sceneCamera != splashCam)
        {
            CullSplash(sceneCamera);
            // Adopt the screen again now that the splash camera is known.
            Release();
        }
        FaceHead();
        if (splashCam != null)
        {
            // The eye stands where the splash camera stood; the splash is drawn by this camera from there.
            var head = VRInput.HeadTracked ? VRInput.HeadPosition : cam.transform.localPosition;
            LoadingSplash.Align(splashCam, origin, head, HeadYaw());
            look = LoadingLook.Splash;
            toPalette = LoadingPalette.Default;
            cam.backgroundColor = Color.black;
        }
        else
        {
            origin.SetPositionAndRotation(Center, Quaternion.identity);
            cam.cullingMask = ~0;
        }
        PlaceProgress();
        SetSkipProgress(0f);
        TrackHead();
        // Shown from black: take the screen's colours at once, no visible blend.
        blending = false;
        ApplyPalette(toPalette);
        space.SetActive(true);
        Shown = RoomUp = true;
        HideGameCamera();
        ApplyLook();
    }

    /// <summary>The frame before a synchronous scene load freezes the headset on its last image: a black void with a
    /// still "LOADING..." label, drawn over everything (this camera's fade sphere is off, and it covers the rig
    /// camera and its fade). Fully synchronous, no easing: the frame this runs in is the one kept. A loading canvas
    /// still alive is never adopted again while it shows (<see cref="Place"/>).</summary>
    public void ShowLeaving()
    {
        Undo();
        seen.Clear();
        look = LoadingLook.Leaving;
        blending = false;
        CullSplash(null);
        FaceHead();
        origin.SetPositionAndRotation(Center, Quaternion.identity);
        cam.cullingMask = ~0;
        cam.backgroundColor = Color.black;
        PrepareLabel();
        var head = VRInput.HeadTracked ? VRInput.HeadPosition.y : EyeHeight;
        leaving.transform.SetPositionAndRotation(
            origin.TransformPoint(
                new Vector3(anchor.x, head, anchor.z) + facing * new Vector3(0f, 0f, PanelDistance)
            ),
            origin.rotation * facing
        );
        space.SetActive(true);
        Shown = RoomUp = true;
        HideGameCamera();
        TrackHead();
        ApplyLook();
        LeavingFrame = Time.frameCount;
        Plugin.Log.LogInfo($"[ui.menu] leaving void up at frame {LeavingFrame}");
        LeavingShown?.Invoke();
    }

    public void Hide()
    {
        space.SetActive(false);
        Shown = RoomUp = false;
        RestoreGameCamera();
        CullSplash(null);
        cam.cullingMask = ~0;
        look = LoadingLook.Simple;
        origin.SetPositionAndRotation(Center, Quaternion.identity);
        fadeSphere.gameObject.SetActive(true);
    }

    /// <summary>Faces the space the way the player is looking now, so nobody has to turn around, centred on where
    /// they stand.</summary>
    private void FaceHead()
    {
        facing = Quaternion.Euler(0f, HeadYaw(), 0f);
        var head = VRInput.HeadTracked ? VRInput.HeadPosition : Vector3.zero;
        anchor = new Vector3(head.x, 0f, head.z);
        StandRoom();
    }

    /// <summary>Puts the room's floor under the head and takes the eye height over it: the tracking origin is no floor
    /// where the runtime tracks none (#343).</summary>
    private void StandRoom()
    {
        var head = VRInput.HeadTracked ? VRInput.HeadPosition.y : float.NaN;
        anchor.y = HeightCalibration.LayoutFloor(
            XRRuntimeInfo.FloorTracking,
            head,
            XRBootstrapDriver.KnownWorn
        );
        eyeHeight = HeightCalibration.LayoutEye(head - anchor.y, EyeHeight);
        floor.transform.localPosition = new Vector3(0f, anchor.y, 0f);
    }

    /// <summary>The player recentered, here or from the headset's menu: the room stands in front of them again, its
    /// screen laid out anew for where the eyes are now. The splash is a timeline seen from its own camera: only the eye
    /// goes back there. The leaving void is one frozen frame and stays.</summary>
    private void Recentered()
    {
        if (look == LoadingLook.Leaving)
            return;
        if (splashCam != null)
        {
            FaceHead();
            LoadingSplash.Align(splashCam, origin, VRInput.HeadPosition, HeadYaw());
            PlaceProgress();
            return;
        }
        Release();
        Show();
    }

    private static float HeadYaw() =>
        VRInput.HeadTracked ? BodySlotLayout.HeadYawDeg(VRInput.HeadRotation.N()) : 0f;

    /// <summary>What shows for the current look: the floor only under the plain screens, the progress ring for
    /// loads (the flight screen too: its own bar does not show in the planetarium), the skip ring for the splash,
    /// motes in the white void, the label while leaving.</summary>
    private void ApplyLook()
    {
        UseRingSprite();
        floor.SetActive(LoadingLooks.HasFloor(look));
        progressRing.gameObject.SetActive(
            look is LoadingLook.Simple or LoadingLook.Plane or LoadingLook.White
        );
        skipRing.gameObject.SetActive(look == LoadingLook.Splash);
        leaving.SetActive(look == LoadingLook.Leaving);
        fadeSphere.gameObject.SetActive(look != LoadingLook.Leaving);
        var showMotes = look == LoadingLook.White && MoteSprite();
        if (showMotes)
            PlaceMotes();
        motes.SetActive(showMotes);
        var showStars =
            look == LoadingLook.Plane
            && planetarium.StarStyle != null
            && planetarium.StarAngle > 0f;
        if (showStars)
            PlaceStars();
        starSphere.SetActive(showStars);
    }

    /// <summary>Puts the current screen back as the game made it (VR stopped); screens are adopted again on
    /// their next placement.</summary>
    public void Release()
    {
        Undo();
        seen.Clear();
    }

    private void Undo()
    {
        backing.Restore();
        RestoreInk();
        splash.Undo();
        planetarium.Undo();
        for (int i = 0; i < layers.Count; i++)
            if (layers[i] != null)
            {
                var p = layers[i].localPosition;
                layers[i].localPosition = new Vector3(p.x, p.y, layerZ[i]);
            }
        layers.Clear();
        layerZ.Clear();
        layerSet.Clear();
        for (int i = 0; i < grown.Count; i++)
            if (grown[i] != null)
                grown[i].localScale = grownScale[i];
        grown.Clear();
        grownScale.Clear();
    }

    /// <summary>Gives inked art its own colour back, keeping the live alpha (the game's Animator owns it). The
    /// splash calls this once its void turns light.</summary>
    private void RestoreInk()
    {
        for (int i = 0; i < inked.Count; i++)
            if (inked[i] != null)
            {
                var c = inkedColors[i];
                inked[i].color = new Color(c.r, c.g, c.b, inked[i].color.a);
            }
        inked.Clear();
        inkedColors.Clear();
    }

    /// <summary>The game's camera (old scene, then the new one) keeps rendering under the room until the load
    /// ends, extra wait included (A/LoadingScreenHandler.cs:132). Cull everything so it costs almost nothing.
    /// Not <c>enabled = false</c>: game code reads <c>Camera.main</c> every frame without a null check
    /// (Zorro DistanceDisablerHandler.Update, SmallShadowHandler.Update). Its post pass goes too: the room's
    /// own camera draws over it (depth 100, solid clear), so that pass is wasted work.</summary>
    private void HideGameCamera()
    {
        var main = MainCamera.instance;
        if (main == hiddenMain)
            return;
        RestoreGameCamera();
        hiddenMain = main;
        hiddenCam = main != null ? main.GetComponent<Camera>() : null;
        if (hiddenCam == null)
            return;
        hiddenMask = hiddenCam.cullingMask;
        hiddenCam.cullingMask = 0;
        if (hiddenCam.TryGetComponent(out hiddenData))
        {
            hiddenPost = hiddenData.renderPostProcessing;
            hiddenData.renderPostProcessing = false;
        }
    }

    private void RestoreGameCamera()
    {
        if (hiddenCam != null)
            hiddenCam.cullingMask = hiddenMask;
        if (hiddenData != null)
            hiddenData.renderPostProcessing = hiddenPost;
        hiddenMain = null;
        hiddenCam = null;
        hiddenData = null;
    }

    /// <summary>The loading camera stands in for the splash camera: the splash camera is culled to nothing (its
    /// flat render, post effects and streak are replaced, not drawn twice), and the loading camera draws what it
    /// drew (the splash canvas and its particles) plus the space's own objects. Post-processing stays off on the
    /// loading camera, so the lens distortion, chromatic aberration and bloom of LogoCombineSequence.cs:46 stay
    /// off too.</summary>
    private void CullSplash(Camera sceneCamera)
    {
        if (splashCam == sceneCamera)
            return;
        if (splashCam != null)
            splashCam.cullingMask = splashMask;
        splashCam = sceneCamera;
        if (splashCam == null)
        {
            cam.cullingMask = ~0;
            return;
        }
        splashMask = splashCam.cullingMask;
        splashCam.cullingMask = 0;
        cam.cullingMask = splashMask | (1 << space.layer);
    }

    public PlacementResult Place(
        Canvas canvas,
        out Vector3 position,
        out Quaternion rotation,
        out float widthMeters
    )
    {
        // A loading canvas outlives the load by seconds (destroyed 6 s after Finish): never over the leaving void.
        if (look == LoadingLook.Leaving)
        {
            PanelPose(out position, out rotation);
            widthMeters = 0f;
            return PlacementResult.Hidden;
        }
        if (seen.Add(canvas.GetInstanceID()))
            Adopt(canvas);
        if (
            look != LoadingLook.Splash
            || splashCam == null
            || !splash.Place(splashCam, canvas, out position, out rotation, out _)
        )
            PanelPose(out position, out rotation);
        widthMeters = canvasWidth * layout.MetersPerUnit;
        return Shown ? PlacementResult.Placed : PlacementResult.Hidden;
    }

    /// <summary>A new screen: pick its look, hide its backing, ink art drawn for a light backing, spread its layers
    /// in depth and blend the space towards its colours. Once per canvas, never per frame.</summary>
    private void Adopt(Canvas canvas)
    {
        Undo();
        fills.Clear();
        kept.Clear();
        var rootName = canvas.transform.root.name;
        look = splashCam != null ? LoadingLook.Splash : LookFor(rootName);
        backing.Scan(canvas, fills, kept);
        var root = (RectTransform)canvas.transform;
        adoptTime = Time.unscaledTime;
        holdLogged = false;
        if (look == LoadingLook.Splash)
            AdoptSplash(canvas, root);
        else
            AdoptScreen(canvas, root);
        PlaceProgress();
        ApplyLook();
        Plugin.Log.LogInfo(
            $"[ui.menu] loading space for '{rootName}': look {look}, hid {backing.HiddenCount} fill(s), "
                + $"inked {inked.Count}, {layers.Count} layer(s), {canvasWidth * layout.MetersPerUnit:0.00} m wide, "
                + $"art {layout.ContentBottom:0.00} m above the floor"
        );
    }

    /// <summary>The plain, white and flight screens: fitted to a comfortable view in front of the player.</summary>
    private void AdoptScreen(Canvas canvas, RectTransform root)
    {
        var target = LoadingPalette.For(fills, destination);
        whiteVoid = ToColor(LoadingLooks.WhiteVoid(destination));
        // The white void is light: dark art reads on it as drawn, light art (the cream LOADING text) takes its ink.
        if (look == LoadingLook.White)
            InkLightArt();
        else
            InkDarkArt(target);
        StandRoom();
        ringDistance = RingDistance;
        if (look == LoadingLook.Plane)
            planetarium.Find(canvas, kept);
        // Fit once to know the scale, grow the text against it, then fit again so the grown text is inside the
        // bounds (the second fit may shrink a little: the text then lands just under the minimum, never over the art).
        Fit(root);
        if (GrowText(canvas.transform))
            Fit(root);
        if (look == LoadingLook.Plane)
        {
            planetarium.Adopt(root, layout, PanelDistance, eyeHeight);
            Spread(canvas, PlaneLayerStep, PlaneLayerSpread);
        }
        else
            Spread(canvas, LayerStep, MaxLayerSpread);
        Plugin.Log.LogInfo(
            $"[ui.menu] loading palette horizon {target.Horizon} accent {target.Accent}"
                + (look == LoadingLook.White ? $", white void {whiteVoid}" : "")
        );
        BlendTo(target);
    }

    /// <summary>The splash: its canvas where its camera saw it, logos in depth and in their own colours, the void
    /// composited from its fills (<see cref="LoadingSplash"/>).</summary>
    private void AdoptSplash(Canvas canvas, RectTransform root)
    {
        blending = false;
        toPalette = LoadingPalette.Default;
        canvasWidth = root.rect.width > 0f ? root.rect.width : 1920f;
        splash.Place(splashCam, canvas, out _, out _, out var width);
        var eye = cam.transform.localPosition.y - anchor.y;
        // The skip ring stands nearer, under the eye's sight line to the resting logo's bottom: the logo grows to
        // that size after this point, so its bounds now would put the ring on it.
        ringDistance = LoadingLayout.SplashRingDistance;
        layout = new LoadingLayout(
            width > 0f ? width / canvasWidth : PanelWidth / canvasWidth,
            eye,
            LoadingLayout.UnderEye(eye, LoadingLayout.SplashLogoDegrees, ringDistance)
        );
        splash.Adopt(splashCam);
        Spread(canvas, SplashLayerStep, SplashLayerSpread);
        cam.backgroundColor = Color.black;
        ApplyPalette(LoadingPalette.Default);
    }

    /// <summary>The look for a loading screen by its root name (<see cref="LoadingLooks.ForScreen"/>). The handler's
    /// prefab names (A/LoadingScreenHandler.cs:18-24) are logged once, so a renamed prefab shows in the log.</summary>
    private static LoadingLook LookFor(string rootName)
    {
        var handler = RetrievableResourceSingleton<LoadingScreenHandler>.Instance;
        if (handler != null && !lookNamesLogged)
        {
            lookNamesLogged = true;
            Plugin.Log.LogInfo(
                $"[ui.menu] loading prefabs: basic '{Name(handler.loadingScreenPrefabBasic)}', plane "
                    + $"'{Name(handler.loadingScreenPrefabPlane)}', white '{Name(handler.loadingScreenPrefabWhite)}', "
                    + $"white instant '{Name(handler.loadingScreenPrefabWhiteInstant)}'"
            );
        }
        return LoadingLooks.ForScreen(rootName);
    }

    private static string Name(LoadingScreen prefab) => prefab != null ? prefab.name : null;

    /// <summary>The fit shrinks the whole screen to a comfortable view, which leaves its text too small to read
    /// (the plane screen's ring spells LOADING... five times round the globe by design, LoadingScreenAnimation.cs:29,
    /// and reveals it with progress, :51). Each text grows about its own pivot to
    /// <see cref="ReadableText.MinDegrees"/>; a ring (CircularTextMeshPro) stays a ring round the same centre.</summary>
    private bool GrowText(Transform root)
    {
        var rootScale = Mathf.Abs(root.lossyScale.y);
        if (rootScale < 1e-9f)
            return false;
        foreach (var g in kept)
        {
            if (g is not TMPro.TMP_Text text)
                continue;
            var t = text.transform;
            var units = text.fontSize * Mathf.Abs(t.lossyScale.y) / rootScale;
            var k = ReadableText.Grow(units * layout.MetersPerUnit, PanelDistance, MaxTextGrowth);
            if (k <= 1.01f)
                continue;
            grown.Add(t);
            grownScale.Add(t.localScale);
            t.localScale *= k;
            Plugin.Log.LogInfo($"[ui.menu] loading text '{t.name}' grown x{k:0.00}");
        }
        return grown.Count > 0;
    }

    private void InkDarkArt(LoadingPalette target)
    {
        // Only if a backing was hidden: dark art on an untouched screen still has its backdrop.
        if (backing.HiddenCount == 0)
            return;
        foreach (var g in kept)
        {
            var c = g.color;
            if (!LoadingPalette.NeedsInk(new Rgba(c.r, c.g, c.b, c.a)))
                continue;
            inked.Add(g);
            inkedColors.Add(c);
            g.color = new Color(target.Ink.R, target.Ink.G, target.Ink.B, c.a);
        }
    }

    /// <summary>The white void's counterpart of <see cref="InkDarkArt"/>: art too light to read on the void (under
    /// <see cref="LoadingLooks.MinTextContrast"/>) takes the void's dark ink, keeping its live alpha.</summary>
    private void InkLightArt()
    {
        if (backing.HiddenCount == 0)
            return;
        var bright = new Rgba(whiteVoid.r, whiteVoid.g, whiteVoid.b);
        var ink = WhiteInk();
        foreach (var g in kept)
        {
            var c = g.color;
            if (
                LoadingLooks.Contrast(new Rgba(c.r, c.g, c.b), bright)
                >= LoadingLooks.MinTextContrast
            )
                continue;
            inked.Add(g);
            inkedColors.Add(c);
            g.color = new Color(ink.r, ink.g, ink.b, c.a);
        }
    }

    /// <summary>Pushes the screen's top-level layers apart, earlier siblings further back, so the background
    /// animation sits behind the globe and the plane in stereo. Draw order is unchanged (hierarchy order). Layers
    /// whose graphics are not kept (backings, the planetarium's grid) stay put.</summary>
    private void Spread(Canvas canvas, float layerStep, float maxSpread)
    {
        if (backing.HiddenCount == 0)
            return;
        var root = canvas.transform;
        var unitsPerMeter = 1f / layout.MetersPerUnit;
        for (int i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            var g = child.GetComponentInChildren<Graphic>(true);
            if (g == null || !kept.Contains(g))
                continue;
            layers.Add(child);
            layerZ.Add(child.localPosition.z);
        }
        var step = layers.Count > 1 ? Mathf.Min(layerStep, maxSpread / (layers.Count - 1)) : 0f;
        for (int i = 0; i < layers.Count; i++)
        {
            var p = layers[i].localPosition;
            var back = (layers.Count - 1 - i) * step * unitsPerMeter;
            layers[i].localPosition = new Vector3(p.x, p.y, layerZ[i] + back);
            layerSet.Add(layers[i].localPosition.z);
        }
    }

    private void BlendTo(LoadingPalette target)
    {
        toPalette = target;
        if (!Shown)
            return;
        fromPalette = palette;
        blendStart = Time.unscaledTime;
        blending = true;
    }

    private void ApplyPalette(LoadingPalette p)
    {
        palette = p;
        // The splash writes its own composited void (LoadingSplash.Tick).
        if (look != LoadingLook.Splash)
            cam.backgroundColor = ClearTarget();
        // The floor melts into the void.
        horizonFade.color = ToColor(p.Void);
        grid.color = ToColor(p.GridLine);
        // On the white void the light accent would not show: a darker shade of the void instead.
        var accent = look == LoadingLook.White ? LightTint() : ToColor(p.Accent);
        progressImage.color = accent;
        skipFill.color = ToColor(p.Accent);
        if (look == LoadingLook.White)
        {
            var mote = new Color(accent.r, accent.g, accent.b, MoteAlpha);
            for (int i = 0; i < moteImages.Length; i++)
                moteImages[i].color = mote;
        }
        var ink = look == LoadingLook.White ? WhiteInk() : ToColor(p.Ink);
        for (int i = 0; i < inked.Count; i++)
        {
            var g = inked[i];
            if (g != null)
                g.color = new Color(ink.r, ink.g, ink.b, g.color.a);
        }
    }

    private static Color ToColor(Rgba c) => new(c.R, c.G, c.B, 1f);

    /// <summary>The clear colour each look wants (the splash eases its own).</summary>
    private Color ClearTarget() =>
        look switch
        {
            LoadingLook.White => whiteVoid,
            LoadingLook.Leaving => Color.black,
            LoadingLook.Splash => cam.backgroundColor,
            _ => ToColor(palette.Void),
        };

    private Color WhiteInk() =>
        ToColor(LoadingLooks.WhiteInk(new Rgba(whiteVoid.r, whiteVoid.g, whiteVoid.b)));

    private Color LightTint() =>
        new(whiteVoid.r * MoteTint, whiteVoid.g * MoteTint, whiteVoid.b * MoteTint, 1f);

    private void PanelPose(out Vector3 position, out Quaternion rotation)
    {
        position = origin.TransformPoint(
            anchor
                + Vector3.up * layout.CenterHeight
                + facing * new Vector3(layout.CenterX, 0f, PanelDistance)
        );
        rotation = origin.rotation * facing;
    }

    private void OnEnable() => LatePose.Posed += TrackHead;

    private void OnDestroy() => RoomUp = false;

    private void OnDisable() => LatePose.Posed -= TrackHead;

    private void LateUpdate()
    {
        if (!Shown)
            return;
        // The rig (order 600) has taken this frame's recenter.
        if (VRRig.Instance != null && VRRig.Instance.RecenterAskedFrame == Time.frameCount)
            Recentered();
        TrackHead();
        UpdateProgress();
        backing.Reassert();
        if (blending)
        {
            var t = (Time.unscaledTime - blendStart) / BlendSeconds;
            blending = t < 1f;
            ApplyPalette(LoadingPalette.Lerp(fromPalette, toPalette, Mathf.SmoothStep(0f, 1f, t)));
        }
        switch (look)
        {
            case LoadingLook.Splash:
                splash.Tick(splashCam, cam, Time.unscaledDeltaTime);
                break;
            case LoadingLook.Plane:
                planetarium.Tick();
                break;
            case LoadingLook.White:
                BobMotes();
                break;
        }
        if (!holdLogged && Time.unscaledTime - adoptTime > 1f && look != LoadingLook.Leaving)
            LogHold();
        // Runs after RigDriver (order 600) has bound and copied a new scene's camera.
        HideGameCamera();
    }

    /// <summary>Once, a second after adoption: whether the layer depths and the grid sky still hold, or an Animator
    /// wrote over them (then they need a per-frame rewrite).</summary>
    private void LogHold()
    {
        holdLogged = true;
        var lost = 0;
        for (int i = 0; i < layers.Count; i++)
            if (layers[i] != null && !Mathf.Approximately(layers[i].localPosition.z, layerSet[i]))
                lost++;
        Plugin.Log.LogInfo(
            $"[ui.menu] loading space offsets after 1 s: {layers.Count - lost}/{layers.Count} layer depth(s) hold"
                + (
                    look == LoadingLook.Plane
                        ? $", grid sky {(planetarium.SkyHolds ? "holds" : "undone")}"
                        : ""
                )
        );
    }

    private void TrackHead()
    {
        if (!VRInput.HeadTracked || cam == null)
            return;
        cam.transform.SetLocalPositionAndRotation(VRInput.HeadPosition, VRInput.HeadRotation);
    }

    /// <summary>Real progress when Photon drives the load, otherwise a fifth of the ring circling.</summary>
    private void UpdateProgress()
    {
        var progress = PhotonNetwork.LevelLoadingProgress;
        var fill = progressImage.rectTransform;
        if (progress > 0f && progress < 1f)
        {
            progressImage.fillAmount = progress;
            fill.localRotation = Quaternion.identity;
        }
        else
        {
            progressImage.fillAmount = 0.2f;
            fill.localRotation = Quaternion.Euler(0f, 0f, -Time.unscaledTime * 216f);
        }
    }

    private void Build()
    {
        space = new GameObject("Space");
        space.transform.SetParent(transform, false);
        space.transform.position = Center;
        origin = space.transform;

        var camGo = new GameObject("LoadingCamera");
        camGo.transform.SetParent(origin, false);
        camGo.transform.localPosition = new Vector3(0f, EyeHeight, 0f);
        cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 200f;
        cam.depth = 100f;
        cam.stereoTargetEye = StereoTargetEyeMask.Both;
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = false;
        data.renderShadows = false;
        data.antialiasing = AntialiasingMode.None;
        // Renderer 1 (URP_RenderTexture) has no full-screen features, so the game's fog pass cannot grey out the room.
        if (
            UniversalRenderPipeline.asset != null
            && UniversalRenderPipeline.asset.rendererDataList.Length > 1
        )
            data.SetRenderer(1);
        fadeSphere = FadeSphere.Attach(camGo.transform, cam);
        splash = new LoadingSplash(backing);

        BuildFloor();
        BuildProgress();
        BuildSkipRing();
        BuildLabel();
        BuildMotes();
        BuildStars();
        ApplyPalette(LoadingPalette.Default);
        space.SetActive(false);
    }

    private void BuildFloor()
    {
        var canvas = WorldCanvas("Floor", new Vector2(FloorHalf * 200f, FloorHalf * 200f), 0.01f);
        canvas.sortingOrder = RoomOrder;
        canvas.transform.localPosition = Vector3.zero;
        canvas.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        floor = canvas.gameObject;

        grid = UIBuild.Child<RawImage>(floor.transform, "Grid");
        grid.texture = GridTexture();
        // One cell per metre.
        grid.uvRect = new Rect(0f, 0f, FloorHalf * 2f, FloorHalf * 2f);
        UIBuild.Stretch(grid.rectTransform);

        horizonFade = UIBuild.Child<RawImage>(floor.transform, "HorizonFade");
        horizonFade.texture = RadialFadeTexture();
        UIBuild.Stretch(horizonFade.rectTransform);
    }

    private void BuildProgress()
    {
        progressRing = BuildRing("Progress", out progressBack, out progressImage);
        progressBack.color = new Color(1f, 1f, 1f, 0.12f);
    }

    /// <summary>Progress and skip rings just under the art, in front of it, <see cref="LoadingLayout.RingDegrees"/>
    /// across from the eye at whichever distance they stand.</summary>
    private void PlaceProgress()
    {
        var share = ringDistance / RingDistance;
        var height = layout.RingCenter(RingSize * share);
        var position = origin.TransformPoint(
            anchor + Vector3.up * height + facing * new Vector3(0f, 0f, ringDistance)
        );
        var rotation = origin.rotation * facing;
        var scale = Vector3.one * (RingSize / 128f * share);
        progressRing.SetPositionAndRotation(position, rotation);
        skipRing.SetPositionAndRotation(position, rotation);
        progressRing.localScale = scale;
        skipRing.localScale = scale;
    }

    /// <summary>Degrees under the eye's level of the lowest drawn corner of the visible kept art
    /// (<paramref name="art"/>, -90 when none shows) and of the skip ring's top (<paramref name="ringTop"/>), seen from
    /// <paramref name="eye"/> (self-test).</summary>
    internal void SkipRingClearance(
        Vector3 eye,
        out float art,
        out float ringTop,
        out Graphic lowest
    )
    {
        art = -90f;
        lowest = null;
        foreach (var g in kept)
        {
            // Faint art covers nothing: a logo faded out before or after its turn, or the burst's big star glow
            // ('Combined', about 0.1 alpha at 4 s).
            if (
                g == null
                || !g.isActiveAndEnabled
                || g.color.a * g.canvasRenderer.GetInheritedAlpha() < 0.5f
            )
                continue;
            var rt = g.rectTransform;
            var r = Drawn(g, rt.rect, rt.pivot);
            Corners[0] = new Vector3(r.xMin, r.yMin);
            Corners[1] = new Vector3(r.xMax, r.yMin);
            for (int i = 0; i < 2; i++)
            {
                var a = DegreesUnder(eye, rt.TransformPoint(Corners[i]));
                if (a > art)
                {
                    art = a;
                    lowest = g;
                }
            }
        }
        var ring = (RectTransform)skipRing;
        ringTop = DegreesUnder(eye, ring.TransformPoint(new Vector3(0f, ring.rect.yMax)));
    }

    private static float DegreesUnder(Vector3 eye, Vector3 p)
    {
        var d = p - eye;
        return Mathf.Atan2(-d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
    }

    private void BuildLabel()
    {
        var canvas = WorldCanvas("Leaving", new Vector2(1200f, 200f), LabelScale);
        leaving = canvas.gameObject;
        leavingText = UIBuild.Child<TextMeshProUGUI>(canvas.transform, "Text");
        UIBuild.Stretch(leavingText.rectTransform);
        leavingText.alignment = TextAlignmentOptions.Center;
        leavingText.fontSize = 72f;
        leavingText.textWrappingMode = TextWrappingModes.NoWrap;
        leaving.SetActive(false);
    }

    /// <summary>The label: the game's own localised LOADING (as A/LoadingScreenAnimationSimple.cs:36 writes it), in
    /// the basic screen's font and colour, taken on first use. The game swaps CJK fallbacks inside that font
    /// (A/FontFallbackSwapper.cs:29), so the copy covers every language.</summary>
    private void PrepareLabel()
    {
        leavingText.text = LocalizedText.GetText("LOADING") + "...";
        if (leavingFont)
            return;
        leavingFont = true;
        var handler = RetrievableResourceSingleton<LoadingScreenHandler>.Instance;
        var prefab = handler != null ? handler.loadingScreenPrefabBasic : null;
        var source = prefab != null ? prefab.GetComponentInChildren<TMP_Text>(true) : null;
        if (source != null && source.font != null)
        {
            leavingText.font = source.font;
            leavingText.fontSharedMaterial = source.fontSharedMaterial;
            leavingText.color = source.color;
        }
        else
        {
            leavingText.font = TMP_Settings.defaultFontAsset;
            leavingText.color = new Color(0.89f, 0.86f, 0.82f, 1f);
        }
    }

    private void BuildMotes()
    {
        var canvas = WorldCanvas("Motes", new Vector2(100f, 100f), 0.01f);
        motes = canvas.gameObject;
        for (int i = 0; i < MoteCount; i++)
        {
            var image = UIBuild.Child<Image>(canvas.transform, "Mote");
            // 6-12 cm across.
            var size = 6f + 6f * Frac(i * 0.381966f);
            image.rectTransform.sizeDelta = new Vector2(size, size);
            moteImages[i] = image;
        }
        motes.SetActive(false);
    }

    /// <summary>The soft dot the flight screen draws its glow and bar ends with (sprite UI_BlurCircle), read from
    /// the prefab (A/LoadingScreenHandler.cs:20) without instantiating it. False if it is gone.</summary>
    private bool MoteSprite()
    {
        if (moteSpriteTried)
            return moteSprite;
        moteSpriteTried = true;
        var handler = RetrievableResourceSingleton<LoadingScreenHandler>.Instance;
        var prefab = handler != null ? handler.loadingScreenPrefabPlane : null;
        if (prefab != null)
            foreach (var image in prefab.GetComponentsInChildren<Image>(true))
                if (image.sprite != null && image.sprite.name == "UI_BlurCircle")
                {
                    foreach (var mote in moteImages)
                        mote.sprite = image.sprite;
                    moteSprite = true;
                    break;
                }
        if (!moteSprite)
            Plugin.Log.LogInfo(
                "[ui.menu] UI_BlurCircle not found on the plane prefab: no motes in the white void"
            );
        return moteSprite;
    }

    /// <summary>Motes scattered round the player (Core <see cref="LoadingLooks.MotePoint"/>), each facing the eye.</summary>
    private void PlaceMotes()
    {
        var eye = origin.TransformPoint(
            new Vector3(anchor.x, cam.transform.localPosition.y, anchor.z)
        );
        for (int i = 0; i < MoteCount; i++)
        {
            var p = LoadingLooks.MotePoint(i, MoteCount);
            var position = origin.TransformPoint(anchor + new Vector3(p.X, p.Y, p.Z));
            moteBase[i] = position;
            moteImages[i]
                .transform.SetPositionAndRotation(
                    position,
                    Quaternion.LookRotation(position - eye)
                );
        }
    }

    private void BuildStars()
    {
        var canvas = WorldCanvas("Stars", new Vector2(100f, 100f), 0.01f);
        // Under the flight screen's canvas: the globe and the grid draw over any star behind them.
        canvas.sortingOrder = RoomOrder;
        starSphere = canvas.gameObject;
        for (int i = 0; i < StarCount; i++)
            starImages[i] = UIBuild.Child<Image>(canvas.transform, "Star");
        starSphere.SetActive(false);
    }

    /// <summary>The game's stars (on the grid sky, ahead) copied over a whole sphere round the eye at the sky's
    /// distance (Core <see cref="LoadingLooks.StarPoint"/>), so the void is starry all round and below too, each
    /// in the game's sprite and colour at about the game's size, facing the eye. World-locked: placed once per
    /// show or screen.</summary>
    private void PlaceStars()
    {
        var style = planetarium.StarStyle;
        var eye = anchor + Vector3.up * eyeHeight;
        // Canvas units are centimetres (WorldCanvas at 0.01 m per unit).
        var size = planetarium.StarAngle * LoadingPlanetarium.SkyMeters * 100f;
        var skyConeCos = Mathf.Cos(LoadingPlanetarium.SkyHalfAngle * Mathf.Deg2Rad);
        for (int i = 0; i < StarCount; i++)
        {
            var image = starImages[i];
            image.sprite = style.sprite;
            image.material = style.material;
            // At rest: an Animator may be fading the game's stars in at adoption.
            image.color = new Color(style.color.r, style.color.g, style.color.b, 1f);
            image.preserveAspect = true;
            var s = size * LoadingLooks.StarSize(i);
            image.rectTransform.sizeDelta = new Vector2(s, s);
            var p = LoadingLooks.StarPoint(i, StarCount);
            // The sky disc ahead carries the game's own stars: none of ours in its cone.
            image.enabled = p.Z < skyConeCos;
            var dir = facing * new Vector3(p.X, p.Y, p.Z);
            image.transform.SetPositionAndRotation(
                origin.TransformPoint(eye + dir * LoadingPlanetarium.SkyMeters),
                origin.rotation * Quaternion.LookRotation(dir) * Quaternion.Euler(0f, 0f, i * 47f)
            );
        }
    }

    /// <summary>Each mote bobs on its own (6-9 s, its own phase): no shared drift, so no sense of moving.
    /// Transforms only.</summary>
    private void BobMotes()
    {
        if (!motes.activeSelf)
            return;
        var t = Time.unscaledTime * 2f * Mathf.PI;
        for (int i = 0; i < MoteCount; i++)
        {
            var period = 6f + 3f * Frac(i * 0.618034f);
            var phase = i * 2.399f;
            var mote = moteImages[i].transform;
            mote.position =
                moteBase[i]
                + Vector3.up * (0.05f * Mathf.Sin(t / period + phase))
                + mote.right * (0.03f * Mathf.Sin(t / (period * 1.3f) + phase));
        }
    }

    private static float Frac(float x) => x - Mathf.Floor(x);

    /// <summary>Hold progress of the splash skip, 0..1.</summary>
    public void SetSkipProgress(float progress)
    {
        skipFill.fillAmount = progress;
        // Breathes while idle so it reads as something to act on; no motion, only alpha.
        var idle = 0.3f + 0.15f * Mathf.Sin(Time.unscaledTime * 3f);
        skipBack.color = new Color(1f, 1f, 1f, progress > 0f ? 0.45f : idle);
    }

    /// <summary>
    /// The scene this load is heading to (LoadingScreenHandler.LoadSceneProcess, A/LoadingScreenHandler.cs:132).
    /// A grey screen (black or white) takes its colour: an expedition takes the current ascent's colour
    /// (AscentData.ascents[currentAscent + 2].color, as A/AscentUI.cs:17 and A/EndScreen.cs:626 index it), the
    /// airport the plane screen's travel wash. Null clears it.
    /// </summary>
    public void SetDestination(string scene)
    {
        destination = DestinationKey(scene);
        whiteVoid = ToColor(LoadingLooks.WhiteVoid(destination));
        if (backing.Canvas != null && look != LoadingLook.Splash && look != LoadingLook.Leaving)
            BlendTo(LoadingPalette.For(fills, destination));
    }

    /// <summary>Forgets the destination without touching the room (it is fading out or gone).</summary>
    public void ClearDestination() => destination = null;

    private Rgba? DestinationKey(string scene)
    {
        if (string.IsNullOrEmpty(scene) || scene is "Title" or "Pretitle")
            return null;
        if (scene == "Airport")
            return airportKey ??= AirportKey();
        var data = SingletonAsset<AscentData>.Instance;
        var ascents = data != null ? data.ascents : null;
        if (ascents == null || ascents.Count == 0)
            return null;
        var c = ascents[Mathf.Clamp(Ascents.currentAscent + 2, 0, ascents.Count - 1)].color;
        return new Rgba(c.r, c.g, c.b, c.a);
    }

    /// <summary>The plane screen's own plain full-canvas washes (prefab LoadingScreen: Black, Color, Screen,
    /// Fade), read from the prefab (A/LoadingScreenHandler.cs:20) without instantiating it.</summary>
    private static Rgba AirportKey()
    {
        var handler = RetrievableResourceSingleton<LoadingScreenHandler>.Instance;
        var prefab = handler != null ? handler.loadingScreenPrefabPlane : null;
        var washes = new List<Rgba>();
        if (prefab != null)
            foreach (var image in prefab.GetComponentsInChildren<Image>(true))
                if (
                    image.sprite == null
                    && image.rectTransform.anchorMin == Vector2.zero
                    && image.rectTransform.anchorMax == Vector2.one
                )
                    washes.Add(
                        new Rgba(image.color.r, image.color.g, image.color.b, image.color.a)
                    );
        return LoadingPalette.TryPickKey(washes, out var key) ? key : default;
    }

    /// <summary>Scales and lifts the panel so the kept art (not the canvas rect) fits the comfortable view
    /// and stays above the floor; the plane screen's globe and grid hang far below the flat screen edge.</summary>
    private void Fit(RectTransform root)
    {
        canvasWidth = root.rect.width > 0f ? root.rect.width : 1920f;
        float minX = float.MaxValue,
            minY = float.MaxValue,
            maxX = float.MinValue,
            maxY = float.MinValue;
        foreach (var g in kept)
        {
            var rt = g.rectTransform;
            var r = Drawn(g, rt.rect, rt.pivot);
            Corners[0] = new Vector3(r.xMin, r.yMin);
            Corners[1] = new Vector3(r.xMin, r.yMax);
            Corners[2] = new Vector3(r.xMax, r.yMin);
            Corners[3] = new Vector3(r.xMax, r.yMax);
            var rise = look == LoadingLook.Plane ? planetarium.RiseLeft(rt) : 0f;
            for (int i = 0; i < 4; i++)
            {
                Vector2 p = root.InverseTransformPoint(rt.TransformPoint(Corners[i]));
                p.y += rise;
                minX = Mathf.Min(minX, p.x);
                maxX = Mathf.Max(maxX, p.x);
                minY = Mathf.Min(minY, p.y);
                maxY = Mathf.Max(maxY, p.y);
            }
        }
        if (minX > maxX)
            minX = maxX = minY = maxY = 0f;
        layout = LoadingLayout.Fit(
            minX,
            maxX,
            minY,
            maxY,
            canvasWidth,
            PanelWidth,
            PanelDistance,
            eyeHeight
        );
        // The flight screen: the globe, not the art's middle, straight ahead at the eye, so the sky centres on the
        // same line. The floor lift is dropped on purpose (that look has no floor): the art may reach under floor
        // level.
        if (look == LoadingLook.Plane && planetarium.GlobeCenter(root) is { } globe)
            layout = layout.CenteredOn(
                globe.x,
                globe.y,
                minX,
                maxX,
                minY,
                maxY,
                PanelDistance,
                eyeHeight
            );
    }

    /// <summary>The part of the rect an aspect-preserving image really draws (the plane screen's grid rect is
    /// 3439x8188 but draws a 3439 disc).</summary>
    internal static Rect Drawn(Graphic g, Rect r, Vector2 pivot)
    {
        if (
            g is not Image { preserveAspect: true, sprite: { } sprite }
            || sprite.rect.height <= 0f
            || r.height <= 0f
        )
            return r;
        var aspect = sprite.rect.width / sprite.rect.height;
        if (aspect > r.width / r.height)
        {
            var h = r.width / aspect;
            return new Rect(r.x, r.y + (r.height - h) * pivot.y, r.width, h);
        }
        var w = r.height * aspect;
        return new Rect(r.x + (r.width - w) * pivot.x, r.y, w, r.height);
    }

    private void BuildSkipRing() => skipRing = BuildRing("SkipRing", out skipBack, out skipFill);

    /// <summary>A hidden ring canvas: a track and a fill drawn clockwise from the top. The sprite comes on first
    /// show (<see cref="UseRingSprite"/>).</summary>
    private Transform BuildRing(string name, out Image back, out Image fill)
    {
        var ring = WorldCanvas(name, new Vector2(128f, 128f), RingSize / 128f);
        back = UIBuild.Child<Image>(ring.transform, "Back");
        UIBuild.Stretch(back.rectTransform);
        fill = UIBuild.Child<Image>(ring.transform, "Fill");
        fill.type = UnityEngine.UI.Image.Type.Filled;
        fill.fillMethod = UnityEngine.UI.Image.FillMethod.Radial360;
        fill.fillOrigin = (int)UnityEngine.UI.Image.Origin360.Top;
        fill.fillClockwise = true;
        UIBuild.Stretch(fill.rectTransform);
        ring.gameObject.SetActive(false);
        return ring.transform;
    }

    /// <summary>Degrees the progress (or the skip) ring covers from <paramref name="eye"/>, as drawn: its canvas width
    /// at its world scale; 0 while it is hidden (self-test).</summary>
    internal float RingDegrees(Vector3 eye, bool skip)
    {
        var ring = (RectTransform)(skip ? skipRing : progressRing);
        return ring.gameObject.activeInHierarchy
            ? MarkSize.Degrees(
                ring.rect.width * ring.lossyScale.x,
                Vector3.Distance(eye, ring.position)
            )
            : 0f;
    }

    /// <summary>Whether the loading space's rings draw the game's UI_Ring_Thin, not the generated one
    /// (self-test).</summary>
    internal static bool GameRing { get; private set; }

    /// <summary>Puts the game's ring sprite on both rings, once, at the first show: not at build time, which runs in
    /// Install and would create the game's loading handler early (RetrievableResourceSingleton.Instance).</summary>
    private void UseRingSprite()
    {
        if (ringSpriteSet)
            return;
        ringSpriteSet = true;
        var sprite = GameRingSprite();
        GameRing = sprite != null;
        if (sprite == null)
            sprite = RingSprite();
        progressBack.sprite = progressImage.sprite = skipBack.sprite = skipFill.sprite = sprite;
    }

    /// <summary>The game's thin ring (sprite UI_Ring_Thin), read from the confirm page prefab's window border without
    /// instantiating it: the resource <c>RetrievableResourceSingleton&lt;ConfirmPage&gt;</c> loads by its type name
    /// (Zorro.Core/RetrievableResourceSingleton.cs:43, Peak.UI/ConfirmPage.cs:9). The plane prefab holds no ring (its
    /// bar is a strip). Null if it is gone; the miss is logged once.</summary>
    internal static Sprite GameRingSprite()
    {
        if (gameRingTried)
            return gameRing;
        gameRingTried = true;
        var prefab = Resources.Load<GameObject>(nameof(Peak.UI.ConfirmPage));
        if (prefab != null)
            foreach (var image in prefab.GetComponentsInChildren<Image>(true))
                if (image.sprite != null && image.sprite.name == "UI_Ring_Thin")
                {
                    gameRing = image.sprite;
                    break;
                }
        if (gameRing == null)
            Plugin.Log.LogWarning(
                "[ui.menu] UI_Ring_Thin not found on the ConfirmPage prefab: rings use the generated one"
            );
        return gameRing;
    }

    /// <summary>A soft white ring, built once: the fallback when the game's ring is gone.</summary>
    internal static Sprite RingSprite()
    {
        if (generatedRing != null)
            return generatedRing;
        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
        {
            wrapMode = TextureWrapMode.Clamp,
        };
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var dx = (x + 0.5f) / size * 2f - 1f;
            var dy = (y + 0.5f) / size * 2f - 1f;
            var d = Mathf.Sqrt(dx * dx + dy * dy);
            var a = Mathf.Clamp01(1f - Mathf.Abs(d - 0.8f) / 0.14f);
            pixels[y * size + x] = new Color(1f, 1f, 1f, a * a * (3f - 2f * a));
        }
        tex.SetPixels(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        generatedRing = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f));
        return generatedRing;
    }

    private Canvas WorldCanvas(string name, Vector2 size, float metersPerPixel)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(origin, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = PeakXR.Core.DrawOrder.WorldUi;
        var rect = (RectTransform)go.transform;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one * metersPerPixel;
        return canvas;
    }

    // The textures are greyscale; the palette tints them through the graphic colour, so a new room costs
    // a few colour writes and no texture rebuild.

    private static Texture2D GridTexture()
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
        {
            wrapMode = TextureWrapMode.Repeat,
        };
        var pixels = new Color32[size * size];
        var cell = (byte)(GridCell * 255f);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var line = x < 2 || y < 2;
            pixels[y * size + x] = line
                ? new Color32(255, 255, 255, 150)
                : new Color32(cell, cell, cell, 255);
        }
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);
        tex.anisoLevel = 8;
        return tex;
    }

    /// <summary>Clear in the middle, the void colour at the rim: the floor melts into the void.</summary>
    private static Texture2D RadialFadeTexture()
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
        {
            wrapMode = TextureWrapMode.Clamp,
        };
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var dx = (x + 0.5f) / size * 2f - 1f;
            var dy = (y + 0.5f) / size * 2f - 1f;
            var t = Mathf.SmoothStep(
                0f,
                1f,
                Mathf.InverseLerp(0.15f, 0.95f, Mathf.Sqrt(dx * dx + dy * dy))
            );
            pixels[y * size + x] = new Color(1f, 1f, 1f, t);
        }
        tex.SetPixels(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        return tex;
    }
}
