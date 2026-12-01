using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.597: the launchers' fore-grip lines (Core <see cref="ForeGrip"/>), where the free hand takes the barrel
/// as on a rifle's fore-end, in each hand.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.597: each launcher of <see cref="ForeGrip"/> held naturally in the right hand, then the left, with
    /// <c>Interaction.RequireTwoHands</c> and <c>UI.ActionHints</c> on (put back after). Its second-grip segment is that
    /// hand's fore line (ItemHoldInfo.SecondLineHold), at least <see cref="TwoHandPose.LineMinLength"/> long, both ends at
    /// or behind the muzzle. The free hand 0.20 m from the line's middle shows the ring within
    /// <see cref="RingSpotSlack"/> of the line (the ring marks PhysicalInteraction.SecondGripSpot); closing there joins
    /// (<see cref="LocalHold.TwoHand"/>); a TwoHanded launcher's trigger, pressed only until it reaches the game, is then
    /// not refused as NeedsTwoHands. Let go, a hand closing at the old <c>Hand_L</c> (<c>ItemHoldInfo.SecondGrip</c>)
    /// joins too, through the item's surface. Shot joined per launcher and hand. The drawn support hand is not judged:
    /// the two-hand launcher pose keeps it at its controller (GripMath.TwoHandAim).
    /// </summary>
    IEnumerator ForeGripStep()
    {
        var twoHands = InteractConfig.Instance.RequireTwoHandsEntry;
        if (twoHands == null)
        {
            stepSkip = "interact.physical not bound";
            yield break;
        }
        bool wasTwoHands = twoHands.Value;
        OnRestore(() => twoHands.Value = wasTwoHands);
        twoHands.Value = true;
        var hints = AffordanceFeature.ActionHints;
        bool ring = Affordance.Enabled && hints != null;
        if (ring)
        {
            bool wasHints = hints.Value;
            OnRestore(() => hints.Value = wasHints);
            hints.Value = true;
        }
        var all = new List<Item>(SandboxActions.Items);
        var notes = new List<string>();
        var failures = new List<string>();
        // Each pass's dropped copy is removed after it: a pile of launchers in front of the player can take a hand
        // reaching a metre out (a Candidate) and refuse its join.
        SnapshotItems();
        foreach (var launcher in ForeGrip.Items)
        {
            // Exact: a missing RopeShooter must not resolve to RopeShooterAnti.
            var pick = FindItem(all, launcher);
            if (pick == null || !string.Equals(pick.name, launcher, StringComparison.Ordinal))
            {
                failures.Add(launcher + " not in the database");
                continue;
            }
            for (int h = 0; h < 2; h++)
            {
                bool left = h == 1;
                yield return GiveAndHold(pick);
                if (!stepOk)
                {
                    AbortNote(failures);
                    yield break;
                }
                LocalHold.ItemInLeftHand = left;
                LocalHold.TwoHand = false;
                yield return Wait(0.8f);
                yield return ForeGripPass(launcher, left, ring, notes, failures);
                yield return ReleaseHeld();
                SweepNewItems();
            }
        }
        if (!ring)
            notes.Add("ui.affordance not installed: the ring not judged");
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    IEnumerator ForeGripPass(
        string name,
        bool left,
        bool ring,
        List<string> notes,
        List<string> failures
    )
    {
        bool free = !left;
        var rig = VRRig.Instance;
        var c = Character.localCharacter;
        var held = HeldItem();
        var info = new ItemHoldInfo();
        string item = name + (left ? " left" : " right");
        if (held == null || !info.Bind(held) || !ForeGrip.TryGet(name, out var entry))
        {
            failures.Add(item + ": not in hand");
            yield break;
        }
        var rest = Script(free).Position;
        yield return GripTo(free, 0f, 0.05f);
        yield return GripTo(left, 1f, 0.1f);
        yield return HoldNaturally(left);
        // The fit and the published barrel slide may land a frame or two after the hold.
        bool fore = false;
        yield return WaitFor(() => info.SecondLineHold(left, out _, out _, out fore) && fore, 2f);
        if (!fore)
        {
            failures.Add(
                F(
                    $"{item}: no fore line (rightHandOnly {held.rightHandOnly}, Hand_L {info.GripLeft != null}, {info.Profile.Handedness})"
                )
            );
            yield break;
        }
        info.SecondLineHold(left, out var la, out var lb, out _);
        float muzzle = float.IsNaN(entry.MuzzleZ) ? info.BoundsMax.z : entry.MuzzleZ;
        float length = Vector3.Distance(la, lb);
        string line = F(
            $"{item}: fore line {length:0.000} m, z {Mathf.Min(la.z, lb.z):0.000} to {Mathf.Max(la.z, lb.z):0.000}, muzzle {muzzle:0.000}"
        );
        if (length < TwoHandPose.LineMinLength - 0.001f)
            failures.Add("fore line too short: " + line);
        if (Mathf.Max(la.z, lb.z) > muzzle + 0.005f)
            failures.Add("fore line past the muzzle: " + line);

        Vector3 Mid()
        {
            info.SecondLineWorld(left, out var a, out var b);
            return (a + b) * 0.5f;
        }
        // Square to the line from the side the free hand rests on, so the middle stays the nearest point coming in.
        Vector3 Approach(float d)
        {
            info.SecondLineWorld(left, out var a, out var b);
            var p = (a + b) * 0.5f;
            var dir = rig.Origin.TransformPoint(rest) - p;
            dir -= Vector3.Project(dir, b - a);
            if (dir.sqrMagnitude < 1e-6f)
                dir = left ? rig.Head.right : -rig.Head.right;
            return p + dir.normalized * d;
        }
        LookAtPoint(Mid());
        if (ring)
        {
            yield return MoveTo(free, () => Approach(0.2f), 0.3f);
            yield return Wait(0.5f);
            bool drawn = AffordanceRuntime.GripRingDrawn(free, out var centre, out _);
            info.SecondLineWorld(left, out var wa, out var wb);
            float off = drawn ? Vector3.Distance(centre, NearestOnSegment(centre, wa, wb)) : -1f;
            line += drawn ? F($"; ring {off:0.000} m off the line") : "; no ring";
            if (!drawn)
                failures.Add(item + ": no ring with the free hand 0.20 m from the fore line");
            else if (off > RingSpotSlack)
                failures.Add(F($"{item}: ring {off:0.000} m off the fore line"));
        }

        yield return MoveTo(free, Mid, 0.3f);
        yield return GripTo(free, 1f, 0.1f);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        bool joined = LocalHold.TwoHand;
        line += F($"; joined at the middle {joined}");
        if (!joined)
            failures.Add(item + ": the free hand closing at the fore line's middle did not join");
        else if (info.Profile.Handedness == Handedness.TwoHanded)
        {
            // Released the frame the press reaches the game: held through the cast, the AntiZooka fires its bubble.
            Affordance.ResetGate();
            float mark = CueMark();
            bool reached = false;
            Script(left).Trigger = 1f;
            for (float end = Now + 0.4f; Now < end && !reached; )
            {
                yield return null;
                reached = c.input.usePrimaryIsPressed;
            }
            Script(left).Trigger = 0f;
            yield return Wait(0.2f);
            var cue = CueLog.Capture.Hand(left);
            bool refused = cue.Reason == DenyReason.NeedsTwoHands && cue.ReasonAt >= mark;
            line += F($"; use reached the game {reached}, last cue {cue.Reason}");
            if (!reached || refused)
                failures.Add(
                    F(
                        $"{item}: use refused in both hands with Interaction.RequireTwoHands on (reached {reached}, cue {cue.Reason})"
                    )
                );
        }
        if (joined)
        {
            yield return Wait(0.4f);
            yield return ShotAt($"vr-597-{name.Replace(' ', '-')}-{(left ? "L" : "R")}", Mid());
        }
        yield return GripTo(free, 0f, 0.05f);
        yield return MoveTrack(free, rest, 0.3f);
        yield return WaitFor(() => !LocalHold.TwoHand, 1f);

        if (!info.SecondGrip(left, out var handL))
            failures.Add(item + ": no Hand_L grip");
        else
        {
            info.SecondLineWorld(left, out var fa, out var fb);
            float fromLine = Vector3.Distance(handL, NearestOnSegment(handL, fa, fb));
            yield return MoveTo(
                free,
                () => info.SecondGrip(left, out var g) ? g : held.Center(),
                0.4f
            );
            yield return GripTo(free, 1f, 0.1f);
            yield return WaitFor(() => LocalHold.TwoHand, 2f);
            // Within reach of the line the join may come through the line, not only the surface: noted.
            line += F(
                $"; old Hand_L {fromLine:0.000} m off the fore line{(fromLine <= TwoHandPose.SecondGripReach ? " (within its reach)" : "")}, joined {LocalHold.TwoHand}"
            );
            if (!LocalHold.TwoHand)
                failures.Add(
                    $"{item}: a hand closing at the old Hand_L did not join ({PhysicalInteraction.LastGripNote})"
                );
            yield return GripTo(free, 0f, 0.05f);
            yield return MoveTrack(free, rest, 0.3f);
        }
        Plugin.Log.LogInfo("[selftest] vr.597 " + line);
        notes.Add(line);
    }

    static Vector3 NearestOnSegment(Vector3 p, Vector3 a, Vector3 b) =>
        TwoHandPose.NearestOnLine(p.N(), a.N(), b.N()).U();
}
