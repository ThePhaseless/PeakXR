using PeakXR.Core;
using PeakXR.UI.Common;
using PeakXR.UI.World;
using PeakXR.VR;
using Portningsbolaget;
using UnityEngine;

namespace PeakXR.UI.Spatial;

/// <summary>
/// Small status icons that would otherwise ride the body panel go on the wrist, just below the status bar: the
/// quicksave toast (<c>GUIManager.quickSave</c>, A/GUIManager.cs:252, shown at :1293), the mute icon
/// (<c>muteIcon</c>, :78, set at :407) and the voice indicators (<c>VoiceIndicatorUiHandler</c>,
/// A/Portningsbolaget/VoiceIndicatorUiHandler.cs). Only in wrist mode while the wrist is tracked; otherwise they
/// stay on the body panel. A worn pack with fuel (the Jetpack: <c>UseRemainingPercentage</c> on the back slot's data,
/// kept by CharacterMovement.TryJetpack, A/CharacterMovement.cs:448-457, and RPCAddFuelToJetpack,
/// A/CharacterBackpackHandler.cs:166-178) shows as a uses ring (<see cref="UsesRingView"/>) at the status bar's left
/// end, as the flat hotbar's backpack cell shows its fuel bar (A/InventoryItemUI.cs:110, :159-181).
/// </summary>
internal sealed class WristExtras
{
    private const float Spacing = 4f;
    private const float Below = 0.035f;

    /// <summary>The pack ring's outer diameter, degrees, at text scale 1: as tall as the status bar is, and more.</summary>
    internal const float PackDegrees = 4.5f;

    /// <summary>Gap between the status bar's end and the pack ring, metres at text scale 1.</summary>
    private const float PackGap = 0.006f;

    private readonly SpatialBox box = new("PeakXR_WristExtras");
    private int shownMask = -1;
    private GameObject packRoot;
    private UsesRingView packRing;
    private float packFuel = -1f;

    /// <summary>The worn pack's fuel ring while drawn: its root (placed and scaled to the outer diameter) and value
    /// (self-test).</summary>
    internal bool PackDrawn(out Transform root, out float value)
    {
        root = packRoot != null ? packRoot.transform : null;
        value = packRing != null ? packRing.Value : -1f;
        return packRing != null && packRing.Drawn;
    }

    public void Release()
    {
        box.Restore();
        shownMask = -1;
        ShowPack(-1f);
    }

    public void Forget()
    {
        box.Forget();
        shownMask = -1;
    }

    public void Tick(GUIManager gui, RectTransform hudRoot, VRRig rig)
    {
        TickPack();
        if (!box.Holding)
        {
            if (gui.quickSave != null)
                box.Move(hudRoot, gui.quickSave.transform, Vector2.zero);
            if (gui.muteIcon != null)
                box.Move(hudRoot, gui.muteIcon.transform, Vector2.zero);
            var voice = gui.hudCanvas.GetComponentInChildren<VoiceIndicatorUiHandler>(true);
            if (voice != null)
                box.Move(hudRoot, voice.transform, Vector2.zero);
            if (!box.Holding)
                return;
            box.SetVisible(true);
        }
        int mask = 0;
        for (int i = 0; i < box.Count && i < 31; i++)
        {
            var item = box.Item(i);
            if (item != null && item.gameObject.activeSelf)
                mask |= 1 << i;
        }
        if (mask != shownMask)
        {
            shownMask = mask;
            box.Stack(Spacing);
        }
        Pose(rig);
    }

    public void Pose(VRRig rig)
    {
        PosePack(rig);
        if (!box.Holding || !HudSplit.WristValid)
            return;
        var rotation = HudSplit.WristRotation;
        // The wrist bar grows with UI.TextScale, so the gap below its centre does too.
        var p =
            HudSplit.WristPosition + rotation * (Vector3.down * (Below * SpatialRuntime.TextScale));
        var mpp = SpatialMath.MetersPerPixel(
            Vector3.Distance(p, rig.Head.position),
            SpatialRuntime.DegreesPerPixel * 0.8f
        );
        box.Pose(p, rotation, mpp);
    }

    /// <summary>The back slot's fuel as the hotbar's backpack cell reads it: only your own (TrySetFuel hides it while
    /// you watch someone else), only a pack that carries the value and shows it.</summary>
    private void TickPack()
    {
        var c = Character.localCharacter;
        var slot = c != null && Character.observedCharacter == c ? c.player.backpackSlot : null;
        float fuel = -1f;
        if (slot != null && !slot.IsEmpty() && slot.prefab != null && slot.data != null)
            fuel = UsesRing.Shown(
                slot.data.TryGetDataEntry<FloatItemData>(
                    DataEntryKey.UseRemainingPercentage,
                    out var left
                ),
                slot.prefab.UIData.hideFuel,
                left != null ? left.Value : 0f
            );
        ShowPack(fuel);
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

    /// <summary>Just past the status bar's left end, in its plane, turned as it is.</summary>
    private void PosePack(VRRig rig)
    {
        if (packRoot == null)
            return;
        bool on = packFuel >= 0f && HudSplit.WristValid;
        if (packRoot.activeSelf != on)
            packRoot.SetActive(on);
        if (!on)
            return;
        var rotation = HudSplit.WristRotation;
        float scale = SpatialRuntime.TextScale;
        float size = SpatialMath.SpanMeters(
            Vector3.Distance(HudSplit.WristPosition, rig.Head.position),
            PackDegrees * scale
        );
        var p =
            HudSplit.WristPosition
            + rotation
                * (
                    Vector3.left
                    * (HudSplit.WristWidthMeters * 0.5f + PackGap * scale + size * 0.5f)
                );
        packRoot.transform.SetPositionAndRotation(p, rotation);
        packRoot.transform.localScale = new Vector3(size, size, size);
    }
}
