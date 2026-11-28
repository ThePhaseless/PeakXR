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
/// it, once anything is spent (Core <see cref="UsesRing.ShowHeld"/>). It is redrawn only when the value changes. The throw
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
        SetFuel(UsesRing.ShowHeld(fuel) ? fuel : -1f);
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
}
