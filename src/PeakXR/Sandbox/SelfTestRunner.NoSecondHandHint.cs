using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact.Physical;
using PeakXR.Inventory;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.14g: no second-hand hint while the held item is busy, or wants no second hand.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Seconds a launcher's ring may take to fade once it is at the slot or the fire.</summary>
    const float SecondHintFade = 0.4f;

    /// <summary>
    /// vr.14g, with <c>UI.ActionHints</c> on (put back after): the free hand 0.20 m from the held item's second grip, and
    /// neither the ring nor slot <see cref="HintSlot.SecondGrip"/> shows while an Apple is eaten at the mouth, a Bandage is
    /// pressed to the free forearm, an Apple is at its belt slot, a RescueHook is at its slot, or an Apple and a ChainShooter
    /// are in a campfire's cook column. Each launcher shows both in the plain hold first, so its silence is the place's
    /// doing.
    /// The fire is left as found.
    /// </summary>
    IEnumerator NoSecondHandHintStep()
    {
        var c = Character.localCharacter;
        var hints = AffordanceFeature.ActionHints;
        var inv = BodyInventory.Instance;
        var fire = Nearest<Campfire>(c.Center, f => f.state != Campfire.FireState.Spent);
        if (!Affordance.Enabled || hints == null || !inv.Valid || fire == null)
        {
            stepSkip = fire == null ? "no campfire loaded" : "ui.affordance or the body slots off";
            yield break;
        }
        bool wasHints = hints.Value;
        OnRestore(() => hints.Value = wasHints);
        hints.Value = true;
        var apple = FindItem(SandboxActions.Items, AppleFragment);
        var hook = FindItem(SandboxActions.Items, TwoHandLauncher);
        var fails = new List<string>();
        var notes = new List<string>();

        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        yield return NoHintWhile(
            "Apple at the mouth",
            left =>
                Toward(
                    left,
                    MouthGesture
                        .MouthPoint(
                            VRInput.HeadPosition.N(),
                            VRInput.HeadRotation.N(),
                            MouthGesture.DefaultOffset
                        )
                        .U()
                ),
            () => HeldItem().castProgress > 0.1f,
            0f,
            true,
            fails,
            notes
        );
        yield return LowerAndRelease();

        yield return GiveAndHold(FindItem(SandboxActions.Items, "Bandage"));
        if (!stepOk)
            yield break;
        // The free arm out in front, its forearm behind the hand, as vr.22b holds it.
        HeadFrame(out var head, out var forward, out _);
        var arm = head + forward * 0.6f + Vector3.down * 0.35f;
        bool free = !LocalHold.ItemInLeftHand;
        yield return MoveTrack(free, arm, 0.4f);
        Script(free).Rotation = HandLook(forward, Vector3.up);
        yield return NoHintWhile(
            "Bandage on the forearm",
            left => Toward(left, arm - forward * 0.17f),
            () => HeldItem().castProgress > 0.1f,
            0f,
            false,
            fails,
            notes
        );
        FreeTurn(free);
        yield return LowerAndRelease();

        yield return GiveAndHold(apple);
        if (!stepOk)
            yield break;
        yield return AtOwnSlot("Apple at its slot", 0f, fails, notes);
        yield return LowerAndRelease();

        yield return GiveAndHold(hook);
        if (!stepOk)
            yield break;
        yield return PlainHoldShowsHint(fails, notes);
        yield return AtOwnSlot("RescueHook at its slot", SecondHintFade, fails, notes);
        yield return LowerAndRelease();

        // Over the fire not the hook: the game reads its middle at its claw (Item.mainRenderer, Item.cs:510), 0.9 m ahead of
        // the fist, out of the column within an arm's reach. This launcher's is near the fist, and it asks for the second
        // hand the same, shown here away from the fire.
        var launcher = FindItem(SandboxActions.Items, "ChainShooter");
        yield return GiveAndHold(launcher);
        if (!stepOk)
            yield break;
        yield return PlainHoldShowsHint(fails, notes);
        yield return LowerAndRelease();

        var fireBase = ItemGestures.FireBase(fire);
        yield return ApproachFire(fireBase);
        foreach (var prefab in new[] { apple, launcher })
        {
            yield return GiveAndHold(prefab);
            if (!stepOk)
                yield break;
            bool itemLeft = LocalHold.ItemInLeftHand;
            // One turn all the way: SetHand aims a moving hand away from the head, and that swings the item off the path
            // measured here.
            HeadFrame(out _, out var ahead, out _);
            HoldTurn(itemLeft, HandLook(ahead, Vector3.up));
            yield return Wait(EquipWeldSettle);
            var middle = HeldItem().Center();
            var hand =
                VRRig.Instance.Hand(itemLeft).position
                + HeatZone.Nearest(middle.N(), fireBase.N(), 0.3f, 0.85f, 0.85f).U()
                - middle;
            yield return StoopOver(hand, 0.6f);
            nextFireTrace = 0f;
            yield return NoHintWhile(
                prefab.name + " in the cook column",
                left =>
                {
                    Toward(left, VRRig.Instance.Origin.InverseTransformPoint(hand));
                    HoldInReach(left);
                },
                () => FireGestures.InCookColumn(HeldItem().Center()),
                prefab == launcher ? SecondHintFade : 0f,
                true,
                fails,
                notes,
                () => FireTrace("vr.14g", HeldItem().Center(), fireBase, itemLeft)
            );
            FreeTurn(itemLeft);
            yield return LowerAndRelease();
        }
        Conclude(fails, notes);
    }

    /// <summary>One frame of a 1.5 m/s approach to a tracking-space point.</summary>
    void Toward(bool left, Vector3 tracking) =>
        SetHand(
            left,
            HandScript
                .Approach(Script(left).Position.N(), tracking.N(), 1.5f, Time.unscaledDeltaTime)
                .U()
        );

    /// <summary>Both hands down at the sides, then the item let go, so the drop is no use, stow or hand-over.</summary>
    IEnumerator LowerAndRelease()
    {
        HeadFrame(out var head, out var forward, out var right);
        var low = head + forward * 0.3f + Vector3.down * 0.3f;
        yield return MoveTrack(true, low - right * 0.35f, 0.3f);
        yield return MoveTrack(false, low + right * 0.35f, 0.3f);
        yield return ReleaseHeld();
    }

    /// <summary>World point 0.20 m from the held item's second grip, on the free hand's side.</summary>
    static Vector3 BesideSecondGrip(ItemHoldInfo info, Item item, bool left)
    {
        var rig = VRRig.Instance;
        if (!info.SecondSpotWorld(left, rig.Hand(!left).position, out var spot))
            spot = item.Center();
        return spot + rig.Head.right * (left ? 0.2f : -0.2f);
    }

    /// <summary>The control: the launcher in the plain hold asks for the free hand beside its grip.</summary>
    IEnumerator PlainHoldShowsHint(List<string> fails, List<string> notes)
    {
        bool left = LocalHold.ItemInLeftHand;
        var item = HeldItem();
        var info = new ItemHoldInfo();
        info.Bind(item);
        yield return GripTo(left, 1f, 0.1f);
        yield return HoldNaturally(left);
        yield return MoveTo(!left, () => BesideSecondGrip(info, item, left), 0.3f);
        yield return Wait(0.5f);
        string text = SecondGripText();
        bool ring = AffordanceRuntime.GripRingDrawn(!left, out _, out _);
        notes.Add($"{item.name} in the plain hold: ring {ring}, plate '{text ?? "none"}'");
        if (!ring || text == null)
            fails.Add("setup did not hold: " + notes[^1]);
    }

    IEnumerator AtOwnSlot(string what, float settle, List<string> fails, List<string> notes)
    {
        var c = Character.localCharacter;
        var inv = BodyInventory.Instance;
        var selected = c.refs.items.currentSelectedSlot;
        int slot = -1;
        for (int i = 0; selected.IsSome && i < inv.Count; i++)
            if (inv.Slot(i).GameSlot == selected.Value)
                slot = i;
        if (slot < 0)
        {
            fails.Add($"setup did not hold: {what}: no body slot for the selected hotbar slot");
            yield break;
        }
        yield return NoHintWhile(
            what,
            left => Toward(left, inv.Anchor(slot)),
            () => inv.TakesHeld(c, LocalHold.ItemInLeftHand),
            settle,
            true,
            fails,
            notes
        );
    }

    /// <summary>
    /// <paramref name="carry"/> moves the holding hand each frame, until <paramref name="there"/> has held for
    /// <paramref name="settle"/> s and 0.6 s more. With no settle time the hint may not show on the way either. With
    /// <paramref name="placeFree"/> the free hand keeps beside the second grip; either way it must come inside the ring's
    /// range there, or the silence proves nothing.
    /// </summary>
    IEnumerator NoHintWhile(
        string what,
        Action<bool> carry,
        Func<bool> there,
        float settle,
        bool placeFree,
        List<string> fails,
        List<string> notes,
        Func<string> where = null
    )
    {
        bool left = LocalHold.ItemInLeftHand;
        var item = HeldItem();
        var rig = VRRig.Instance;
        var info = new ItemHoldInfo();
        info.Bind(item);
        yield return GripTo(!left, 0f, 0.05f);
        yield return GripTo(left, 1f, 0.1f);
        float since = float.NaN;
        float nearest = float.PositiveInfinity;
        int judged = 0;
        string shown = null,
            spotted = null;
        for (float end = Now + 6f; Now < end && !(Now - since > settle + 0.6f); )
        {
            carry(left);
            if (placeFree)
                SetHand(
                    !left,
                    rig.Origin.InverseTransformPoint(BesideSecondGrip(info, item, left))
                );
            yield return null;
            // Eaten or used up: what was judged stands.
            if (item == null || HeldItem() != item)
                break;
            spotted = where?.Invoke();
            if (!there())
                since = float.NaN;
            else if (float.IsNaN(since))
                since = Now;
            bool settled = Now - since >= settle;
            if (settled)
            {
                judged++;
                var hand = rig.Hand(!left).position;
                if (!info.SecondSpotWorld(left, hand, out var spot))
                    spot = item.Center();
                nearest = Mathf.Min(nearest, Vector3.Distance(hand, spot));
            }
            if (settled || settle <= 0f)
            {
                if (SecondGripText() is { } text)
                    shown = $"plate '{text}'";
                else if (AffordanceRuntime.GripRingDrawn(!left, out _, out _))
                    shown = "the ring";
            }
        }
        string line = F(
            $"{what}: {judged} frames there, free hand {nearest:0.00} m from the second grip, shown {shown ?? "nothing"}"
        );
        if (spotted != null)
            line += "; " + spotted;
        Plugin.Log.LogInfo("[selftest] vr.14g " + line);
        notes.Add(line);
        if (shown != null)
            fails.Add(line);
        else if (judged == 0 || nearest > SecondGripRing.ShowWithin)
            fails.Add("setup did not hold: " + line);
    }
}
