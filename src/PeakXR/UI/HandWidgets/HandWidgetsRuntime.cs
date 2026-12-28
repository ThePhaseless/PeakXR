using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Common;
using PeakXR.UI.Spatial;
using PeakXR.UI.World;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.UI.HandWidgets;

/// <summary>
/// Moves the friend feed container (A/GUIManager.cs:56 <c>friendProgressTF</c>, filled at :484) into a hand-posed box on
/// the converted HUD canvas; a hand at the face parks it low in view (<see cref="HandWidgetPlace"/>) instead of in front of
/// the eyes. A hold has its progress in the plate at its target (<see cref="TargetPrompt"/>) or over the held item
/// (<see cref="HeldHints"/>): the game's ring (A/UI_UseItemProgress.cs:5) then waits in a box, unseen, and is on the HUD
/// while there is no such plate (<see cref="SpatialRuntime.TargetPlates"/>, <see cref="SpatialRuntime.HeldPlates"/>).
/// The widgets stay on that canvas, so the game keeps driving them and they die with the scene; everything moved is put
/// back when a setting returns to Hud or VR UI stops.
/// </summary>
[DefaultExecutionOrder(31100)]
internal sealed class HandWidgetsRuntime : MonoBehaviour
{
    /// <summary>Keeps the game's ring off the HUD while a plate's bar stands in for it.</summary>
    private readonly SpatialBox ring = new("PeakXR_HandRing");
    private readonly MovedWidget feed = new();
    private readonly ProgressPulseTracker pulses = new();
    private GUIManager gui;
    private UI_UseItemProgress ringWidget;
    private ProgressSource ringSource;
    private bool ringLeft;

    /// <summary>The held item whose own cast ran last frame: the frame it ends on reads whether it finished, since
    /// a let-go at 95-99% ends it as a finish does (Item.cs:909 vs :926). Null for a fill the item does not cast
    /// (the rope spool's <c>overrideProgress</c>, RopeTier.cs:120), judged by the fill.</summary>
    private Item castItem;

    public static void Create()
    {
        var go = new GameObject("PeakXR_HandWidgets");
        DontDestroyOnLoad(go);
        go.AddComponent<HandWidgetsRuntime>();
    }

    private void OnEnable() => LatePose.Posed += OnBeforeRender;

    private void OnDisable() => LatePose.Posed -= OnBeforeRender;

    private void LateUpdate()
    {
        var cfg = HandWidgetsFeature.Settings;
        var rig = VRRig.Instance;
        var current = GUIManager.instance;
        if (current != gui)
        {
            // The old HUD died with its scene, and the boxes with it.
            ring.Forget();
            feed.Forget();
            gui = current;
            ringWidget =
                gui != null && gui.hudCanvas != null
                    ? gui.hudCanvas.GetComponentInChildren<UI_UseItemProgress>(true)
                    : null;
        }

        var ready = UIWorldRuntime.Ready && rig != null && gui != null && gui.hudCanvas != null;
        var feedOnHand =
            ready && gui.friendProgressTF != null && cfg.Feed.Value != FeedPlacement.Hud;
        Sync(feed, feedOnHand, feedOnHand ? gui.friendProgressTF : null, "PeakXR_HandFeed");

        var progress = 0f;
        var source = ProgressSource.None;
        if (ready)
            Progress(out source, out progress);
        PlaceRing(ready && ringWidget != null && BarInPlate, source);
        if (source != ringSource && source != ProgressSource.None)
        {
            var c = Character.localCharacter;
            var hasItem = c != null && c.data.currentItem != null;
            ringLeft = ProgressHand.PickLeft(
                source,
                hasItem,
                LocalHold.ItemInLeftHand,
                PhysicalInteraction.PickHand,
                GripHand(),
                VRInput.LeftHanded,
                !Interact.Tools.HandPiton.Placing ? -1
                    : Interact.Tools.HandPiton.PlacingLeft ? 0
                    : 1
            );
        }
        ringSource = source;
        RingHand =
            source == ProgressSource.None ? -1
            : !ring.Holding ? 2
            : ringLeft ? 0
            : 1;
        // finishedCast stays set on the C# object through the frame even when the cast consumed the item.
        bool? finished = castItem != null ? castItem.finishedCast : null;
        Haptics(
            pulses.Update(source != ProgressSource.None, progress, finished),
            cfg.RingHaptics.Value > 0f
        );
        var held = source == ProgressSource.Item ? Character.localCharacter.data.currentItem : null;
        castItem = held != null && held.castProgress > 0f ? held : null;

        if (ready)
            Pose(rig, cfg);
    }

