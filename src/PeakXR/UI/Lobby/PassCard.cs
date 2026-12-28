using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Interact.Physical;
using PeakXR.Inventory;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.UI.World;
using PeakXR.VR;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PeakXR.UI.Lobby;

/// <summary>
/// The game's own boarding pass (Canvas_BoardingPass) held as a card in the free hand (#275): put it on the check-in
/// kiosk's card pad to board, the way a real gate reads a pass. The insert runs what the Start button runs
/// (A/BoardingPass.cs:111, :228 <c>StartGame</c>, then A/AirportCheckInKiosk.cs:117-124 sends
/// <c>LoadIslandMaster</c> unless a load runs), so vanilla peers see the normal start.
/// <para>
/// The hand is fixed on the pass's open edge (A/AirportCheckInKiosk.cs:111-115 opens it, then sets <c>kiosk</c>):
/// the hand whose grip took the kiosk, else the previous card's hand (back from the run options), else the off hand,
/// skipping a busy hand and a fixed laser hand (Core <see cref="BoardingCard.PickHand"/>). <c>HandTarget</c> keeps the
/// kiosk only while that grip stays closed, and a kiosk opened by pointing or gaze sets none, so those opens have no
/// opener and take the previous or the off hand. The open window blocks walking and grabs (A/MenuWindow.cs:21), so
/// what the hands hold at the open edge holds until it closes. With no hand free the pass docks at the kiosk.
/// </para>
/// <para>
/// The slot is the recessed pad on the counter of level3 <c>AirportGateKiosk</c> (mesh <c>kiosk</c>, measured
/// offline, <see cref="BoardingCard.SlotLocal"/>). A changed mesh falls back to the kiosk's top centre with one log
/// line, and near it the coaching plate says what the push does (the pass's own START), wherever the slot is.
/// </para>
/// Runs after ui.world (31000) has placed the canvas for the frame.
/// </summary>
[DefaultExecutionOrder(31010)]
internal sealed class PassCard : MonoBehaviour
{
    private readonly CardInsert insert = new();
    private readonly Vector3[] corners = new Vector3[4];
    private UILobbySettings cfg;
    private int refreshFrame = -1;
    private int placedFrame = -1;
    private float placedScale = 1f;
    private bool wasOpen;
    private int last = -1;
    private Canvas canvas;
    private BoardingPass placedPass;
    private RectTransform cardFor;
    private AirportCheckInKiosk slotKiosk;
    private Vector3 fallbackSlot;

    /// <summary>What the slot's plate says, made once per open of the pass.</summary>
    private string markText;

    public static PassCard Instance { get; private set; }

    /// <summary>The card hand, 0 left, 1 right, -1 none (docked or closed since a scene load).</summary>
    public int Hand { get; private set; } = -1;

    /// <summary>The pass's own 1300x500 rect (the child of Canvas_BoardingPass holding Start), or the canvas.</summary>
    public RectTransform CardRect { get; private set; }

    /// <summary>The kiosk mesh matched the measured one: the slot is the counter pad, not the top-centre fallback.</summary>
    public bool SlotValid { get; private set; }

    /// <summary>The <paramref name="left"/> hand holds the open pass as a card: drawn like a hand with an item, on its
    /// controller (DrawnHands).</summary>
    internal static bool HeldIn(bool left) =>
        Instance != null
        && Instance.wasOpen
        && Instance.Hand == (left ? 0 : 1)
        && Instance.placedFrame >= Time.frameCount - 1;

    public Vector3 Slot { get; private set; }

    public Vector3 SlotOut { get; private set; }

    public bool Armed => insert.Armed;

    /// <summary>Distance from the slot to the nearest card point, world metres.</summary>
    public float NearestDistance { get; private set; }

    /// <summary>Inserts that called <c>StartGame</c>, and inserts refused, for the self-tests.</summary>
    public int Inserts { get; private set; }

    public int Refusals { get; private set; }

    public static PassCard Create(UILobbySettings cfg)
    {
        var go = new GameObject("PeakXR_PassCard");
        DontDestroyOnLoad(go);
        var card = go.AddComponent<PassCard>();
        card.cfg = cfg;
        Instance = card;
        return card;
    }

