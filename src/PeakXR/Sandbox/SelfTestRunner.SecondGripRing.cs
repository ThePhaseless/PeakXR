using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.14c: the second grip shows its ring alone, and only with the free hand near (Core
/// <see cref="SecondGripRing"/>).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Items vr.14c tries: one with a single second grip, one with a second-grip line (the torch's
    /// <c>Hand_L</c> slid along its stick, ItemHoldInfo.SecondLine).</summary>
    static readonly string[] RingItems = { "BingBong", "Torch" };

    /// <summary>How far (m) the drawn ring may sit from the point it marks: PoseRing lifts it toward the eye by
    /// its radius, at least 0.03 m.</summary>
    const float RingSpotSlack = 0.06f;

    /// <summary>
    /// vr.14c: with the item in the right hand held naturally, the free left hand comes in square to the item's
    /// second grip (on the torch, to a point of its line away from <c>Hand_L</c>): 0.60 m off, no ring; 0.375 m
    /// (inside the edge band) from outside, still none; 0.20 m, the ring alone at the point, faded in, with no hover
    /// line, chevron or label though <c>UI.ActionHintText</c> is on; back to 0.375 m, it stays; 0.60 m, gone; then
    /// the hand closes on the grip and joins, and the ring is gone. Shots far, near and joined per item.
    /// </summary>
    IEnumerator SecondGripRingStep()
    {
        var hints = AffordanceFeature.ActionHints;
        var text = AffordanceFeature.ActionHintText;
        if (!Affordance.Enabled || hints == null || text == null)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        bool savedHints = hints.Value;
        bool savedText = text.Value;
        bodyRestore = () =>
        {
            hints.Value = savedHints;
            text.Value = savedText;
        };
        hints.Value = true;
        // A label would be up after 0.4 s if the ring still brought the hover cue with it.
        text.Value = true;
        var all = new List<Item>(SandboxActions.Items);
        var notes = new List<string>();
        var failures = new List<string>();
        foreach (var itemName in RingItems)
        {
            var pick = FindItem(all, itemName);
            if (pick == null)
            {
                failures.Add(itemName + " not in the database");
                continue;
            }
            yield return GiveAndHold(pick);
            if (!stepOk)
                yield break;
            LocalHold.ItemInLeftHand = false;
            LocalHold.TwoHand = false;
            yield return Wait(0.8f);
            yield return RingPass(notes, failures);
            yield return ReleaseHeld();
        }
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    IEnumerator RingPass(List<string> notes, List<string> failures)
    {
        const bool free = true;
        var rig = VRRig.Instance;
        var held = HeldItem();
        var info = new ItemHoldInfo();
        if (held == null || !info.Bind(held) || !info.SecondLineWorld(false, out _, out _))
        {
            failures.Add("nothing with a second grip in the right hand");
            yield break;
        }
        string item = held.name;
        var rest = Script(free).Position;
        yield return GripTo(free, 0f, 0.05f);
        yield return GripTo(false, 1f, 0.1f);
        yield return HoldNaturally(false);
        // A point of the line 0.8 of the way from one end (the grip itself on a single-grip item), approached square
        // to the line from the side the free hand rests on, so that point stays the nearest one all the way in.
        float along = 0.8f;
        Vector3 Target()
        {
            info.SecondLineWorld(false, out var a, out var b);
            return a + (b - a) * along;
        }
        Vector3 Approach(float d)
        {
            info.SecondLineWorld(false, out var a, out var b);
            var p = Target();
            var axis = b - a;
            var dir = rig.Origin.TransformPoint(rest) - p;
            if (axis.sqrMagnitude > 1e-6f)
                dir -= Vector3.Project(dir, axis);
            if (dir.sqrMagnitude < 1e-6f)
                dir = -rig.Head.right;
            return p + dir.normalized * d;
        }
        info.SecondLineWorld(false, out var la, out var lb);
        info.SecondGrip(false, out var handL);
        string line = F(
            $"{item}: line {Vector3.Distance(la, lb):0.00} m, marked point {Vector3.Distance(Target(), handL):0.00} m from Hand_L"
        );

        // Each phase: put the hand there, let the fade settle, read the ring and the hand's real distance.
        bool drawn = false;
        float alpha = 0f;
        float gap = 0f;
        float off = 0f;
        IEnumerator At(float d)
        {
            yield return MoveTo(free, () => Approach(d), 0.3f);
            yield return Wait(0.5f);
            gap = Vector3.Distance(rig.Hand(free).position, Target());
            drawn = AffordanceRuntime.GripRingDrawn(free, out var centre, out alpha);
            off = drawn ? Vector3.Distance(centre, Target()) : 0f;
        }
        // The hand must land where the phase means it to (min..max m from the point), or the phase proves nothing.
        void Expect(string phase, bool want, float min = 0f, float max = float.PositiveInfinity)
        {
            line += F($"; {phase} {gap:0.000} m: ring {(drawn ? F($"{alpha:0.00}") : "off")}");
            if (gap < min || gap > max)
                failures.Add(
                    F(
                        $"{item} {phase}: the hand landed {gap:0.000} m off, outside {min:0.00}-{max:0.00} m"
                    )
                );
            if (drawn != want)
                failures.Add(
                    F($"{item} {phase}: ring {(drawn ? "drawn" : "missing")} at {gap:0.00} m")
                );
        }

        float band = (SecondGripRing.ShowWithin + SecondGripRing.HideBeyond) * 0.5f;
        yield return At(0.6f);
        Expect("far", false, SecondGripRing.HideBeyond);
        yield return ShotAt("vr-14c-" + item + "-far", Target());
        yield return At(band);
        Expect("edge from outside", false, SecondGripRing.ShowWithin, SecondGripRing.HideBeyond);
        yield return At(0.2f);
        Expect("near", true, 0f, SecondGripRing.ShowWithin);
        bool hover = AffordanceRuntime.HoverDrawn(free);
        bool label = AffordanceRuntime.LabelShown;
        line += F($" ({off:0.000} m off the point, hover {hover}, label {label})");
        if (drawn && alpha < 0.99f)
            failures.Add(F($"{item} near: ring faded in only to {alpha:0.00}"));
        if (drawn && off > RingSpotSlack)
            failures.Add(F($"{item} near: ring {off:0.000} m off the nearest grip point"));
        if (hover || label)
            failures.Add($"{item} near: more than the ring (hover parts {hover}, label {label})");
        yield return ShotAt("vr-14c-" + item + "-near", Target());
        yield return At(band);
        Expect("edge from inside", true, SecondGripRing.ShowWithin, SecondGripRing.HideBeyond);
        yield return At(0.6f);
        Expect("far again", false, SecondGripRing.HideBeyond);

        yield return At(0f);
        yield return GripTo(free, 1f, 0.1f);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        if (!LocalHold.TwoHand)
            failures.Add(item + ": the free hand did not join");
        yield return Wait(0.4f);
        drawn = AffordanceRuntime.GripRingDrawn(free, out _, out alpha);
        gap = 0f;
        Expect("joined", false);
        yield return ShotAt("vr-14c-" + item + "-joined", Target());
        yield return GripTo(free, 0f, 0.05f);
        yield return MoveTrack(free, rest, 0.3f);
        Plugin.Log.LogInfo("[selftest] vr.14c " + line);
        notes.Add(line);
    }
}