    /// <summary>Off the HUD while a plate's bar shows the hold. Only a running hold moves it, so it does not go back and
    /// forth between two.</summary>
    private void PlaceRing(bool offHud, ProgressSource source)
    {
        bool plate = source switch
        {
            ProgressSource.None => true,
            ProgressSource.Item => SpatialRuntime.HeldPlates,
            _ => SpatialRuntime.TargetPlates,
        };
        if (!offHud || !plate)
        {
            ring.Restore();
            return;
        }
        if (source == ProgressSource.None || ring.Holding)
            return;
        ring.Move((RectTransform)gui.hudCanvas.transform, ringWidget.transform, Vector2.zero);
        ring.SetVisible(true);
        // By alpha and not inactive: the game's own component goes on filling it.
        ring.SetAlpha(0f);
    }

    private void OnBeforeRender()
    {
        var rig = VRRig.Instance;
        if (UIWorldRuntime.Ready && rig != null)
            Pose(rig, HandWidgetsFeature.Settings);
    }

    /// <summary>The hand whose grip the game's interact acts for (a grab, or the grip fallback that picks its target):
    /// -1 none, 0 left, 1 right; the left wins a tie.</summary>
    private static int GripHand()
    {
        static bool Presses(bool left) =>
            PhysicalInteraction.HandAction(left) switch
            {
                GripPressAction.GrabInteractible => true,
                GripPressAction.Interact => PhysicalInteraction.Picks(left),
                _ => false,
            };
        // A hand laid on what it runs (the revival statue) holds interact without a grip.
        int touch = Interact.Physical.GestureRequests.InteractHand;
        if (touch >= 0)
            return touch;
        if (Presses(true))
            return 0;
        return Presses(false) ? 1 : -1;
    }

    private void Sync(MovedWidget widget, bool onHand, Transform item, string name)
    {
        if (onHand)
            widget.MoveInto(item, (RectTransform)gui.hudCanvas.transform, name);
        else
            widget.Restore();
    }

    private void Pose(VRRig rig, HandWidgetsSettings cfg)
    {
        var head = rig.Head;
        if (head == null)
            return;
        if (feed.Active)
        {
            var feedAt = cfg.Feed.Value;
            var left =
                feedAt == FeedPlacement.LeftHand
                || (feedAt == FeedPlacement.OffHand && VRInput.OffHandLeft);
            var hand = rig.Hand(left);
            if (hand != null)
            {
                // Above the hand and to the outside, clear of what it holds.
                var side = Vector3.Cross(Vector3.up, hand.position - head.position).normalized;
                var pos = hand.position + Vector3.up * 0.14f + side * (left ? -0.04f : 0.04f);
                pos = HandWidgetPlace
                    .ClearOfFace(
                        pos.N(),
                        hand.position.N(),
                        head.position.N(),
                        head.rotation.N(),
                        HandWidgetPlace.FeedParked,
                        left
                    )
                    .U();
                feed.Pose(pos, head.position, cfg.FeedWidth.Value);
            }
        }
    }

    /// <summary>Holds show their progress as the bar of a plate, not as the game's ring on the HUD
    /// (<c>UI.Hand.ProgressRing</c>).</summary>
    internal static bool BarInPlate => HandWidgetsFeature.Settings?.Ring.Value != RingPlacement.Hud;

    /// <summary>The hold that fills now and how far, or false; the same priority as A/UI_UseItemProgress.cs:31
    /// <c>UpdateFillAmount</c>.</summary>
    internal static bool Progress(out ProgressSource source, out float fraction)
    {
        source = ProgressSource.None;
        fraction = 0f;
        var c = Character.localCharacter;
        if (c == null)
            return false;
        float spike = c.refs.items.climbingSpikeCastProgress;
        var item = c.data.currentItem;
        var interaction = Interaction.instance;
        if (spike > 0f)
        {
            source = ProgressSource.ClimbingSpike;
            fraction = spike;
        }
        else if (item != null && item.shouldShowCastProgress)
        {
            if (item.progress > 0f)
            {
                source = ProgressSource.Item;
                fraction = item.progress;
            }
        }
        else if (
            interaction != null
            && interaction.currentHeldInteractible != null
            && interaction.constantInteractableProgress > 0f
        )
        {
            source = ProgressSource.Interactable;
            fraction = interaction.constantInteractableProgress;
        }
        return source != ProgressSource.None;
    }