    private void OnEnable()
    {
        LatePose.Posed += OnBeforeRender;
        VRSession.Stopped += Clear;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        LatePose.Posed -= OnBeforeRender;
        VRSession.Stopped -= Clear;
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Clear();

    private void Clear()
    {
        Hand = -1;
        last = -1;
        wasOpen = false;
        placedFrame = -1;
        canvas = null;
        placedPass = null;
        cardFor = null;
        CardRect = null;
        slotKiosk = null;
        markText = null;
        insert.Reset();
        MenuPoke.HeldBy(null, -1);
    }

    /// <summary>
    /// The card pose for the pass canvas this frame, called by <see cref="KioskDock"/>. False (docked instead) with
    /// the setting off, outside VR, without a kiosk or with no hand free.
    /// </summary>
    internal bool TryPlace(
        Canvas passCanvas,
        BoardingPass pass,
        out Vector3 position,
        out Quaternion rotation,
        out float widthMeters
    )
    {
        position = default;
        rotation = Quaternion.identity;
        widthMeters = 0f;
        canvas = passCanvas;
        placedPass = pass;
        Refresh(pass);
        var rig = VRRig.Instance;
        if (
            Hand < 0
            || pass.kiosk == null
            || rig == null
            || rig.Head == null
            || rig.Hand(Hand == 0) == null
            || !Pose(rig, out position, out rotation, out placedScale, out widthMeters)
        )
            return false;
        placedFrame = Time.frameCount;
        return true;
    }

    /// <summary>Picks the hand on the open edge, once per frame. Off, outside VR, or with no hand free, the card hand
    /// is cleared so the holding hand's poke works on the docked pass again.</summary>
    private void Refresh(BoardingPass pass)
    {
        if (refreshFrame == Time.frameCount)
            return;
        refreshFrame = Time.frameCount;
        bool open = pass.isOpen;
        bool rising = open && !wasOpen;
        wasOpen = open;
        if (!VRSession.Active || !cfg.PassInHand.Value)
        {
            if (Hand >= 0)
                Drop();
            return;
        }
        if (rising)
            PickHand(pass);
    }

    private void Drop()
    {
        Hand = -1;
        insert.Reset();
        MenuPoke.HeldBy(null, -1);
    }

    private void PickHand(BoardingPass pass)
    {
        var kiosk = pass.kiosk;
        int opener = -1;
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            if (
                kiosk == null
                || PhysicalInteraction.HandTarget(left) is not AirportCheckInKiosk target
                || target != kiosk
            )
                continue;
            if (PhysicalInteraction.GripClosed(left))
            {
                opener = i;
                break;
            }
            if (opener < 0)
                opener = i;
        }
        bool busyLeft = Busy(true);
        bool busyRight = Busy(false);
        var pointer = UIWorldFeature.Settings?.PointerHand.Value ?? PointerHandMode.LastUsed;
        int laserFixed = pointer switch
        {
            PointerHandMode.Left => 0,
            PointerHandMode.Right => 1,
            _ => -1,
        };
        Hand = BoardingCard.PickHand(
            opener,
            last,
            VRInput.LeftHanded ? 1 : 0,
            laserFixed,
            busyLeft,
            busyRight
        );
        insert.Reset();
        markText = null;
        if (canvas == null)
            canvas = pass.GetComponentInParent<Canvas>(true);
        MenuPoke.HeldBy(Hand >= 0 ? canvas : null, Hand);
        var card = canvas != null ? Card((RectTransform)canvas.transform, pass) : null;
        string why =
            $"opener {opener}, busy L/R {busyLeft}/{busyRight}, laser {pointer}, rect '{(card != null ? card.name : "none")}' {(card != null ? card.rect.size : Vector2.zero)}";
        if (Hand >= 0)
        {
            last = Hand;
            Plugin.Log.LogInfo(
                $"[ui.lobby] boarding pass card in the {(Hand == 0 ? "left" : "right")} hand ({why})"
            );
        }
        else
            Plugin.Log.LogInfo(
                $"[ui.lobby] boarding pass: no free hand: docked at the kiosk ({why})"
            );
    }

