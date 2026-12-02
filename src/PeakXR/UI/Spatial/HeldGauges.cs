using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.UI.Spatial;

/// <summary>
/// U4: readouts that belong to the held item ride on it. The rope gauge (<c>UI_Rope</c>, A/UI_Rope.cs:5, shown by
/// <c>GUIManager.UpdateRope</c>, A/GUIManager.cs:661, while a <c>RopeSpool</c> is held) moves next to the spool, and
/// the item's fuel or uses (<c>DataEntryKey.UseRemainingPercentage</c>, the value the hotbar fuel bar reads in
/// <c>InventoryItemUI.TrySetFuel</c>, A/InventoryItemUI.cs:159-181) shows as a rimmed ring (<see cref="UsesRingView"/>)
/// on the inner side of the holding hand, clear of the button labels on its outer side and the progress ring above
/// it, full ones too, as the hotbar shows a full bar; not for a rope spool, whose length gauge already says it. A worn
/// pack with fuel (the Jetpack: the back slot's <c>UseRemainingPercentage</c>, kept by CharacterMovement.TryJetpack,
/// A/CharacterMovement.cs:448-457, and RPCAddFuelToJetpack, A/CharacterBackpackHandler.cs:166-178) shows the same
/// ring just past the stamina bar's left end, wherever that bar is drawn (wrist, top of view, body panel), as the
/// hotbar's backpack cell shows its fuel bar (A/InventoryItemUI.cs:110, :159-181). Rings hide while a menu or the
/// laser is up. Each is redrawn only when its value changes. The throw
/// charge bar (<c>throwGO</c>, A/GUIManager.cs:112, button fallback only) sits above the throwing hand.
/// </summary>
internal sealed class HeldGauges
{
    /// <summary>The held ring's outer diameter, degrees: three times the old 2.6 degree arc, which read as a sliver.</summary>
    internal const float FuelDegrees = 7.5f;

    /// <summary>The labels' hand clearance (<see cref="ButtonLabels"/>), so the ring clears the hand as they do.</summary>
    private const float HandRadius = 0.08f;

    private readonly SpatialBox rope = new("PeakXR_RopeGauge");
    private readonly SpatialBox throwBar = new("PeakXR_ThrowBar");
    private GameObject fuelRoot;
    private UsesRingView fuelRing;

    /// <summary>The pack ring's outer diameter over the stamina bar frame's height, and the gap to the frame's end.</summary>
    internal const float PackSize = 2.8f;

    /// <summary>The pack ring is never smaller than this, degrees as the eye sees it: by the small top-of-view meter
    /// 2.8 frame heights came to 2.3 degrees and barely showed (ui.07 shot); 4.5 is its size on the wrist.</summary>
    internal const float PackMinDegrees = 4.5f;

    private const float PackGap = 0.3f;
    private GameObject packRoot;
    private UsesRingView packRing;
    private float packFuel = -1f;
    private RectTransform staminaFrame;
    private RectTransform shownFrame;
    private CanvasGroup staminaGroup;
    private CanvasRenderer frameRenderer;
    private readonly Vector3[] frameCorners = new Vector3[4];
    private bool fuelVisible,
        ropeShown;
    private int ropeCentre;

    /// <summary>Dark plate behind the throw charge bar, so the translucent bar reads over the hand, sleeve or item
    /// behind it instead of looking sunk into them.</summary>
    private Image throwPlate;
    private const float ThrowPlatePad = 10f;

    public void Release()
    {
        ropeShown = false;
        rope.Restore();
        throwBar.Restore();
        if (throwPlate != null)
            throwPlate.gameObject.SetActive(false);
        SetFuel(-1f);
        ShowPack(-1f);
    }

    public void Forget()
    {
        ropeShown = false;
        rope.Forget();
        throwBar.Forget();
    }

    /// <summary>The held ring while drawn: its root (placed and scaled to the outer diameter) and value (self-test).</summary>
    internal bool FuelDrawn(out Transform root, out float value)
    {
        root = fuelRoot != null ? fuelRoot.transform : null;
        value = fuelRing != null ? fuelRing.Value : -1f;
        return fuelVisible && fuelRing != null && fuelRing.Drawn;
    }

    /// <summary>The worn pack's ring while drawn: its root (placed and scaled to the outer diameter), value, and the
    /// stamina bar frame it sits by (self-test).</summary>
    internal bool PackDrawn(out Transform root, out float value, out RectTransform frame)
    {
        root = packRoot != null ? packRoot.transform : null;
        value = packRing != null ? packRing.Value : -1f;
        frame = staminaFrame;
        return packRing != null && packRing.Drawn;
    }

