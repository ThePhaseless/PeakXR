using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.Keyboard;
using PeakXR.UI.Lobby;
using PeakXR.UI.Passport;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace PeakXR.UI.World;

/// <summary>
/// Controller laser for world-space uGUI. A disabled, 1-degree camera sits on the aim pose so the
/// laser hit is always the centre of its "screen"; converted canvases use it as their event camera, so
/// the game's own GraphicRaycasters, sliders, scroll views, dropdowns and input fields work unchanged.
/// Events are dispatched here alongside the game's input module, the way PointerInputModule does it.
/// Events go to the front hit, as in vanilla, but the beam and dot end on the first hit that is drawn or usable
/// (<see cref="PointerPick"/>, <see cref="PointerHitRule"/>), so they pass through empty transparent areas; a control
/// seen through an invisible blocker gets a red dot and the Blocked cue instead of a click that silently fails.
/// </summary>
internal sealed class LaserPointer
{
    internal const int PointerId = -7100;
    private const float DragAngle = 1.2f;

    // Hits looked at per ray for the beam; the first drawn or usable one usually is the first or second.
    private const int MaxCandidates = 8;
    private static readonly Color CursorColor = new(1f, 1f, 1f, 0.95f);

    // Dark rim around the dot so it reads on white text and bright sky; the dot takes the hint colour on a control.
    private static readonly Color RimColor = new(0f, 0f, 0f, 0.7f);
    private static readonly Color HoverColor = new(
        Affordance.HintColor.r,
        Affordance.HintColor.g,
        Affordance.HintColor.b,
        0.95f
    );
    private const float RimScale = 1.6f;

    // shortcut: the hand's size and rim width were picked without the headset, tune them after the in-game check.
    private const float HandScale = 2.5f;
    private const float HandRimScale = 1.15f;

    // The game's flat-screen hand (CursorAnimation.cs:5-7, on the Title scene's MainMenu root), looked up once per
    // scene load; null (not found yet, or not in this scene) keeps the sphere dot.
    private static bool sceneHooked;
    private static bool searchDue = true;
    private static Texture2D handOpen;
    private static Texture2D handClosed;
    private static readonly Color BeamColor = new(1f, 1f, 1f, 0.55f);

    // Dark edge on each side of the beam, so it reads over bright water and sky (#338): LaserLook.EdgeWidth.
    private static readonly Color EdgeColor = new(0f, 0f, 0f, LaserLook.EdgeAlpha);
    private const float BeamStart = 0.004f;
    private const float BeamTip = 0.0015f;
    private static readonly Color BeamHoverColor = new(1f, 1f, 1f, 0.85f);

    public static Camera EventCamera { get; private set; }

    /// <summary>Clicks under this transform keep the current selection, so the VR keyboard can type into the
    /// focused input field without the press deselecting it (which would end the edit).</summary>
    public static Transform KeepSelectionRoot;

    /// <summary>Show the laser although no interactive panel is open (an open radial wheel on the HUD).</summary>
    public static bool ForceShow;

    /// <summary>The hand whose trigger made the last laser press, so a click handler can cue on that hand.</summary>
    public static bool PressLeft { get; private set; }

    /// <summary>
    /// The control under the laser press being handled (null over none or once released), for a refusal that tints it.
    /// </summary>
    public static Selectable PressedControl { get; private set; }

    /// <summary>What the laser is over this frame (null over nothing) and from which hand, for self-test logs.</summary>
    public static GameObject Over { get; private set; }

    public static bool OverLeft { get; private set; }

    /// <summary>Where this frame's beam ends and whether a dot sits there, for self-test vr.137.</summary>
    public static Vector3 BeamEnd { get; private set; }

    public static bool DotShown { get; private set; }

    /// <summary>Self-test vr.137 only: this width (metres) for the whole dark edge, 0 for its own.</summary>
    internal static float SelfTestEdgeWidth { get; set; }