    /// <summary>The hand holds the current item, the world, a friend, a second item hand or the carried pack.</summary>
    private static bool Busy(bool left)
    {
        var c = Character.localCharacter;
        bool item =
            c != null
            && c.data != null
            && c.data.currentItem != null
            && LocalHold.ItemInLeftHand == left;
        return item || PhysicalInteraction.WorldGripHolds(left) || PackHold.Instance.Carrying(left);
    }

    /// <summary>
    /// The pass rect: the direct child of the canvas root that holds Start. The <c>BoardingPass</c> component sits on
    /// the canvas root itself (level3 Canvas_BoardingPass, 1920x1080 scaler), its 1300x500 pass is the child.
    /// </summary>
    private RectTransform Card(RectTransform root, BoardingPass pass)
    {
        if (cardFor == root && CardRect != null)
            return CardRect;
        var t = pass.startGameButton != null ? pass.startGameButton.transform : null;
        while (t != null && t.parent != root)
            t = t.parent;
        CardRect = t is RectTransform rect ? rect : root;
        cardFor = root;
        return CardRect;
    }

    /// <summary>The canvas pose that puts the pass rect, <c>CardWidth</c> wide, at the card hand's edge
    /// (<see cref="BookPose.ComputeHeld"/>, as the passport), and the canvas width that does it.</summary>
    private bool Pose(
        VRRig rig,
        out Vector3 position,
        out Quaternion rotation,
        out float scale,
        out float widthMeters
    )
    {
        position = default;
        rotation = Quaternion.identity;
        scale = 1f;
        widthMeters = 0f;
        var root = (RectTransform)canvas.transform;
        var card = Card(root, placedPass);
        var r = card.rect;
        var canvasWidth = root.rect.width;
        if (r.width < 1f || canvasWidth < 1f)
            return false;
        bool left = Hand == 0;
        var head = rig.Head;
        BookPose.ComputeHeld(
            Passport.HandBook.HoldPoint(rig, left).N(),
            head.position.N(),
            head.forward.N(),
            left,
            BookHold.Edge,
            BoardingCard.HalfSize(cfg.CardWidth.Value, r.width, r.height),
            0f,
            out var pos,
            out var rot,
            out scale,
            rig.Scale,
            RealScale.Real(BoardingCard.EdgeGap),
            wrist: 0f,
            edgeDrop: BoardingCard.EdgeDrop
        );
        rotation = rot.U();
        widthMeters = cfg.CardWidth.Value * scale * canvasWidth / r.width;
        // The card's centre in canvas units from its local layout, not the canvas's live (maybe zero) scale.
        var centre = ReferenceEquals(card, root)
            ? (Vector3)r.center
            : card.localPosition + card.localRotation * Vector3.Scale(r.center, card.localScale);
        position = pos.U() - rotation * (centre * (widthMeters / canvasWidth));
        return true;
    }

    private void LateUpdate()
    {
        var gui = GUIManager.instance;
        var pass = gui != null ? gui.boardingPass : null;
        if (pass == null)
            return;
        Refresh(pass);
        var kiosk = pass.kiosk;
        if (
            !pass.isOpen
            || Hand < 0
            || placedFrame != Time.frameCount
            || kiosk == null
            || CardRect == null
        )
            return;

        if (slotKiosk != kiosk)
            MeasureSlot(kiosk);
        var k = kiosk.transform;
        Slot = SlotValid ? k.TransformPoint(BoardingCard.SlotLocal.U()) : fallbackSlot;
        SlotOut = SlotValid
            ? k.TransformDirection(BoardingCard.SlotOutLocal.U()).normalized
            : Vector3.up;

        CardRect.GetWorldCorners(corners);
        var centre = (corners[0] + corners[2]) * 0.5f;
        var half = new Vector2(
            (corners[3] - corners[0]).magnitude * 0.5f,
            (corners[1] - corners[0]).magnitude * 0.5f
        );
        var nearest = BoardingCard
            .NearestOnCard(Slot.N(), centre.N(), CardRect.rotation.N(), half.N())
            .U();
        NearestDistance = (Slot - nearest).magnitude;

        bool left = Hand == 0;
        if (!insert.Spent && NearestDistance <= RealScale.World(BoardingCard.MarkDistance))
        {
            markText ??= MarkText(pass);
            Affordance.Mark(left, Slot, DenyHint.At(Slot), markText);
        }
        if (
            insert.Update(
                NearestDistance,
                BoardingCard.FromFront(centre.N(), Slot.N(), SlotOut.N()),
                RealScale.World(BoardingCard.Radius),
                RealScale.World(BoardingCard.ArmDistance)
            )
        )
            Insert(pass, left);
    }

