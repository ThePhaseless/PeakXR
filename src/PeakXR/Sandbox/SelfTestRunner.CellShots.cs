using System.Collections;
using PeakXR.Core;
using PeakXR.Inventory;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>ui.07c: close-ups of the belt's slot cells, for a before/after comparison of how they are drawn (#302).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// An Apple and Bandages in game slots 0 and 1, slot 2 empty: each belt cell from 0.2 m
    /// (<c>ui-07c-rest-&lt;slot&gt;</c>), the belt from 0.45 m (<c>ui-07c-belt</c>), then slot 0 selected from 0.2 m
    /// (<c>ui-07c-selected</c>). It notes each cell's item and drawn colours and judges nothing; it uses only what
    /// every build has, so the same step runs on a build before the change.
    /// </summary>
    IEnumerator CellShotsStep(string id)
    {
        if (filter == null || !filter.Matches(id))
        {
            stepSkip =
                $"runs only when chosen by name ({SelfTestFeature.OnlyFlag} ...,{id}): pictures for a comparison, it judges nothing";
            yield break;
        }
        if (!SlotGhosts.Showing)
        {
            stepSkip = "belt not showing";
            yield break;
        }
        var c = Character.localCharacter;
        var apple = FindItem(SandboxActions.Items, "Apple");
        var bandages = FindItem(SandboxActions.Items, "Bandages");
        if (apple == null || bandages == null)
        {
            stepSkip = $"{(apple == null ? "Apple" : "Bandages")} missing from the database";
            yield break;
        }
        // Unequip first: EmptyHotbar does nothing while an item is in hand.
        OnRestore(() =>
        {
            if (c.data.currentItem != null)
                c.refs.items.EquipSlot(Optionable<byte>.None);
            EmptyHotbar(c);
        });
        EmptyHotbar(c);
        foreach (var item in new[] { apple, bandages })
        {
            if (!c.player.AddItem(item.itemID, null, out var slot) || slot == null)
            {
                Fail($"no free slot for the {item.name}");
                yield break;
            }
        }
        var inv = BodyInventory.Instance;
        string note = "";
        string Cell(int i)
        {
            var slot = c.player.GetItemSlot(inv.Slot(i).GameSlot);
            string held = slot == null || slot.IsEmpty() ? "empty" : slot.prefab.name;
            return SlotGhosts.CellDrawn(i, out var frame, out var backing)
                ? F($"slot {i} ({held}): frame {frame}, backing {backing}; ")
                : F($"slot {i} ({held}): no game cell drawn; ");
        }

        yield return HandsAside();
        // A slot with a uses ring draws no cell, so any slot's will do.
        yield return Until(
            () =>
                SlotGhosts.CellDrawn(0, out _, out _)
                || SlotGhosts.CellDrawn(1, out _, out _)
                || SlotGhosts.CellDrawn(2, out _, out _),
            3f,
            "belt cells not drawn"
        );
        if (!stepOk)
            yield break;
        for (int i = 0; i < BodySlotLayout.MaxHotbar; i++)
        {
            var at = SlotGhosts.Drawn(i);
            if (at == null)
                continue;
            note += "rest " + Cell(i);
            yield return ShotAt($"ui-07c-rest-{i}", at.position, 0.2f);
        }
        var middle = SlotGhosts.Drawn(1);
        if (middle != null)
            yield return ShotAt("ui-07c-belt", middle.position, 0.45f);

        // The body slot that shows game slot 0, as SlotGhosts.Pose reads it.
        int sel = -1;
        for (int i = 0; i < inv.Count; i++)
        {
            if (inv.Slot(i).GameSlot == 0)
            {
                sel = i;
                break;
            }
        }
        if (sel < 0 || SlotGhosts.Drawn(sel) == null)
            note += "no drawn body slot shows game slot 0: selected shot skipped";
        else
        {
            c.refs.items.EquipSlot(Optionable<byte>.Some(0));
            yield return Wait(1f);
            var at = SlotGhosts.Drawn(sel);
            if (at != null)
            {
                note += "selected " + Cell(sel);
                yield return ShotAt("ui-07c-selected", at.position, 0.2f);
            }
            else
                note += "selected slot hidden once equipped: selected shot skipped";
            c.refs.items.EquipSlot(Optionable<byte>.None);
            yield return Wait(0.3f);
        }
        EmptyHotbar(c);
        EndHands();
        stepNote = note;
    }
}
