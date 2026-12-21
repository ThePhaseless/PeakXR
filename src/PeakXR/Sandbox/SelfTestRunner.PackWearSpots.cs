using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.Inventory;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>vr.443: a carried pack let go where a player reaches behind their back goes on (#443). The other pack steps
/// release at the product's own anchor, so a zone in the wrong place cannot fail them.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The spots, from the eyes along the head's level heading: out to the carrying hand's side, under the eyes,
    /// behind them (m). (a) is the product anchor, (e)-(h) reuse (b).</summary>
    static readonly Vector3 OverShoulder = new(0.15f, 0.2f, 0.25f);
    static readonly Vector3 ShoulderBlade = new(0.12f, 0.38f, 0.28f);
    static readonly Vector3 BehindNape = new(0f, 0.25f, 0.22f);

    /// <summary>
    /// <c>vr.443-pack-wear-spots</c>, in each hand A: a Backpack worn, A's grip over the shoulder carries it (Held with
    /// B empty, then Worn with an Apple in B), and A opens at a spot set from the eyes, never from
    /// <see cref="BodyInventory.Anchor"/>: (a) the anchor, (b) over the shoulder, (c) the shoulder blade, (d) behind the
    /// nape, (e) (b) reached by a 1 m/s sweep from in front and opened while moving (recorded only), (f) (b) 0.3 s after a
    /// 90 degree snap turn, (g) (b) after A held out to its side 1 s (the chest's reach turn), (h) (b) with the head moved
    /// 0.2 m to A's side and 0.1 m forward, the body left behind. Every spot but (e) must wear within 2 s; every spot
    /// runs, and a FAIL lists each miss with the gate it missed and the hypothesis it supports.
    /// </summary>
    IEnumerator PackWearSpotsStep()
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (prefab == null || apple == null || PackBodySlot() < 0 || rig == null)
        {
            Fail(
                $"needs a Backpack and an Apple item, body slots and the rig (valid {BodyInventory.Instance.Valid})"
            );
            yield break;
        }
        if (!PackHold.PanelOn || !InventoryConfig.Instance.BackpackOverShoulder)
        {
            stepSkip = "Inventory.PackPanel or Inventory.BackpackOverShoulder off";
            yield break;
        }
        // Later steps expect no worn pack, as hands.unwear does (Player.EmptySlot, Player.cs:215).
        OnRestore(() =>
        {
            var p = Character.localCharacter != null ? Character.localCharacter.player : null;
            if (p != null && !p.backpackSlot.IsEmpty())
                p.EmptySlot(Optionable<byte>.Some(3));
        });
        OnRestore(ReleaseHead);
        // With ReleaseToDrop off a Worn release wears anywhere (PackCarry), so the Worn half would pass for nothing.
        var drop = InteractConfig.Instance.ReleaseToDropEntry;
        if (drop != null && !drop.Value)
        {
            drop.Value = true;
            OnRestore(() => drop.Value = false);
        }
        var misses = new List<string>();
        var notes = new List<string>();
        foreach (bool worn in new[] { false, true })
        {
            foreach (bool a in new[] { true, false })
            {
                foreach (char spot in "abcdefgh")
                {
                    yield return WearSpot(
                        c,
                        rig,
                        prefab,
                        worn ? apple : null,
                        a,
                        spot,
                        misses,
                        notes
                    );
                    if (!stepOk)
                    {
                        // The setup failure stands; the misses before it still go with it.
                        if (misses.Count > 0)
                            failNote +=
                                F($" | {misses.Count} spots dropped the pack before it: ")
                                + string.Join("; ", misses);
                        yield break;
                    }
                }
                yield return StandUp(a);
            }
        }
        yield return ClearBack();
        stepNote = string.Join("; ", notes);
        if (misses.Count > 0)
            Fail(F($"#443: {misses.Count} spots dropped the pack: ") + string.Join("; ", misses));
    }

    /// <summary>One release of vr.443: wears a fresh pack, carries it in <paramref name="a"/> (Worn with
    /// <paramref name="apple"/> given to the other hand, else Held), opens at <paramref name="spot"/> and records the
    /// outcome.</summary>
    IEnumerator WearSpot(
        Character c,
        VRRig rig,
        Backpack prefab,
        Item apple,
        bool a,
        char spot,
        List<string> misses,
        List<string> notes
    )
    {
        bool b = !a;
        string carry = apple != null ? "Worn" : "Held";
        string label = F($"({spot}) {Side(a)} {carry}");
        ClearGroundPacks();
        // The last spot's Apple is dropped, not left to the open hand (which may holster it), as vr.32 does.
        if (HeldItem() is { } kept && kept is not Backpack)
        {
            yield return DropHeld();
            if (!stepOk)
                yield break;
        }
        yield return WearNew(prefab);
        if (!stepOk)
            yield break;
        if (apple != null)
        {
            yield return GiveTo(b, apple);
            if (!stepOk)
                yield break;
        }
        yield return ShoulderGrip(a);
        yield return UntilPack(
            () => apple != null ? WornCarry(c, a) : HeldCarry(c, a),
            2f,
            $"{label}: the shoulder grip did not carry the pack {carry}"
        );
        if (!stepOk)
            yield break;
        Vector3 Spot(Vector3 at) => rig.Origin.TransformPoint(SpotTracking(a, at));
        string read = null;
        bool turned = false;
        bool scripted = false;
        var home = Vector3.zero;
        var level = Quaternion.identity;
        var moved = Vector3.zero;
        switch (spot)
        {
            case 'a':
                yield return OpenAtSpot(a, () => ShoulderAnchorWorld(a), r => read = r);
                break;
            case 'b':
                yield return OpenAtSpot(a, () => Spot(OverShoulder), r => read = r);
                break;
            case 'c':
                yield return OpenAtSpot(a, () => Spot(ShoulderBlade), r => read = r);
                break;
            case 'd':
                yield return OpenAtSpot(a, () => Spot(BehindNape), r => read = r);
                break;
            case 'e':
            {
                // A fast reach back: from in front at 1 m/s, the grip open by the time it arrives (H4).
                yield return MoveTo(a, () => HandFront(a), 0.5f);
                var from = Script(a).Position;
                var to = SpotTracking(a, OverShoulder);
                float seconds = Mathf.Max(0.2f, Vector3.Distance(from, to));
                bool opening = false;
                for (float t0 = Now; Now - t0 < seconds; )
                {
                    SetHand(a, Vector3.Lerp(from, to, (Now - t0) / seconds));
                    if (!opening && Now - t0 >= seconds - 0.1f)
                    {
                        opening = true;
                        read = SpotRead(a);
                        StartCoroutine(GripTo(a, 0f, 0.1f));
                    }
                    yield return null;
                }
                SetHand(a, to);
                yield return Wait(0.2f);
                break;
            }
            case 'f':
                // H2: the slots turn with the drawn body, which lags a snap turn.
                yield return MoveTo(a, () => Spot(OverShoulder), 0.5f);
                yield return Wait(0.3f);
                rig.RotateYaw(90f);
                turned = true;
                yield return Wait(0.3f);
                read = SpotRead(a);
                yield return GripTo(a, 0f, 0.1f);
                yield return Wait(0.2f);
                break;
            case 'g':
                // H2: the chest turns toward a hand held out to its side.
                yield return MoveTrack(b, SpotTracking(b, new Vector3(0.25f, 0.75f, 0f)), 0.4f);
                yield return MoveTrack(a, SpotTracking(a, new Vector3(0.65f, 0.25f, -0.05f)), 0.5f);
                yield return Wait(1f);
                yield return OpenAtSpot(a, () => Spot(OverShoulder), r => read = r);
                break;
            case 'h':
            {
                // H1: the head steps off the body (body-view about r0.17 f-0.10 as at t2023), the hand carried along
                // over the shoulder, and opens well inside the stance delay, before the body walks under it.
                yield return MoveTo(a, () => Spot(OverShoulder), 0.5f);
                yield return Wait(0.2f);
                home = VRInput.HeadPosition;
                level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
                var sideways = level * (a ? Vector3.left : Vector3.right);
                moved = sideways * 0.2f + level * Vector3.forward * 0.1f;
                ScriptHead(home, level);
                scripted = true;
                yield return MoveHead(home, level, HandsNow(), Vector3.zero, moved, 0.3f);
                read = SpotRead(a);
                yield return GripTo(a, 0f, 0.1f);
                yield return Wait(0.1f);
                break;
            }
        }
        yield return WaitFor(() => !Carrier.Active && !PackInHand(c) && BackFilled(c), 2f);
        bool wore = !Carrier.Active && !PackInHand(c) && BackFilled(c);
        string outcome = wore
            ? "wear"
            : F(
                $"not worn (last act {Carrier.LastAct}, carry {(Carrier.Active ? "on" : "off")}, back {(BackFilled(c) ? "filled" : "empty")})"
            );
        string line = F($"{label}: {outcome}; {read}");
        Plugin.Log.LogInfo("[selftest] pack-wear-spot " + line);
        if (wore || spot == 'e')
            notes.Add(spot == 'e' ? line + " (recorded only)" : F($"{label} wear"));
        else
            misses.Add(line + "; " + MissCause(a, spot));
        if (turned)
        {
            rig.RotateYaw(-90f);
            yield return Wait(0.5f);
        }
        if (scripted)
        {
            yield return MoveHead(home, level, HandsNow(), moved, Vector3.zero, 0.3f);
            ReleaseHead();
            yield return StanceSettle();
        }
    }

    /// <summary>The hand moves to <paramref name="at"/>, stops, reads the zone, then opens slowly
    /// (<see cref="SlowOpenAt"/> with the read taken before the open).</summary>
    IEnumerator OpenAtSpot(bool left, Func<Vector3> at, Action<string> read)
    {
        yield return MoveTo(left, at, 0.5f);
        yield return Wait(0.3f);
        read(SpotRead(left));
        yield return GripTo(left, 0f, 0.4f);
        yield return Wait(0.2f);
    }

    /// <summary>A spot <paramref name="at"/> from the eyes in tracking space: out to <paramref name="left"/>'s side,
    /// under the eyes, behind them, along the head's level heading.</summary>
    static Vector3 SpotTracking(bool left, Vector3 at)
    {
        HeadFrame(out var head, out var forward, out var right);
        return head + (left ? -right : right) * at.x + Vector3.down * at.y - forward * at.z;
    }

    /// <summary>The shoulder (pack) anchor on <paramref name="left"/>'s side in world, the product's own spot.</summary>
    static Vector3 ShoulderAnchorWorld(bool left)
    {
        var inv = BodyInventory.Instance;
        for (int i = 0; i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == 3 && inv.Slot(i).Offset.X < 0f == left)
                return VRRig.Instance.Origin.TransformPoint(inv.Anchor(i));
        }
        return ShoulderWorld();
    }

    /// <summary>The release's numbers, as PackHold's <c>pack release</c> line (#443) reads them, plus the slots' yaw off
    /// the head's: the zone test, the nearest shoulder anchor against the catch, the hand ahead of the tracked neck
    /// against the gate, and the drawn body off the view.</summary>
    static string SpotRead(bool left)
    {
        var inv = BodyInventory.Instance;
        var hand = VRInput.Hand(left).Position;
        var neck = HeadNeck
            .Point(VRInput.HeadPosition.N(), VRInput.HeadRotation.N(), HeadNeck.Offset, 1f)
            .U();
        var toBody = Quaternion.Inverse(Quaternion.Euler(0f, inv.SlotYaw, 0f));
        var off = toBody * (hand - neck);
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == 3)
                nearest = Mathf.Min(nearest, Vector3.Distance(hand, inv.Anchor(i)));
        }
        float headYaw = Quaternion
            .LookRotation(Flat(VRInput.HeadRotation * Vector3.forward))
            .eulerAngles.y;
        var body = toBody * VRRig.Instance.Origin.InverseTransformVector(RigDriver.BodyFromView);
        lastSpotYaw = Mathf.DeltaAngle(headYaw, inv.SlotYaw);
        lastSpotNearest = nearest;
        lastSpotAhead = off.z;
        lastSpotBody = new Vector2(body.x, body.z).magnitude;
        return F(
            $"at the anchor {inv.AtPackAnchor(left)}, nearest shoulder anchor {nearest:0.000} m (catch {SpotCatch:0.00}), ahead of the tracked neck {off.z:0.000} m (gate {BodySlotLayout.BackGateForward:0.00}), hand from the neck f{off.z:0.00} r{off.x:0.00} u{off.y:0.00}, slot yaw {lastSpotYaw:+0;-0} deg off the head, body-view f{body.z:0.00} r{body.x:0.00}"
        );
    }

    const float SpotCatch = BodySlotLayout.BackRadius * BodySlotLayout.ReleaseReach;

    /// <summary>The last <see cref="SpotRead"/>'s slot yaw off the head (deg), nearest anchor and ahead (m).</summary>
    static float lastSpotYaw,
        lastSpotNearest,
        lastSpotAhead,
        lastSpotBody;

    /// <summary>Which gate the last read missed and the #443 hypothesis that miss supports.</summary>
    static string MissCause(bool left, char spot)
    {
        string gate =
            lastSpotAhead > BodySlotLayout.BackGateForward ? "missed the forward gate"
            : lastSpotNearest > SpotCatch ? "missed the catch"
            : "inside both gates (the release path, not the zone)";
        float yaw = Mathf.Abs(lastSpotYaw);
        bool far = lastSpotNearest > SpotCatch;
        string why =
            spot is 'f' or 'g' && yaw >= 25f && far
                ? F($"H2: the slots turn with the body, {yaw:0} deg off the head")
            : spot is 'c' or 'd' && yaw <= 5f && far
                ? "H3: the zone sits on the shoulder, not the back"
            : spot == 'h' && lastSpotBody >= 0.1f
                ? F($"H1: the body {lastSpotBody:0.00} m off the view moves the zone")
            : "no hypothesis singled out";
        return F($"{Side(left)} hand {gate}; {why}");
    }
}