    /// <summary>The laser or a fingertip (<see cref="MenuPoke"/>) is on a panel or a trigger is held (a slider drag can
    /// leave the panel). Read by the self-test; it holds no panel, <see cref="HoldsPanels"/> does.</summary>
    public static bool Engaged { get; private set; }

    /// <summary>A trigger of either hand is held or a fingertip is on a control: a press is on its way, without the
    /// laser that only rests on a panel as wide as the title's (<see cref="Engaged"/> counts it).</summary>
    public static bool Pressing { get; private set; }

    /// <summary>Lazily following panels (menus, the title, the end screen) stay put: a press is on its way
    /// (<see cref="Pressing"/>) or the keyboard is up, typed on where it was placed. A laser that only rests on a panel
    /// is no hold: it pinned a screen the player had turned away from (#8).</summary>
    public static bool HoldsPanels => Pressing || VRKeyboard.IsOpen;

    /// <summary>Laser clicks dropped so far: released off the control they pressed while it was still shown
    /// (self-test vr.19 checks its clicks drop none).</summary>
    public static int DroppedClicks { get; private set; }

    // A dim dot over a disabled control: it is there, but it will not take the press.
    private static readonly Color LockedColor = new(0.55f, 0.55f, 0.55f, 0.7f);

    private readonly PointerHands hands = new();
    private readonly List<RaycastResult> results = new();
    private readonly LineRenderer line;
    private readonly LineRenderer edge;
    private readonly Transform cursor;
    private readonly Material cursorMaterial;
    private readonly GameObject dotLook;
    private readonly GameObject handLook;
    private readonly Material handMaterial;
    private readonly Material handRimMaterial;
    private bool handShown;
    private readonly Material beamMaterial;
    private bool hoverLook;
    private readonly RaycastResult[] candidates = new RaycastResult[MaxCandidates];
    private readonly PointerPick.Hit[] kinds = new PointerPick.Hit[MaxCandidates];
    private bool blocked;
    private Vector3 visualPoint;
    private PointerEventData data;
    private EventSystem dataSystem;
    private Vector3 pressForward;
    private bool visible = true;
    private GameObject hoverObject;
    private Selectable overSelectable;
    private Selectable hoverSelectable;

    // The hovered control is disabled (a boarding-pass arrow at its limit, kick for a non-host, a locked setting).
    private Selectable lockedSelectable;
    private bool lockedLook;

