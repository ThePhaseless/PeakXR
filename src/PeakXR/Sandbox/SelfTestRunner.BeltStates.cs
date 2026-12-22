using System.Collections;
using System.Collections.Generic;
using BepInEx.Configuration;
using PeakXR.Core;
using PeakXR.Inventory;
using PeakXR.UI.Common;
using PeakXR.VR;
using UnityEngine;
using Zorro.Core;

namespace PeakXR.Sandbox;

/// <summary>
/// <c>vr.670-belt-states</c> (#444, #445, #464): the owner's drawing of the belt, state by state and with either hand: a
/// Compass, a gap, an Apple and a worn Backpack. Every cell is checked twice, as its materials say and as the eye gets
/// it: a sheet of known brightness goes behind the cells, so what a cell lets through tells its fill, whatever the
/// beach looks like there. On bright, middle and dark ground a white cell must also stand out from a grey one.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The positions of the drawing's scene, from the left.</summary>
    const int CompassAt = 0;
    const int GapAt = 1;
    const int AppleAt = 2;

    /// <summary>How far behind its cell a ground sheet stands (m).</summary>
    const float GroundBehind = 0.03f;

    /// <summary>The grounds' luminance: snow, rock, shadow (Core <c>SlotCellTests</c> holds the grey to the same).</summary>
    static readonly float[] BeltGrounds = { SlotCell.BrightGround, 0.3f, 0.03f };

    /// <summary>Darkest a white cell reads on the darkest ground: its tile alone gives 0.5, a grey one is 0.13.</summary>
    const float WhiteLeast = 0.3f;

    /// <summary>Most a grey cell, which is opaque, changes from bright ground to dark. An empty one lets half through and
    /// changes by 0.4.</summary>
    const float GreyMost = 0.05f;

    readonly List<string> beltStateNotes = new();

    /// <summary>One sheet per cell: the three item positions, then the pack's.</summary>
    readonly GameObject[] groundSheets = new GameObject[BodySlotLayout.MaxHotbar + 1];
    Material groundMaterial;

    /// <summary>The Apple's white cell on each ground, read with both hands aside.</summary>
    readonly float[] whiteOn = new float[3];

    IEnumerator BeltStatesStep()
    {
        var inv = BodyInventory.Instance;
        if (!inv.Valid || !SlotGhosts.Showing || !PackHold.PanelOn)
        {
            stepSkip = "body slots, the slot ghosts or Inventory.PackPanel off";
            yield break;
        }
        var compass = FindItem(SandboxActions.Items, "Compass");
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var filler = FindItem(SandboxActions.Items, "Bandages");
        var pack = PackPrefab(BackpackSlot.BackpackType.Backpack);
        if (
            compass == null
            || apple == null
            || filler == null
            || pack == null
            || !Plugin.Settings.TryGetEntry("Inventory", "BackpackSlot", out ConfigEntry<bool> slot)
            || !Plugin.Settings.TryGetEntry("UI", "ButtonLabels", out ConfigEntry<bool> labels)
            || !Plugin.Settings.TryGetEntry<string>("Input", "DominantHand", out var dominant)
        )
        {
            Fail(
                "needs a Compass, an Apple, Bandages, a Backpack and the BackpackSlot, ButtonLabels and DominantHand settings"
            );
            yield break;
        }
        bool slotWas = slot.Value;
        bool labelsWere = labels.Value;
        string handWas = dominant.Value;
        OnRestore(() =>
        {
            slot.Value = slotWas;
            labels.Value = labelsWere;
            dominant.Value = handWas;
            foreach (var sheet in groundSheets)
                Destroy(sheet);
            Destroy(groundMaterial);
        });
        slot.Value = true;
        // A drawn item's hints and their see-through controller cross the cells whose colour is measured.
        labels.Value = false;
        MakeGroundSheets();
        beltStateNotes.Clear();
        try
        {
            foreach (bool left in new[] { false, true })
            {
                // The pack's slot is on the main hand's side.
                dominant.Value = left ? "Left" : "Right";
                yield return Frames(3);
                if (VRInput.LeftHanded != left)
                {
                    Fail($"Input.DominantHand {dominant.Value} did not make that the main hand");
                    yield break;
                }
                var cases = new[]
                {
                    ItemStates(left, pack, compass, apple),
                    PackStates(left, pack, compass, apple),
                    StashState(left, pack, compass, apple),
                    FullState(left, pack, compass, apple, filler),
                };
                foreach (var body in cases)
                {
                    yield return body;
                    if (!stepOk)
                        yield break;
                }
            }
            yield return ClearBack();
        }
        finally
        {
            Note(string.Join("; ", beltStateNotes));
        }
    }

    // ---------------------------------------------------------------- the ten states

    /// <summary>The scene of the drawing with both hands aside. With <paramref name="filler"/> it takes the gap and the
    /// Apple's place, so the belt is full.</summary>
    IEnumerator DrawnBelt(
        bool left,
        Backpack pack,
        Item compass,
        Item apple,
        string label,
        Item filler = null
    )
    {
        var c = Character.localCharacter;
        yield return PackCaseStart(left, pack, label);
        if (!stepOk)
            yield break;
        // The game fills its first empty slot, so the gap is made after.
        c.player.AddItem(compass.itemID, null, out _);
        c.player.AddItem((filler != null ? filler : apple).itemID, null, out _);
        c.player.AddItem((filler != null ? filler : apple).itemID, null, out _);
        if (filler == null)
            c.player.EmptySlot(Optionable<byte>.Some(GapAt));
        yield return CaseHandsAside();
        yield return Frames(2);
        yield return stowEndOfFrame;
    }

    /// <summary>States 1 to 6: all put away; an empty hand over the Apple; the Apple out; then over the gap, over its own
    /// place and over the Compass.</summary>
    IEnumerator ItemStates(bool left, Backpack pack, Item compass, Item apple)
    {
        string label = Side(left) + " item";
        var scene = new[] { compass, null, apple };
        const CellFill none = CellFill.None,
            white = CellFill.Out,
            grey = CellFill.Acts;
        yield return DrawnBelt(left, pack, compass, apple, label);
        if (!stepOk)
            yield break;
        yield return BeltState("1-put-away", left, new[] { none, none, none, none }, scene);
        if (!stepOk)
            yield break;

        yield return EnterSlot(left, AppleAt, label);
        if (!stepOk)
            yield break;
        yield return BeltState(
            "2-hand-over-item",
            left,
            new[] { none, none, grey, none },
            scene,
            AppleAt
        );
        if (!stepOk)
            yield break;

        yield return DrawAtPosition(left, AppleAt, apple, label);
        if (!stepOk)
            yield break;
        yield return CaseHandsAside();
        yield return BeltState(
            "3-item-out",
            left,
            new[] { none, none, white, none },
            scene,
            AppleAt
        );
        for (int g = 0; stepOk && g < BeltGrounds.Length; g++)
            whiteOn[g] = BandOn(BeltGrounds[g], AppleAt);
        if (!stepOk)
            yield break;

        yield return EnterSlot(left, GapAt, label);
        if (!stepOk)
            yield break;
        yield return BeltState(
            "4-item-over-gap",
            left,
            new[] { none, grey, white, none },
            new[] { compass, apple, apple },
            GapAt
        );
        if (!stepOk)
            yield break;
        yield return GreyOnGrounds(left);
        if (!stepOk)
            yield break;

        yield return EnterSlot(left, AppleAt, label);
        if (!stepOk)
            yield break;
        yield return BeltState(
            "5-item-over-own-place",
            left,
            new[] { none, none, grey, none },
            scene,
            AppleAt
        );
        if (!stepOk)
            yield break;

        yield return EnterSlot(left, CompassAt, label);
        if (!stepOk)
            yield break;
        yield return BeltState(
            "6-item-over-item",
            left,
            new[] { grey, none, grey, none },
            new[] { apple, null, compass },
            CompassAt
        );
    }

    /// <summary>States 7 and 8: an empty hand over the pack; the pack in the hand, then over its slot again.</summary>
    IEnumerator PackStates(bool left, Backpack pack, Item compass, Item apple)
    {
        string label = Side(left) + " pack";
        var scene = new[] { compass, null, apple };
        const CellFill none = CellFill.None;
        yield return DrawnBelt(left, pack, compass, apple, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        yield return BeltState(
            "7-hand-over-pack",
            left,
            new[] { none, none, none, CellFill.Acts },
            scene,
            slot
        );
        if (!stepOk)
            yield break;
        yield return TakeAtBelt(left, label);
        if (!stepOk)
            yield break;
        yield return CaseHandsAside();
        yield return stowEndOfFrame;
        yield return BeltState("8-pack-out", left, new[] { none, none, none, CellFill.Out }, scene);
        if (!stepOk)
            yield break;
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        yield return BeltState(
            "8-pack-over-its-slot",
            left,
            new[] { none, none, none, CellFill.Acts },
            scene,
            slot
        );
    }

    /// <summary>State 9: the Apple over the pack, small on its cell.</summary>
    IEnumerator StashState(bool left, Backpack pack, Item compass, Item apple)
    {
        string label = Side(left) + " item over the pack";
        yield return DrawnBelt(left, pack, compass, apple, label);
        if (!stepOk)
            yield break;
        yield return DrawAtPosition(left, AppleAt, apple, label);
        if (!stepOk)
            yield break;
        int slot = BeltPackSlot();
        yield return EnterSlot(left, slot, label);
        if (!stepOk)
            yield break;
        yield return BeltState(
            "9-item-over-pack",
            left,
            new[] { CellFill.None, CellFill.None, CellFill.Out, CellFill.Acts },
            new[] { compass, null, apple },
            slot,
            badge: apple
        );
    }

    /// <summary>State 10: the belt is full and the Apple in hand has no place on it.</summary>
    IEnumerator FullState(bool left, Backpack pack, Item compass, Item apple, Item filler)
    {
        string label = Side(left) + " belt full";
        yield return DrawnBelt(left, pack, compass, apple, label, filler);
        if (!stepOk)
            yield break;
        yield return GiveTo(left, apple);
        if (!stepOk)
            yield break;
        yield return EnterSlot(left, GapAt, label);
        if (!stepOk)
            yield break;
        yield return BeltState(
            "10-belt-full",
            left,
            new CellFill[4],
            new[] { compass, filler, filler },
            GapAt,
            red: true
        );
    }

    // ---------------------------------------------------------------- the checks

    /// <summary>
    /// Fails unless the four cells (<paramref name="fills"/>: the item positions, then the pack's) have these fills, the
    /// icons in <paramref name="icons"/>, a frame that is red on the item positions exactly when <paramref name="red"/>,
    /// and the badge given; first from the materials, then from the pixels over a bright and a dark sheet. A cell faded
    /// behind an arm has no pixels to judge and is left out, <paramref name="whole"/>, the state's own cell, never.
    /// </summary>
    IEnumerator BeltState(
        string state,
        bool left,
        CellFill[] fills,
        Item[] icons,
        int whole = -1,
        Item badge = null,
        bool red = false
    )
    {
        string label = $"{Side(left)} {state}";
        if (whole >= 0)
            yield return WaitFor(() => SlotGhosts.Cover(whole) >= 1f, 2f);
        yield return stowEndOfFrame;
        ExpectPackCell(label, fills[BodySlotLayout.MaxHotbar], badge);
        ExpectRed(label, red);
        for (int i = 0; stepOk && i < BodySlotLayout.MaxHotbar; i++)
        {
            bool white = SlotGhosts.TileShown(i),
                grey = SlotGhosts.GreyShown(i);
            if (!SlotGhosts.CellDrawn(i, out _, out _))
                Fail($"{label}: position {i} is not drawn as the game's cell");
            else if (white != (fills[i] == CellFill.Out) || grey != (fills[i] == CellFill.Acts))
                Fail($"{label}: position {i} is white {white}, grey {grey}, want {fills[i]}");
            else if (icons[i] != null)
                ExpectIcon(label, i, icons[i]);
            else if (SlotGhosts.IconShown(i) != null)
                Fail($"{label}: position {i} shows the icon {IconNote(i)}, want none");
        }
        if (stepOk && whole >= 0 && SlotGhosts.Cover(whole) < 1f)
            Fail(
                F(
                    $"{label}: slot {whole} is faded to {SlotGhosts.Cover(whole):0.00} behind {SlotGhosts.CoveredBy(whole)}"
                )
            );
        if (!stepOk)
            yield break;

        var read = new List<string>();
        for (int k = 0; stepOk && k < fills.Length; k++)
        {
            int i = GroundCell(k);
            if (SlotGhosts.Cover(i) < 1f)
            {
                read.Add("faded");
                continue;
            }
            float bright = BandOn(BeltGrounds[0], i),
                dark = BandOn(BeltGrounds[^1], i);
            if (!stepOk)
                yield break;
            var seen =
                dark >= WhiteLeast ? CellFill.Out
                : Mathf.Abs(bright - dark) <= GreyMost ? CellFill.Acts
                : CellFill.None;
            read.Add(F($"{bright:0.00}/{dark:0.00}"));
            if (seen != fills[k])
                Fail(
                    F(
                        $"{label}: slot {i} looks {seen} (luminance {bright:0.000} on bright ground, {dark:0.000} on dark), want {fills[k]}"
                    )
                );
        }
        beltStateNotes.Add($"{label} {string.Join(" ", read)}");
        if (stepOk)
            yield return ShotAt(
                $"vr-670-{state}-{Side(left)}",
                PositionWorld(NearPosition(VRInput.LeftHanded))
            );
    }

    /// <summary>State 4 on each ground: the Apple's white cell against the grey gap, with a picture. When the arm fades the
    /// white cell, it counts as read in state 3.</summary>
    IEnumerator GreyOnGrounds(bool left)
    {
        var ratios = new List<string>();
        for (int g = 0; g < BeltGrounds.Length; g++)
        {
            bool whole = SlotGhosts.Cover(AppleAt) >= 1f;
            float white = whole ? BandOn(BeltGrounds[g], AppleAt) : whiteOn[g];
            float grey = BandOn(BeltGrounds[g], GapAt);
            if (!stepOk)
                yield break;
            float ratio = Contrast.Ratio(white, grey);
            ratios.Add(
                F($"{BeltGrounds[g]:0.00} {ratio:0.00}:1{(whole ? "" : " (white read in 3)")}")
            );
            if (white < grey || ratio < Contrast.MinPart)
                Fail(
                    F(
                        $"{Side(left)} on ground {BeltGrounds[g]:0.00}: white (luminance {white:0.000}) reads {ratio:0.00}:1 against grey ({grey:0.000}), want {Contrast.MinPart:0}:1"
                    )
                );
            ShowGround(BeltGrounds[g]);
            yield return ShotAt(
                F($"vr-670-4-ground-{BeltGrounds[g]:0.00}-{Side(left)}"),
                PositionWorld(GapAt)
            );
            HideGround();
            yield return stowEndOfFrame;
        }
        beltStateNotes.Add($"{Side(left)} white to grey on ground {string.Join(", ", ratios)}");
    }

    // ---------------------------------------------------------------- the ground sheets

    /// <summary>The body slot of ground sheet <paramref name="k"/>'s cell.</summary>
    static int GroundCell(int k) => k < BodySlotLayout.MaxHotbar ? k : BeltPackSlot();

    /// <summary>Over the hands and the body, which stand behind some cells too, and under every layer of the cells (the
    /// backing is at <c>HandUi - 2</c>).</summary>
    void MakeGroundSheets()
    {
        groundMaterial = UIMaterials.Create(Color.black, true, 3000);
        for (int k = 0; k < groundSheets.Length; k++)
        {
            var sheet = groundSheets[k] = GameObject.CreatePrimitive(PrimitiveType.Quad);
            sheet.name = "PeakXR.SelfTest.Ground";
            Strip<Collider>(sheet);
            var renderer = sheet.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = groundMaterial;
            renderer.sortingOrder = DrawOrder.HandUi - 3;
            sheet.SetActive(false);
        }
    }

    /// <summary>Ground of this luminance behind every cell, where the cells are drawn now.</summary>
    void ShowGround(float luminance)
    {
        float g = Mathf.LinearToGammaSpace(luminance);
        groundMaterial.color = new Color(g, g, g, 1f);
        for (int k = 0; k < groundSheets.Length; k++)
        {
            var cell = SlotGhosts.Drawn(GroundCell(k));
            var sheet = groundSheets[k].transform;
            groundSheets[k].SetActive(cell != null);
            if (cell == null)
                continue;
            // A quad faces back along its forward, so behind is ahead.
            sheet.SetPositionAndRotation(
                cell.position + cell.forward * GroundBehind,
                cell.rotation
            );
            sheet.localScale = cell.lossyScale;
        }
    }

    void HideGround()
    {
        foreach (var sheet in groundSheets)
            sheet.SetActive(false);
    }

    /// <summary><see cref="CellBand"/> of slot <paramref name="i"/> with ground of this luminance behind the cells.</summary>
    float BandOn(float luminance, int i)
    {
        ShowGround(luminance);
        try
        {
            return CellBand(i);
        }
        finally
        {
            HideGround();
        }
    }
}
