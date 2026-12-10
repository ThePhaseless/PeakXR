using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>vr.601 (#271): the stow cue (the ghost at <see cref="BodyInventory.StowTarget"/> and the one tick) follows
/// the release's own decision, so it shows exactly when letting go would put the item away. Every reading is taken at
/// a frame's end, after <c>BodyInventory.Tick</c> and <c>SlotGhosts.LateUpdate</c> have both run.</summary>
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
    int pinGs;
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
        if (apple == null)
        {
            Fail("no Apple in the item database");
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
                yield return CrossSlotCase(left, apple);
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

    /// <summary>Empty hands, an empty hotbar, the case hand open at <see cref="ChestFront"/>.</summary>
    IEnumerator StowCaseStart(bool left)
    {
        var c = Character.localCharacter;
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
        return inv.Anchor(i) + outward * (inv.Slot(i).GameSlot == 3 ? -ApproachOut : ApproachOut);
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

    /// <summary>Distance (tracking space) from the drawn ghost's bounds centre to slot <paramref name="slot"/>'s
    /// anchor; NaN, failing, when no ghost is drawn.</summary>
    float GhostNear(int slot, string what)
    {
        var g = SlotGhosts.StowGhostDrawn(out _);
        var rs = g != null ? g.GetComponentsInChildren<Renderer>() : Array.Empty<Renderer>();
        if (rs.Length == 0)
        {
            Fail(what + ": no stow ghost drawn");
            return float.NaN;
        }
        var b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++)
            b.Encapsulate(rs[i].bounds);
        var centre = VRRig.Instance.Origin.InverseTransformPoint(b.center);
        return Vector3.Distance(centre, BodyInventory.Instance.Anchor(slot));
    }

    /// <summary>
    /// Holds the gripped item at body slot <paramref name="slot"/> (-1: at <see cref="ChestFront"/>), then opens the
    /// grip there. A slot is entered straight in from <see cref="Approach"/>; ticks count from that point, after
    /// <see cref="StartClear"/>. Every sample checks that a ghost is drawn exactly when a stow is predicted.
    /// <paramref name="check"/> runs once after the first hold sample; the latch is the last normal hold sample.
    /// <paramref name="hovered"/>, when set, must stay hovered while the item is in hand.
    /// </summary>
    IEnumerator Pin(
        bool left,
        int slot,
        string label,
        Func<IEnumerator> check = null,
        int hovered = -1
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
            bool ghost = SlotGhosts.StowGhostDrawn(out int gs) != null;
            pinAnyPred |= pred || ghost;
            if (ghost != pred)
            {
                Fail(
                    $"{label} ({phase}): ghost drawn {ghost} (slot {gs}) but stow predicted {pred} (target {inv.StowTarget})"
                );
                return false;
            }
            if (hovered >= 0 && HeldItem() != null && !inv.Hovered(hovered))
            {
                Fail($"{label} ({phase}): slot {hovered} not hovered with the hand in it");
                return false;
            }
            pinPred = pred;
            pinTarget = inv.StowTarget;
            pinGs = gs;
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
                // The hand keeps its last pinned point while the check spans its frames.
                yield return check();
                if (!stepOk)
                    yield break;
                // The hide flag and time the check put back take effect at this frame's LateUpdate.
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
            int gs = pinGs;
            bool hov = pinHovered;
            string where = pinWhere;
            if (!Sample("release"))
                yield break;
            // The ramp's samples only check; the latch stays on the last hold sample.
            pinPred = held;
            pinTarget = target;
            pinGs = gs;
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
            $"{label}: predicted {pinPred} (target {pinTarget}, ghost slot {pinGs}), stowed {stowed}, ticks {ticks}, {pinWhere}"
        );
        if (stowed != expect)
            Fail($"{label}: stowed {stowed}, want {expect}");
        else if (pinPred != stowed)
            Fail($"{label}: the cue predicted a stow {pinPred} but the release stowed {stowed}");
        else if (ticks != (stowed ? 1 : 0))
            Fail($"{label}: {ticks} stow ticks, want {(stowed ? 1 : 0)}");
    }

    /// <summary>(a) Held still at its own slot: the ghost in that slot, one tick, a stow.</summary>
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
        IEnumerator Check()
        {
            float d = GhostNear(own, label);
            if (!stepOk)
                yield break;
            stowNotes.Add(
                F(
                    $"{label}: ghost centre {d:0.000} m from slot {own} (radius {inv.Slot(own).Radius:0.00})"
                )
            );
            if (d > inv.Slot(own).Radius)
            {
                Fail(
                    F(
                        $"{label}: the ghost centre is {d:0.00} m from slot {own}, past its radius {inv.Slot(own).Radius:0.00}"
                    )
                );
                yield break;
            }
            var world = VRRig.Instance.Origin.TransformPoint(inv.Anchor(own));
            yield return ShotAt(shot ?? "vr-601-stow-ghost-" + Side(left), world);
            if (shot == null && !left)
                yield return GhostPixels(own);
        }
        yield return Pin(left, own, label, Check);
        if (!stepOk)
            yield break;
        yield return Until(() => HeldItem() == null, 2f, label + ": the Apple stayed in hand");
        if (!stepOk)
            yield break;
        StowOutcome(label, SlotHolds(c, game, apple.itemID) && HeldItem() == null, true);
        if (stepOk && (pinGs != own || pinTarget != own))
            Fail($"{label}: ghost slot {pinGs} and stow target {pinTarget}, want slot {own}");
    }

    /// <summary>Right-hand (a): a probe camera at the eye, time held, proves the ghost's shape reads: hiding only the
    /// ghost changes most of its silhouette, found by drawing it opaque for one render (Core
    /// <see cref="DrawnPixels.ShapeReads"/>). A share of its box passed a ghost the sand swallowed (#271). It must also
    /// only darken what it covers, untinted (<see cref="DrawnPixels.GhostTone"/>): the item's vertex paint turned the
    /// old pale fill pink (#313).</summary>
    IEnumerator GhostPixels(int own)
    {
        var rig = VRRig.Instance;
        var ghost = SlotGhosts.StowGhostDrawn(out _);
        if (ghost == null || rig.HeadCamera == null)
        {
            Fail("pixel proof: no ghost or no head camera");
            yield break;
        }
        var parts = new List<Renderer>(ghost.GetComponentsInChildren<Renderer>());
        // Made and cleaned up as vr.247's head probe (SelfTestRunner.Head.cs:74-80, :298-307).
        var go = new GameObject("PeakXR.SelfTest.StowGhostProbe");
        var probe = go.AddComponent<Camera>();
        probe.enabled = false;
        probe.stereoTargetEye = StereoTargetEyeMask.None;
        var texture = new RenderTexture(ProbeSize, ProbeSize, 24);
        probe.targetTexture = texture;
        float saved = Time.timeScale;
        try
        {
            go.transform.position = rig.HeadCamera.transform.position;
            go.transform.LookAt(rig.Origin.TransformPoint(BodyInventory.Instance.Anchor(own)));
            var rect = PartsRect(probe, parts);
            if (rect.width * rect.height < 64)
            {
                Fail(
                    $"pixel proof: the ghost projects to only {rect.width * rect.height} px in the probe"
                );
                yield break;
            }
            // vr.173's pattern: hand velocity runs on unscaled time (PhysicalInteraction.cs:626), so the pinned hand
            // still reads slow; the ghost hands hidden add no noise (Head.cs:227).
            Time.timeScale = 0f;
            ReachGhost.HiddenForTest = true;
            yield return stowEndOfFrame;
            probe.Render();
            var before = ReadRect(texture, rect);
            // A frame passes, so the noise spans one frame like the signal (Head.cs:229-236).
            yield return stowEndOfFrame;
            probe.Render();
            var shown = ReadRect(texture, rect);
            // Same frame: only the colours differ, and they are back before the eye renders.
            SlotGhosts.StowGhostSolidForTest(true);
            probe.Render();
            var solid = ReadRect(texture, rect);
            SlotGhosts.StowGhostSolidForTest(false);
            SlotGhosts.StowGhostHiddenForTest = true;
            // That frame's LateUpdate turns the ghost root off.
            yield return stowEndOfFrame;
            if (SlotGhosts.StowGhostDrawn(out _) != null)
            {
                Fail("pixel proof: the ghost is still drawn with StowGhostHiddenForTest set");
                yield break;
            }
            probe.Render();
            var off = ReadRect(texture, rect);
            float noise = DrawnPixels.ChangedShare(before, shown);
            float signal = DrawnPixels.ChangedShare(shown, off);
            // One dark silhouette now (#313): no fill part (off as fillSolid), so the silhouette's share decides.
            bool reads = DrawnPixels.ShapeReads(
                before,
                shown,
                off,
                solid,
                off,
                out float rim,
                out _
            );
            bool tone = DrawnPixels.GhostTone(
                shown,
                off,
                solid,
                out float spread,
                out float darken
            );
            string read = F(
                $"hiding the ghost changed {rim:P0} of its silhouette ({signal:P1} of its {rect.width}x{rect.height} px, the frame before {noise:P1}); channel spread {spread:0.00}, luminance x{darken:0.00}"
            );
            stowNotes.Add("pixels: " + read);
            if (!reads)
                Fail(
                    F(
                        $"pixel proof: the ghost's shape does not read: {read}; want {DrawnPixels.MinShapeShare:P0}"
                    )
                );
            else if (!tone)
                Fail(
                    F(
                        $"pixel proof: the ghost tints or lightens what it covers (channel spread {spread:0.00} > {DrawnPixels.MaxTintSpread:0.00} or luminance x{darken:0.00} > {DrawnPixels.MaxGhostDarken:0.00}); a black silhouette only darkens"
                    )
                );
        }
        finally
        {
            Time.timeScale = saved;
            ReachGhost.HiddenForTest = false;
            SlotGhosts.StowGhostHiddenForTest = false;
            SlotGhosts.StowGhostSolidForTest(false);
            UnityEngine.Object.Destroy(go);
            texture.Release();
            UnityEngine.Object.Destroy(texture);
        }
    }

    /// <summary>(b) Held still at the chest-front point: no ghost, no tick, a drop.</summary>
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
            Fail(label + ": a ghost or a stow was predicted at the chest-front point");
    }

    /// <summary>(c) Swung through its own slot at throw speed: no ghost or prediction on any frame, no tick, a throw.</summary>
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
            if (inv.StowTarget >= 0 || SlotGhosts.StowGhostDrawn(out _) != null)
            {
                Fail(
                    F(
                        $"{label}: a stow ghost or prediction at t {t:0.00} (target {inv.StowTarget})"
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

    /// <summary>(d) The belt full, the overflow Apple at belt slot 0: no ghost, no tick, the Apple stays in hand.</summary>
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
        yield return Pin(left, 0, label);
        if (!stepOk)
            yield break;
        yield return Wait(0.5f);
        bool kept = HeldItem() != null;
        StowOutcome(label, !kept, false);
        if (stepOk && pinAnyPred)
            Fail(label + ": a ghost or a stow was predicted for a refused release");
        yield return DropHeld();
        if (!stepOk)
            yield break;
        EmptyHotbar(c);
    }

    /// <summary>(e) Held in belt slot 0 (a filler in it): slot 0 stays hovered, the ghost shows in the Apple's own
    /// slot, one tick, the Apple lands there.</summary>
    IEnumerator CrossSlotCase(bool left, Item apple)
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        string label = $"{Side(left)} cross slot";
        yield return StowCaseStart(left);
        if (!stepOk)
            yield break;
        c.player.AddItem(apple.itemID, null, out _);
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
        IEnumerator Check()
        {
            float d = GhostNear(own, label);
            float dOther = GhostNear(other, label);
            if (!stepOk)
                yield break;
            stowNotes.Add(
                F(
                    $"{label}: ghost centre {d:0.000} m from slot {own}, {dOther:0.000} m from slot {other}"
                )
            );
            if (d > inv.Slot(own).Radius || dOther <= inv.Slot(other).Radius)
                Fail(
                    F(
                        $"{label}: the ghost centre is {d:0.00} m from its own slot {own} and {dOther:0.00} m from slot {other}, want it in the own slot only"
                    )
                );
        }
        yield return Pin(left, other, label, Check, hovered: other);
        if (!stepOk)
            yield break;
        yield return Until(() => HeldItem() == null, 2f, label + ": the Apple stayed in hand");
        if (!stepOk)
            yield break;
        StowOutcome(label, SlotHolds(c, game, apple.itemID) && HeldItem() == null, true);
        if (stepOk && (pinTarget != own || pinGs != own))
            Fail(
                $"{label}: stow target {pinTarget} and ghost slot {pinGs}, want the own slot {own}"
            );
        else if (stepOk && SlotEmpty(c, 0))
            Fail($"{label}: the filler left hotbar slot 0");
        EmptyHotbar(c);
    }

    /// <summary>(f) Right hand, a Backpack worn: an Apple at the shoulder anchor shows the ghost there, ticks once and
    /// goes into a pocket.</summary>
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
        IEnumerator Check()
        {
            float d = GhostNear(pack, label);
            if (!stepOk)
                yield break;
            stowNotes.Add(F($"{label}: ghost centre {d:0.000} m from anchor {pack}"));
            if (d > inv.Slot(pack).Radius)
                Fail(
                    F(
                        $"{label}: the ghost centre is {d:0.00} m from the shoulder anchor, past its radius {inv.Slot(pack).Radius:0.00}"
                    )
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
        if (
            stepOk
            && (
                pinTarget < 0
                || inv.Slot(pinTarget).GameSlot != 3
                || !pinHovered
                || pinGs != pinTarget
            )
        )
            Fail(
                $"{label}: stow target {pinTarget} (hovered {pinHovered}), ghost slot {pinGs}, want the hovered shoulder anchor"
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