    public LaserPointer(Transform parent)
    {
        var camGo = new GameObject("PeakXR_PointerCamera");
        camGo.transform.SetParent(parent, false);
        EventCamera = camGo.AddComponent<Camera>();
        EventCamera.enabled = false;
        EventCamera.stereoTargetEye = StereoTargetEyeMask.None;
        EventCamera.fieldOfView = 1f;
        EventCamera.nearClipPlane = 0.01f;
        EventCamera.farClipPlane = 50f;
        EventCamera.cullingMask = 0;
        EventCamera.clearFlags = CameraClearFlags.Nothing;

        beamMaterial = UIMaterials.Create(BeamColor, drawOnTop: false, renderQueue: 3100);
        line = NewLine("PeakXR_Laser", parent, beamMaterial);
        // Drawn first, so the part outside the beam shows as its dark edge.
        edge = NewLine(
            "PeakXR_LaserEdge",
            parent,
            UIMaterials.Create(EdgeColor, drawOnTop: false, renderQueue: 3099)
        );

        // One root holds both looks, so placement, scale and visibility stay one transform.
        cursor = new GameObject("PeakXR_Cursor").transform;
        cursor.SetParent(parent, false);
        cursorMaterial = UIMaterials.Create(CursorColor, drawOnTop: true, renderQueue: 3200);
        dotLook = UIMaterials.MeshObject(
            "PeakXR_CursorDot",
            UIMaterials.SphereMesh(),
            cursorMaterial,
            cursor
        );
        dotLook.GetComponent<MeshRenderer>().sortingOrder = DrawOrder.LaserCursor;
        // Child of the dot, drawn first: the part outside the dot shows as a dark ring.
        var ring = UIMaterials.MeshObject(
            "PeakXR_CursorRim",
            UIMaterials.SphereMesh(),
            UIMaterials.Create(RimColor, drawOnTop: true, renderQueue: 3199),
            dotLook.transform
        );
        ring.GetComponent<MeshRenderer>().sortingOrder = DrawOrder.LaserBeam;
        ring.transform.localScale = Vector3.one * RimScale;

        handMaterial = TexturedMaterial(CursorColor, 3200);
        handRimMaterial = TexturedMaterial(RimColor, 3199);
        if (handMaterial != null)
        {
            var primitive = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var quad = primitive.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(primitive);
            handLook = UIMaterials.MeshObject("PeakXR_CursorHand", quad, handMaterial, cursor);
            handLook.GetComponent<MeshRenderer>().sortingOrder = DrawOrder.LaserCursor;
            // The same hand in the dark, a little larger and drawn first: a dark outline on white text and bright sky.
            var rim = UIMaterials.MeshObject(
                "PeakXR_CursorHandRim",
                quad,
                handRimMaterial,
                handLook.transform
            );
            rim.GetComponent<MeshRenderer>().sortingOrder = DrawOrder.LaserBeam;
            rim.transform.localScale = new Vector3(HandRimScale, HandRimScale, 1f);
            handLook.SetActive(false);
        }

        if (!sceneHooked)
        {
            sceneHooked = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        SetVisible(false, false);
    }

    /// <summary>A line as wide as the beam; <see cref="Process"/> widens the edge's each frame.</summary>
    private static LineRenderer NewLine(string name, Transform parent, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var drawn = go.AddComponent<LineRenderer>();
        drawn.useWorldSpace = true;
        drawn.positionCount = 2;
        drawn.startWidth = BeamStart;
        drawn.endWidth = BeamTip;
        drawn.numCapVertices = 2;
        drawn.shadowCastingMode = ShadowCastingMode.Off;
        drawn.receiveShadows = false;
        drawn.sharedMaterial = material;
        drawn.sortingOrder = DrawOrder.LaserBeam;
        return drawn;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        searchDue = true;
        handOpen = null;
        handClosed = null;
    }

    /// <summary>Alpha-blended textured material drawn on top, on a shader every player build ships (as SlotGhosts);
    /// null when none is found, and the sphere dot stays.</summary>
    private static Material TexturedMaterial(Color color, int queue)
    {
        var shader = Shader.Find("UI/Default");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            return null;
        var material = new Material(shader) { color = color, renderQueue = queue };
        material.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
        return material;
    }

    /// <summary>The game's hand textures for this scene, looked up the first time the cursor shows after a load.</summary>
    private static bool HandFound()
    {
        if (searchDue)
        {
            searchDue = false;
            var anim = Object.FindAnyObjectByType<CursorAnimation>(FindObjectsInactive.Include);
            handOpen = anim != null ? anim.cursorOpen : null;
            handClosed = anim != null && anim.curserClosed != null ? anim.curserClosed : handOpen;
            var scene = SceneManager.GetActiveScene().name;
            Plugin.Log.LogInfo(
                handOpen != null
                    ? $"[ui.world] laser cursor: the game's hand '{handOpen.name}' in {scene}"
                    : $"[ui.world] laser cursor: no CursorAnimation hand in {scene}, sphere dot"
            );
        }
        return handOpen != null;
    }

    private void ShowHand(bool hand)
    {
        if (handShown == hand)
            return;
        handShown = hand;
        dotLook.SetActive(!hand);
        handLook.SetActive(hand);
    }

    /// <summary>Hide the laser and release anything it was pressing.</summary>
    public void Hide()
    {
        Engaged = false;
        SetBlocked(false);
        Cancel();
        SetVisible(false, false);
        hoverObject = null;
        overSelectable = null;
        hoverSelectable = null;
        lockedSelectable = null;
        SetHoverLook(false);
        SetLockedLook(false);
    }

    /// <summary>The hand that holds the open passport or the boarding card (left true). Null when none does, or when the
    /// other controller is off: with one controller the laser stays usable. Unlike <see cref="Common.HeldPage"/> it
    /// leaves out the guidebook, which has no controls, and counts a passport whose page is not at the hand.</summary>
    private static bool? HoldingHand()
    {
        bool left;
        if (HandBook.PassportOpen)
            left = HandBook.BookInLeftHand();
        else if (PassCard.HeldIn(true))
            left = true;
        else if (PassCard.HeldIn(false))
            left = false;
        else
            return null;
        return VRInput.Hand(!left).Disconnected ? null : left;
    }

    public void Process(bool show, UIWorldSettings cfg, VRRig rig, float dt)
    {
        bool was = hands.ActiveLeft;
        hands.Mode = cfg.PointerHand.Value;
        hands.HoldingLeft = HoldingHand();
        hands.Update(VRInput.Left.Trigger, VRInput.Right.Trigger, dt);
        // A press one hand started is not the other's to finish.
        if (hands.ActiveLeft != was)
            Cancel();
        Pressing = hands.Left.Held || hands.Right.Held || MenuPoke.Engaged;

        var aim = rig.Aim(hands.ActiveLeft);
        var system = EventSystem.current;
        if (!show || aim == null || system == null)
        {
            Hide();
            // The other hand's fingertip can still be on a menu while this hand's aim is lost.
            Engaged = MenuPoke.Engaged;
            return;
        }
        if (data == null || dataSystem != system)
        {
            Cancel();
            data = new PointerEventData(system) { pointerId = PointerId };
            dataSystem = system;
        }

        EventCamera.transform.SetPositionAndRotation(aim.position, aim.rotation);
        data.Reset();
        data.button = PointerEventData.InputButton.Left;
        data.position = new Vector2(EventCamera.pixelWidth * 0.5f, EventCamera.pixelHeight * 0.5f);
        data.delta = Vector2.zero;
        data.scrollDelta = Vector2.zero;

        results.Clear();
        system.RaycastAll(data, results);
        var pick = PickOnWorldCanvases(out var hit);
        results.Clear();
        data.pointerCurrentRaycast = hit;
        var over = hit.gameObject;
        var shown = pick.Visual >= 0 ? candidates[pick.Visual].worldPosition : Vector3.zero;
        SetBlocked(pick.Blocked);
        visualPoint = shown;
        if (blocked)
            Affordance.Hover(hands.ActiveLeft, shown, DenyReason.Blocked, keep: true);

        Over = over;
        OverLeft = hands.ActiveLeft;
        Engaged = over != null || hands.Held || MenuPoke.Engaged;
        HandleEnterExit(over);
        TickOnHover(over, cfg.HoverHaptics.Value > 0f);
        SetHoverLook(hoverSelectable != null && !blocked);
        bool locked = lockedSelectable != null && !blocked && IsLocked(lockedSelectable);
        SetLockedLook(locked);
        if (hands.Pressed)
            Press(system, over, aim);
        if (hands.Held)
            Drag(aim);
        if (hands.Released)
            Release(over);

        var stick = VRInput.Hand(hands.ActiveLeft).Stick.y;
        if (over != null && !hands.Held && Mathf.Abs(stick) > 0.2f)
        {
            data.scrollDelta = new Vector2(0f, stick * cfg.ScrollSpeed.Value * dt);
            ExecuteEvents.ExecuteHierarchy(
                ExecuteEvents.GetEventHandler<IScrollHandler>(over),
                data,
                ExecuteEvents.scrollHandler
            );
        }

        var origin = aim.position;
        bool landed = pick.Visual >= 0;
        // No dot past a gap in a panel, the dot means something that counts; the beam still reaches the panel (#137).
        var end = landed
            ? shown
            : origin
                + aim.forward
                    * LaserLook.MissBeam(
                        over != null
                            ? Vector3.Distance(origin, hit.worldPosition)
                            : WorldCanvases.PanelCrossing(origin, aim.forward)
                    );
        BeamEnd = end;
        DotShown = landed;
        line.SetPosition(0, origin);
        line.SetPosition(1, end);
        edge.SetPosition(0, origin);
        edge.SetPosition(1, end);
        var eye = rig.Head != null ? rig.Head.position : origin;
        float proof = SelfTestEdgeWidth;
        edge.startWidth =
            proof > 0f
                ? proof
                : BeamStart + 2f * LaserLook.EdgeWidth(Vector3.Distance(eye, origin));
        edge.endWidth =
            proof > 0f ? proof : BeamTip + 2f * LaserLook.EdgeWidth(Vector3.Distance(eye, end));
        if (landed)
        {
            // Constant angular size from the eye, a step bigger over a usable control.
            cursor.position = end - aim.forward * 0.002f;
            float size = LaserLook.CursorDiameter(Vector3.Distance(eye, end), hoverLook);
            bool hand = handLook != null && HandFound();
            ShowHand(hand);
            if (hand)
            {
                // +Z away from the eye: Unity's quad reads unmirrored from its -Z side. Closed while the trigger holds.
                cursor.rotation = Quaternion.LookRotation(
                    end - eye,
                    rig.Head != null ? rig.Head.up : aim.up
                );
                size *= HandScale;
                var texture = hands.Held ? handClosed : handOpen;
                if (handMaterial.mainTexture != texture)
                {
                    handMaterial.mainTexture = texture;
                    handRimMaterial.mainTexture = texture;
                }
            }
            cursor.localScale = Vector3.one * size;
        }
        // A hand at the face would draw the beam across the view; the dot alone still shows the target.
        SetVisible(
            true,
            landed,
            rig.Head == null || !LaserLook.CrossesFace(origin.N(), end.N(), eye.N())
        );
        for (int i = 0; i < MaxCandidates; i++)
            candidates[i] = default;
    }

    private void SetBlocked(bool value)
    {
        if (blocked == value)
            return;
        blocked = value;
        ApplyLook();
    }

    /// <summary>Over an interactable control: the dot takes the hint colour and the beam brightens, so the target
    /// reads as live even where the game's own hover is subtle (the pause ribbons only grow by 15%).</summary>
    private void SetHoverLook(bool value)
    {
        if (hoverLook == value)
            return;
        hoverLook = value;
        ApplyLook();
    }

    private static bool IsLocked(Selectable s) =>
        s != null && s.isActiveAndEnabled && !s.IsInteractable();

    private void SetLockedLook(bool value)
    {
        if (lockedLook == value)
            return;
        lockedLook = value;
        ApplyLook();
    }

    private void ApplyLook()
    {
        cursorMaterial.color =
            blocked ? Affordance.DenyColor
            : hoverLook ? HoverColor
            : lockedLook ? LockedColor
            : CursorColor;
        if (handMaterial != null)
            handMaterial.color = cursorMaterial.color;
        beamMaterial.color = hoverLook && !blocked ? BeamHoverColor : BeamColor;
    }

    /// <summary>One tick when the laser lands on a new interactable control. The lookup runs only when
    /// the hovered graphic changes, and moving between a button's own graphics does not tick again. Whether the
    /// control is locked is read every frame: a click that disables it (an ascent arrow at its last step) leaves the
    /// beam on it, and the next press must still get Locked (run 50, vr.116: it got nothing).</summary>
    private void TickOnHover(GameObject over, bool tick)
    {
        if (over != hoverObject)
        {
            hoverObject = over;
            overSelectable = over != null ? over.GetComponentInParent<Selectable>() : null;
        }
        var selectable = overSelectable;
        lockedSelectable = selectable != null && !selectable.IsInteractable() ? selectable : null;
        if (lockedSelectable != null)
            selectable = null;
        if (selectable == hoverSelectable)
            return;
        hoverSelectable = selectable;
        if (selectable != null && tick)
            UIHaptics.Play(hands.ActiveLeft, HapticVocabulary.Tick);
    }

    /// <summary>
    /// The hits on converted canvases, front first, up to the first drawn or usable one. <paramref name="routed"/>,
    /// the front one, gets the events (vanilla blocking); the result says where the beam ends.
    /// </summary>
    private PointerPick.Result PickOnWorldCanvases(out RaycastResult routed)
    {
        int count = 0;
        foreach (var r in results)
        {
            if (r.gameObject == null || r.module is not GraphicRaycaster raycaster)
                continue;
            var canvas = raycaster.GetComponent<Canvas>();
            if (canvas == null || !WorldCanvases.IsConverted(canvas.rootCanvas))
                continue;
            candidates[count] = r;
            kinds[count] = PointerHitRule.Classify(r.gameObject);
            if (kinds[count++] != PointerPick.Hit.None || count == MaxCandidates)
                break;
        }
        routed = count > 0 ? candidates[0] : default;
        return PointerPick.Resolve(kinds, count);
    }

    private void Press(EventSystem system, GameObject over, Transform aim)
    {
        data.eligibleForClick = true;
        data.delta = Vector2.zero;
        data.dragging = false;
        data.useDragThreshold = true;
        data.pressPosition = data.position;
        data.pointerPressRaycast = data.pointerCurrentRaycast;
        pressForward = aim.forward;
        PressLeft = hands.ActiveLeft;
        PressedControl = over != null ? over.GetComponentInParent<Selectable>() : null;
        // The blocker in front takes the press, as in vanilla; say why the control behind does not react.
        if (blocked)
            Affordance.DenyKept(hands.ActiveLeft, visualPoint, DenyReason.Blocked);
        // A disabled control ignores the press in vanilla too: the buzz says so; the greyed beam already shows it.
        else if (lockedSelectable != null && IsLocked(lockedSelectable))
            Affordance.Deny(hands.ActiveLeft, visualPoint, DenyReason.Locked);
        if (over == null)
        {
            // Evidence for presses that did nothing (a pause menu near a wall ignored two clicks): log the miss.
            Plugin.Log.LogInfo(
                $"[ui.world] laser press hit no panel (blocked {blocked}, aim {aim.position}, forward {aim.forward})"
            );
            return;
        }

        if (
            ExecuteEvents.GetEventHandler<ISelectHandler>(over) != system.currentSelectedGameObject
            && (KeepSelectionRoot == null || !over.transform.IsChildOf(KeepSelectionRoot))
        )
            system.SetSelectedGameObject(null, data);

        var pressed = ExecuteEvents.ExecuteHierarchy(over, data, ExecuteEvents.pointerDownHandler);
        var click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(over);
        if (pressed == null)
            pressed = click;
        // A press on a panel's background or a gap between controls does nothing in vanilla too: name what it hit,
        // so a click that did nothing is told apart from a lost one.
        if (pressed == null && !blocked)
            Plugin.Log.LogInfo(
                $"[ui.world] laser press on '{over.name}' found no control (aim {aim.position}, forward {aim.forward})"
            );

        var now = Time.unscaledTime;
        data.clickCount =
            pressed == data.lastPress && now - data.clickTime < 0.3f ? data.clickCount + 1 : 1;
        data.clickTime = now;
        data.pointerPress = pressed;
        data.rawPointerPress = over;
        data.pointerClick = click;

        data.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(over);
        if (data.pointerDrag != null)
            ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.initializePotentialDrag);
    }

