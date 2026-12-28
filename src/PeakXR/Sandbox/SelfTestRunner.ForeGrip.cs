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
    /// <summary>A sweep that never turned the aim this far (degrees) ahead of the fist would prove nothing, and one
    /// still this far off the held barrel behind it did not hand the aim back.</summary>
    const float SweepTurnedDeg = 20f;

    /// <summary>The held launcher's most turn in one frame of the sweep: a steady part (degrees), a rate (degrees a
    /// second: the 0.25 s ease of a 50 degree switch peaks at 300, the moving hand adds up to 150) over the frame and
    /// one physics tick, and a cap under the 45 degrees a switch at the cone's edge would jump by.</summary>
    const float SweepStepDeg = 5f,
        SweepStepRate = 450f,
        SweepStepMax = 40f;

    /// <summary>A frame longer than this (s) holds most of an ease, so its step is not judged.</summary>
    const float SweepHitch = 0.1f;

    /// <summary>A support hand that closed while a hand change was easing may be drawn this far (m) off its controller:
    /// the push out of the surface, but not the 0.19 m the item had still to travel.</summary>
    const float RejoinSeatOff = 0.10f;

    /// <summary>
    /// vr.597: each launcher of <see cref="ForeGrip"/> held naturally in the right hand, then the left, with
    /// <c>Interaction.RequireTwoHands</c> and <c>UI.ActionHints</c> on (put back after). Its second-grip segment is that
    /// hand's fore line (ItemHoldInfo.SecondLineHold), at least <see cref="TwoHandPose.LineMinLength"/> long, both ends at
    /// or behind the muzzle. The free hand 0.20 m from the line's middle shows the ring within
    /// <see cref="RingSpotSlack"/> of the line (the ring marks PhysicalInteraction.SecondGripSpot); closing there joins
    /// (<see cref="LocalHold.TwoHand"/>); a TwoHanded launcher's trigger, pressed only until it reaches the game, is then
    /// not refused as NeedsTwoHands. The support hand then moves 0.10 m sideways: 0.4 s later the aim has turned and the
    /// held barrel lies within <see cref="BarrelOnAimDegrees"/> of it (<see cref="HandAim.TryHeld"/>). Let go, a hand
    /// closing at the old <c>Hand_L</c> (<c>ItemHoldInfo.SecondGrip</c>) joins too, through the item's surface. From
    /// there the ChainShooter's support hand sweeps out past 0.15 m, ahead, in and out again along the barrel and
    /// back past the fist: it takes the aim ahead, gives it back behind, and the launcher never jumps in one frame.
    /// Last, joined at the line's middle, its main hand opens and closes again at once, while the launcher still eases
    /// to the other hand: 0.5 s later that hand's seat is within <see cref="RejoinSeatOff"/> of its controller.
    /// Shot joined per launcher and hand. The drawn support hand is vr.14f's to judge.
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
            yield return Steer();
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
            var oneHand = InHand(held.transform.forward);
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
            else if (string.Equals(name, "ChainShooter", StringComparison.Ordinal))
                yield return Sweep(oneHand);
            yield return GripTo(free, 0f, 0.05f);
            yield return MoveTrack(free, rest, 0.3f);
            if (string.Equals(name, "ChainShooter", StringComparison.Ordinal))
                yield return Rejoin();
        }
        Plugin.Log.LogInfo("[selftest] vr.597 " + line);
        notes.Add(line);

        // In the main controller's frame, which the step holds still: the body's own turning drops out.
        Vector3 InHand(Vector3 world) => Quaternion.Inverse(rig.Hand(left).rotation) * world;

        // Square to the barrel (tracking space), toward the support hand's own side.
        Vector3 Aside(Vector3 barrel)
        {
            var right = rig.Origin.InverseTransformDirection(rig.Head.right);
            return Vector3.ProjectOnPlane(free ? -right : right, barrel).normalized;
        }

        IEnumerator Steer()
        {
            var before = HandAim.TryHeld(out _, out var aim)
                ? InHand(aim * Vector3.forward)
                : Vector3.zero;
            var aside = Aside(rig.Origin.InverseTransformDirection(aim * Vector3.forward));
            // On the short ChainShooter the fore grip lies nearer the fist than the distance from which a support hand
            // steers; its Sweep takes the hand far enough ahead.
            float apart = Vector3.Distance(rig.Hand(free).position, rig.Hand(left).position);
            bool steers =
                apart >= HandAim.TwoHandMinSeparation
                || !string.Equals(name, "ChainShooter", StringComparison.Ordinal);
            yield return MoveTrack(free, Script(free).Position + aside * 0.1f, 0.3f);
            yield return Wait(0.4f);
            yield return new WaitForEndOfFrame();
            // Off the hold's pose the aim is the item's own forward, and the two would agree whatever the hold does.
            if (
                held == null
                || !LocalHold.TwoHand
                || !HandAim.HoldPoseOn(c)
                || !HandAim.TryHeld(out _, out aim)
            )
            {
                failures.Add(
                    F(
                        $"{item}: setup: no two-hand aim after the sideways move (joined {LocalHold.TwoHand}, hold pose {HandAim.HoldPoseOn(c)})"
                    )
                );
                yield break;
            }
            var shot = aim * Vector3.forward;
            float turned = Vector3.Angle(before, InHand(shot));
            float off = Vector3.Angle(held.transform.forward, shot);
            line += F(
                $"; hands {apart:0.000} m apart{(steers ? "" : " (too near to steer)")}, support hand 0.10 m sideways: aim turned {turned:0.0} deg, barrel {off:0.0} deg off it"
            );
            if (steers && turned < BarrelOnAimDegrees)
                failures.Add(
                    F($"{item}: the support hand ahead did not steer the aim ({turned:0.0} deg)")
                );
            if (off > BarrelOnAimDegrees)
                failures.Add(F($"{item}: the held barrel {off:0.0} deg off the shot"));
        }

        IEnumerator Rejoin()
        {
            yield return WaitFor(() => !LocalHold.TwoHand, 1f);
            yield return MoveTo(free, Mid, 0.3f);
            yield return GripTo(free, 1f, 0.1f);
            yield return WaitFor(() => LocalHold.TwoHand, 2f);
            yield return Wait(0.4f);
            yield return GripTo(left, 0f, 0.02f);
            yield return WaitFor(() => LocalHold.ItemInLeftHand == free, 1f);
            float changed = Now;
            yield return GripTo(left, 1f, 0.02f);
            yield return WaitFor(() => LocalHold.TwoHand, 0.5f);
            float after = Now - changed;
            yield return Wait(0.5f);
            var driver = AvatarPoseDriver.Of(c);
            var hand = driver != null ? driver.HandRigOf(left) : null;
            if (
                hand == null
                || !LocalHold.TwoHand
                || LocalHold.ItemInLeftHand != free
                || !driver.SecondHandSeat(out var seat, out _)
            )
            {
                failures.Add(
                    F(
                        $"{item}: setup: no join after the hand change (joined {LocalHold.TwoHand}, changed {LocalHold.ItemInLeftHand == free}, {PhysicalInteraction.LastGripNote})"
                    )
                );
                yield break;
            }
            var at = rig.Hand(left);
            hand.BoneFromController(at.position, at.rotation, out var bone, out _);
            float off = Vector3.Distance(seat, bone);
            string rejoin = F(
                $"closed again {after:0.00} s after a hand change: support hand {off:0.000} m off its controller"
            );
            line += "; " + rejoin;
            if (off > RejoinSeatOff)
                failures.Add($"{item}: {rejoin}");
            // Back to the first hand, which closes on it as the second.
            yield return GripTo(free, 0f, 0.05f);
            yield return MoveTrack(free, rest, 0.3f);
        }

        IEnumerator Sweep(Vector3 oneHand)
        {
            var fist = Script(left).Position;
            var barrel = rig.Origin.InverseTransformDirection(rig.Hand(left).rotation * oneHand);
            var aside = Aside(barrel);
            // Along the barrel and beside it, metres from the fist. Ahead lies 37 degrees off the barrel, inside the
            // 45 degree cone; the near point on the same line is under the 0.15 m separation.
            Vector2[] legs =
            [
                new(0f, 0.2f),
                new(0.2f, 0.15f),
                new(0.08f, 0.06f),
                new(0.2f, 0.15f),
                new(-0.1f, 0.2f),
            ];
            var endOfFrame = new WaitForEndOfFrame();
            yield return endOfFrame;
            var last = Quaternion.Inverse(rig.Hand(left).rotation) * held.transform.rotation;
            float worst = 0f,
                worstLimit = 0f,
                ahead = 0f,
                behind = 0f;
            int jumps = 0,
                hitches = 0;
            for (int i = 0; i < legs.Length; i++)
            {
                var from = Script(free).Position;
                var to = fist + barrel * legs[i].x + aside * legs[i].y;
                // Each leg rests 0.4 s at its end, so the 0.25 s ease of a switch on the way is over.
                for (float start = Now; Now - start < 1.6f; )
                {
                    SetHand(free, HandScript.Along(from.N(), to.N(), (Now - start) / 1.2f).U());
                    yield return endOfFrame;
                    if (held == null || !LocalHold.TwoHand)
                    {
                        failures.Add(item + ": setup: the join ended during the sweep");
                        yield break;
                    }
                    var now = Quaternion.Inverse(rig.Hand(left).rotation) * held.transform.rotation;
                    float step = Quaternion.Angle(last, now);
                    last = now;
                    if (Time.deltaTime > SweepHitch)
                    {
                        hitches++;
                        continue;
                    }
                    float limit = Mathf.Min(
                        SweepStepDeg + SweepStepRate * (Time.deltaTime + Time.fixedDeltaTime),
                        SweepStepMax
                    );
                    if (step > limit)
                        jumps++;
                    if (step > worst)
                    {
                        worst = step;
                        worstLimit = limit;
                    }
                }
                float turned = Vector3.Angle(oneHand, InHand(held.transform.forward));
                if (i == 3)
                    ahead = turned;
                else if (i == 4)
                    behind = turned;
            }
            string sweep = F(
                $"support hand swept past the fist: barrel turned {ahead:0.0} deg ahead, {behind:0.0} deg behind, most in one frame {worst:0.0} deg (limit {worstLimit:0.0}), {jumps} jumps, {hitches} hitch frames not judged"
            );
            line += "; " + sweep;
            if (jumps > 0)
                failures.Add($"{item}: the launcher jumped in one frame: {sweep}");
            if (ahead < SweepTurnedDeg)
                failures.Add($"{item}: the support hand ahead did not take the barrel: {sweep}");
            if (behind >= SweepTurnedDeg)
                failures.Add($"{item}: the support hand behind still turns the barrel: {sweep}");
        }
    }

    static Vector3 NearestOnSegment(Vector3 p, Vector3 a, Vector3 b) =>
        TwoHandPose.NearestOnLine(p.N(), a.N(), b.N()).U();
}
