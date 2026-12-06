using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// The VR backpack wheel against the game's own (#257, D2): <see cref="WheelShows"/> checks a drawn copy (<see
/// cref="PackWheelView"/>) against vanilla <c>InitWheel</c> and <c>canInteract</c> with the expected state read from
/// the pack itself, not from <see cref="PackPanelState"/>; <see cref="WheelHover"/> checks the hovered slice and its
/// vanilla centre text; <see cref="WheelAtHand"/> checks where the carried wheel hangs from the carrying hand (#296).
/// 04c-flat-pack-wheel shoots the game's own wheel in flat play as the reference picture for the
/// VR shots vr-589-ground-wheel-&lt;hand&gt; and vr-588-carried-wheel-&lt;hand&gt;.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// <paramref name="panel"/>'s wheel is drawn as vanilla's would be for its pack: the root active and the copy's
    /// <c>BG</c> dimmer off; slice active states as <c>InitWheel</c> (BackpackWheel.cs:36-49: pocket b's slice for b
    /// under the pack's slot count, the Wear slice for a ground pack, the Fuel slice and gauge for a Jetpack); each
    /// pocket icon on with the item's icon and cook colour when filled, off when empty; the Wear icon the pack's;
    /// each active slice's <c>Button.interactable</c> vanilla's <c>canInteract</c> (BackpackWheelSlice.cs:63-88) for
    /// the free item (the held one, never the Held carry pack itself); the fuel arrow within 1 degree of
    /// <c>50 - fuel * 100</c> (BackpackWheel.cs:50-53); every graphic drawn on top. Adds a reason to
    /// <paramref name="fails"/> for each miss and returns a one-line note.
    /// </summary>
    static string WheelShows(int panel, List<string> fails)
    {
        string what = panel == Inventory.PackPanel.CarriedPanel ? "carried wheel" : "pointed wheel";
        var p = Panels.Panel(panel);
        var root = PackWheelView.Root(panel);
        var w = PackWheelView.Wheel(panel);
        if (!p.Open || root == null || w == null || !root.activeInHierarchy)
        {
            fails.Add($"{what} not drawn (open {p.Open})");
            return what + " not drawn";
        }
        int before = fails.Count;
        for (int i = 0; i < w.transform.childCount; i++)
        {
            var child = w.transform.GetChild(i);
            if (child.gameObject.activeSelf && PackWheelView.IsBackdrop(child))
                fails.Add($"{what} draws the game's dimmer '{child.name}'");
        }

        // What vanilla would show, from the pack itself.
        Backpack pack;
        BackpackData data = null;
        float fuel = 0f;
        bool ground = p.Ground != null;
        if (ground)
        {
            pack = p.Ground;
            data = pack.GetData<BackpackData>(DataEntryKey.BackpackData);
        }
        else
        {
            var slot =
                p.Wearer != null && p.Wearer.player != null ? p.Wearer.player.backpackSlot : null;
            pack = slot != null ? slot.prefab as Backpack : null;
            if (slot != null && slot.data != null)
            {
                slot.data.TryGetDataEntry(DataEntryKey.BackpackData, out data);
                if (slot.data.TryGetDataEntry<FloatItemData>(DataEntryKey.Fuel, out var f))
                    fuel = f.Value / 100f;
            }
        }
        if (pack == null || data == null)
        {
            fails.Add(what + ": its pack or pockets are gone");
            return what + ": no pack";
        }
        bool jet = pack.backpackType == BackpackSlot.BackpackType.Jetpack;
        if (jet && ground)
            fuel = pack.GetFuel();
        int pockets = Mathf.Min(pack.slotCount, data.itemSlots.Length);

        var free = Character.localCharacter.data.currentItem;
        if (free != null && Carrier.IsHeldCarry(free))
            free = null;
        bool canStash = free != null && free.UIData.canBackpack;

        string slices = "";
        void Check(BackpackWheelSlice s, string name, bool active, bool interact)
        {
            if (s == null)
            {
                fails.Add($"{what} has no {name} slice");
                return;
            }
            if (s.gameObject.activeSelf != active)
                fails.Add(
                    $"{what} {name} slice active {s.gameObject.activeSelf}, vanilla {active}"
                );
            else if (active && s.button != null && s.button.interactable != interact)
                fails.Add(
                    $"{what} {name} slice interactable {s.button.interactable}, vanilla {interact}"
                );
        }

        var wear = w.slices.Length > 0 ? w.slices[0] : null;
        Check(wear, "Wear", ground, true);
        if (ground && wear != null && wear.gameObject.activeSelf)
        {
            // Vanilla loads the pack type's prefab (BackpackWheelSlice.cs:137).
            var proto = PackPrefab(pack.backpackType);
            var icon = (proto != null ? proto : pack).UIData.GetIcon();
            if (!wear.image.enabled || wear.image.texture != icon)
                fails.Add(
                    $"{what} Wear icon {(wear.image.enabled ? TexName(wear.image.texture) : "off")}, vanilla {TexName(icon)}"
                );
            slices += "Wear ";
        }
        for (int b = 0; b < Inventory.PackPanel.MaxPockets && b + 1 < w.slices.Length; b++)
        {
            var s = w.slices[b + 1];
            bool active = b < pockets;
            var slot = active ? data.itemSlots[b] : null;
            bool filled = slot != null && !slot.IsEmpty() && slot.prefab != null;
            Check(s, F($"pocket {b}"), active, filled || canStash);
            if (!active || s == null)
                continue;
            if (s.image.enabled != filled)
                fails.Add(F($"{what} pocket {b} icon on {s.image.enabled}, filled {filled}"));
            else if (filled)
            {
                var icon = slot.prefab.UIData.GetIcon();
                var tint =
                    slot.data != null
                    && slot.data.TryGetDataEntry<IntItemData>(
                        DataEntryKey.CookedAmount,
                        out var cook
                    )
                        ? ItemCooking.GetCookColor(cook.Value)
                        : Color.white;
                if (s.image.texture != icon)
                    fails.Add(
                        F(
                            $"{what} pocket {b} icon {TexName(s.image.texture)}, vanilla {TexName(icon)} ({slot.prefab.name})"
                        )
                    );
                // RGB only: the slice's Animator owns alpha (04c reads vanilla's unhovered icon 0.863, hovered 1).
                var c = s.image.color;
                if (new Color(c.r, c.g, c.b, tint.a) != tint)
                    fails.Add(F($"{what} pocket {b} tint {c}, vanilla {tint}"));
            }
            slices += F($"{b}:{(filled ? slot.prefab.name : "-")} ");
        }
        Check(w.jetpackSlice, "Fuel", jet, true);
        string gauge = "";
        if (w.fuelGauge == null || w.fuelGauge.activeSelf != jet)
            fails.Add(
                $"{what} fuel gauge active {w.fuelGauge != null && w.fuelGauge.activeSelf}, vanilla {jet}"
            );
        else if (jet)
        {
            float want = 50f - (fuel * 100f);
            float z = w.fuelGaugeArrow.localEulerAngles.z;
            if (Mathf.Abs(Mathf.DeltaAngle(z, want)) > 1f)
                fails.Add(
                    F($"{what} fuel arrow at {z:0.0} deg, vanilla {want:0.0} for fuel {fuel:0.00}")
                );
            gauge = F($", gauge {z:0} deg for fuel {fuel:0.00}");
        }
        if (!UI.Common.OnTop.AllOnTop(root.transform))
            fails.Add(what + " has a graphic that is not drawn on top");
        return F(
            $"{what} {pack.backpackType} as vanilla's {(fails.Count == before ? "" : "NOT ")}({slices.Trim()}{gauge}, free {(free != null ? free.name : "none")})"
        );
    }

    static string TexName(Texture t) => t != null ? t.name : "none";

    /// <summary>Waits up to 1 s (the view defers a hover until the slice's Animator is bound) for
    /// <paramref name="slice"/> of <paramref name="panel"/> hovered with vanilla's centre text
    /// <paramref name="want"/>; fails naming what shows instead.</summary>
    IEnumerator WheelHover(int panel, int slice, string want, string what)
    {
        var w = PackWheelView.Wheel(panel);
        yield return WaitFor(
            () =>
                PackWheelView.Hovered(panel, slice)
                && w != null
                && string.Equals(w.chosenItemText.text, want, System.StringComparison.Ordinal),
            1f
        );
        if (
            !PackWheelView.Hovered(panel, slice)
            || w == null
            || !string.Equals(w.chosenItemText.text, want, System.StringComparison.Ordinal)
        )
        {
            Fail(
                $"{what}: slice {slice} hovered {PackWheelView.Hovered(panel, slice)}, centre text '{(w != null ? w.chosenItemText.text : "no wheel")}', vanilla '{want}': "
                    + PackNote()
            );
            yield break;
        }
        // The hover look: the trigger lands frames later and its clip then plays (04c's flat shot waits 0.5 s), so a
        // shot right after the hover flag shows the Normal look.
        var s = slice < w.slices.Length ? w.slices[slice] : w.jetpackSlice;
        var animator = s.button != null ? s.button.animator : null;
        if (animator == null)
            yield break;
        string look = s.button.animationTriggers.highlightedTrigger;
        int lit = Animator.StringToHash("Base Layer." + look);
        bool Lit() =>
            animator.isActiveAndEnabled
            && !animator.IsInTransition(0)
            && animator.GetCurrentAnimatorStateInfo(0).fullPathHash == lit;
        yield return WaitFor(Lit, 1f);
        if (!Lit())
        {
            var st = animator.GetCurrentAnimatorStateInfo(0);
            Fail(
                F(
                    $"{what}: slice {slice} hovered but its Animator is not in '{look}' after 1 s (state {st.fullPathHash}, want {lit}, in transition {animator.IsInTransition(0)})"
                )
            );
            yield break;
        }
        yield return Wait(0.5f);
    }

    /// <summary>Around a wheel shot: the centre text is active and reads <paramref name="want"/>, so the shot shows it
    /// (#257: a VR wheel shot once lacked the text that <see cref="WheelHover"/> had just checked).</summary>
    static string CentreTextShown(int panel, string want, string what, List<string> fails)
    {
        var w = PackWheelView.Wheel(panel);
        var t = w != null ? w.chosenItemText : null;
        string text = t != null ? t.text : "no wheel";
        bool active = t != null && t.isActiveAndEnabled;
        if (
            !active
            || string.IsNullOrEmpty(text)
            || !string.Equals(text, want, System.StringComparison.Ordinal)
        )
            fails.Add(
                $"{what} centre text '{text}' (active {active}) at the shot, vanilla '{want}': {PackNote()}"
            );
        return $"{what} centre text '{text}'";
    }

    /// <summary>Slack for <see cref="WheelAtHand"/>, metres: the wheel is posed in LateUpdate and read a frame later
    /// with the hands settled.</summary>
    const float WheelHandSlack = 0.01f;

    /// <summary>
    /// The drawn carried wheel's centre against the carrying hand's grip (#296), in the frame its placement builds
    /// (<see cref="PackPanelPose.HeldOffset"/>: toward the free hand, up, out from the eye on its level line to the
    /// grip), within <see cref="WheelHandSlack"/> of the limits the placement's constants allow (<see
    /// cref="PackPanelPose.HeldOffsetRange"/>, never a call to <c>Held</c>): exact with no item, the up limit one-sided
    /// when <paramref name="itemMayLift"/> (an item in the free hand under the wheel lifts it). A wheel on the
    /// carrying hand's side, without its 0.1 m clearance, out of line with the grip, posed from the wrong hand or
    /// drawn away from its pose fails. Adds a reason to <paramref name="fails"/> for each miss and returns a one-line
    /// note.
    /// </summary>
    static string WheelAtHand(bool left, bool itemMayLift, string what, List<string> fails)
    {
        var root = PackWheelView.Root(Inventory.PackPanel.CarriedPanel);
        var rig = VRRig.Instance;
        var hand = rig != null ? rig.Hand(left) : null;
        if (root == null || !root.activeInHierarchy || hand == null || rig.Head == null)
        {
            fails.Add(what + " not drawn");
            return what + " not drawn";
        }
        var rect = (RectTransform)root.transform;
        float diameter = rect.rect.width * rect.lossyScale.x;
        var grip = hand.position.N();
        var eye = rig.Head.position.N();
        var at = PackPanelPose.HeldOffset(grip, eye, rig.Head.forward.N(), left, rect.position.N());
        PackPanelPose.HeldOffsetRange(grip, eye, diameter, itemMayLift, out var min, out var max);
        void Judge(float v, float lo, float hi, string name)
        {
            if (v < lo - WheelHandSlack || v > hi + WheelHandSlack)
                fails.Add(
                    F(
                        $"{what}: {v:0.000} m {name} of the {Side(left)} grip, outside {lo:0.000}..{hi:0.000} (diameter {diameter:0.000})"
                    )
                );
        }
        Judge(at.X, min.X, max.X, "toward the free hand");
        Judge(at.Y, min.Y, max.Y, "up");
        Judge(at.Z, min.Z, max.Z, "out from the eye");
        string range = min == max ? "exact" : F($"up {min.Y:0.00}..{max.Y:0.00}");
        return F(
            $"{what} {at.Length():0.00} m from the {Side(left)} grip: {at.X:0.00} toward the free hand, {at.Y:0.00} up, {at.Z:0.00} out ({range})"
        );
    }

    /// <summary>Vanilla's TAKEITEM text for a filled pocket (BackpackWheel.cs:227-233).</summary>
    static string TakeText(BackpackData data, int pocket)
    {
        var slot = data != null && pocket < data.itemSlots.Length ? data.itemSlots[pocket] : null;
        return slot == null || slot.IsEmpty() || slot.prefab == null
            ? ""
            : LocalizedText.GetText("TAKEITEM").Replace("#", slot.prefab.GetItemName(slot.data));
    }

    /// <summary>Vanilla's WEAR text for a ground pack's Wear slice (BackpackWheel.cs:180-187).</summary>
    static string WearText(BackpackSlot.BackpackType type) =>
        LocalizedText
            .GetText("WEAR")
            .Replace("#", LocalizedText.GetText("NAME_" + type.ToString().ToUpperInvariant()));

    // ---------------------------------------------------------------- 04c

    /// <summary>
    /// 04c, flat runs only: the game's own backpack wheel, the reference picture for the VR wheel's shots. A Backpack
    /// spawned 3 m ahead (out of interact reach) with an Apple stashed in pocket 0 by the game's <c>Backpack.Stash</c>
    /// (Backpack.cs:119-131); interact held (<see cref="SelfTestInputPatch.InteractHeld"/>, or the wheel's Update
    /// chooses and closes, BackpackWheel.cs:96-100); the wheel opened by the game's <c>OpenBackpackWheel</c>
    /// (GUIManager.cs:572-579); pocket 0's slice hovered through the shot (its hover look once, its text each frame: a
    /// resting gamepad stick dehovers every frame, BackpackWheel.cs:280-284); the centre text vanilla's TAKEITEM for the Apple. Closed before
    /// interact is let go, nothing taken.
    /// </summary>
    IEnumerator FlatPackWheelStep()
    {
        var c = Character.localCharacter;
        var gui = GUIManager.instance;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (
            c == null
            || gui == null
            || gui.backpackWheel == null
            || prefab == null
            || apple == null
        )
        {
            SetupFailed("needs the character, the HUD's backpack wheel, a Backpack and an Apple");
            yield break;
        }
        SandboxActions.SetGodMode(true);
        yield return DropHeld();
        if (
            !SandboxActions.SpawnItemAt(prefab, SandboxActions.FrontPoint(3f) + (Vector3.up * 0.5f))
        )
        {
            SetupFailed(SandboxActions.LastMessage);
            yield break;
        }
        spawned.Add(SandboxActions.LastSpawned);
        var pack = SandboxActions.LastSpawned.GetComponent<Backpack>();
        if (pack == null || !SandboxActions.GiveItem(apple))
        {
            SetupFailed(
                pack == null ? "the spawned pack has no Backpack" : SandboxActions.LastMessage
            );
            yield break;
        }
        yield return WaitFor(() => Holding(apple), 5f);
        if (!Holding(apple))
        {
            SetupFailed("the Apple did not come into hand");
            yield break;
        }
        spawned.Add(HeldItem().gameObject);
        yield return Wait(0.8f);
        // The wheel closes itself past 6 m (BackpackWheel.cs:101-105).
        if (pack == null || Vector3.Distance(pack.transform.position, c.Center) > 5f)
        {
            SetupFailed(
                pack == null
                    ? "the pack is gone"
                    : F(
                        $"the pack came to rest {Vector3.Distance(pack.transform.position, c.Center):0.0} m away"
                    )
            );
            yield break;
        }
        pack.Stash(c, 0);
        BackpackData Data() => pack.GetData<BackpackData>(DataEntryKey.BackpackData);
        yield return WaitFor(() => PocketOf(Data(), apple.itemID) == 0, 3f);
        if (PocketOf(Data(), apple.itemID) != 0)
        {
            SetupFailed("the Apple was not stashed in pocket 0");
            yield break;
        }

        SelfTestInputPatch.InteractHeld = true;
        yield return null;
        gui.OpenBackpackWheel(
            BackpackReference.GetFromBackpackItem(pack),
            pack.slotCount,
            pack.backpackType
        );
        var w = gui.backpackWheel;
        if (!c.data.usingBackpackWheel || !w.gameObject.activeInHierarchy)
        {
            EndFlatPackWheel();
            Fail(
                $"the game's wheel did not open (wheel active {gui.wheelActive}, window blocking {gui.windowBlockingInput})"
            );
            yield break;
        }
        var slice = w.slices[1];
        // The hover look once (Selectable keeps it until exit or disable; re-entering each frame would restart its
        // animation), once the Animator is bound (an earlier trigger is dropped), and the hover text each frame.
        var animator = slice.button.animator;
        yield return WaitFor(
            () => animator == null || (animator.isActiveAndEnabled && animator.hasBoundPlayables),
            0.5f
        );
        slice.button.OnPointerEnter(null);
        void Hover() => slice.Hover();
        for (float until = Now + 0.5f; Now < until; )
        {
            Hover();
            yield return null;
        }
        Hover();
        string want = TakeText(Data(), 0);
        string text = w.chosenItemText.text;
        bool open = c.data.usingBackpackWheel;
        // Hovered through every frame until the shot is taken (Shot, without losing the hover).
        var (index, step) = ShotStep();
        var shot = Enqueue(index, step, "04c-flat-pack-wheel", 0f, noteToStep: true);
        for (float end = Now + 2f; shot != null && !shot.Taken && Now < end; )
        {
            Hover();
            yield return null;
        }
        yield return Taken(shot);

        string seen = "";
        for (int k = 0; k <= w.slices.Length; k++)
        {
            var s = k < w.slices.Length ? w.slices[k] : w.jetpackSlice;
            if (s != null && s.gameObject.activeSelf)
                seen +=
                    (
                        k == w.slices.Length ? "fuel"
                        : k == 0 ? "wear"
                        : F($"pocket {k - 1}")
                    )
                    + (
                        s.image.enabled
                            ? ":" + TexName(s.image.texture) + F($"@{s.image.color.a:0.000}")
                            : ""
                    )
                    + " ";
        }
        slice.Dehover();
        EndFlatPackWheel(despawn: false);
        if (!open || !string.Equals(text, want, System.StringComparison.Ordinal))
        {
            Fail(
                $"the flat wheel (open {open}) reads '{text}', vanilla '{want}'; slices {seen.Trim()}"
            );
            yield break;
        }
        if (c.data.usingBackpackWheel || PocketOf(Data(), apple.itemID) != 0)
        {
            Fail(
                $"after closing: wheel in use {c.data.usingBackpackWheel}, the Apple in pocket {PocketOf(Data(), apple.itemID)}"
            );
            yield break;
        }
        Note($"'{text}'; slices {seen.Trim()}");
    }

    /// <summary>The flat wheel closed before interact is let go (so its Update never chooses), then 04c's pack
    /// removed. After the step too: a timed-out 04c leaves both.</summary>
    void EndFlatPackWheel() => EndFlatPackWheel(despawn: true);

    void EndFlatPackWheel(bool despawn)
    {
        var gui = GUIManager.instance;
        if (gui != null && gui.backpackWheel != null && Character.localCharacter != null)
        {
            gui.backpackWheel.chosenSlice = Optionable<BackpackWheelSlice.SliceData>.None;
            if (
                gui.backpackWheel.gameObject.activeSelf
                || Character.localCharacter.data.usingBackpackWheel
            )
                gui.CloseBackpackWheel();
        }
        SelfTestInputPatch.InteractHeld = false;
        if (despawn)
            Despawn();
    }
}
