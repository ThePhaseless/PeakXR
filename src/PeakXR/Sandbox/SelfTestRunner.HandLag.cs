using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.UI.World;
using PeakXR.VR;
using NVector3 = System.Numerics.Vector3;
using Vector3 = UnityEngine.Vector3;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.633 (#307): how far the drawn hands, the wrist HUD and a held item's grip trail the controller. Both scripted
/// controllers run a steady circle; a <see cref="LatePose.Posed"/> handler, subscribed after every pose writer, reads
/// each target and the circle at the same instant, which is an exact late read of the scripted controller, and Core
/// <see cref="HandLag"/> turns the phase gap into milliseconds. Scripted input enters after the device read, so this
/// measures VRInput to rig to IK and proxy to drawn, not the runtime's prediction (the perf line's sample age does).
/// </summary>
internal sealed partial class SelfTestRunner
{
    const float CircleRadius = 0.10f;
    const float CirclePeriod = 1f;
    const float Omega = 2f * MathF.PI / CirclePeriod;
    const int WarmPeriods = 1;
    const int MeasuredPeriods = 3;
    const int MinLagFrames = 30;
    const float MaxRigLagMs = 200f;

    // Stays under half the period (500 ms), where the phase wraps and a long lag would read small.
    const float MaxLagMs = 400f;
    const int MaxLagFrames = 1024;
    const int LagTargets = 6;

    static readonly Vector3 LostPoint = new(float.NaN, 0f, 0f);

    bool circling;
    long circleStart;
    Vector3 circleCentreL;
    Vector3 circleCentreR;
    Vector3 circleRight;
    Vector3 circleUp;

    readonly NVector3[][] lagDrawn = LagRows(LagTargets);

    /// <summary>The circle at the instant each frame was read: 0 left, 1 right.</summary>
    readonly NVector3[][] lagLate = LagRows(2);
    readonly float[] lagScratch = new float[MaxLagFrames];
    readonly bool[] lagLost = new bool[LagTargets];
    int lagFrames;
    bool recording;
    string lagError;
    (string Name, bool Left, Func<Vector3> World)[] lagTargets;

    static NVector3[][] LagRows(int rows)
    {
        var all = new NVector3[rows][];
        for (int i = 0; i < rows; i++)
            all[i] = new NVector3[MaxLagFrames];
        return all;
    }

    // Stopwatch, because Time.unscaledTime holds still within a frame, which would make the late read equal the
    // sample and every lag 0.
    double CircleSeconds() =>
        (Stopwatch.GetTimestamp() - circleStart) / (double)Stopwatch.Frequency;

    void StartCircle()
    {
        HeadFrame(out _, out _, out var right);
        circleRight = right;
        circleUp = Vector3.up;
        // Each circle starts where its hand is.
        circleCentreL = scriptLeft.Position - circleRight * CircleRadius;
        circleCentreR = scriptRight.Position - circleRight * CircleRadius;
        circleStart = Stopwatch.GetTimestamp();
        circling = true;
    }

    void StopCircle()
    {
        circling = false;
        recording = false;
        LatePose.Posed -= LagSample;
    }

    Vector3 CircleAt(bool left, double t) =>
        HandLag
            .OnCircle(
                (left ? circleCentreL : circleCentreR).N(),
                circleRight.N(),
                circleUp.N(),
                CircleRadius,
                Omega,
                t
            )
            .U();

    /// <summary>In the sampler, before the hands are emitted. Positions only: <see cref="SetHand"/> would re-aim
    /// the rotation at the head every frame and turn each target's offset along the circle.</summary>
    void CircleStep()
    {
        double t = CircleSeconds();
        scriptLeft.Position = CircleAt(true, t);
        scriptRight.Position = CircleAt(false, t);
    }

    /// <summary>Before render, after every other pose writer: one row of every target and the circle at this
    /// instant. <see cref="LatePose"/> has no guard, so a throw stops the measurement and the case reports it.</summary>
    void LagSample()
    {
        try
        {
            if (!recording || lagFrames >= MaxLagFrames)
                return;
            double t = CircleSeconds();
            if (t < WarmPeriods * CirclePeriod)
                return;
            if (t >= (WarmPeriods + MeasuredPeriods) * CirclePeriod)
            {
                recording = false;
                return;
            }
            var rig = VRRig.Instance;
            if (rig == null || rig.Origin == null)
                return;
            var origin = rig.Origin;
            lagLate[0][lagFrames] = CircleAt(true, t).N();
            lagLate[1][lagFrames] = CircleAt(false, t).N();
            for (int k = 0; k < lagTargets.Length; k++)
            {
                if (lagLost[k])
                    continue;
                var world = lagTargets[k].World();
                if (float.IsNaN(world.x))
                {
                    lagLost[k] = true;
                    continue;
                }
                lagDrawn[k][lagFrames] = origin.InverseTransformPoint(world).N();
            }
            lagFrames++;
        }
        catch (Exception e)
        {
            lagError = e.Message;
            StopCircle();
        }
    }

    /// <summary>One case: the rig grips, the drawn hand bones, the wrist HUD when it is split onto the wrist, and
    /// <paramref name="extra"/>, each measured over <see cref="MeasuredPeriods"/> whole turns.</summary>
    IEnumerator MeasureCase(
        string label,
        List<string> notes,
        List<string> fails,
        params (string Name, bool Left, Func<Vector3> World)[] extra
    )
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var parts = new List<string>();
        var targets = new List<(string Name, bool Left, Func<Vector3> World)>
        {
            ("rig grip L", true, () => RigGrip(rig, true)),
            ("rig grip R", false, () => RigGrip(rig, false)),
            ("drawn hand L", true, () => c != null ? DrawnHandBone(c, true) : LostPoint),
            ("drawn hand R", false, () => c != null ? DrawnHandBone(c, false) : LostPoint),
        };
        if (HudSplit.WristRoot != null)
        {
            var ui = UIWorldFeature.Settings;
            bool wristLeft = ui != null ? ui.WristLeft : VRInput.OffHandLeft;
            targets.Add(
                (
                    "wrist HUD",
                    wristLeft,
                    () => HudSplit.WristRoot != null ? HudSplit.WristRoot.position : LostPoint
                )
            );
        }
        else
            parts.Add("wrist HUD n/a");
        targets.AddRange(extra);

        lagTargets = targets.ToArray();
        lagFrames = 0;
        lagError = null;
        Array.Clear(lagLost, 0, LagTargets);
        StartCircle();
        recording = true;
        // Subscribed now, after every widget's own Posed handler, so it reads what they posed this frame.
        LatePose.Posed += LagSample;
        while (circling && CircleSeconds() < (WarmPeriods + MeasuredPeriods) * CirclePeriod + 0.05)
            yield return null;
        StopCircle();

        if (lagError != null)
            fails.Add($"{label}: measurement threw: {lagError}");
        else
        {
            bool enough = lagFrames >= MinLagFrames;
            if (!enough)
                fails.Add($"{label}: measurement failed, {lagFrames} frames");
            for (int k = 0; k < lagTargets.Length; k++)
            {
                var (name, left, _) = lagTargets[k];
                bool rigGrip = name.StartsWith("rig grip", StringComparison.Ordinal);
                if (lagLost[k])
                {
                    parts.Add(name + " n/a (lost)");
                    if (rigGrip)
                        fails.Add($"{label}: {name} lost");
                    continue;
                }
                var (p50, p95) = HandLag.Measure(
                    lagDrawn[k],
                    lagLate[left ? 0 : 1],
                    lagFrames,
                    circleRight.N(),
                    circleUp.N(),
                    Omega,
                    lagScratch
                );
                parts.Add(F($"{name} {p50:0.0}/{p95:0.0}"));
                if (!enough)
                    continue;
                if (rigGrip && (float.IsNaN(p50) || p50 < 0f || p50 > MaxRigLagMs))
                    fails.Add(
                        F(
                            $"{label}: {name} lag {p50:0.0} ms: the measurement does not see the sample age"
                        )
                    );
                else if (float.IsNaN(p50))
                    fails.Add($"{label}: {name} does not follow the circle");
                else if (p50 > MaxLagMs)
                    fails.Add(F($"{label}: {name} lag {p50:0.0} ms over {MaxLagMs:0} ms"));
            }
        }
        notes.Add(label + ": " + string.Join(", ", parts));

        scriptLeft.Position = circleCentreL + circleRight * CircleRadius;
        scriptRight.Position = circleCentreR + circleRight * CircleRadius;
        yield return Wait(0.3f);
    }

    static Vector3 RigGrip(VRRig rig, bool left)
    {
        var hand = rig != null ? rig.Hand(left) : null;
        return hand != null ? hand.position : LostPoint;
    }

    /// <summary>vr.633: drawn-hand lag on a steady circle with empty hands, a Compass in one hand and a two-hand item
    /// joined as vr.14 does. A measurement: it fails only on a broken measurement or a wild value.</summary>
    IEnumerator HandLagStep()
    {
        var notes = new List<string>();
        var fails = new List<string>();
        var head = F(
            $"lag ms p50/p95 at {2f * MathF.PI * CircleRadius / CirclePeriod:0.00} m/s on a {CircleRadius * 100f:0} cm circle: "
        );
        yield return MeasureCase("empty", notes, fails);
        yield return OneHandLag(notes, fails);
        // stepNote after each case: a setup Fail() in a later case still reports the earlier measurements.
        stepNote = head + string.Join("; ", notes);
        if (!stepOk)
            yield break;
        yield return TwoHandLag(notes, fails);
        stepNote = head + string.Join("; ", notes);
        if (!stepOk)
            yield break;
        if (fails.Count > 0)
            Fail(string.Join("; ", fails) + "; all: " + stepNote);
    }

    /// <summary>vr.633's one-hand case: a Compass, as vr.501/502 use it.</summary>
    IEnumerator OneHandLag(List<string> notes, List<string> fails)
    {
        var c = Character.localCharacter;
        var compass = FindItem(SandboxActions.Items, "Compass");
        yield return GiveAndHold(compass);
        if (!stepOk)
            yield break;
        bool l = LocalHold.ItemInLeftHand;
        var held = HeldItem();
        var info = new ItemHoldInfo();
        info.Bind(held);
        yield return GripTo(l, 1f, 0.1f);
        yield return Wait(0.8f);
        yield return MeasureCase(
            $"one-hand {compass.name} ({(l ? "left" : "right")})",
            notes,
            fails,
            ("item grip", l, () => held != null ? HeldGripPoint(c, held, info, l) : LostPoint)
        );
        yield return ReleaseHeld();
    }

    /// <summary>vr.633's two-hand case: the first of <see cref="TwoHandItems"/> found, the free hand joined as
    /// vr.14's TwoHandHeld does, without its checks past the join.</summary>
    IEnumerator TwoHandLag(List<string> notes, List<string> fails)
    {
        var c = Character.localCharacter;
        var all = new List<Item>(SandboxActions.Items);
        Item pick = null;
        foreach (var fragment in TwoHandItems)
        {
            pick = FindItem(all, fragment);
            if (pick != null)
                break;
        }
        if (pick == null)
        {
            fails.Add("no two-hand item (" + string.Join(", ", TwoHandItems) + ")");
            yield break;
        }
        yield return GiveAndHold(pick);
        if (!stepOk)
            yield break;
        var held = HeldItem();
        var info = new ItemHoldInfo();
        info.Bind(held);
        bool l = LocalHold.ItemInLeftHand;
        bool free = !l;
        yield return GripTo(l, 1f, 0.1f);
        var last = held.Center();
        yield return MoveTo(
            free,
            () =>
            {
                if (held != null)
                    last = held.Center();
                return last;
            },
            0.5f
        );
        yield return GripTo(free, 1f, 0.1f);
        // WaitFor, not Until: a failed join keeps the earlier cases' notes.
        yield return WaitFor(() => LocalHold.TwoHand, 2f);
        if (!LocalHold.TwoHand)
        {
            fails.Add("setup failed: the second hand did not join " + pick.name);
            yield break;
        }
        yield return Wait(0.8f);
        yield return MeasureCase(
            $"two-hand {pick.name} ({(l ? "left" : "right")})",
            notes,
            fails,
            ("item grip", l, () => held != null ? HeldGripPoint(c, held, info, l) : LostPoint)
        );
    }
}