    /// <summary>What the push does, in the words of the pass's own Start button, and how.</summary>
    private static string MarkText(BoardingPass pass)
    {
        var start = pass.startGameButton;
        var label = start != null ? start.GetComponentInChildren<TMP_Text>(true) : null;
        return HeldGestures.Coaching(label != null ? label.text : null, HintText.PushCard);
    }

    /// <summary>The kiosk's slot frame, checked against the measured mesh once per kiosk.</summary>
    private void MeasureSlot(AirportCheckInKiosk kiosk)
    {
        slotKiosk = kiosk;
        var mesh = kiosk.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
        SlotValid =
            mesh != null && BoardingCard.MeshMatches(mesh.bounds.min.N(), mesh.bounds.max.N());
        if (SlotValid)
            return;
        KioskDock.Measure(kiosk.transform, out var center, out var top);
        fallbackSlot = new Vector3(center.x, top, center.z);
        Plugin.Log.LogWarning(
            mesh != null
                ? $"[ui.lobby] check-in kiosk mesh changed (min {mesh.bounds.min} max {mesh.bounds.max}): the card slot falls back to the kiosk's top centre"
                : "[ui.lobby] check-in kiosk has no mesh: the card slot falls back to the kiosk's top centre"
        );
    }

    /// <summary>The card went into the slot: start as the Start button does, or refuse at the card hand with a kept
    /// cue (a VR-only gesture with no flat counterpart). One start per open of the pass: a start spends the latch.</summary>
    private void Insert(BoardingPass pass, bool left)
    {
        if (LoadingScreenHandler.loading)
        {
            Refuse(left, DenyReason.NotNow, HintText.CardLoading);
            return;
        }
        var start = pass.startGameButton;
        // Vanilla never disables Start (A/BoardingPass.cs:105-114); a later game version might, as the laser respects.
        if (start == null || !start.interactable || !start.gameObject.activeInHierarchy)
        {
            Refuse(left, DenyReason.Locked, HintText.CardCantBoard);
            return;
        }
        pass.StartGame();
        insert.Spend();
        Inserts++;
        UIHaptics.Play(left, HapticVocabulary.Thunk());
        Plugin.Log.LogInfo(
            $"[ui.lobby] boarding card in the slot: StartGame (ascent {pass.ascentIndex})"
        );
    }

    private void Refuse(bool left, DenyReason reason, string text)
    {
        Refusals++;
        Affordance.DenyKept(left, Slot, reason, DenyHint.At(Slot), text);
        Plugin.Log.LogInfo($"[ui.lobby] boarding card in the slot refused: {reason}");
    }

    /// <summary>Re-poses the card just before rendering so it does not trail the tracked hand, only at the width
    /// <see cref="TryPlace"/> set this frame (a pose for another size would sit the card off it).</summary>
    private void OnBeforeRender()
    {
        var rig = VRRig.Instance;
        if (
            !VRSession.Active
            || placedFrame != Time.frameCount
            || Hand < 0
            || canvas == null
            || placedPass == null
            || rig == null
            || rig.Head == null
            || rig.Hand(Hand == 0) == null
            || !WorldCanvases.IsConverted(canvas)
            || !Pose(rig, out var position, out var rotation, out float scale, out _)
            || Mathf.Abs(scale - placedScale) > 0.01f * placedScale
        )
            return;
        canvas.transform.SetPositionAndRotation(position, rotation);
    }
}