    private void Haptics(ProgressPulse pulse, bool on)
    {
        if (pulse == ProgressPulse.None || !on || !VRSession.Active)
            return;
        if (pulse == ProgressPulse.Complete)
            UIHaptics.Play(ringLeft, HapticVocabulary.Thunk());
        // Holds with their own progress ramp (lid, book, summit, social) feel that; the rest (eating, a piton, a
        // plain held interact) have no ramp and keep the quarter ticks.
        else if (UI.Affordances.Affordance.ProgressActive)
            StepsYielded++;
        else
        {
            StepTicks++;
            UIHaptics.Play(ringLeft, HapticVocabulary.Tick);
        }
    }

    /// <summary>Quarter-step ticks sent, and those left to an <c>Affordance.Progress</c> ramp (self-test).</summary>
    public static int StepTicks { get; private set; }

    public static int StepsYielded { get; private set; }

    /// <summary>For the self-test: the hand whose hold fills this frame, 0 left, 1 right, while the ring is unseen behind
    /// a plate's bar; 2 while the ring is on the HUD, -1 when nothing fills.</summary>
    public static int RingHand { get; private set; } = -1;

    /// <summary>One HUD widget re-parented into a box that is posed in the world each frame.</summary>
    private sealed class MovedWidget
    {
        private const float FallbackPixels = 200f;

        private RectTransform item;
        private Transform parent;
        private int sibling;
        private Vector2 anchorMin,
            anchorMax,
            anchoredPosition;
        private RectTransform box;
        private RectTransform root;

        /// <summary>Rows when the feed was last drawn on top: the game adds a row per friend action
        /// (A/GUIManager.cs:484), and each new one needs the modifier too.</summary>
        private int rows = -1;

        public bool Active => item != null && box != null && item.parent == box;

        public void MoveInto(Transform target, RectTransform hudRoot, string name)
        {
            if (Active || target is not RectTransform rect)
                return;
            root = hudRoot;
            if (box == null)
            {
                // Own (nested) Canvas: posing it every frame re-batches only this box, not the whole HUD.
                box = new GameObject(
                    name,
                    typeof(RectTransform),
                    typeof(Canvas)
                ).GetComponent<RectTransform>();
                box.SetParent(hudRoot, false);
                box.anchorMin = box.anchorMax = box.pivot = new Vector2(0.5f, 0.5f);
                box.sizeDelta = Vector2.zero;
                OnTop.Sort(box);
            }
            box.gameObject.SetActive(true);
            item = rect;
            parent = rect.parent;
            sibling = rect.GetSiblingIndex();
            anchorMin = rect.anchorMin;
            anchorMax = rect.anchorMax;
            anchoredPosition = rect.anchoredPosition;
            rect.SetParent(box, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rows = -1;
        }

        public void Restore()
        {
            if (item != null && parent != null && item.parent == box)
            {
                OnTop.Set(box, false);
                item.SetParent(parent, false);
                item.SetSiblingIndex(sibling);
                item.anchorMin = anchorMin;
                item.anchorMax = anchorMax;
                item.anchoredPosition = anchoredPosition;
            }
            item = null;
            if (box != null)
                box.gameObject.SetActive(false);
        }

        public void Forget()
        {
            item = null;
            box = null;
            root = null;
        }

        /// <summary>Faces the box toward the eye and scales it so the widget is <paramref name="widthMeters"/> wide.</summary>
        public void Pose(Vector3 position, Vector3 eye, float widthMeters)
        {
            var toBox = position - eye;
            if (toBox.sqrMagnitude < 1e-6f)
                return;
            // Layout containers can report zero width before their first row arrives.
            var pixels = item.rect.width >= 8f ? item.rect.width : FallbackPixels;
            var parentScale = root.lossyScale.x;
            var s = widthMeters / pixels;
            if (Mathf.Abs(parentScale) > 1e-6f)
                s /= parentScale;
            box.localScale = new Vector3(s, s, s);
            // Hand UI: the hand and held item under it never cover it.
            if (item.childCount != rows)
            {
                rows = item.childCount;
                OnTop.Set(box, true);
            }
            box.SetPositionAndRotation(position, Quaternion.LookRotation(toBox, Vector3.up));
        }
    }
}