    public void Tick(GUIManager gui, RectTransform hudRoot, VRRig rig)
    {
        if (!rope.Holding && gui.ui_rope != null)
        {
            rope.Move(hudRoot, gui.ui_rope.transform, Vector2.zero);
            rope.SetVisible(true);
        }
        if (!throwBar.Holding && gui.throwGO != null)
        {
            throwBar.Move(hudRoot, gui.throwGO.transform, Vector2.zero);
            throwBar.SetVisible(true);
        }
        bool throwShown =
            throwBar.Holding && throwBar.Item(0) != null && throwBar.Item(0).gameObject.activeSelf;
        if (throwShown && (throwPlate == null || throwPlate.transform.parent != throwBar.Rect))
            throwPlate = ThrowPlate(throwBar.Rect, throwBar.Item(0).rect.size);
        if (throwPlate != null && throwPlate.gameObject.activeSelf != throwShown)
            throwPlate.gameObject.SetActive(throwShown);
        // UI_Rope draws its coil and length text far from its rect's centre (they sat 0.6 m off, on the ground, while
        // the rect was beside the spool): centre the drawn text on the box origin each time it shows, for a few
        // frames while the game writes the length. Stack is idempotent once centred.
        bool ropeOn = rope.Holding && rope.Item(0) != null && rope.Item(0).gameObject.activeSelf;
        if (ropeOn && !ropeShown)
            ropeCentre = 3;
        ropeShown = ropeOn;
        if (ropeOn && ropeCentre > 0)
        {
            ropeCentre--;
            rope.Stack(0f);
        }
        var c = Character.localCharacter;
        var item = c != null ? c.data.currentItem : null;
        float fuel =
            item != null && item.data != null && item.UIData != null
                ? UsesRing.Shown(
                    item.data.TryGetDataEntry<FloatItemData>(
                        DataEntryKey.UseRemainingPercentage,
                        out var value
                    ),
                    item.UIData.hideFuel,
                    value != null ? value.Value : 0f
                )
                : -1f;
        bool menu = UsesRingView.MenuOpen;
        SetFuel(menu || ropeOn ? -1f : fuel);
        staminaFrame = gui.bar != null ? gui.bar.staminaBarOutline : null;
        staminaGroup = gui.staminaCanvasGroup;
        ShowPack(menu ? -1f : PackFuel(c));
        Pose(rig);
    }