    private void Drag(Transform aim)
    {
        if (data.pointerDrag == null)
            return;
        if (!data.dragging)
        {
            var angle = Vector3.Angle(pressForward, aim.forward);
            if (angle > (data.useDragThreshold ? DragAngle : 0.05f))
            {
                ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.beginDragHandler);
                data.dragging = true;
            }
        }
        if (!data.dragging)
            return;
        if (data.pointerPress != data.pointerDrag)
        {
            ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
            data.eligibleForClick = false;
            data.pointerPress = null;
            data.rawPointerPress = null;
        }
        ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.dragHandler);
    }

    private void Release(GameObject over)
    {
        ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
        var click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(over);
        if (data.pointerClick != null && data.pointerClick == click && data.eligibleForClick)
        {
            // One line a pull: a toggle (title Credits) that did not change shows here whether the laser clicked (#134).
            Plugin.Log.LogInfo(
                $"[ui.world] laser click on '{click.name}' ({(hands.ActiveLeft ? "left" : "right")} hand)"
            );
            ExecuteEvents.Execute(data.pointerClick, data, ExecuteEvents.pointerClickHandler);
        }
        // Dropped only while the pressed control is still there to click. One hidden or disabled since the press (its
        // page already switched, live run e7b3cd9: "pressed 'UI_MainMenuButton_Options', released over 'nothing'"
        // right after the settings page opened) lost nothing, and the old line named those too.
        else if (
            data.pointerClick != null
            && ExecuteEvents.CanHandleEvent<IPointerClickHandler>(data.pointerClick)
        )
        {
            DroppedClicks++;
            Plugin.Log.LogInfo(
                $"[ui.world] laser click dropped: pressed '{data.pointerClick.name}', released over "
                    + $"'{(click != null ? click.name : "nothing")}', eligible {data.eligibleForClick}, dragging "
                    + $"{data.dragging}, aim turned {Vector3.Angle(pressForward, EventCamera.transform.forward):0.0} deg"
            );
        }
        if (data.pointerDrag != null && data.dragging && over != null)
            ExecuteEvents.ExecuteHierarchy(over, data, ExecuteEvents.dropHandler);

        data.eligibleForClick = false;
        data.pointerPress = null;
        data.rawPointerPress = null;
        data.pointerClick = null;
        if (data.pointerDrag != null && data.dragging)
            ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.endDragHandler);
        data.dragging = false;
        data.pointerDrag = null;
        // The click has run; a later refusal (keyboard Cancel, a scripted click) must not tint this control.
        PressedControl = null;
    }

    private void Cancel()
    {
        if (data == null)
            return;
        if (data.pointerPress != null)
            ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
        if (data.pointerDrag != null && data.dragging)
            ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.endDragHandler);
        data.eligibleForClick = false;
        data.pointerPress = null;
        data.rawPointerPress = null;
        data.pointerClick = null;
        data.pointerDrag = null;
        data.dragging = false;
        PressedControl = null;
        HandleEnterExit(null);
    }

    /// <summary>Enter/exit events up to the common ancestor, as BaseInputModule does.</summary>
    private void HandleEnterExit(GameObject target)
    {
        if (target == null || data.pointerEnter == null)
        {
            for (int i = 0; i < data.hovered.Count; i++)
                ExecuteEvents.Execute(data.hovered[i], data, ExecuteEvents.pointerExitHandler);
            data.hovered.Clear();
            if (target == null)
            {
                data.pointerEnter = null;
                return;
            }
        }
        if (data.pointerEnter == target)
            return;

        var common = CommonRoot(data.pointerEnter, target);
        if (data.pointerEnter != null)
        {
            for (var t = data.pointerEnter.transform; t != null && t != common; t = t.parent)
            {
                ExecuteEvents.Execute(t.gameObject, data, ExecuteEvents.pointerExitHandler);
                data.hovered.Remove(t.gameObject);
            }
        }

        data.pointerEnter = target;
        for (var t = target.transform; t != null && t != common; t = t.parent)
        {
            ExecuteEvents.Execute(t.gameObject, data, ExecuteEvents.pointerEnterHandler);
            data.hovered.Add(t.gameObject);
        }
    }

    private static Transform CommonRoot(GameObject a, GameObject b)
    {
        if (a == null || b == null)
            return null;
        for (var x = a.transform; x != null; x = x.parent)
        for (var y = b.transform; y != null; y = y.parent)
            if (x == y)
                return x;
        return null;
    }

    /// <summary>The menu laser is drawn this frame (ui.affordance hides its reach ray meanwhile).</summary>
    public static bool Showing { get; private set; }

    private void SetVisible(bool laser, bool dot, bool beam = true)
    {
        Showing = laser;
        if (
            visible == laser
            && cursor.gameObject.activeSelf == dot
            && line.enabled == (laser && beam)
        )
            return;
        visible = laser;
        line.enabled = edge.enabled = laser && beam;
        cursor.gameObject.SetActive(dot);
    }
}
