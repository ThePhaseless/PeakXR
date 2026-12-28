using System.Collections;
using System.Collections.Generic;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>vr.14c: the second grip shows its ring and plate with no hover cue, only on an item that wants the second hand
/// and only with the free hand near (Core <see cref="SecondGripRing"/>).</summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Items vr.14c tries, each with its main hand. The launchers, in both hands, show the ring (Ring). The rest
    /// take a second hand unasked and show none: a single second grip (BingBong), a second-grip line (the torch's
    /// <c>Hand_L</c> slid along its stick, ItemHoldInfo.SecondLine), a TwoHandPole line from grip to grip (the checkpoint
    /// flag) and the rope spool's opposite rim.</summary>
    static readonly (
        string Item,
        bool PrimaryLeft,
        bool Optional,
        bool Hold,
        bool Ring
    )[] RingPasses =
    {
        (TwoHandLauncher, false, false, true, true),
        (TwoHandLauncher, true, false, false, true),
        ("ChainShooter", false, false, true, true),
        ("ChainShooter", true, false, false, true),
        ("BingBong", false, false, false, false),
        ("BingBong", true, false, false, false),
        ("Torch", false, false, false, false),
        ("Torch", true, false, false, false),
        ("Checkpoint", false, true, false, false),
        // The spool's free hand on the opposite rim (GripMove.OppositeRim), both hands, for its joined shot.
        ("RopeSpool", false, false, false, false),
        ("RopeSpool", true, false, false, false),
    };

    /// <summary>The launcher that needs both hands while <c>Interaction.RequireTwoHands</c> is on.</summary>
    const string TwoHandLauncher = "RescueHook";

    /// <summary>How far (m) the drawn ring may sit from the point it marks: PoseRing lifts it toward the eye by
    /// its radius, at least 0.03 m.</summary>
    const float RingSpotSlack = 0.06f;

    /// <summary>The edge-band phases place the hand this far (m) inside the band's ends, re-placing it when it lands
    /// outside.</summary>
    const float RingBandMargin = 0.01f;

    /// <summary>Seconds each shot phase of a pass marked Hold stays still first, long enough for a headset
    /// screenshot (3-8 s through the stream) timed by the phase's log line.</summary>
    const float RingShotHold = 8f;

    /// <summary>The shot holds run only when the filter names vr.14c: a full run gets the checks without the
    /// minute of standing still.</summary>
    bool RingHolds => filter != null && filter.Matches("vr.14c-second-grip-ring");

    /// <summary>
    /// vr.14c, with <c>UI.ActionHints</c> and <c>Interaction.RequireTwoHands</c> on (put back after). A launcher held
    /// naturally, the free hand comes in square to the middle of its second-grip line: 0.60 m off, no ring; in the
    /// 0.35-0.40 m edge band from outside, still none; 0.20 m, the ring at the point, faded in, with its plate
    /// (<see cref="HintText.SecondHand"/>: "to use it" on the launcher that needs both hands, "to steady your aim" on the
    /// other, and on both with the setting off) and no second-grip hover (line, chevron); back in the band, it stays;
    /// 0.60 m, gone; a closed (busy) hand brought to 0.20 m, none, and it comes back once the hand opens;
    /// <c>UI.ActionHints</c> off, none; then the hand closes on the point and joins, and the ring is gone. An item that
    /// wants no second hand shows neither ring nor plate at 0.20 m, and the hand still joins it.
    /// </summary>
    IEnumerator SecondGripRingStep()
    {
        var hints = AffordanceFeature.ActionHints;
        var twoHands = InteractConfig.Instance.RequireTwoHandsEntry;
        if (!Affordance.Enabled || hints == null || twoHands == null)
        {
            stepSkip = "ui.affordance or interact.physical not installed";
            yield break;
        }
        bool savedHints = hints.Value;
        bool savedTwoHands = twoHands.Value;
        bodyRestore = () =>
        {
            hints.Value = savedHints;
            twoHands.Value = savedTwoHands;
        };
        hints.Value = true;
        twoHands.Value = true;
        var all = new List<Item>(SandboxActions.Items);
        var notes = new List<string>();
        var failures = new List<string>();
        foreach (var (itemName, primaryLeft, optional, hold, ring) in RingPasses)
        {
            var pick = FindItem(all, itemName);
            if (pick == null)
            {
                if (optional)
                    notes.Add(itemName + " not in the database, skipped");
                else
                    failures.Add(itemName + " not in the database");
                continue;
            }
            yield return GiveAndHold(pick);
            if (!stepOk)
                yield break;
            LocalHold.ItemInLeftHand = primaryLeft;
            LocalHold.TwoHand = false;
            yield return Wait(0.8f);
            yield return RingPass(
                itemName,
                primaryLeft,
                ring,
                hold && RingHolds ? RingShotHold : 0.3f,
                hints,
                twoHands,
                notes,
                failures
            );
            hints.Value = twoHands.Value = true;
            yield return ReleaseHeld();
        }
        if (failures.Count > 0)
            Fail(string.Join("; ", failures) + "; all: " + string.Join("; ", notes));
        else
            stepNote = string.Join("; ", notes);
    }

    IEnumerator RingPass(
        string itemName,
        bool primaryLeft,
        bool ring,
        float shotHold,
        BepInEx.Configuration.ConfigEntry<bool> hints,
        BepInEx.Configuration.ConfigEntry<bool> twoHands,
        List<string> notes,
        List<string> failures
    )
    {
        bool free = !primaryLeft;
        var rig = VRRig.Instance;
        var held = HeldItem();
        var info = new ItemHoldInfo();
        if (held == null || !info.Bind(held) || !info.SecondLineWorld(primaryLeft, out _, out _))
        {
            failures.Add(
                F($"nothing with a second grip in the {(primaryLeft ? "left" : "right")} hand")
            );
            yield break;
        }
        string item = held.name + (primaryLeft ? " left" : " right");
        string shot = "vr-14c-" + held.name + (primaryLeft ? "-L-" : "-R-");
        var rest = Script(free).Position;
        yield return GripTo(free, 0f, 0.05f);
        yield return GripTo(primaryLeft, 1f, 0.1f);
        yield return HoldNaturally(primaryLeft);
        // A launcher's fore line by its middle. Else a point of the line 0.9 of the way toward its end farther from Hand_L
        // (the grip itself on a single-grip item), approached square to the line from the side the free hand rests on, so
        // that point stays the nearest one all the way in.
        info.SecondLineWorld(primaryLeft, out var la, out var lb);
        info.SecondGrip(primaryLeft, out var handL);
        float along =
            ring ? 0.5f
            : (la - handL).sqrMagnitude > (lb - handL).sqrMagnitude ? 0.1f
            : 0.9f;
        Vector3 Target()
        {
            info.SecondLineWorld(primaryLeft, out var a, out var b);
            return a + (b - a) * along;
        }
        Vector3 Approach(float d)
        {
            info.SecondLineWorld(primaryLeft, out var a, out var b);
            var p = Target();
            var axis = b - a;
            var dir = rig.Origin.TransformPoint(rest) - p;
            if (axis.sqrMagnitude > 1e-6f)
                dir -= Vector3.Project(dir, axis);
            if (dir.sqrMagnitude < 1e-6f)
                dir = primaryLeft ? rig.Head.right : -rig.Head.right;
            return p + dir.normalized * d;
        }
        // The eyes on the grip, as a player reaching for it; the headset view then shows the ring.
        LookAtPoint(Target());
        string line = F(
            $"{item}: line {Vector3.Distance(la, lb):0.00} m, marked point {Vector3.Distance(Target(), handL):0.00} m from Hand_L"
        );

        // Each phase: put the hand there, let the fade settle, read the ring and the hand's real distance.
        bool drawn = false;
        string plate = null;
        float alpha = 0f;
        float gap = 0f;
        float off = 0f;
        IEnumerator At(float d)
        {
            yield return MoveTo(free, () => Approach(d), 0.3f);
            yield return Wait(0.5f);
            Read();
        }
        void Read()
        {
            gap = Vector3.Distance(rig.Hand(free).position, Target());
            drawn = AffordanceRuntime.GripRingDrawn(free, out var centre, out alpha);
            off = drawn ? Vector3.Distance(centre, Target()) : 0f;
            plate = SecondGripText();
        }
        // Into the edge band, re-placed by what the real hand missed by until it sits inside the margin.
        float band = (SecondGripRing.ShowWithin + SecondGripRing.HideBeyond) * 0.5f;
        IEnumerator InBand()
        {
            float d = band;
            yield return At(d);
            for (
                int i = 0;
                i < 3
                    && System.Math.Abs(gap - band)
                        > band - SecondGripRing.ShowWithin - RingBandMargin;
                i++
            )
            {
                d += band - gap;
                yield return At(d);
            }
        }
        // The hand must land where the phase means it to (min..max m from the point), or the phase proves nothing.
        void Expect(string phase, bool want, float min = 0f, float max = float.PositiveInfinity)
        {
            line += F(
                $"; {phase} {gap:0.000} m: ring {(drawn ? F($"{alpha:0.00}") : "off")}, plate '{plate ?? "none"}'"
            );
            // Live, so a headset screenshot can be timed to the phase (the shot phases hold RingShotHold when chosen by name).
            Plugin.Log.LogInfo(F($"[selftest] vr.14c phase {item} {phase}"));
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
            string text = want
                ? HintText.SecondHand(!twoHands.Value || itemName != TwoHandLauncher)
                : null;
            if (plate != text)
                failures.Add(
                    F(
                        $"{item} {phase}: plate '{plate ?? "none"}' at {gap:0.00} m, not '{text ?? "none"}'"
                    )
                );
        }
        float bandLo = SecondGripRing.ShowWithin + RingBandMargin;
        float bandHi = SecondGripRing.HideBeyond - RingBandMargin;

        if (ring)
            yield return Bands();
        else
        {
            yield return At(0.2f);
            Expect("near", false, 0f, SecondGripRing.ShowWithin);
            yield return Wait(shotHold);
            yield return ShotAt(shot + "near", Target());
        }

        yield return At(0f);
        yield return GripTo(free, 1f, 0.1f);
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        if (!LocalHold.TwoHand)
            failures.Add(item + ": the free hand did not join");
        yield return Wait(0.4f);
        Read();
        Expect("joined", false);
        yield return Wait(shotHold);
        yield return ShotAt(shot + "joined", Target());
        yield return GripTo(free, 0f, 0.05f);
        yield return MoveTrack(free, rest, 0.3f);
        Plugin.Log.LogInfo("[selftest] vr.14c " + line);
        notes.Add(line);

        IEnumerator Bands()
        {
            yield return At(0.6f);
            Expect("far", false, SecondGripRing.HideBeyond);
            yield return Wait(shotHold);
            yield return ShotAt(shot + "far", Target());
            yield return InBand();
            Expect("edge from outside", false, bandLo, bandHi);
            yield return At(0.2f);
            Expect("near", true, 0f, SecondGripRing.ShowWithin);
            // The old second-grip cue was a NeedsTwoHands hover; a climb hover from rock nearby is not it.
            bool hover = AffordanceRuntime.HoverDrawn(free, out var reason);
            line += F(
                $" ({off:0.000} m off the point, hover {(hover ? reason.ToString() : "none")})"
            );
            if (drawn && alpha < 0.99f)
                failures.Add(F($"{item} near: ring faded in only to {alpha:0.00}"));
            if (drawn && off > RingSpotSlack)
                failures.Add(F($"{item} near: ring {off:0.000} m off the nearest grip point"));
            if (hover && reason == DenyReason.NeedsTwoHands)
                failures.Add($"{item} near: more than the ring and its plate (hover {reason})");
            twoHands.Value = false;
            yield return Wait(0.3f);
            Read();
            Expect("RequireTwoHands off", true, 0f, SecondGripRing.ShowWithin);
            twoHands.Value = true;
            yield return Wait(0.3f);
            yield return Wait(shotHold);
            yield return ShotAt(shot + "near", Target());
            yield return InBand();
            Expect("edge from inside", true, bandLo, bandHi);
            yield return At(0.6f);
            Expect("far again", false, SecondGripRing.HideBeyond);

            // Busy: a hand closed 0.9 m out, clear of the item's body (run 1: closed at its rest beside the body, it
            // joined), and brought in shows nothing; open, it is free again. A join there needs the controller within
            // 0.1 m of the item's drawn body (#255: BingBong's body 0.18 m off joined at the old 0.2 m), so one still
            // means the hand is on the body: it is not judged, and the press note and a shot record it.
            yield return At(0.9f);
            yield return GripTo(free, 1f, 0.1f);
            yield return Wait(0.2f);
            if (LocalHold.TwoHand)
            {
                Read();
                line += F(
                    $"; closed hand: joined the item's body {gap:0.00} m from the grip, not judged ({PhysicalInteraction.LastGripNote})"
                );
                yield return ShotAt(shot + "closed", rig.Hand(free).position);
                yield return GripTo(free, 0f, 0.05f);
                yield return Wait(0.5f);
                yield return At(0.2f);
            }
            else
            {
                yield return At(0.2f);
                bool sameItem = HeldItem() == held;
                Expect("closed hand", false, 0f, SecondGripRing.ShowWithin);
                if (!sameItem || LocalHold.TwoHand)
                    failures.Add(
                        F(
                            $"{item} closed hand: took something (same item {sameItem}, joined {LocalHold.TwoHand})"
                        )
                    );
            }
            yield return GripTo(free, 0f, 0.05f);
            yield return Wait(0.5f);
            Read();
            Expect("opened", true, 0f, SecondGripRing.ShowWithin);
            hints.Value = false;
            yield return Wait(0.5f);
            Read();
            Expect("UI.ActionHints off", false, 0f, SecondGripRing.ShowWithin);
            hints.Value = true;
        }
    }
}