    /// <summary>The throw bar's plate: first in its box, the bar's size plus a margin, drawn on top like the bar.</summary>
    private static Image ThrowPlate(RectTransform box, Vector2 size)
    {
        var go = new GameObject("PeakXR_ThrowPlate", typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(box, false);
        rt.SetAsFirstSibling();
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = size + 2f * ThrowPlatePad * Vector2.one;
        var image = go.AddComponent<Image>();
        image.sprite = World.BackplateView.PlateSprite();
        image.type = Image.Type.Sliced;
        image.raycastTarget = false;
        var c = MenuBackplate.Color;
        image.color = new Color(c.X, c.Y, c.Z, ButtonLabelStyle.PlateOpacity);
        Common.OnTop.Set(go.transform, true);
        return image;
    }

    public void Pose(VRRig rig)
    {
        PosePack(rig);
        var c = Character.localCharacter;
        var item = c != null ? c.data.currentItem : null;
        if (item == null)
            return;
        var eye = rig.Head.position;
        if (throwBar.Holding && throwBar.Item(0) != null && throwBar.Item(0).gameObject.activeSelf)
        {
            // The button-held throw charge (A/GUIManager.cs:682): just above the throwing hand.
            var hand = rig.Hand(LocalHold.ItemInLeftHand);
            if (hand != null)
            {
                // Clear of the game's chunky hand and the held item, toward the eye.
                var p = hand.position + Vector3.up * 0.14f;
                p += (eye - p).normalized * 0.06f;
                throwBar.Pose(
                    p,
                    SpatialRuntime.FaceEye(p, eye),
                    SpatialMath.MetersPerPixel(
                        Vector3.Distance(p, eye),
                        SpatialRuntime.DegreesPerPixel * 0.8f
                    )
                );
            }
        }
        if (rope.Holding && rope.Item(0) != null && rope.Item(0).gameObject.activeSelf)
        {
            // Above the spool and a little toward you, clear of the rope that pays out of it.
            var p = item.Center() + Vector3.up * 0.09f;
            p += (eye - p).normalized * 0.05f;
            rope.Pose(
                p,
                SpatialRuntime.FaceEye(p, eye),
                SpatialMath.MetersPerPixel(
                    Vector3.Distance(p, eye),
                    SpatialRuntime.DegreesPerPixel * 0.8f
                )
            );
        }
        if (fuelVisible)
        {
            bool left = LocalHold.ItemInLeftHand;
            var hand = rig.Hand(left);
            if (hand == null)
                return;
            // Beside the holding hand as you see it, on its inner side: the button labels take the outer side
            // (ButtonLabels.Column) and the progress ring and throw bar the space above. Mirrors with the hand.
            var p = SpatialMath
                .BesideHand(
                    eye.ToNumerics(),
                    hand.position.ToNumerics(),
                    HandRadius,
                    left,
                    FuelDegrees * 0.5f,
                    0f
                )
                .ToUnity();
            var size = SpatialMath.SpanMeters(Vector3.Distance(p, eye), FuelDegrees);
            fuelRoot.transform.SetPositionAndRotation(p, SpatialRuntime.FaceEye(p, eye));
            fuelRoot.transform.localScale = new Vector3(size, size, size);
        }
    }

    /// <summary>Shows the held ring at <paramref name="fuel"/>, or hides it for a negative value.</summary>
    private void SetFuel(float fuel)
    {
        bool visible = fuel >= 0f;
        if (visible && fuelRoot == null)
        {
            fuelRoot = new GameObject("PeakXR_FuelRing");
            Object.DontDestroyOnLoad(fuelRoot);
            fuelRing = new UsesRingView("Ring", fuelRoot.transform);
        }
        if (fuelRing != null)
            fuelRing.Show(fuel);
        if (fuelVisible == visible)
            return;
        fuelVisible = visible;
        if (fuelRoot != null)
            fuelRoot.SetActive(visible);
    }

    /// <summary>The back slot's fuel as the hotbar's backpack cell reads it (only your own, as TrySetFuel hides it
    /// while you watch someone else, A/InventoryItemUI.cs:161-165; only a pack that carries the value and shows it),
    /// or -1.</summary>
    private static float PackFuel(Character c)
    {
        if (c == null || Character.observedCharacter != c)
            return -1f;
        // No Player yet while a scene loads (leaving a void); the hotbar empties then too, A/GUIManager.cs:1141-1150.
        var player = c.player;
        if (player == null)
            return -1f;
        var slot = player.backpackSlot;
        if (slot == null || slot.IsEmpty() || slot.prefab == null || slot.data == null)
            return -1f;
        return UsesRing.Shown(
            slot.data.TryGetDataEntry<FloatItemData>(
                DataEntryKey.UseRemainingPercentage,
                out var left
            ),
            slot.prefab.UIData.hideFuel,
            left != null ? left.Value : 0f
        );
    }

    private void ShowPack(float fuel)
    {
        packFuel = fuel;
        if (fuel >= 0f && packRoot == null)
        {
            packRoot = new GameObject("PeakXR_PackFuel");
            Object.DontDestroyOnLoad(packRoot);
            packRing = new UsesRingView("Ring", packRoot.transform);
        }
        packRing?.Show(fuel);
    }

    /// <summary>Just past the stamina bar frame's left end, in its plane and turned as it is, sized to its height but
    /// never under <see cref="PackMinDegrees"/>:
    /// wherever ui.world draws the bar (A/StaminaBar.cs:22, the frame whose left end stays put as afflictions widen it,
    /// :135). Hidden while the frame is not drawn.</summary>
    private void PosePack(VRRig rig)
    {
        if (packRoot == null)
            return;
        var frame = staminaFrame;
        bool on = packFuel >= 0f && FrameDrawn(frame);
        if (packRoot.activeSelf != on)
            packRoot.SetActive(on);
        if (!on)
            return;
        frame.GetWorldCorners(frameCorners);
        // Corners: bottom-left, top-left, top-right, bottom-right.
        var up = frameCorners[1] - frameCorners[0];
        float height = up.magnitude;
        var along = frameCorners[3] - frameCorners[0];
        var right = along.sqrMagnitude > 1e-12f ? along.normalized : frame.right;
        var mid = (frameCorners[0] + frameCorners[1]) * 0.5f;
        float size = Mathf.Max(
            height * PackSize,
            SpatialMath.SpanMeters(Vector3.Distance(mid, rig.Head.position), PackMinDegrees)
        );
        // Its near edge a gap short of the frame's left end, whatever its size: it never reaches the bar.
        var p = mid - right * (height * PackGap + size * 0.5f);
        packRoot.transform.SetPositionAndRotation(p, frame.rotation);
        packRoot.transform.localScale = new Vector3(size, size, size);
    }

    /// <summary>The stamina bar frame is drawn: active, its canvas on, and not faded out by a CanvasGroup, numbness's
    /// fade of <c>staminaCanvasGroup</c> included (A/GUIManager.cs:1277), wherever ui.world moved the bar.</summary>
    private bool FrameDrawn(RectTransform frame)
    {
        if (frame == null || !frame.gameObject.activeInHierarchy)
            return false;
        if (staminaGroup != null && staminaGroup.alpha <= 0.01f)
            return false;
        if (frame != shownFrame)
        {
            shownFrame = frame;
            // The frame itself or its first drawn part: CanvasGroup alpha reaches either.
            frameRenderer = frame.GetComponentInChildren<CanvasRenderer>(true);
        }
        // Looked up each frame: ui.world re-parents the bar into a box with its own canvas when StaminaView changes
        // (HudBox), so a cached canvas goes stale. The walk up allocates nothing.
        var frameCanvas = frame.GetComponentInParent<Canvas>();
        return (
                frameCanvas == null
                || (frameCanvas.isActiveAndEnabled && frameCanvas.rootCanvas.isActiveAndEnabled)
            ) && (frameRenderer == null || frameRenderer.GetInheritedAlpha() > 0.01f);
    }
}
