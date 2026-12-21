using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.VR;
using UnityEngine;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.14b: the two-hand pose (<see cref="Core.TwoHandPose"/>) on the real item, in each hand.</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Items vr.14b tries, in order: BingBong first (a front the game holds in both hands). <c>Measure</c>
    /// reads the second grip where the free hand joined (AvatarPoseDriver.SecondGripItemLocal), which the join may
    /// have moved off the drawn grip (a line's nearest point, a fist seated on the game's own, #452).</summary>
    static readonly string[] BetweenItems = { "BingBong", "RopeSpool" };

    /// <summary>How far (m) the middle of the item's grips may be from the middle of the hands.</summary>
    const float BetweenMidSlack = 0.06f;

    /// <summary>How much (m) one hand's gap to its grip may exceed the other's: the error is shared, not carried by one.</summary>
    const float BetweenSplitSlack = 0.05f;

    /// <summary>The front of an item in both hands still faces the eyes this much (dot), the join keeping it.</summary>
    const float BetweenFrontFacing = 0.5f;

    /// <summary>
    /// vr.14b: with the main hand held naturally and the free hand closing on the item's drawn second grip, the item
    /// sits between the hands (its grips' middle on the hands' middle), the hands' gap to their grips is shared when
    /// the free hand moves 0.12 m farther out, an item with a front still shows it to the eyes, and letting the second
    /// hand go eases the item back onto the main grip with no jump. Right hand first, then the left.
    /// </summary>
    IEnumerator TwoHandBetweenStep()
    {
        var all = new List<Item>(SandboxActions.Items);
        Item pick = null;
        foreach (var fragment in BetweenItems)
        {
            pick = FindItem(all, fragment);
            if (pick != null)
                break;
        }
        if (pick == null)
        {
            Fail("no two-hand item (" + string.Join(", ", BetweenItems) + ")");
            yield break;
        }
        var notes = new List<string>();
        var failures = new List<string>();
        for (int h = 0; h < 2; h++)
        {
            bool left = h == 1;
            yield return GiveAndHold(pick);
            if (!stepOk)
                yield break;
            LocalHold.ItemInLeftHand = left;
            LocalHold.TwoHand = false;
            yield return Wait(0.8f);
            yield return BetweenHands(left, notes, failures);
            yield return ReleaseHeld();
        }
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    IEnumerator BetweenHands(bool left, List<string> notes, List<string> failures)
    {
        var rig = VRRig.Instance;
        var held = HeldItem();
        var info = new ItemHoldInfo();
        var driver = AvatarPoseDriver.Of(Character.localCharacter);
        string hand = left ? "left" : "right";
        if (held == null || !info.Bind(held) || driver == null)
        {
            failures.Add($"nothing in the {hand} hand");
            yield break;
        }
        bool free = !left;
        var rest = Script(free).Position;
        // The join is a fresh press: the free hand held the item on the last pass and its grip is still closed.
        yield return GripTo(free, 0f, 0.05f);
        yield return GripTo(left, 1f, 0.1f);
        yield return HoldNaturally(left);
        yield return MoveTo(free, () => info.SecondGrip(left, out var g) ? g : held.Center(), 0.6f);
        yield return GripTo(free, 1f, 0.1f);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        if (!LocalHold.TwoHand)
        {
            failures.Add($"{held.name} {hand}: the second hand did not join");
            yield break;
        }
        yield return Wait(0.6f);
        Measure(out float mid, out float e1, out float e2, out float facing, out float lag);
        // Spacing mismatch: the free hand 0.12 m farther out along the hands' axis.
        var b1 = Bone(left);
        var b2 = Bone(free);
        var away = rig.Origin.InverseTransformVector((b2 - b1).normalized * 0.12f);
        yield return MoveTrack(free, Script(free).Position + away, 0.3f);
        yield return Wait(0.6f);
        Measure(out float mid2, out float f1, out float f2, out _, out _);
        string line = F(
            $"{held.name} {hand}: grips' middle {mid:0.000} m off the hands', gaps {e1:0.000}/{e2:0.000} m; 0.12 m wider: middle {mid2:0.000} m, gaps {f1:0.000}/{f2:0.000} m; front to the eyes {(info.HasFront ? facing.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "n/a")}; item {lag:0.000} m off its hold"
        );
        // Letting go: the main grip against its hand per frame, from before the grip opens, so a snap at the release
        // itself counts. Each frame is judged against what the 0.25 s ease could move in its own time (Core
        // HoldHands.ReleaseJumped, #15): the held item and the hands are interpolated (decomp Item.cs:771,
        // RigCreator.cs:100), so a physics tick's move is spread over the render frames inside it.
        var steps = new List<Vector2>();
        var start = GripOffset();
        var last = start;
        // The grip opens over 0.05 s as GripTo does, recorded through the ramp and 0.5 s after it.
        float from = Script(free).Grip;
        float opening = Now;
        float end = opening + 0.55f;
        while (Now < end)
        {
            Script(free).Grip = Mathf.Lerp(from, 0f, Mathf.Clamp01((Now - opening) / 0.05f));
            yield return null;
            var now = GripOffset();
            steps.Add(new Vector2(Vector3.Distance(now, last), Time.deltaTime));
            last = now;
        }
        float net = Vector3.Distance(last, start);
        float jump = 0f;
        float jumpDt = 0f;
        bool jumped = false;
        foreach (var s in steps)
        {
            if (s.x > jump)
            {
                jump = s.x;
                jumpDt = s.y;
            }
            jumped |= Core.HoldHands.ReleaseJumped(s.x, s.y, net);
        }
        line += F(
            $"; release jump {jump:0.000} m in {jumpDt * 1000f:0} ms of {net:0.000} m net over {steps.Count} frames"
        );
        Plugin.Log.LogInfo("[selftest] vr.14b " + line);
        notes.Add(line);
        if (mid > BetweenMidSlack || mid2 > BetweenMidSlack)
            failures.Add("not between the hands: " + line);
        if (Mathf.Abs(f1 - f2) > BetweenSplitSlack)
            failures.Add("one hand carries the spacing: " + line);
        if (info.HasFront && facing < BetweenFrontFacing)
            failures.Add("front turned away: " + line);
        if (jumped)
            failures.Add("jumped on release: " + line);
        yield return MoveTrack(free, rest, 0.3f);

        Vector3 Bone(bool l)
        {
            var t = rig.Hand(l);
            driver.HandRigOf(l).BoneFromController(t.position, t.rotation, out var p, out _);
            return p;
        }

        // The main grip on the item as it lies, from its hand's controller bone.
        Vector3 GripOffset() =>
            held != null
                ? held.transform.TransformPoint(info.HoldPivot(left)) - Bone(left)
                : default;

        // The grips are judged where the hold puts the item: a main arm short of its controller carries the welded
        // item only as far as it reaches, the ghost hand showing the rest (run 7: BingBong's main arm 0.12-0.13 m
        // short at rest and in the natural hold, both grips 0.08 m off), which is the arm's reach, not the two-hand
        // pose. How far the item lags its hold is reported. The second grip is where the free hand joined.
        void Measure(
            out float midOff,
            out float gap1,
            out float gap2,
            out float front,
            out float holdLag
        )
        {
            midOff = gap1 = gap2 = holdLag = float.PositiveInfinity;
            front = -1f;
            if (
                held == null
                || !driver.SecondGripItemLocal(out var gl, out _)
                || !driver.HeldTarget(out var tp, out var tr)
            )
                return;
            var g2 = HeldItemScale.ToVisual(held, held.transform.TransformPoint(gl));
            var g1 = held.transform.TransformPoint(info.HoldPivot(left));
            var toHold = Quaternion.Inverse(held.transform.rotation);
            g1 = tp + tr * (toHold * (g1 - held.transform.position));
            g2 = tp + tr * (toHold * (g2 - held.transform.position));
            holdLag = Vector3.Distance(held.transform.position, tp);
            var h1 = Bone(left);
            var h2 = Bone(free);
            midOff = Vector3.Distance((g1 + g2) * 0.5f, (h1 + h2) * 0.5f);
            gap1 = Vector3.Distance(g1, h1);
            gap2 = Vector3.Distance(g2, h2);
            // A book's middle is its open spread's centre, rigid to the hand (ItemHoldInfo.Middle).
            var centre = held.transform.TransformPoint(info.Middle(left));
            front = Vector3.Dot(
                held.transform.TransformDirection(info.Front).normalized,
                (rig.Head.position - HeldItemScale.ToVisual(held, centre)).normalized
            );
        }
    }
}
