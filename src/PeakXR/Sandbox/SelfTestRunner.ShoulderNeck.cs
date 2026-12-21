using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>vr.442: the shoulder (pack) anchors and their back gate ride the player's tracked neck, not the drawn body,
/// which can stand well ahead of the view (#442).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// <c>vr.442-shoulder-body-ahead</c>, in each hand: a Backpack worn and a Compass in the hand (no mouth use). The
    /// scripted head steps back by <see cref="HeadForDebt"/>(0.12), as vr.300 holds its debt inside the band, so the
    /// drawn chest stands at least 0.10 m ahead of the view and never walks; read after the step and again after the
    /// throat move. Then (a) each shoulder anchor within 0.005 m of where the tracked neck puts it, (b) each at least
    /// 0.15 m behind the eyes, (c) the hand at the throat (0.02 m ahead of the eyes, 0.18 m under) answers no shoulder
    /// slot, nor does the stow ghost, and (d) the hand on its own shoulder anchor does.
    /// </summary>
    IEnumerator ShoulderBodyAheadStep()
    {
        var inv = BodyInventory.Instance;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var prefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var compass = FindItem(SandboxActions.Items, "Compass");
        if (!inv.Valid || PackBodySlot() < 0 || prefab == null || compass == null || rig == null)
        {
            Fail(
                $"needs body slots, a Backpack and a Compass item and the rig (valid {inv.Valid})"
            );
            yield break;
        }
        if (
            !InventoryConfig.Instance.BackpackOverShoulder
            || !InventoryConfig.Instance.HolsterOnRelease
        )
        {
            stepSkip = "BackpackOverShoulder or HolsterOnRelease off";
            yield break;
        }
        ClearGroundPacks();
        // Later steps expect no worn pack, as hands.unwear does (Player.EmptySlot, Player.cs:215).
        OnRestore(() =>
        {
            var p = Character.localCharacter != null ? Character.localCharacter.player : null;
            if (p != null && !p.backpackSlot.IsEmpty())
                p.EmptySlot(Optionable<byte>.Some(3));
        });
        yield return WearNew(prefab);
        if (!stepOk)
            yield break;
        OnRestore(ReleaseHead);
        var fails = new List<string>();
        var notes = new List<string>();
        foreach (bool b in new[] { false, true })
        {
            string side = Side(b);
            yield return GiveTo(b, compass);
            if (!stepOk)
                yield break;
            var home = VRInput.HeadPosition;
            var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
            var forward = level * Vector3.forward;
            ScriptHead(home, level);
            var rest = HandsNow();
            // vr.300's lever: about 0.12 m of debt, inside StanceWalk.Start (0.15 m), so the body stays ahead.
            var offset = level * Vector3.back * HeadForDebt(0.12f);
            yield return MoveHead(home, level, rest, Vector3.zero, offset, 0.6f);
            yield return Wait(1f);
            float Ahead() =>
                Vector3.Dot(forward, rig.Origin.InverseTransformVector(RigDriver.ChestFromView));
            float ahead1 = Ahead();
            if (ahead1 < 0.06f)
            {
                // Kept with the earlier hand's findings; the step still puts the head and back right below.
                fails.Add(
                    F(
                        $"setup ({side}): the drawn chest stood only {ahead1:0.000} m ahead of the view, so this proves nothing"
                    )
                );
                break;
            }

            // (a) and (b): the anchors where the tracked neck puts them, behind the eyes.
            var eyes = VRInput.HeadPosition;
            var neck = HeadNeck.Point(eyes.N(), VRInput.HeadRotation.N(), HeadNeck.Offset, 1f);
            var anchorNotes = new List<string>();
            for (int i = 0; i < inv.Count; i++)
            {
                if (inv.Slot(i).GameSlot != 3)
                    continue;
                var at = inv.Anchor(i);
                float off = Vector3.Distance(
                    at,
                    BodySlotLayout.Anchor(neck, inv.SlotYaw, inv.Slot(i)).U()
                );
                float behind = Vector3.Dot(forward, eyes - at);
                if (off > 0.005f)
                    fails.Add(
                        F(
                            $"{side}: shoulder anchor {i} {off:0.000} m off where the tracked neck puts it (0.005 m)"
                        )
                    );
                if (behind < 0.15f)
                    fails.Add(
                        F(
                            $"{side}: shoulder anchor {i} only {behind:0.000} m behind the eyes (0.15 m)"
                        )
                    );
                anchorNotes.Add(F($"anchor {i} {off:0.000} m off, {behind:0.000} m behind"));
            }

            // (c) A release at the throat answers no shoulder slot.
            yield return MoveTrack(b, eyes + forward * 0.02f + Vector3.down * 0.18f, 0.4f);
            yield return Wait(0.2f);
            float ahead2 = Ahead();
            int throat = -1;
            int stow = -1;
            int shoulder = -1;
            if (ahead2 < 0.06f)
            {
                fails.Add(
                    F(
                        $"setup ({side}): the body walked back to {ahead2:0.000} m ahead before the throat check"
                    )
                );
            }
            else
            {
                yield return ShotNow($"vr-442-throat-{side}");
                throat = inv.HeldSlot(c, b);
                stow = inv.StowTarget;
                if (IsShoulderSlot(inv, throat) || IsShoulderSlot(inv, stow))
                    fails.Add(
                        F(
                            $"{side}: a release at the throat answers shoulder slot {throat} (stow ghost {stow}) with the body {ahead2:0.000} m ahead"
                        )
                    );

                // (d) Control: over the player's own shoulder it still answers.
                int own = b ? inv.Count - 2 : inv.Count - 1;
                yield return MoveTo(b, () => rig.Origin.TransformPoint(inv.Anchor(own)), 0.5f);
                yield return Wait(0.2f);
                shoulder = inv.HeldSlot(c, b);
                if (!IsShoulderSlot(inv, shoulder))
                    fails.Add(
                        F(
                            $"{side}: a release on the shoulder anchor answers slot {shoulder}, not a shoulder slot"
                        )
                    );
            }
            notes.Add(
                F(
                    $"{side}: ahead {ahead1:0.000}/{ahead2:0.000} m, {string.Join(", ", anchorNotes)}, throat slot {throat} (stow {stow}), shoulder slot {shoulder}"
                )
            );

            // Back: the hand out of the slot first, then head and hands home together, then the Compass dropped.
            yield return MoveTrack(b, (b ? rest.Left : rest.Right) + offset, 0.4f);
            yield return MoveHead(home, level, rest, offset, Vector3.zero, 0.5f);
            yield return Wait(1f);
            yield return DropHeld();
            if (!stepOk)
                yield break;
            yield return OpenHands();
        }
        ReleaseHead();
        yield return ClearBack();
        stepNote = string.Join("; ", notes);
        if (fails.Count > 0)
            Fail(string.Join("; ", fails));
    }

    /// <summary>Slot <paramref name="i"/> is a shoulder (pack) anchor, game slot 3.</summary>
    static bool IsShoulderSlot(BodyInventory inv, int i) =>
        i >= 0 && i < inv.Count && inv.Slot(i).GameSlot == 3;
}
