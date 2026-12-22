using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>vr.601 (#271, #445): the stow cue (the grey cell at <see cref="BodyInventory.StowTarget"/> with the icon it
/// will hold, and the one tick) follows the release's own decision, so it shows exactly when letting go would put the
/// item away. Every reading is taken at a frame's end, after <c>BodyInventory.Tick</c> and
/// <c>SlotGhosts.LateUpdate</c> have both run.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How far out along a slot's own facing a slow case starts its straight move in (m): past the largest
    /// release reach (shoulder 0.2 x 1.25).</summary>
    const float ApproachOut = 0.35f;

    readonly WaitForEndOfFrame stowEndOfFrame = new();
    readonly List<string> stowNotes = new();

    // Pin's readings: StowTicks before the move in, and the last normal hold sample before the grip ramp.
    int pinTicks0;
    bool pinPred;
    int pinTarget;
    bool pinHovered;
    bool pinAnyPred;
    string pinWhere;

    IEnumerator StowGhostStep()
    {
        var inv = BodyInventory.Instance;
        if (!inv.Valid || !InventoryConfig.Instance.HolsterOnRelease || !SlotGhosts.Showing)
        {
            stepSkip = "body slots, HolsterOnRelease or the slot ghosts off";
            yield break;
        }
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var bandages = FindItem(SandboxActions.Items, "Bandages");
        if (apple == null || bandages == null)
        {
            Fail("no Apple or Bandages in the item database");
            yield break;
        }
        stowNotes.Clear();
        try
        {
            foreach (bool left in new[] { true, false })
            {
                yield return OwnSlotCase(left, apple, null);
                if (!stepOk)
                    yield break;
                yield return ChestFrontCase(left, apple);
                if (!stepOk)
                    yield break;
                yield return SwingCase(left, apple);
                if (!stepOk)
                    yield break;
                yield return RefusedCase(left, apple);
                if (!stepOk)
                    yield break;
                yield return CrossSlotCase(left, apple, bandages);
                if (!stepOk)
                    yield break;
                yield return NoPocketCase(left, apple);
                if (!stepOk)
                    yield break;
            }
            yield return ShoulderCase(apple);
            if (!stepOk)
                yield break;
            yield return ChestLayoutCase(apple);
        }
        finally
        {
            Note(string.Join("; ", stowNotes));
        }
    }

    /// <summary>Empty hands, an empty hotbar, the belt in the game's order, the case hand open at
    /// <see cref="ChestFront"/>.</summary>
    IEnumerator StowCaseStart(bool left)
    {
        var c = Character.localCharacter;
        BodyInventory.Instance.ResetOrder();
        if (HeldItem() != null)
        {
            yield return DropHeld();
            if (!stepOk)
                yield break;
        }
        Script(left).Grip = 0f;
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        EmptyHotbar(c);
        for (byte i = 0; i < 3; i++)
        {
            var s = c.player.GetItemSlot(i);
            if (s != null && !s.IsEmpty())
            {
                Fail($"hotbar slot {i} still holds {s.prefab.name} at the case start");
                yield break;
            }
        }
    }

    /// <summary>The body slot of the held item's hotbar slot, or -1 (failing).</summary>
    int HeldBodySlot(Character c)
    {
        var inv = BodyInventory.Instance;
        var selected = c.refs.items.currentSelectedSlot;
        for (int i = 0; selected.IsSome && i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == selected.Value)
                return i;
        }
        Fail(
            $"no body slot for the held item's hotbar slot {(selected.IsSome ? selected.Value : -1)}"
        );
        return -1;
    }

    static bool SlotHolds(Character c, byte gameSlot, ushort id)
    {
        var s = c.player.GetItemSlot(gameSlot);
        return s != null && !s.IsEmpty() && s.prefab.itemID == id;
    }

    static bool SlotEmpty(Character c, byte gameSlot)
    {
        var s = c.player.GetItemSlot(gameSlot);
        return s == null || s.IsEmpty();
    }

    /// <summary>Tracking-space start of a slow case's move in.</summary>
    static Vector3 Approach(int i)
    {
        var inv = BodyInventory.Instance;
        // Straight out along the slot's own facing: no neighbour's reach lies on a hotbar slot's line; the line behind a
        // shoulder anchor is clear under the Belt layout, the only one case (f) runs in.
        var outward = inv.Facing(i) * Vector3.forward;
        return inv.Anchor(i) + outward * (inv.Slot(i).Back ? -ApproachOut : ApproachOut);
    }

    /// <summary>Fails unless the hand is outside every slot and no stow is predicted, so the ticks counted from here
    /// are this case's own.</summary>
    void StartClear(bool left, string where)
    {
        var inv = BodyInventory.Instance;
        bool inSlot = inv.HandInSlot(left);
        int held = inv.HeldSlot(Character.localCharacter, left);
        int target = inv.StowTarget;
        if (!inSlot && held < 0 && target < 0)
            return;
        var origin = VRRig.Instance.Origin;
        var hand = origin.TransformPoint(VRInput.Hand(left).Position);
        int near = -1;
        float best = float.MaxValue;
        for (int i = 0; i < inv.Count; i++)
        {
            float d = Vector3.Distance(hand, origin.TransformPoint(inv.Anchor(i)));
            if (d < best)
            {
                best = d;
                near = i;
            }
        }
        Fail(
            F(
                $"{where}: the {Side(left)} hand does not start clear (in a slot {inSlot}, release slot {held}, stow target {target}); nearest anchor {near} at {best:0.00} m"
            )
        );
    }

    /// <summary>What is wrong with the grey cells while an item is in hand: grey belongs to the stow target, and in a swap
    /// to the held item's own position <paramref name="swap"/> with it. Null when right, and once the hand is empty: an
    /// open hand in a filled slot greys it for its own grip.</summary>
    static string GreyFault(int swap)
    {
        if (HeldItem() == null)
            return null;
        var inv = BodyInventory.Instance;
        int target = inv.StowTarget;
        for (int i = 0; i < inv.Count; i++)
        {
            bool want = target >= 0 && (i == target || i == swap);
            if (SlotGhosts.GreyShown(i) != want)
                return $"slot {i} drawn grey {!want} with the stow target {target}";
        }
        return null;
    }

    /// <summary>Fails unless slot <paramref name="i"/> is drawn with <paramref name="item"/>'s icon.</summary>
    void ExpectIcon(string label, int i, Item item)
    {
        var icon = SlotGhosts.IconShown(i);
        if (icon == null || icon != item.UIData.GetIcon())
            Fail(
                $"{label}: slot {i} shows the icon {(icon != null ? icon.name : "none")}, want the {item.name}'s"
            );
    }

    /// <summary>Fails unless every item cell's frame is red, or none is.</summary>
    void ExpectRed(string label, bool red)
    {
        for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
            if (SlotGhosts.RedShown(i) != red)
                Fail($"{label}: slot {i}'s frame is red {!red}, want {red}");
    }

    /// <summary>Both hands where <see cref="HandsAside"/> hangs them, out of the eye's way to the belt, their grips as
    /// they are: what one holds stays in it.</summary>
    IEnumerator CaseHandsAside()
    {
        foreach (bool left in new[] { true, false })
        {
            // Beside the belt's own heading: after glances to the side the head stands up to 60 degrees off it (Core
            // BodyYaw), and beside the head a hand would hang in the pack's slot.
            HeadFrame(out var head, out _, out _);
            var at =
                head
                + Quaternion.Euler(0f, BodyInventory.Instance.SlotYaw, 0f)
                    * new Vector3(left ? -0.3f : 0.3f, -0.8f, -0.25f);
            yield return MoveTo(left, () => VRRig.Instance.Origin.TransformPoint(at), 0.4f);
        }
    }

    /// <summary>The luminance the eye gets from cell <paramref name="slot"/>'s own fill: a probe camera at the eye reads
    /// the bare band between icon and frame, 3x3 pixels on each of its four sides. NaN, failing, when the cell or the
    /// eye is missing.</summary>
    float CellBand(int slot)
    {
        // Midway between the icon's edge (0.25 of the cell root's size) and the frame's inner edge (0.29).
        const float band = 0.27f;
        var rig = VRRig.Instance;
        var cell = SlotGhosts.Drawn(slot);
        if (cell == null || rig.HeadCamera == null)
        {
            Fail($"pixel proof: slot {slot} is not drawn, or no head camera");
            return float.NaN;
        }
        // Made and cleaned up as vr.247's head probe (SelfTestRunner.Head.cs).
        var go = new GameObject("PeakXR.SelfTest.CellProbe");
        var probe = go.AddComponent<Camera>();
        probe.enabled = false;
        probe.stereoTargetEye = StereoTargetEyeMask.None;
        // Narrow, so the 4 cm band stays wider than the 3 pixels read from it.
        probe.fieldOfView = 25f;
        var texture = new RenderTexture(ProbeSize, ProbeSize, 24);
        probe.targetTexture = texture;
        try
        {
            go.transform.position = rig.HeadCamera.transform.position;
            go.transform.LookAt(cell.position);
            probe.Render();
            float sum = 0f;
            for (int side = 0; side < 4; side++)
            {
                var dir = Quaternion.Euler(0f, 0f, side * 90f) * Vector3.right;
                var v = probe.WorldToViewportPoint(cell.TransformPoint(dir * band));
                int x = Mathf.FloorToInt(v.x * ProbeSize) - 1,
                    y = Mathf.FloorToInt(v.y * ProbeSize) - 1;
                if (v.z <= 0f || x < 0 || y < 0 || x + 3 > ProbeSize || y + 3 > ProbeSize)
                {
                    Fail($"pixel proof: slot {slot}'s band is outside the probe's view");
                    return float.NaN;
                }
                var (r, g, b) = DrawnPixels.MeanColour(ReadRect(texture, new RectInt(x, y, 3, 3)));
                sum += Contrast.Luminance(new System.Numerics.Vector3(r, g, b) / 255f);
            }
            return sum / 4f;
        }
        finally
        {
            Destroy(go);
            texture.Release();
            Destroy(texture);
        }
    }

    /// <summary>
    /// Holds the gripped item at body slot <paramref name="slot"/> (-1: at <see cref="ChestFront"/>), then opens the
    /// grip there. A slot is entered straight in from <see cref="Approach"/>; ticks count from that point, after
    /// <see cref="StartClear"/>. Every sample checks that the target's cell is grey exactly when a stow is predicted
    /// (<see cref="GreyFault"/>); <paramref name="swap"/> is the held item's own position in a swap, grey with it.
    /// <paramref name="check"/> runs once after the first hold sample; the latch is the last normal hold sample.
    /// <paramref name="hovered"/>, when set, must stay hovered while the item is in hand.
    /// </summary>
    IEnumerator Pin(
        bool left,
        int slot,
        string label,
        Action check = null,
        int hovered = -1,
        int swap = -1,
        string shot = null
    )
    {
        var inv = BodyInventory.Instance;
        var c = Character.localCharacter;
        var origin = VRRig.Instance.Origin;
        if (slot >= 0)
            yield return MoveTo(left, () => origin.TransformPoint(Approach(slot)), 0.4f);
        // MoveTo's last pose is read by the next frame's Tick.
        yield return stowEndOfFrame;
        StartClear(left, label + " approach");
        if (!stepOk)
            yield break;
        pinTicks0 = inv.StowTicks;
        if (slot >= 0)
            yield return MoveTo(left, () => origin.TransformPoint(inv.Anchor(slot)), 0.6f);
        if (OverReach(left) is { } far)
        {
            Fail(label + ": " + far);
            yield break;
        }
        Vector3 Point() =>
            slot >= 0 ? inv.Anchor(slot) : origin.InverseTransformPoint(ChestFront());
        pinAnyPred = false;

        bool Sample(string phase)
        {
            bool pred = inv.StowTarget >= 0;
            pinAnyPred |= pred;
            if (GreyFault(swap) is { } fault)
            {
                Fail($"{label} ({phase}): {fault}");
                return false;
            }
            if (hovered >= 0 && HeldItem() != null && !inv.Hovered(hovered))
            {
                Fail($"{label} ({phase}): slot {hovered} not hovered with the hand in it");
                return false;
            }
            pinPred = pred;
            pinTarget = inv.StowTarget;
            pinHovered = pinTarget >= 0 && inv.Hovered(pinTarget);
            pinWhere = F(
                $"hand {Vector3.Distance(VRInput.Hand(left).Position, Point()):0.00} m from its point, release slot {inv.HeldSlot(c, left)}"
            );
            return true;
        }

        Script(left).Grip = 1f;
        bool checkDue = check != null;
        for (float start = Now; ; )
        {
            SetHand(left, Point());
            yield return stowEndOfFrame;
            if (!Sample("hold"))
                yield break;
            if (checkDue)
            {
                checkDue = false;
                check();
                if (!stepOk)
                    yield break;
                // The hand keeps its last pinned point while the shot spans its frames.
                if (shot != null)
                    yield return ShotAt(shot, origin.TransformPoint(Point()));
                yield return stowEndOfFrame;
                continue;
            }
            if (Now - start >= 0.3f)
                break;
        }
        for (float start = Now; ; )
        {
            float t = Now - start;
            Script(left).Grip = Mathf.Clamp01((0.3f - t) / 0.3f);
            SetHand(left, Point());
            yield return stowEndOfFrame;
            bool held = pinPred;
            int target = pinTarget;
            bool hov = pinHovered;
            string where = pinWhere;
            if (!Sample("release"))
                yield break;
            // The ramp's samples only check; the latch stays on the last hold sample.
            pinPred = held;
            pinTarget = target;
            pinHovered = hov;
            pinWhere = where;
            if (t >= 0.3f)
                break;
        }
        Script(left).Grip = 0f;
    }

    /// <summary>The stow outcome checks every case shares.</summary>
    void StowOutcome(string label, bool stowed, bool expect)
    {
        int ticks = BodyInventory.Instance.StowTicks - pinTicks0;
        stowNotes.Add(
            $"{label}: predicted {pinPred} (target {pinTarget}), stowed {stowed}, ticks {ticks}, {pinWhere}"
        );
        if (stowed != expect)
            Fail($"{label}: stowed {stowed}, want {expect}");
        else if (pinPred != stowed)
            Fail($"{label}: the cue predicted a stow {pinPred} but the release stowed {stowed}");
        else if (ticks != (stowed ? 1 : 0))
            Fail($"{label}: {ticks} stow ticks, want {(stowed ? 1 : 0)}");
    }

    /// <summary>(a) Held still at its own slot: that cell grey with the Apple's icon, one tick, a stow. In the right hand
    /// the drawn white (the Apple out, the hand away) and grey must also read apart.</summary>
    IEnumerator OwnSlotCase(bool left, Item apple, string shot)
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        string label = $"{Side(left)} own slot{(shot != null ? " (" + shot + ")" : "")}";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        int own = HeldBodySlot(c);
        if (own < 0)
            yield break;
        byte game = inv.Slot(own).GameSlot;
        bool reads = shot == null && !left;
        float white = 0f;
        if (reads)
        {
            yield return CaseHandsAside();
            yield return WaitFor(() => SlotGhosts.Cover(own) >= 1f, 2f);
            yield return stowEndOfFrame;
            if (!SlotGhosts.TileShown(own) || SlotGhosts.Cover(own) < 1f)
                Fail(
                    F(
                        $"{label}: slot {own} is not drawn white and whole with its Apple in a hand held aside (white {SlotGhosts.TileShown(own)}, cover {SlotGhosts.Cover(own):0.00}, {SlotGhosts.CoveredBy(own)})"
                    )
                );
            else
                white = CellBand(own);
            if (!stepOk)
                yield break;
        }
        void Check()
        {
            ExpectIcon(label, own, apple);
            if (!reads || !stepOk)
                return;
            float grey = CellBand(own);
            if (!stepOk)
                return;
            float ratio = Contrast.Ratio(white, grey);
            stowNotes.Add(
                F($"pixels: white {white:0.000} to grey {grey:0.000} luminance, {ratio:0.00}:1")
            );
            if (white < grey || ratio < Contrast.MinPart)
                Fail(
                    F(
                        $"pixel proof: a white cell (luminance {white:0.000}) reads {ratio:0.00}:1 against a grey one ({grey:0.000}), want {Contrast.MinPart:0}:1"
                    )
                );
        }
        yield return Pin(left, own, label, Check, shot: shot ?? "vr-601-stow-ghost-" + Side(left));
        if (!stepOk)
            yield break;
        yield return Until(() => HeldItem() == null, 2f, label + ": the Apple stayed in hand");
        if (!stepOk)
            yield break;
        StowOutcome(label, SlotHolds(c, game, apple.itemID) && HeldItem() == null, true);
        if (stepOk && pinTarget != own)
            Fail($"{label}: stow target {pinTarget}, want slot {own}");
    }

    /// <summary>(b) Held still at the chest-front point: no grey, no tick, a drop.</summary>
    IEnumerator ChestFrontCase(bool left, Item apple)
    {
        var c = Character.localCharacter;
        string label = $"{Side(left)} chest front";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        var selected = c.refs.items.currentSelectedSlot;
        yield return Pin(left, -1, label);
        if (!stepOk)
            yield break;
        yield return Until(() => HeldItem() == null, 2f, label + ": the Apple was not dropped");
        if (!stepOk)
            yield break;
        bool inHotbar = selected.IsSome && SlotHolds(c, selected.Value, apple.itemID);
        StowOutcome(label, inHotbar, false);
        if (stepOk && pinAnyPred)
            Fail(label + ": a stow was predicted at the chest-front point");
    }

    /// <summary>(c) Swung through its own slot at throw speed: no grey or prediction on any frame, no tick, a throw.</summary>
    IEnumerator SwingCase(bool left, Item apple)
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        string label = $"{Side(left)} swing";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        int own = HeldBodySlot(c);
        if (own < 0)
            yield break;
        byte game = inv.Slot(own).GameSlot;
        // As vr.450 (Hands.cs:1851-1857): the grip opens 70 % along the 0.9 m path, right at the slot, at 6 m/s.
        HeadFrame(out _, out var forward, out _);
        var windup = inv.Anchor(own) - forward * 0.63f;
        yield return MoveTo(left, () => VRRig.Instance.Origin.TransformPoint(windup), 0.4f);
        yield return Wait(0.2f);
        StartClear(left, label + " windup");
        if (!stepOk)
            yield break;
        pinTicks0 = inv.StowTicks;
        // SwingRelease (Hands.cs:994-1007), sampled at each frame's end.
        var release = windup + forward * 0.9f;
        for (float start = Now; ; )
        {
            float t = Mathf.Clamp01((Now - start) / 0.15f);
            SetHand(left, Vector3.Lerp(windup, release, t));
            if (t >= 0.7f)
                Script(left).Grip = 0f;
            yield return stowEndOfFrame;
            if (inv.StowTarget >= 0 || GreyFault(-1) != null)
            {
                Fail(
                    F(
                        $"{label}: a grey cell or a stow predicted at t {t:0.00} (target {inv.StowTarget})"
                    )
                );
                yield break;
            }
            if (t >= 1f)
                break;
        }
        yield return Until(() => HeldItem() == null, 1.5f, label + ": the Apple stayed in hand");
        if (!stepOk)
            yield break;
        int ticks = inv.StowTicks - pinTicks0;
        bool holstered = SlotHolds(c, game, apple.itemID);
        stowNotes.Add($"{label}: slot {own}, holstered {holstered}, ticks {ticks}");
        if (holstered)
            Fail($"{label}: a throw let go over slot {own} was holstered");
        else if (ticks != 0)
            Fail($"{label}: {ticks} stow ticks on a throw");
    }

    /// <summary>(d) The belt full, the overflow Apple at belt slot 0: every item frame red, no grey, no tick, the Apple
    /// stays in hand.</summary>
    IEnumerator RefusedCase(bool left, Item apple)
    {
        var c = Character.localCharacter;
        string label = $"{Side(left)} refused";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        for (int i = 0; i < 3; i++)
            c.player.AddItem(apple.itemID, null, out _);
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return Pin(left, 0, label, () => ExpectRed(label, true));
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        bool kept = HeldItem() != null;
        StowOutcome(label, !kept, false);
        if (stepOk && pinAnyPred)
            Fail(label + ": a stow was predicted for a refused release");
        yield return DropHeld();
        if (!stepOk)
            yield break;
        EmptyHotbar(c);
    }

    /// <summary>(e) Held in belt slot 0 (Bandages in it): slot 0 stays hovered, it and the Apple's own position are grey
    /// with each other's icon, one tick. The Apple is then shown there and the Bandages at the Apple's old position, each
    /// in its own game slot still (#444).</summary>
    IEnumerator CrossSlotCase(bool left, Item apple, Item bandages)
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        string label = $"{Side(left)} cross slot";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        c.player.AddItem(bandages.itemID, null, out _);
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        int own = HeldBodySlot(c);
        if (own < 0)
            yield break;
        byte game = inv.Slot(own).GameSlot;
        if (game == 0 || game > 2)
        {
            Fail(
                $"{label}: the Apple went to hotbar slot {game}, want 1 or 2 with the filler in slot 0"
            );
            yield break;
        }
        const int other = 0;
        void Check()
        {
            ExpectIcon(label, other, apple);
            ExpectIcon(label, own, bandages);
        }
        yield return Pin(left, other, label, Check, hovered: other, swap: own);
        if (!stepOk)
            yield break;
        yield return Until(() => HeldItem() == null, 2f, label + ": the Apple stayed in hand");
        if (!stepOk)
            yield break;
        StowOutcome(label, SlotHolds(c, game, apple.itemID) && HeldItem() == null, true);
        if (stepOk && pinTarget != other)
            Fail($"{label}: stow target {pinTarget}, want the hovered slot {other}");
        else if (stepOk && SlotEmpty(c, 0))
            Fail($"{label}: the filler left hotbar slot 0");
        else if (stepOk && (inv.Slot(other).GameSlot != game || inv.Slot(own).GameSlot != 0))
            Fail(
                $"{label}: position {other} shows hotbar slot {inv.Slot(other).GameSlot} and position {own} slot {inv.Slot(own).GameSlot}, want {game} and 0"
            );
        EmptyHotbar(c);
    }

    /// <summary>(g) An Apple that no slot takes (its own <c>canPocket</c> off) at its slot: every item frame red, its own
    /// cell white, no tick, and it stays in hand. Away from the belt nothing is red.</summary>
    IEnumerator NoPocketCase(bool left, Item apple)
    {
        var c = Character.localCharacter;
        string label = $"{Side(left)} not pocketable";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        int own = HeldBodySlot(c);
        if (own < 0)
            yield break;
        // The held instance's copy of the data, which goes with it.
        HeldItem().UIData.canPocket = false;
        yield return MoveTo(left, () => ChestFront(), 0.4f);
        yield return stowEndOfFrame;
        ExpectRed(label + " away from the belt", false);
        if (!stepOk)
            yield break;
        yield return Pin(
            left,
            own,
            label,
            () =>
            {
                ExpectRed(label, true);
                if (stepOk && !SlotGhosts.TileShown(own))
                    Fail($"{label}: its own slot {own} is not white with the Apple in hand");
            }
        );
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        StowOutcome(label, HeldItem() == null, false);
        if (stepOk && pinAnyPred)
            Fail(label + ": a stow was predicted for a refused release");
        yield return DropHeld();
        if (!stepOk)
            yield break;
        EmptyHotbar(c);
    }

    /// <summary>(f) Right hand, a Backpack worn: an Apple at the shoulder anchor turns the pack's cell grey with the Apple
    /// as its badge, ticks once and goes into a pocket.</summary>
    IEnumerator ShoulderCase(Item apple)
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        const string label = "right shoulder";
        if (!InventoryConfig.Instance.BackpackOverShoulder || PackBodySlot() < 0)
        {
            stowNotes.Add(
                label + ": SKIP, no shoulder anchor (BackpackOverShoulder off or no body slots)"
            );
            yield break;
        }
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        if (prefab == null)
        {
            Fail("no Backpack in the item database");
            yield break;
        }
        yield return StowCaseStart(false);
        if (!stepOk)
            yield break;
        ClearGroundPacks();
        yield return WearNew(prefab);
        if (!stepOk)
            yield break;
        yield return GiveTo(false, apple);
        if (!stepOk)
            yield break;
        int pack = PackBodySlot();
        void Check()
        {
            ExpectIcon(label, pack, prefab);
            var icon = SlotGhosts.BadgeShown(out int at);
            if (stepOk && (at != pack || icon != apple.UIData.GetIcon()))
                Fail(
                    $"{label}: badge {(icon != null ? icon.name : "none")} on slot {at}, want the Apple's on {pack}"
                );
        }
        yield return Pin(false, pack, label, Check);
        if (!stepOk)
            yield break;
        yield return Until(
            () => HeldItem() == null && PocketOf(WornData(c), apple.itemID) >= 0,
            2f,
            label + ": the Apple did not go into a pocket"
        );
        if (!stepOk)
            yield break;
        StowOutcome(label, true, true);
        if (stepOk && (pinTarget < 0 || !inv.Slot(pinTarget).Back || !pinHovered))
            Fail(
                $"{label}: stow target {pinTarget} (hovered {pinHovered}), want the hovered shoulder anchor"
            );
        yield return ClearBack();
    }

    /// <summary>Case (a) in the right hand under the Chest layout, put back after.</summary>
    IEnumerator ChestLayoutCase(Item apple)
    {
        if (!Plugin.Settings.TryGetEntry<string>("Inventory", "SlotLayout", out var layout))
        {
            Fail("no Inventory.SlotLayout setting");
            yield break;
        }
        string was = layout.Value;
        try
        {
            layout.Value = BodySlotLayout.Chest;
            // The anchors rebuild at the next Tick (InventoryConfig.Revision).
            yield return null;
            yield return null;
            if (!BodyInventory.Instance.Valid)
            {
                Fail("the body slots are not valid under the Chest layout");
                yield break;
            }
            yield return OwnSlotCase(false, apple, "vr-601-stow-ghost-chest");
        }
        finally
        {
            layout.Value = was;
        }
    }
}
