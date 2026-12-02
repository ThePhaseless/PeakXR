using System.Collections;
using System.Collections.Generic;
using PeakXR.Inventory;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// Issue #14 steps: letting a held item go into a backpack on the ground (vr.284), now through its backpack wheel
/// (#257), and the pointing helper other pack steps share. vr.283 (feed a friend) and vr.285 (stash into a friend's
/// pack) are retired: the single-player script runs offline only and has no second player; the two-client checkpoints
/// <c>feed</c> and <c>vr.330-pack-stash</c> cover them.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.284, in each hand: an Apple in hand, the same hand pointed at a Backpack on the ground 1.2 m ahead opens its
    /// wheel, drawn as vanilla's (<see cref="WheelShows"/>); its laser on pocket 1 and a slow release put the Apple there (<c>Backpack.Stash</c>, Backpack.cs:119),
    /// the pocket the laser showed (#105), not in hand nor on the ground. In the left pass the right hand rests where it
    /// may arm on the pack first; the left hand must still own the panel, as the newest hand to arm.
    /// </summary>
    IEnumerator GroundPackStashStep()
    {
        var c = Character.localCharacter;
        var packPrefab = PackPrefab(BackpackSlot.BackpackType.Backpack);
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        if (packPrefab == null || apple == null)
        {
            Fail("needs a Backpack and an Apple item");
            yield break;
        }
        if (!PackHold.PanelOn)
        {
            stepSkip = "Inventory.PackPanel off";
            yield break;
        }
        var rig = VRRig.Instance;
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no open ground to drop the pack on in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.5f);
        const int pointed = Inventory.PackPanel.PointedPanel;
        string note = "";
        foreach (bool left in new[] { true, false })
        {
            // The left pass leaves the right hand at its rest, where it arms on the pack ahead and may open the panel
            // first: the left hand pointing must still take it, as the newest hand to arm (#257).
            if (left)
                yield return StandUp(false);
            var pack = SpawnPack(packPrefab, 1.2f);
            if (pack == null)
                yield break;
            yield return Wait(0.8f);
            yield return GiveTo(left, apple);
            if (!stepOk)
                yield break;
            bool restOwned = Panels.PointHand == 1 && ReferenceEquals(Panels.PointedPack, pack);
            yield return PointAtPack(left, () => pack.Center(), pack, park: !left);
            if (!stepOk)
                yield break;
            yield return AimRow(left, pointed, 1, RowAct.Put);
            if (!stepOk)
                yield break;
            var wheelFails = new List<string>();
            string wheel = WheelShows(pointed, wheelFails);
            if (wheelFails.Count > 0)
            {
                Fail(string.Join("; ", wheelFails));
                yield break;
            }
            yield return ShotAt($"vr-284-ground-pack-stash-{Side(left)}", pack.Center(), 1f);
            yield return ReleaseOnRow(left, pointed, 1);
            yield return UntilPack(
                () => HeldItem() == null,
                2f,
                "the Apple stayed in hand on release"
            );
            if (!stepOk)
                yield break;
            yield return Wait(0.3f);
            int at = PocketOf(pack.GetData<BackpackData>(DataEntryKey.BackpackData), apple.itemID);
            if (at != 1)
            {
                Fail(
                    at < 0
                        ? "the Apple is not in the pack: " + PackNote()
                        : $"the laser was on pocket 1 and the Apple went into pocket {at}"
                );
                yield break;
            }
            note +=
                $"{Side(left)}: put into pocket 1 of the ground pack, the one the laser showed{(left ? $", the right hand at rest {(restOwned ? "owned the panel first" : "did not open it")}, the left took it" : "")}, {wheel}; ";
        }
        stepNote = note.TrimEnd(' ', ';');
    }

    /// <summary>The scripted hand on the eye's line to <paramref name="world"/>, <paramref name="reach"/> m out and
    /// turned <paramref name="offYaw"/> degrees about the eye, so it aims along that line (a scripted hand aims along
    /// its fingers). A panel near the hand needs a short <paramref name="reach"/>, so the ray starts in front of it.</summary>
    void PointAt(bool left, Vector3 world, float offYaw = 0f, float reach = 0.55f)
    {
        var head = VRInput.HeadPosition;
        var to = VRRig.Instance.Origin.InverseTransformPoint(world) - head;
        SetHand(left, head + Quaternion.Euler(0f, offYaw, 0f) * to.normalized * reach);
    }
}
