using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Framework;
using PeakXR.Inventory;
using PeakXR.Locomotion;
using PeakXR.Rig;
using PeakXR.VR;
using UnityEngine;
using HandPoses = (
    UnityEngine.Vector3 Left,
    UnityEngine.Quaternion LeftTurn,
    UnityEngine.Vector3 Right,
    UnityEngine.Quaternion RightTurn
);

namespace PeakXR.Sandbox;

/// <summary>
/// The body stays under the head (#10, #50, #51, #52, #169): the stance steps. Each step
/// faces open ground and recenters, takes I4's baseline, scripts the head on the calibrated spot, and reports every
/// clause under its key through <see cref="StanceJudges"/>; the runner-owned <see cref="StanceSampler"/> judges I1, I2
/// and I4 over the whole step. In #169 M0 every key records (<c>RECORD</c>) and only the steps' existing checks
/// still fail a step.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Sets up a stance step: the arms tracked, open ground, a recenter, then I4's baseline standing (a no-op
    /// outside a stance step). Null with the step failed or skipped (no player.locomotion: the body does not walk
    /// by itself then).</summary>
    IEnumerator StanceSetup(Action<Character> ready)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var driver = c != null ? AvatarPoseDriver.Of(c) : null;
        if (driver == null || rig == null)
        {
            Fail("no pose driver or rig");
            yield break;
        }
        if (LocomotionConfig.LeanRadiusSetting == null)
        {
            stepSkip = "player.locomotion missing: the body does not walk by itself";
            yield break;
        }
        yield return WaitFor(() => driver.ArmWeight >= 1f, ArmTrackedWait);
        if (!ClearHeading(c, rig, out float turn, out string obstacle))
        {
            Fail("no clear 1.3 m to step in in any heading: " + obstacle);
            yield break;
        }
        rig.RotateYaw(turn);
        yield return Wait(0.8f);
        yield return RecenterHead(rig);
        bodyRestore = ReleaseHead;
        yield return StanceJudges.Baseline();
        ready(c);
    }

    /// <summary>Steepest stand tilt (deg) the flat-ground snap cases run on: a 90 degree snap on a 14.2 degree
    /// face moved each foot 0.4 m along the slope and the game lifted the downhill one 0.1 m (I5, I15, I17).</summary>
    const float LevelTilt = 3f;

    /// <summary>Mean hand-to-target error (m) after a <see cref="LevelStand"/> warp that fails setup as a folded arm.
    /// b25 g3: a folded left arm read 0.86-0.95 m from its controller, a resting one 0.18 m.</summary>
    const float MaxStandHandOff = 0.3f;

    /// <summary>Tilt (deg) of the stand: the game's ground normal (<c>CharacterData.groundNormal</c>, CharacterData.cs:66)
    /// and four down-rays 0.2 m around the feet (<see cref="Slope"/>), whichever is steepest.</summary>
    static float StandTilt(Character c)
    {
        float tilt = Vector3.Angle(c.data.groundNormal, Vector3.up);
        for (int i = 0; i < 4; i++)
            tilt = Mathf.Max(
                tilt,
                Slope(c.Center + Quaternion.Euler(0f, i * 90f, 0f) * Vector3.forward * 0.2f)
            );
        return tilt;
    }

    /// <summary>Keeps the body on a stand within <see cref="LevelTilt"/>: where it stands, else the segment's home spot
    /// and facing (<see cref="HomeStand"/>), else flat open ground nearby (<see cref="OpenSpotNear"/>), else a level
    /// <see cref="TestSlope"/> slab (removed after the step, or by <see cref="RemoveTestSlab"/>), each warp waited out to
    /// 2.2 s for the pivot's warp gate. Notes the stand's tilt, and <c>stand not level</c> when none was. With
    /// <paramref name="naturalGround"/> false it skips the home spot and open ground and only builds the slab, so a step
    /// that has already turned keeps its heading and a stand measured after its own pivot. After a stand that warped,
    /// with scripted hands, arms tracked and nothing held, it samples the arms for 1 s and fails setup when a hand stays
    /// over <see cref="MaxStandHandOff"/> off its target: an arm the warp left folded (#297).</summary>
    IEnumerator LevelStand(
        Character c,
        VRRig rig,
        string label,
        List<string> notes,
        bool naturalGround = true
    )
    {
        float tilt = StandTilt(c);
        string at = "where it stood";
        if (naturalGround && tilt > LevelTilt && HomeStand(out var spot, out var facing))
        {
            yield return FaceHome(rig, facing);
            yield return WarpStand(c, spot);
            yield return WaitFor(() => Time.time - c.timeLastWarped >= 2.2f, 3f);
            tilt = StandTilt(c);
            at = HomeNote(spot, facing);
        }
        if (naturalGround && tilt > LevelTilt && OpenSpotNear(Feet(c), LevelTilt) is { } flat)
        {
            yield return WarpStand(c, flat);
            yield return WaitFor(() => Time.time - c.timeLastWarped >= 2.2f, 3f);
            tilt = StandTilt(c);
            at = F($"flat ground at ({flat.x:0.00}, {flat.z:0.00})");
        }
        // A home spot on a 14.2 degree face with no flat ground within 5 m (vr.311, vr.315): a level slab, downhill first
        // so it floats clear of the ground rather than sinking into it (TestSlope is false with ground over its middle).
        if (tilt > LevelTilt)
        {
            var feet = Feet(c);
            var downhill = Flat(c.data.groundNormal);
            RaycastHit top = default;
            bool built = false;
            for (int i = 0; i < 8 && !built; i++)
                built = TestSlope(feet, Quaternion.Euler(0f, i * 45f, 0f) * downhill, 0f, out top);
            if (built)
            {
                yield return WarpStand(c, top.point);
                yield return WaitFor(() => Time.time - c.timeLastWarped >= 2.2f, 3f);
                tilt = StandTilt(c);
                at = F($"a level test slab at ({top.point.x:0.00}, {top.point.z:0.00})");
            }
            else
                RemoveTestSlab();
        }
        var driver = AvatarPoseDriver.Of(c);
        if (
            at != "where it stood"
            && VRInput.TestOverride != null
            && driver != null
            && c.data.currentItem == null
        )
        {
            if (driver.ArmWeight < 1f)
                notes.Add(
                    F($"{label}: arms not tracked after the stand (weight {driver.ArmWeight:0.00})")
                );
            else
            {
                var left = default(ArmSample);
                var right = default(ArmSample);
                yield return SampleArms(
                    c,
                    driver,
                    () => left,
                    v => left = v,
                    () => right,
                    v => right = v
                );
                foreach (var (side, s) in new[] { ("left", left), ("right", right) })
                {
                    float err = s.Count > 0 ? s.TargetError / s.Count : 0f;
                    if (err > MaxStandHandOff)
                        SetupFailed(
                            F(
                                $"{label}: {side} hand {err:0.00} m off its target after the stand's warp (an arm left folded, #297)"
                            )
                        );
                }
            }
        }
        notes.Add(F($"{label}: stand tilt {tilt:0.0} deg, {at}"));
        if (tilt > LevelTilt)
            notes.Add(F($"{label}: stand not level ({tilt:0.0} deg)"));
    }

    /// <summary>The scripted hands' poses, for <see cref="PlaceHands"/>.</summary>
    HandPoses HandsNow() =>
        (scriptLeft.Position, scriptLeft.Rotation, scriptRight.Position, scriptRight.Rotation);

    /// <summary>Carries the scripted hands with a walking or turning player, from their poses in <paramref name="from"/>:
    /// turned about <paramref name="pivot"/>, then moved. Left behind in the room they pull the mass centre the eye model
    /// rides, which a player's never do this way: 0.10 m off after vr.396's 1.2 m walk, 0.07 m in vr.45b (run 20).</summary>
    void PlaceHands(in HandPoses from, Vector3 pivot, Quaternion turn, Vector3 move)
    {
        scriptLeft.Position = pivot + turn * (from.Left - pivot) + move;
        scriptLeft.Rotation = turn * from.LeftTurn;
        scriptRight.Position = pivot + turn * (from.Right - pivot) + move;
        scriptRight.Rotation = turn * from.RightTurn;
    }

    /// <summary>Moves the scripted head (looking <paramref name="level"/>) and the hands with it from
    /// <paramref name="from"/> to <paramref name="to"/> off <paramref name="home"/> over <paramref name="seconds"/>, eased,
    /// or at a constant speed when <paramref name="linear"/>.</summary>
    IEnumerator MoveHead(
        Vector3 home,
        Quaternion level,
        HandPoses hands,
        Vector3 from,
        Vector3 to,
        float seconds,
        bool linear = false
    )
    {
        float t0 = Now;
        while (Now - t0 < seconds)
        {
            float k = (Now - t0) / seconds;
            var at = Vector3.Lerp(from, to, linear ? k : Mathf.SmoothStep(0f, 1f, k));
            ScriptHead(home + at, level);
            PlaceHands(hands, home, Quaternion.identity, at);
            yield return null;
        }
        ScriptHead(home + to, level);
        PlaceHands(hands, home, Quaternion.identity, to);
    }

    /// <summary>
    /// <c>vr.300-snap-turn-step</c>: with the head still, four 30 degree snaps one way and two the other,
    /// two of 45, a smooth 180 at 60 deg/s and a 90 at 150 deg/s (<c>VRRig.RotateYaw</c>, as the turn stick does). Each:
    /// I17 and I15 on the drawn root through it and the second after, the body's heading taking a snap within 0.1 s
    /// (<c>vr.300-heading</c>), I3 2 s after it and I5 over it all; then a rest for I4. Then the head held forward to
    /// about 0.12 m of debt (<see cref="HeadForDebt"/>), inside the band but in the step warning's stretch, through two
    /// 90 degree snaps and a 180 (<c>vr.300-inside-band</c>: no push, the root's travel per snap within I15's bound, the
    /// warning ticking on the off hand only, I19). C8, C9. On a level stand (<see cref="LevelStand"/>), so a filtered
    /// run and a full run judge the same ground.
    /// </summary>
    IEnumerator SnapTurnStepStep()
    {
        var notes = new List<string>();
        // Before the setup, as vr.311: a filtered run starts on the spawn's 14 degree face, where the snaps read slope
        // effects (I15 0.010-0.017 m off the pieces, a foot lifted 0.024 m) that a full run's stand does not show.
        var c0 = Character.localCharacter;
        var rig0 = VRRig.Instance;
        if (c0 != null && rig0 != null)
            yield return LevelStand(c0, rig0, "vr.300", notes);
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        // The setup's restore replaces the level slab's.
        OnRestore(RemoveTestSlab);
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var hands = HandsNow();
        ScriptHead(home, level);
        yield return null;
        var fails = new List<string>();
        var turns = new (string Name, float Degrees, float Rate)[]
        {
            ("snap 30 right 1", 30f, 0f),
            ("snap 30 right 2", 30f, 0f),
            ("snap 30 right 3", 30f, 0f),
            ("snap 30 right 4", 30f, 0f),
            ("snap 30 left 1", -30f, 0f),
            ("snap 30 left 2", -30f, 0f),
            ("snap 45 1", 45f, 0f),
            ("snap 45 2", 45f, 0f),
            ("smooth 180 at 60 deg/s", 180f, 60f),
            ("smooth 90 at 150 deg/s", 90f, 150f),
        };
        foreach (var (name, degrees, rate) in turns)
        {
            var whole = StanceSampler.Open();
            var judged = StanceSampler.Open();
            float took = float.NaN;
            if (rate <= 0f)
                yield return Snap(c, rig, degrees, t => took = t, trace: false);
            else
            {
                float seconds = Mathf.Abs(degrees) / rate;
                float t0 = Now;
                while (Now - t0 < seconds)
                {
                    rig.RotateYaw(Mathf.Sign(degrees) * rate * Time.unscaledDeltaTime);
                    yield return null;
                }
                yield return Wait(1f);
            }
            StanceSampler.Close(judged);
            StanceJudges.I17(name, judged, fails, notes);
            if (rate <= 0f)
            {
                StanceJudges.Judge(
                    "vr.300-heading",
                    took <= 0.1f,
                    F($"{name}: the heading took the snap in {took:0.00} s"),
                    "0.1 s",
                    fails,
                    notes,
                    judged
                );
                SnapTravel(name, judged, false, fails, notes);
            }
            else
            {
                // A smooth turn moves the root by the pivot's pieces: each physics step's RigShift for the rig turn it counted. A long
                // frame turns the rig its whole span at once and lands as one lump, which a speed against arm x rate read as a slide
                // (b35: 0.45 and 1.12 m/s with the root 0.002-0.004 m off its pieces). So I15 bounds the root's offset from its drawn
                // pieces at every frame, I5's measure, with the snap's limit (#205).
                StanceJudges.Judge(
                    "I15",
                    judged.RootOffPiecesMost <= StanceJudges.I15OffPieces && judged.Dropped < 0.01f,
                    F(
                        $"{name}: the drawn root at most {judged.RootOffPiecesMost:0.000} m off {judged.Pieces} pivot pieces as drawn ({judged.PieceTravel:0.000} m), the ledger dropped {judged.Dropped:0.000} m; its fastest 0.1 s {judged.RootSpeedMost:0.00} m/s, longest frame {judged.FrameMost * 1000f:0} ms"
                    ),
                    F(
                        $"{StanceJudges.I15OffPieces:0.000} m off the pieces at every frame, 0.01 m dropped"
                    ),
                    fails,
                    notes,
                    judged
                );
            }
            if (name == "snap 30 right 4")
                yield return ShotNow("C8-fourth-snap");
            yield return Wait(2f);
            StanceJudges.I3(c, name + ", 2 s after", false, fails, notes);
            StanceSampler.Close(whole);
            StanceJudges.I5(name, whole, fails, notes);
            if (degrees >= 180f)
            {
                yield return Witness("C9-after-180");
                yield return LookDownShot("C9-look-down");
            }
        }
        yield return StanceRest(7f);

        // 0.12 m of debt held inside the band, in the warning's stretch on purpose, through two 90 degree snaps and a 180.
        StanceJudges.Part = "vr.300-inside-band";
        var held = level * Vector3.forward * HeadForDebt(0.12f);
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        yield return Wait(1f);
        var heldWindow = StanceSampler.Open();
        foreach (float degrees in new[] { 90f, 90f, 180f })
        {
            string what = F($"snap {degrees:0} with 0.12 m of debt held");
            var w = StanceSampler.Open();
            rig.RotateYaw(degrees);
            yield return Wait(1f);
            StanceSampler.Close(w);
            StanceJudges.NoPush(StanceJudges.Part, what, w, fails, notes);
            SnapTravel(what, w, degrees >= 180f, fails, notes);
            StanceJudges.I17(what, w, fails, notes);
            yield return Wait(1f);
        }
        StanceSampler.Close(heldWindow);
        StanceJudges.OffHandTicks(
            "the 0.12 m debt held through the snaps",
            heldWindow,
            fails,
            notes
        );
        yield return MoveHead(home, level, hands, held, Vector3.zero, 0.6f);
        StanceJudges.Part = null;
        yield return StanceSettle();
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>One snap turn and the second after it, and when the body's heading took it: its offset from the look
    /// back where it was before, within 3 degrees. The two-client steps' snaps <paramref name="trace"/> every step;
    /// vr.300's no longer do, as its I17 judge checks the debt on every frame.</summary>
    static IEnumerator Snap(
        Character c,
        VRRig rig,
        float degrees,
        Action<float> took,
        bool trace = true
    )
    {
        float before = Mathf.DeltaAngle(RigDriver.BodyHeading(c, 0f), RigDriver.LookHeading(c, 0f));
        if (trace)
            RigDriver.TraceEveryStepUntil = Time.unscaledTime + 0.5f;
        rig.RotateYaw(degrees);
        float t0 = Now;
        bool taken = false;
        while (Now - t0 < 1f)
        {
            yield return null;
            float off = Mathf.DeltaAngle(
                RigDriver.BodyHeading(c, 0f),
                RigDriver.LookHeading(c, 0f)
            );
            if (!taken && Mathf.Abs(Mathf.DeltaAngle(off, before)) <= 3f)
            {
                taken = true;
                took(Now - t0);
            }
        }
    }

    /// <summary>I15 for a snap: the drawn root's travel within <see cref="StanceJudges.I15OffPieces"/> of the pivot's
    /// applied pieces once they are drawn, so no slide after it, and the ledger dropping under 0.01 m; a 180
    /// (<paramref name="halfTurn"/>) moves the root at most <see cref="StanceJudges.I15HalfTurn"/>.</summary>
    static void SnapTravel(
        string name,
        StanceWindow w,
        bool halfTurn,
        List<string> fails,
        List<string> notes
    ) =>
        StanceJudges.Judge(
            "I15",
            w.RootOffPieces <= StanceJudges.I15OffPieces
                && w.Dropped < 0.01f
                && (!halfTurn || w.RootMost <= StanceJudges.I15HalfTurn),
            F(
                $"{name}: the drawn root moved {w.RootMost:0.000} m, {w.RootOffPieces:0.000} m off {w.Pieces} pivot pieces ({w.PieceTravel:0.000} m), the ledger dropped {w.Dropped:0.000} m"
            ),
            halfTurn
                ? F(
                    $"{StanceJudges.I15OffPieces:0.000} m off the pieces, 0.01 m dropped, {StanceJudges.I15HalfTurn:0.000} m"
                )
                : F($"{StanceJudges.I15OffPieces:0.000} m off the pieces, 0.01 m dropped"),
            fails,
            notes,
            w
        );

    /// <summary>
    /// <c>vr.301-room-step</c>: the scripted head and hands step forward to about 0.08 m of debt
    /// (<see cref="HeadForDebt"/>) and hold it 6 s, inside the band (<c>vr.301-inside-band</c>: no push, no tick, I3),
    /// and back; step 0.3 m forward and hold (I6, I7, I3 at
    /// rest); step 0.6 m right at 0.6 m/s (I6, I7, the walk starting by the time the debt passes the at-once distance
    /// as <c>vr.301-at-once</c>, I11 with the drawn eyes' lead and lag along the step and the torso, the legs' pace as a note, no tick,
    /// I3 at rest); and home, with the vignette's peak over both steps (<c>vr.301-vignette</c>). In this run the I6
    /// tally of vr.45 and vr.301 is judged when the step ends. C15, C16.
    /// </summary>
    IEnumerator RoomStepStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var forward = level * Vector3.forward;
        var right = level * Vector3.right;
        var hands = HandsNow();
        ScriptHead(home, level);
        var fails = new List<string>();
        var notes = new List<string>();

        StanceJudges.Part = "vr.301-inside-band";
        var inside = StanceSampler.Open();
        var insideStep = forward * HeadForDebt(0.08f);
        yield return MoveHead(home, level, hands, Vector3.zero, insideStep, 0.6f);
        yield return Wait(6f);
        StanceSampler.Close(inside);
        StanceJudges.NoPush(StanceJudges.Part, "inside-band step", inside, fails, notes);
        StanceJudges.NoTick("inside-band step", inside, fails, notes);
        StanceJudges.I3(c, "inside-band step", false, fails, notes);
        yield return MoveHead(home, level, hands, insideStep, Vector3.zero, 0.6f);
        StanceJudges.Part = null;
        yield return StanceSettle();

        var near = forward * 0.3f;
        bool vignetting = true;
        float vignettePeak = 0f;
        StartCoroutine(PeakVignette(() => vignetting, v => vignettePeak = v));
        var step = StanceSampler.Open();
        yield return MoveHead(home, level, hands, Vector3.zero, near, 0.6f);
        yield return Wait(2.5f);
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        StanceSampler.Close(step);
        StanceJudges.I6("0.3 m step", step, fails, notes);
        StanceJudges.I7("0.3 m step", step, fails, notes);
        // About 0.30 x scale of debt against 0.35: too near the bound to judge intent, consistency only.
        StanceJudges.I20("0.3 m step", step, null, fails, notes);
        yield return StanceRest(7f);
        StanceJudges.I3(
            c,
            "0.3 m step",
            step.Pushes > 0 && LocomotionInput.StanceClosed,
            fails,
            notes
        );
        yield return Witness("C16-after-step");
        yield return LookDownShot("C16-look-down");

        var aside = near + right * 0.6f;
        var along = Flat(rig.Origin.TransformDirection(right));
        var walk = StanceSampler.Open(debtOver: LocomotionConfig.LeanRadius * rig.Scale);
        var meter = LegMeter.For(c, along);
        walkLead = walkLag = walkModelLead = float.NegativeInfinity;
        walkSampling = true;
        StartCoroutine(SampleWalkLead(c, rig, along));
        if (meter != null)
            StartCoroutine(TickLegs(meter));
        yield return MoveHead(home, level, hands, near, aside, 1f, linear: true);
        yield return Wait(2f);
        yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        walkSampling = false;
        vignetting = false;
        StanceSampler.Close(walk);
        StanceJudges.Judge(
            "vr.301-vignette",
            vignettePeak < 0.05f,
            F($"vignette peak {vignettePeak:0.00} over the 0.3 m and 0.6 m steps"),
            "0.05",
            fails,
            notes,
            walk
        );
        StanceJudges.I6("0.6 m step", walk, fails, notes);
        StanceJudges.I7("0.6 m step", walk, fails, notes);
        StanceJudges.I20("0.6 m step", walk, false, fails, notes);
        float late = walk.FirstPushAt - walk.DebtOverAt;
        // The push and the debt are both seen once per frame: one frame late is on time (flake-2: 0.06 s at 15 fps), as vr.317's drop allows (SelfTestRunner.StanceCases.cs:1560).
        float allow = Mathf.Max(0.05f, walk.FrameMost);
        StanceJudges.Judge(
            "vr.301-at-once",
            !float.IsNaN(walk.FirstPushAt) && (float.IsNaN(walk.DebtOverAt) || late <= allow),
            float.IsNaN(walk.FirstPushAt) ? "no push"
                : float.IsNaN(walk.DebtOverAt)
                    ? "the walk began before the debt reached the at-once distance"
                : F($"the walk began {late:0.00} s after the debt passed the at-once distance"),
            F($"by the time the debt passes it ({allow:0.00} s, longest frame)"),
            fails,
            notes,
            walk
        );
        // The legs' pace is a note here: over this step's 0.6 m (two or three stance phases, a sixth of it the coast
        // after the push) the meter read 0.37-0.82 on healthy walks across some 50 runs of four builds, and 0.43-0.49
        // on the walks #97 found broken, so no floor tells them apart. vr.396 judges the legs over its 1.2 m walk.
        float ratio = meter != null ? meter.Ratio : float.NaN;
        StanceJudges.Judge(
            "I11",
            walkLead <= MaxWalkLead
                && walkLag <= MaxWalkLag
                && !(walk.TorsoMost > StanceJudges.I11Torso),
            F(
                $"0.6 m step: drawn eyes led {walkLead:0.000} m and trailed {walkLag:0.000} m, torso {walk.TorsoMost:0.000} m forward of its baseline ({walk.TorsoNote}), {(meter != null ? meter.Note() : "no feet to read the legs from")}{(ratio < MinLegRatio ? F($", under vr.396's {MinLegRatio:0.0} floor") : "")} (note)"
            ),
            F(
                $"lead {MaxWalkLead:0.00} m, lag {MaxWalkLag:0.0} m, torso {StanceJudges.I11Torso:0.000} m"
            ),
            fails,
            notes,
            walk
        );
        StanceJudges.NoTick("0.6 m step", walk, fails, notes);
        yield return StanceRest(7f);
        StanceJudges.I3(
            c,
            "0.6 m step",
            walk.Pushes > 0 && LocomotionInput.StanceClosed,
            fails,
            notes
        );
        yield return MoveHead(home, level, hands, aside, Vector3.zero, 1f, linear: true);
        yield return StanceSettle();

        // Unjudged repeat for the picture: 0.2 s after the head stops on the sideways step.
        yield return MoveHead(home, level, hands, Vector3.zero, right * 0.6f, 1f, linear: true);
        yield return Wait(0.2f);
        yield return Witness("C15-side-step");
        yield return MoveHead(home, level, hands, right * 0.6f, Vector3.zero, 1f, linear: true);
        yield return StanceSettle();
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>
    /// <c>vr.302-glance-still</c>: the scripted head looks 70 degrees aside on its neck and back within a
    /// second, four times, then holds 3 s: I5 with the mass centre within 0.03 m over it all, I16's glance clause per
    /// glance, the head bone turned at least 50 degrees on the body at a peak (<c>vr.302-head-bone</c>); a rest for
    /// I4. Then the same from about 0.08 m of held debt (<see cref="HeadForDebt"/>), just before the warning's stretch:
    /// its start of 0.10 m less I16's 0.02 m (<c>vr.302-inside-band</c>). Then the same from the raw 0.09 m
    /// head offset, at the stretch's edge, the glance rule's check (<c>vr.302-stretch-edge</c>). No step warning tick
    /// in any part. C10, C11.
    /// </summary>
    IEnumerator GlanceStillStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        ScriptHead(home, level);
        // Recenter on the scripted head, so the glances start with no debt from the switch to it (rig run 1).
        yield return RecenterHead(rig);
        var fails = new List<string>();
        var notes = new List<string>();
        yield return Witness("C10-before");
        var still = StanceSampler.Open();
        float bone = 0f;
        yield return Glances(c, home, level, forward, fails, notes, b => bone = b);
        yield return Wait(3f);
        StanceSampler.Close(still);
        StanceJudges.I5("four glances and 3 s", still, fails, notes, 0.03f);
        // The head bone turns on the neck only with Avatar.HeadLook on (AvatarPoseDriver.Apply.cs).
        if (!AvatarConfig.Instance.HeadLook)
            notes.Add("Avatar.HeadLook off: head bone not judged");
        else
            StanceJudges.Judge(
                "vr.302-head-bone",
                bone >= 50f,
                F($"the head bone turned {bone:0} deg on the body at the peak"),
                "50 deg",
                fails,
                notes
            );
        yield return Witness("C10-after");
        yield return StanceRest(7f);

        StanceJudges.Part = "vr.302-inside-band";
        var held = forward * HeadForDebt(0.08f);
        yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
        yield return Wait(1f);
        var off = StanceSampler.Open();
        yield return Glances(c, home + held, level, forward, fails, notes, _ => { });
        yield return Wait(3f);
        StanceSampler.Close(off);
        StanceJudges.I5("four glances from about 0.08 m of debt", off, fails, notes, 0.03f);
        StanceJudges.NoTick("four glances from about 0.08 m of debt", off, fails, notes);

        // The raw 0.09 m head reads about 0.095 m of debt, so ToStep sits about 0.055 m held still. A scripted
        // glance's 0.011 m neck error takes it inside StepWarn.Stretch, so this part ticks unless the warning starts
        // late in a glance (StepWarn.GlanceMargin): a run read 21 ticks.
        StanceJudges.Part = "vr.302-stretch-edge";
        var edge = forward * 0.09f;
        yield return MoveHead(home, level, hands, held, edge, 0.6f);
        yield return Wait(1f);
        var atEdge = StanceSampler.Open();
        yield return Glances(c, home + edge, level, forward, fails, notes, _ => { });
        yield return Wait(3f);
        StanceSampler.Close(atEdge);
        StanceJudges.I5("four glances at the stretch's edge", atEdge, fails, notes, 0.03f);
        StanceJudges.NoTick("four glances at the stretch's edge", atEdge, fails, notes);
        yield return MoveHead(home, level, hands, edge, Vector3.zero, 0.6f);
        StanceJudges.Part = null;
        yield return StanceSettle();

        // Unjudged repeat for the picture: the glance's peak held 0.3 s.
        for (float t0 = Now; Now - t0 < 0.35f; )
        {
            ScriptGlance(home, level, forward, Now - t0);
            yield return null;
        }
        ScriptGlance(home, level, forward, 0.35f);
        yield return Wait(0.3f);
        yield return Witness("C11-glance-peak");
        for (float t0 = Now; Now - t0 < 0.35f; )
        {
            ScriptGlance(home, level, forward, 0.35f + (Now - t0), 0f);
            yield return null;
        }
        ScriptHead(home, level);
        yield return StanceSettle();
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>Four of <see cref="ScriptGlance"/>'s glances from <paramref name="home"/>, I16 over each; hands back
    /// the head bone's largest turn on the body.</summary>
    IEnumerator Glances(
        Character c,
        Vector3 home,
        Quaternion level,
        Vector3 forward,
        List<string> fails,
        List<string> notes,
        Action<float> bone
    )
    {
        float most = 0f;
        for (int g = 1; g <= 4; g++)
        {
            var glance = StanceSampler.Open();
            float t0 = Now;
            while (Now - t0 < 1f)
            {
                ScriptGlance(home, level, forward, Now - t0);
                yield return null;
                most = Mathf.Max(most, HeadBoneTurn(c));
            }
            StanceSampler.Close(glance);
            StanceJudges.I16(F($"glance {g}"), glance, 0.02f, fails, notes);
        }
        ScriptHead(home, level);
        bone(most);
    }

    /// <summary>How far the head bone (<c>refs.head</c>) faces off the body's heading, degrees, level.</summary>
    static float HeadBoneTurn(Character c)
    {
        var f = c.refs.head.transform.forward;
        float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        return Mathf.Abs(Mathf.DeltaAngle(yaw, RigDriver.BodyHeading(c, yaw)));
    }

    /// <summary>The scripted head of a glance <paramref name="t"/> seconds in: out over 0.35 s, held
    /// <paramref name="held"/> s, back over 0.35 s, at 70 degrees, turning on the scripted neck under eyes at
    /// <paramref name="home"/> looking along <paramref name="forward"/>.</summary>
    void ScriptGlance(Vector3 home, Quaternion level, Vector3 forward, float t, float held = 0.3f)
    {
        float k =
            t < 0.35f ? t / 0.35f
            : t < 0.35f + held ? 1f
            : t < 0.7f + held ? 1f - (t - 0.35f - held) / 0.35f
            : 0f;
        var q = Quaternion.Euler(0f, 70f * Mathf.SmoothStep(0f, 1f, k), 0f);
        ScriptHead(home, Quaternion.LookRotation(forward), q * level);
    }

    /// <summary>
    /// <c>vr.303-belt-look-down</c>: the belt slots hang from the player's tracked neck (#441) and still sit at the hips
    /// of the body the player sees (#51). The scripted head pitches on its neck from level to 60 degrees down, where the
    /// body stands back by the step back less its eyes' lead (vr.273). <c>vr.303-belt-neck</c>: at both, the point the
    /// layout is built around, recovered from the slots, is within 0.005 m of the tracked neck. <c>vr.303-belt</c> is the
    /// belt-from-hip check in the body's heading frame: the slots' mean, from the avatar's hip, may move by at most 0.1 m
    /// level (along the heading and across it) between the two, so the step back stays too small to leave the belt
    /// floating ahead of the hips (it was 0.28 m once). How far that point stands from S and from the head bone are notes
    /// (<see cref="NoteBeltPivot"/>).
    /// </summary>
    IEnumerator BeltLookDownStep()
    {
        var inv = BodyInventory.Instance;
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        if (!inv.Valid || c.refs.hip == null)
        {
            ReleaseHead();
            stepSkip = "body slots off";
            yield break;
        }
        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var fails = new List<string>();
        var notes = new List<string>();
        var rel = new Vector3[2];
        var neckOff = new float[2];
        float from = 0f;
        for (int p = 0; p < 2; p++)
        {
            float pitch = p * 60f;
            yield return PitchHead(home, level, from, pitch, 0.6f);
            from = pitch;
            yield return StanceSettle();
            if (stanceTimedOut)
            {
                ReleaseHead();
                Fail(F($"look {-pitch:0} deg: the walk was still running at the judge"));
                yield break;
            }
            var belt = Vector3.zero;
            var pivot = Vector3.zero;
            int n = 0;
            for (int i = 0; i < inv.Count; i++)
            {
                // The hotbar's belt slots only: the backpack's and the shoulders' sit elsewhere.
                var slot = inv.Slot(i);
                if (slot.GameSlot >= 3)
                    continue;
                var anchor = inv.Anchor(i);
                belt += rig.Origin.TransformPoint(anchor);
                // Anchor = pivot + R(body yaw)·Offset (BodySlotLayout.Anchor), and Facing = body yaw + Heading.
                var yaw = inv.Facing(i) * Quaternion.Euler(0f, -slot.Heading, 0f);
                pivot += anchor - yaw * slot.Offset.U();
                n++;
            }
            if (n == 0)
            {
                ReleaseHead();
                stepSkip = "no belt slots in the layout";
                yield break;
            }
            belt /= n;
            // Tracking space, where the slots are laid out: no world scale and no follow lag in it.
            pivot /= n;
            neckOff[p] = Vector3.Distance(pivot, TrackedNeck());
            // The belt from the hip in the body's heading frame: z along the heading, x across it.
            rel[p] =
                Quaternion.Euler(0f, -RigDriver.BodyHeading(c, 0f), 0f)
                * Flat0(belt - c.refs.hip.Rig.position);
            if (p > 0)
                NoteBeltPivot(c, rig, rig.Origin.TransformPoint(pivot), notes);
        }
        ReleaseHead();
        float d = Vector3.Distance(rel[1], rel[0]);
        StanceJudges.Judge(
            "vr.303-belt",
            d <= 0.1f,
            F(
                $"the belt from the hip in the body's frame moved {d:0.000} m between level and -60 (along {rel[0].z:0.000} to {rel[1].z:0.000} m)"
            ),
            "0.1 m",
            fails,
            notes
        );
        StanceJudges.Judge(
            "vr.303-belt-neck",
            Mathf.Max(neckOff[0], neckOff[1]) <= SlotOnNeck,
            F(
                $"the belt's neck point {neckOff[0]:0.000} m from the tracked neck at level, {neckOff[1]:0.000} m at -60"
            ),
            F($"{SlotOnNeck:0.000} m"),
            fails,
            notes
        );
        Conclude(fails, notes);
    }

    /// <summary>The body's neck point S this frame: the view's neck plus <see cref="RigDriver.BodyFromView"/>,
    /// at the view's neck's height (the judges read it level); null while the view is off the body.</summary>
    static Vector3? BodyNeckPoint(VRRig rig) =>
        RigDriver.BodyAnchor != null
            ? HeadNeck
                .Point(rig.Head.position.N(), rig.Head.rotation.N(), HeadNeck.Offset, rig.Scale)
                .U() + RigDriver.BodyFromView
            : null;

    /// <summary>Notes for <c>vr.303-belt</c>: the belt layout's neck pivot (<paramref name="pivot"/>, the point
    /// <c>BodySlotLayout.Anchor</c> builds the slots around) level from the body's neck point S and from the drawn
    /// avatar's head bone's joint (<c>refs.head</c>, Character.cs:502). Neither judges: the pivot is the player's tracked
    /// neck, so its distance to S is how far the body stands off the view, and the head bone's joint moves with the
    /// look-down pose.</summary>
    static void NoteBeltPivot(Character c, VRRig rig, Vector3 pivot, List<string> notes)
    {
        if (BodyNeckPoint(rig) is { } s)
            notes.Add(
                F(
                    $"vr.303-belt: the pivot {LevelOf(pivot - s):0.000} m level from the body's neck point S"
                )
            );
        var head = c.refs.head;
        notes.Add(
            head != null
                ? F(
                    $"vr.303-belt: the pivot {LevelOf(pivot - head.transform.position):0.000} m level from the head bone's joint"
                )
                : "vr.303-belt: no head bone to note"
        );
    }

    /// <summary>Impulse (per part, inside a 1 m radius) sent every physics step, as wind sends it (WindChillZone.cs:250), for
    /// <see cref="StancePushSeconds"/>: run 10's single impulse of 20 moved it 0.004 m against its planted feet. A
    /// steady push slides a standing scout without knocking it down. 10 at 50 Hz is about the 6 a frame at 90 Hz it
    /// was sent at before.</summary>
    const float StancePush = 10f;

    /// <summary>How long the push lasts (s). Run 12 stopped it once the mass centre had moved 0.08 m, at 0.10 s: the
    /// upper body rocks first, and the body came back to 0.033 m, too little to judge. Run 11's 0.11 s moved it
    /// 0.106 m.</summary>
    const float StancePushSeconds = 0.3f;

    /// <summary>
    /// <c>vr.304-push-moves-view</c>: a push on a standing body (the game's knockback RPC,
    /// <c>Character.RPCA_AddForceAtPosition</c>, Character.cs:460, as vr.07 sends it) is vanilla motion. I10: the view
    /// goes with the body (its level travel within 0.05 m of the body's after 2 s) and no stance walk starts in those
    /// 2 s, so a push is never walked back and peers never see the scout resist it. A push that moved the body under
    /// 0.05 m fails as too weak to judge, as today. C23.
    /// </summary>
    IEnumerator PushMovesViewStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var home = CaseHome(rig);
        ScriptHead(home, Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward)));
        yield return Wait(0.5f);
        yield return Witness("C23-before-push");
        var right = Vector3.Cross(Vector3.up, Flat(rig.Head.forward));
        var body0 = Vector3.ProjectOnPlane(RigDriver.ViewRoot(c), Vector3.up);
        var origin0 = Vector3.ProjectOnPlane(rig.Origin.position, Vector3.up);
        bool walked = false;
        float t0 = Now;
        float pushed = 0f;
        var tick = new WaitForFixedUpdate();
        while (Now - t0 < 2f)
        {
            if (Now - t0 < StancePushSeconds)
            {
                c.photonView.RPC(
                    "RPCA_AddForceAtPosition",
                    Photon.Pun.RpcTarget.All,
                    right * StancePush,
                    c.Center,
                    1f
                );
                pushed = Now - t0;
            }
            // Once a physics step, as wind pushes (WindChillZone.FixedUpdate, WindChillZone.cs:164, :250).
            yield return tick;
            walked |= RigDriver.StanceWalking;
        }
        var body = Vector3.ProjectOnPlane(RigDriver.ViewRoot(c), Vector3.up) - body0;
        var view = Vector3.ProjectOnPlane(rig.Origin.position, Vector3.up) - origin0;
        float apart = (view - body).magnitude;
        yield return Witness("C23-after-push");
        ReleaseHead();
        var fails = new List<string>();
        var notes = new List<string>();
        StanceJudges.Judge(
            "I10",
            !walked && apart <= 0.05f,
            F(
                $"push {pushed:0.00} s: body {body.magnitude:0.000} m, view {view.magnitude:0.000} m ({apart:0.000} m apart), stance walk {(walked ? "started" : "never started")}{(c.data.fallSeconds > 0f ? ", knocked down" : "")}"
            ),
            "0.05 m apart, no walk",
            fails,
            notes
        );
        if (body.magnitude < 0.05f)
            fails.Add(F($"the push moved the body {body.magnitude:0.000} m, not enough to judge"));
        Conclude(fails, notes);
    }

    /// <summary>Wind's reach, as <c>WindChillZone.forceRadius</c> (WindChillZone.cs:39).</summary>
    const float WindRadius = 2f;

    /// <summary>The storm's full force per part (<c>WindChillZone.windForce</c>, WindChillZone.cs:52), and a weak one: the
    /// range a hold capped at 2 m/s^2 could matter over.</summary>
    const float WindFull = 15f;
    const float WindWeak = 1f;

    /// <summary>How long a pass blows (s), and its ramp up, as <c>currentForceMult</c> (WindChillZone.cs:167).</summary>
    const float WindSeconds = 3f;
    const float WindRampSeconds = 1f;

    /// <summary>Seconds after the last force before a pass reads its travel, so the view's lag has closed.</summary>
    const float WindTailSeconds = 1f;

    /// <summary>Seconds after the first force <see cref="BodyHold"/> may still read an open gate: the marker reaches the
    /// gate on the next rendered frame, and then the next physics step, at 25 fps up to 0.06 s.</summary>
    const float WindGateSeconds = 0.15f;

    /// <summary>Latest the outside marker may call vr.305's full wind steady (s from the wind's start).</summary>
    const float WindSteadyMarkMax = 0.6f;

    /// <summary>The held room step of vr.305's full-wind pass is <see cref="LocomotionInput.StanceAtOnce"/> plus this
    /// (world m), 1 s into the wind, so the walk starts at once inside the steady window at any world scale instead of
    /// waiting out the delay into the wind's end.</summary>
    const float WindStepPast = 0.05f;

    /// <summary>What one <see cref="WindPass"/> read.</summary>
    sealed class WindRun
    {
        public float Body;
        public float Apart;
        public float View;
        public float ViewAlong;
        public int Held;
        public int Pushes;

        /// <summary>Walks started in the run: stance pushes whose index in their walk is 1 (a follow-up push is the
        /// same walk).</summary>
        public int Walks;

        public bool Marked;
        public bool Walked;
        public bool Down;

        /// <summary>Pivot pieces applied while the impulse rule held (an impulse fresh).</summary>
        public int FreshPieces;

        /// <summary>Seconds from the wind's start to the first steady outside mark; infinity when none came.</summary>
        public float SteadyAt = float.PositiveInfinity;

        /// <summary>The held room step along the wind (world m), zero without one.</summary>
        public float Step;
    }

    /// <summary>
    /// <c>vr.305-wind-through-glance</c>: wind moves body and view together at any strength, with the head still or
    /// looking around (#139). Wind-like impulses (<c>Character.RPCA_AddForceAtPosition</c>, Character.cs:460, every
    /// physics step as WindChillZone.cs:250 sends them, so the outside marker sees them) blow for 3 s, at a weak level
    /// and at the storm's full one, once with the head still and once with vr.302's glance repeating, from the same
    /// spot. I10 per run: the outside marker saw it, the hold let go after the first force, no stance walk, body and
    /// view within 0.05 m; the glance's travel within max(0.05 m, 15%) of the still head's. A run knocked down rides a
    /// ragdoll, so its travel and view aren't compared. Then the full wind once more with a held room step along the wind
    /// 1 s in, <c>AtOnce</c> plus <see cref="WindStepPast"/> world metres (<c>vr.305-wind-step</c>: one walk, the view's
    /// travel within max(0.05 m, 15%) of the still run's plus the step). The wind blows along a heading clear for 8 m
    /// over level ground (<see cref="ClearHeading"/>), since the full wind throws the body that far.
    /// Each level and the stepped pass record <c>vr.305-no-pivot-on-impulse</c>.
    /// A last pass sends zero force through the same RPC with the glance, as a storm does in shelter (#140): no outside
    /// force, and the rig origin within <see cref="MaxLeanDrift"/> level (I10).
    /// </summary>
    IEnumerator WindThroughGlanceStep()
    {
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var start = c.Center;
        var fails = new List<string>();
        var notes = new List<string>();
        var along = ClearHeading(
            c,
            VRRig.Instance,
            out float windTurn,
            out string windBlocked,
            8f,
            8f
        )
            ? Quaternion.Euler(0f, windTurn, 0f) * Flat(VRRig.Instance.Head.forward)
            : Flat(VRRig.Instance.Head.forward);
        if (windBlocked != null)
            notes.Add("no heading clear and level for 8 m, the wind blows ahead: " + windBlocked);
        bodyRestore += () =>
        {
            if (c != null)
                SandboxActions.Warp(c, start);
        };
        WindRun fullStill = null;
        foreach (var (level, impulse) in new[] { ("weak", WindWeak), ("full", WindFull) })
        {
            WindRun still = null;
            WindRun glancing = null;
            yield return WindPass(c, start, along * impulse, false, r => still = r);
            yield return WindPass(c, start, along * impulse, true, r => glancing = r);
            JudgeWind(level, still, glancing, fails, notes);
            fullStill = still;
        }
        WindRun stepped = null;
        yield return WindPass(c, start, along * WindFull, false, r => stepped = r, roomStep: true);
        JudgeWindStep(fullStill, stepped, fails, notes);
        WindRun zero = null;
        yield return WindPass(c, start, Vector3.zero, true, r => zero = r);
        StanceJudges.Judge(
            "I10",
            !zero.Marked && zero.View <= MaxLeanDrift,
            F(
                $"zero force: marked {zero.Marked}, view moved {zero.View:0.000} m, body {zero.Body:0.000} m"
            ),
            F($"not marked, {MaxLeanDrift:0.00} m"),
            fails,
            notes
        );
        Conclude(fails, notes);
    }

    /// <summary>One <see cref="WindThroughGlanceStep"/> pass from <paramref name="start"/>: placed there and recentered,
    /// <paramref name="wind"/> ramps up and blows, the head still or glancing, then the tail. With
    /// <paramref name="roomStep"/> the head and hands step <see cref="WindRun.Step"/> (world m, <c>AtOnce</c> plus
    /// <see cref="WindStepPast"/>) along the wind 1 s in and hold, and the tail waits out the walk.</summary>
    IEnumerator WindPass(
        Character c,
        Vector3 start,
        Vector3 wind,
        bool glance,
        Action<WindRun> done,
        bool roomStep = false
    )
    {
        var run = new WindRun();
        done(run);
        var rig = VRRig.Instance;
        var driver = AvatarPoseDriver.Of(c);
        SandboxActions.Warp(c, start);
        yield return Wait(0.5f);
        yield return WaitFor(
            () =>
                !c.warping
                && c.data.fullyConscious
                && c.data.isGrounded
                && !LocomotionInput.OutsideNow,
            ViewHoldGate.OutsideSeconds + 3f
        );
        if (LocomotionInput.OutsideNow)
            Fail("the last pass's outside force never ended");
        yield return RecenterHead(rig);
        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        ScriptHead(home, level);
        yield return Wait(0.5f);
        var body0 = Vector3.ProjectOnPlane(RigDriver.ViewRoot(c), Vector3.up);
        var origin0 = Vector3.ProjectOnPlane(rig.Origin.position, Vector3.up);
        var view0 = rig.Head.position;
        var along = wind.sqrMagnitude > 1e-6f ? wind.normalized : Flat(rig.Head.forward);
        var origin = new Bounds(rig.Origin.position, Vector3.zero);
        // The room step along the wind, in tracking space for the scripted head.
        var stepDir = Flat(rig.Origin.InverseTransformDirection(along));
        if (roomStep)
            run.Step = LocomotionInput.StanceAtOnce + WindStepPast;
        var tick = new WaitForFixedUpdate();
        int pushes0 = StanceCounters.Pushes;
        int pushList0 = StanceSampler.Pushes.Count;
        int steady0 = StanceCounters.SteadyMarks;
        int pieces = StanceCounters.Pieces;
        float t0 = Now;
        float gateBy = float.PositiveInfinity;
        while (Now - t0 < WindSeconds + WindTailSeconds)
        {
            float t = Now - t0;
            if (t < WindSeconds)
            {
                var force = wind * Mathf.Clamp01(t / WindRampSeconds);
                c.photonView.RPC(
                    "RPCA_AddForceAtPosition",
                    Photon.Pun.RpcTarget.All,
                    force,
                    c.Center,
                    WindRadius
                );
                if (float.IsPositiveInfinity(gateBy) && force.sqrMagnitude > 1e-6f)
                    gateBy = t + WindGateSeconds;
                if (glance)
                    ScriptGlance(home, level, forward, t % 1f);
            }
            else if (glance)
                ScriptGlance(home, level, forward, 1f);
            if (roomStep && t >= 1f)
            {
                var at =
                    stepDir * (run.Step / rig.Scale * Mathf.SmoothStep(0f, 1f, (t - 1f) / 0.6f));
                ScriptHead(home + at, level);
                PlaceHands(hands, home, Quaternion.identity, at);
            }
            // Once a physics step, as wind pushes (WindChillZone.FixedUpdate, WindChillZone.cs:164, :250).
            yield return tick;
            run.Marked |= LocomotionInput.OutsideNow;
            run.Walked |= RigDriver.StanceWalking;
            run.Down |= c.data.fallSeconds > 0f;
            // Only a piece after the mark: one landed earlier in the same tick saw no impulse (both are fixedTime).
            if (
                LocomotionInput.PivotHeldOff
                && StanceCounters.PieceAt > LocomotionInput.OutsideForceAt
            )
                run.FreshPieces += StanceCounters.Pieces - pieces;
            pieces = StanceCounters.Pieces;
            if (float.IsPositiveInfinity(run.SteadyAt) && StanceCounters.SteadyMarks > steady0)
                run.SteadyAt = Now - t0;
            if (t >= gateBy && driver != null && driver.BodyHeld)
                run.Held++;
            origin.Encapsulate(rig.Origin.position);
        }
        if (roomStep)
            yield return WaitFor(() => StanceQuiet, StanceWaitMax);
        var body = Vector3.ProjectOnPlane(RigDriver.ViewRoot(c), Vector3.up) - body0;
        var view = Vector3.ProjectOnPlane(rig.Origin.position, Vector3.up) - origin0;
        run.Body = body.magnitude;
        run.Apart = (view - body).magnitude;
        run.View = FlatSize(origin);
        run.ViewAlong = Vector3.Dot(rig.Head.position - view0, along);
        run.Pushes = StanceCounters.Pushes - pushes0;
        // A follow-up push from a leftover past HoldBand is part of the same walk (the I7 decision).
        for (int i = pushList0; i < StanceSampler.Pushes.Count; i++)
        {
            if (StanceSampler.Pushes[i].Index == 1)
                run.Walks++;
        }
        ScriptHead(home, level);
    }

    /// <summary>One wind level's I10 verdicts: each run's, and the glance's travel against the still head's.</summary>
    static void JudgeWind(
        string level,
        WindRun still,
        WindRun glancing,
        List<string> fails,
        List<string> notes
    )
    {
        NoPivotOnImpulse(level, still.FreshPieces + glancing.FreshPieces, fails, notes);
        foreach (var (name, run) in new[] { ("still", still), ("glance", glancing) })
            StanceJudges.Judge(
                "I10",
                run.Marked && run.Held == 0 && !run.Walked && (run.Down || run.Apart <= 0.05f),
                F(
                    $"{level} {name}: marked {run.Marked}, hold on {run.Held} steps after the first force, stance walk {run.Walked}, body {run.Body:0.000} m ({run.Apart:0.000} m from the view){(run.Down ? ", knocked down" : "")}"
                ),
                "marked, no hold, no walk, 0.05 m apart",
                fails,
                notes
            );
        if (still.Down || glancing.Down)
        {
            notes.Add(level + ": knocked down, travel not compared");
            return;
        }
        float most = Mathf.Max(0.05f, 0.15f * still.Body);
        StanceJudges.Judge(
            "I10",
            Mathf.Abs(glancing.Body - still.Body) <= most,
            F(
                $"{level}: the glance moved the body {glancing.Body:0.000} m, the still head {still.Body:0.000} m"
            ),
            F($"{most:0.000} m"),
            fails,
            notes
        );
        if (level == "full" && still.Body < 0.05f)
            fails.Add(F($"full: moved the body {still.Body:0.000} m, too little to judge"));
    }

    /// <summary><c>vr.305-no-pivot-on-impulse</c>: no pivot piece while an impulse is fresh (the pivot's outside
    /// gate, <see cref="LocomotionInput.PivotHeldOff"/>), counted each physics step of the passes.</summary>
    static void NoPivotOnImpulse(
        string level,
        int pieces,
        List<string> fails,
        List<string> notes
    ) =>
        StanceJudges.Judge(
            "vr.305-no-pivot-on-impulse",
            pieces == 0,
            F($"{level}: {pieces} pivot pieces while an impulse was fresh"),
            "0 pieces",
            fails,
            notes
        );

    /// <summary><c>vr.305-wind-step</c>: in full wind the outside marker calls the force steady within
    /// <see cref="WindSteadyMarkMax"/> of its start, the held room step (world m, along the wind) walks once (a
    /// follow-up push in the same walk is the same walk, at most <see cref="StanceWalk.MaxPushes"/> pushes), and the
    /// view travels the still run's way plus the step's, within max(0.05 m, 15%) (so the absorb never took the wind's
    /// travel).</summary>
    static void JudgeWindStep(
        WindRun still,
        WindRun stepped,
        List<string> fails,
        List<string> notes
    )
    {
        NoPivotOnImpulse("full step", stepped.FreshPieces, fails, notes);
        float step = stepped.Step;
        float want = still.Body + step;
        float most = Mathf.Max(0.05f, 0.15f * still.Body);
        float off = stepped.ViewAlong - want;
        StanceJudges.Judge(
            "vr.305-wind-step",
            !stepped.Down
                && stepped.SteadyAt <= WindSteadyMarkMax
                && stepped.Walks == 1
                && stepped.Pushes <= LocomotionInput.StanceMaxPushes
                && Mathf.Abs(off) <= most,
            F(
                $"{stepped.Walks} walks ({stepped.Pushes} pushes), the view travelled {stepped.ViewAlong:0.000} m against {want:0.000} m (the still run's {still.Body:0.000} m and the step's {step:0.000} m){(stepped.Down ? ", knocked down" : "")}, steady mark at {stepped.SteadyAt:0.00} s"
            ),
            F(
                $"steady mark by {WindSteadyMarkMax:0.0} s, 1 walk, at most {LocomotionInput.StanceMaxPushes} pushes, {most:0.000} m"
            ),
            fails,
            notes
        );
    }

    /// <summary>Most the drawn eyes may lead the view while walking forward (m, along the walk): the view trails a
    /// stick walk by at most rig.camera's 0.1 m body follow lag, and room-scale's walk may coast a little past.</summary>
    const float MaxWalkLead = 0.15f;

    /// <summary>vr.395: seconds into the stick walk before its torso is judged: the walk fade has taken the held lean
    /// out (<see cref="BodyStance.WalkFadeSeconds"/>) and the ragdoll followed (#293).</summary>
    const float WalkTorsoFrom = BodyStance.WalkFadeSeconds + 0.1f;

    /// <summary>vr.395: most the lean may bend a walk once the fade has taken the held lean out (deg). It owes nothing
    /// then; 10 to 12 were the gait's own head travel read as a lean (#380).</summary>
    const float MaxWalkBend = 3f;

    /// <summary>Most the drawn eyes may trail the view walking in the room (I11, m): where a look 45 degrees down shows
    /// the ground in place of the own feet.</summary>
    const float MaxWalkLag = 0.5f;

    /// <summary>The animated legs' speed against the ground's (<see cref="WalkForwardStep"/>): 1 when the stance foot
    /// stays put. Outside this the legs visibly run ahead of, or drag behind, the body. The floor is vanilla's own gait
    /// floor: <c>vr.390-walk-legs-flat</c> read 0.55-0.65 with VR off, and vr.395 read 0.55 and 0.71 across two
    /// runs, with PeakXR's only part in that gait <c>input.movementInput</c>, what the animator
    /// (CharacterAnimations.cs:185-186) and the force (Bodypart.cs:291-298) read in vanilla (#97).</summary>
    const float MinLegRatio = 0.5f;

    const float MaxLegRatio = 1.6f;

    static AccessTools.FieldRef<Bodypart, Vector3> animOffset;

    /// <summary>The animated legs' pace against the ground's over physics steps, all of it and under 0.5 move input
    /// (#97: the stance walk pushes mostly at 0.27-0.46): the stance foot (the lower animated foot,
    /// <c>Bodypart.targetOffsetRelativeToHip</c>, Bodypart.cs:39, :130) moves back along the hip at the legs' speed, so
    /// its world travel is the slip. The animation runs on the physics step (CharacterRagdoll.cs:155-174), so the frame
    /// rate does not change the reading.</summary>
    sealed class LegMeter
    {
        readonly Character c;
        readonly Bodypart left;
        readonly Bodypart right;
        readonly Vector3 along;
        float legs;
        float legsLow;
        float groundLow;
        int stance = -1;
        Vector3 lastFoot;
        Vector3 lastHip;

        LegMeter(Character c, Bodypart left, Bodypart right, Vector3 along)
        {
            this.c = c;
            this.left = left;
            this.right = right;
            this.along = along;
        }

        /// <summary>Metres the body walked at pace.</summary>
        public float Ground { get; private set; }

        /// <summary>The legs' pace over the ground's, NaN under 0.05 m of walking.</summary>
        public float Ratio => Ground > 0.05f ? legs / Ground : float.NaN;

        /// <summary>A meter for walking along <paramref name="along"/>, null without feet.</summary>
        public static LegMeter For(Character c, Vector3 along)
        {
            animOffset ??= GameMember.Field<Bodypart, Vector3>("targetOffsetRelativeToHip");
            var parts = c.refs.ragdoll.partDict;
            return
                parts.TryGetValue(BodypartType.Foot_L, out var l)
                && parts.TryGetValue(BodypartType.Foot_R, out var r)
                ? new LegMeter(c, l, r, along)
                : null;
        }

        /// <summary>Once per physics step.</summary>
        public void Tick()
        {
            // The stance foot's animated place in the world: the hip plus its animated offset (Bodypart.WorldTargetPos).
            var hip = c.refs.hip.transform.position;
            var l = hip + animOffset(left);
            var r = hip + animOffset(right);
            int now = l.y <= r.y ? 0 : 1;
            var foot = now == 0 ? l : r;
            float hipStep = Vector3.Dot(hip - lastHip, along);
            // Walking pace only: the start and the stop are the gait blending in and out.
            if (now == stance && hipStep > 0.3f * Time.fixedDeltaTime)
            {
                float slip = hipStep - Vector3.Dot(foot - lastFoot, along);
                legs += slip;
                Ground += hipStep;
                if (c.input.movementInput.magnitude < 0.5f)
                {
                    legsLow += slip;
                    groundLow += hipStep;
                }
            }
            stance = now;
            lastFoot = foot;
            lastHip = hip;
        }

        /// <summary>The ratio, whole and split at 0.5 move input.</summary>
        public string Note()
        {
            float groundHigh = Ground - groundLow;
            return F(
                $"legs {Ratio:0.00} x the ground speed over {Ground:0.00} m (input under 0.5: {(groundLow > 0.05f ? legsLow / groundLow : float.NaN):0.00} over {groundLow:0.00} m; 0.5 and over: {(groundHigh > 0.05f ? (legs - legsLow) / groundHigh : float.NaN):0.00} over {groundHigh:0.00} m)"
            );
        }
    }

    /// <summary>Reports the shown vignette's peak strength (<see cref="LocomotionDriver.Intensity"/>) each frame while
    /// <paramref name="running"/>, at most 60 s so a step that timed out does not leave it running.</summary>
    static IEnumerator PeakVignette(Func<bool> running, Action<float> peak)
    {
        float most = 0f;
        float t0 = Now;
        while (running() && Now - t0 < 60f)
        {
            most = Mathf.Max(most, LocomotionDriver.Intensity);
            peak(most);
            yield return null;
        }
    }

    /// <summary>Ticks <paramref name="meter"/> every physics step while <see cref="walkSampling"/>.</summary>
    IEnumerator TickLegs(LegMeter meter)
    {
        var tick = new WaitForFixedUpdate();
        while (walkSampling)
        {
            yield return tick;
            meter.Tick();
        }
    }

    /// <summary>
    /// <c>vr.390-walk-legs-flat</c>, flat runs only: the same reading as vr.395 with VR off, the move input held full
    /// forward by the input patch (<see cref="SelfTestInputPatch.WalkUntil"/>) and nothing of PeakXR's in the gait, so
    /// the note is the game's own baseline for <see cref="MinLegRatio"/> (#97). Fails outside the same limits; a walk
    /// that something blocks is skipped. Not a stance step: with VR off no view is placed for the judges.
    /// </summary>
    IEnumerator WalkLegsFlatStep()
    {
        var c = Character.localCharacter;
        var meter = c != null ? LegMeter.For(c, c.data.lookDirection_Flat.normalized) : null;
        if (meter == null)
        {
            Fail("no character or feet");
            yield break;
        }
        var tick = new WaitForFixedUpdate();
        float until = Now + 1.2f;
        SelfTestInputPatch.WalkUntil = until;
        while (Now < until)
        {
            yield return tick;
            meter.Tick();
        }
        var note = "flat walk: " + meter.Note();
        if (meter.Ground < 0.5f)
            SetupSkip("the walk was blocked: " + note);
        else if (meter.Ratio < MinLegRatio || meter.Ratio > MaxLegRatio)
            Fail(note);
        else
            stepNote = note;
    }

    bool walkSampling;
    float walkLead;
    float walkLag;
    float walkModelLead;

    /// <summary>The drawn eyes' lead and lag on the view along <paramref name="along"/> (and the eye model's lead), at the
    /// end of each rendered frame, where the view, the eye model and the eye renderers are the same frame's. Read after
    /// a physics step, the renderers were up to a frame and a step ahead of the view (vr.395: 0.216 m against
    /// the model's 0.085 m at 2.5 m/s).</summary>
    IEnumerator SampleWalkLead(Character c, VRRig rig, Vector3 along)
    {
        var end = new WaitForEndOfFrame();
        float t0 = Now;
        while (walkSampling && Now - t0 < 15f && c != null)
        {
            yield return end;
            var view = rig.Head.position;
            if (RigDriver.TryEyeRenderers(c, out var drawn))
            {
                float lead = Vector3.Dot(drawn - view, along);
                walkLead = Mathf.Max(walkLead, lead);
                walkLag = Mathf.Max(walkLag, -lead);
            }
            if (BodyNeckPoint(rig) is { } neck)
            {
                // The eye model ahead of S by the neck's level offset at the body's heading.
                var forward =
                    Quaternion.Euler(0f, RigDriver.BodyHeading(c, rig.Origin.eulerAngles.y), 0f)
                    * Vector3.forward;
                var model =
                    neck
                    - BodyStance.BodyNeck(default, forward.N(), HeadNeck.Offset, rig.Scale).U();
                walkModelLead = Mathf.Max(walkModelLead, Vector3.Dot(model - view, along));
            }
        }
    }

    /// <summary>
    /// <c>vr.395-walk-forward-stick</c> and <c>vr.396-walk-forward-room</c>: walking forward, the body stays with the
    /// head and the legs keep pace with it (a tester saw the scout bend and its legs outrun the body). Both: the body
    /// warped onto the segment's home spot and facing (<see cref="HomeStand"/>), 2.2 s for the warp's pivot gate, then
    /// turned to a heading clear and level to 3 m when one exists (a note when not); first an
    /// unjudged reference walk, the same stick input from the head at home, then a warp back to the start. Stick: then from the
    /// head held 0.12 m forward (inside the band, along the walk), the move stick held forward 1.2 s
    /// (<c>vr.395-walk-bend</c>: the lean at most <see cref="MaxWalkBend"/> after its fade; <c>vr.395-walk</c>:
    /// drawn eyes leading the view by at most 0.15 m, the physical torso within 0.05 m forward of the reference walk's peak, since the torso clause (#169) catches PeakXR's bend,
    /// not the game's own run pose that a standing baseline counts; the torso read from
    /// <see cref="WalkTorsoFrom"/> into the walk, once it has faded the held lean, a standing lean vr.45 judges (#293),
    /// the line printing both torsos; the legs' ratio 0.5-1.6; I18: the offset within
    /// 0.05 m 1 s after the stop when the walk went past it, never larger than it started, and the view moving only along the body's own
    /// travel). Room: the scripted head and hands walk 1.2 m forward over 2 s (I11: the drawn eyes leading by at most
    /// 0.15 m and trailing by at most 0.5 m, the legs' ratio; <c>I11-torso</c>: the torso's peak within 0.05 m forward
    /// of the same unjudged stick reference walk's, run first as the stick branch's, since the room walk too carries the
    /// game's run pose (#294)). The drawn eyes are read at the end of every rendered frame (<see cref="SampleWalkLead"/>), the legs
    /// every physics step (<see cref="LegMeter"/>). C17, C18 from unjudged repeats.
    /// </summary>
    IEnumerator WalkForwardStep(bool room)
    {
        // Both walks start on the segment's home spot on a lane level to the stick walk's 3 m, not wherever the earlier
        // steps left the body (a run started 0.5 m up an uphill lane, where the body bounced): the room walk runs the
        // stick reference walk too (#294), and a slope under it would shift its torso peak.
        string id = room ? "vr.396" : "vr.395";
        var homeNotes = new List<string>();
        Vector3? homeFeet = null;
        var c0 = Character.localCharacter;
        var rig0 = VRRig.Instance;
        if (!HomeStand(out var homeSpot, out var homeFacing))
            homeNotes.Add(id + ": no settle home spot");
        else if (c0 != null && rig0 != null)
        {
            yield return FaceHome(rig0, homeFacing);
            yield return WarpStand(c0, homeSpot);
            // The pivot's 1 s warp gate would refuse the lane turn's pieces (as RealSnaps waits).
            yield return WaitFor(() => Time.time - c0.timeLastWarped >= 2.2f, 3f);
            homeFeet = homeSpot;
            homeNotes.Add(id + ": stood on " + HomeNote(homeSpot, homeFacing));
            // StanceSetup's ClearHeading tries a turn of 0 first, so it keeps this lane.
            if (ClearHeading(c0, rig0, out float lane, out _, levelFor: 3f))
            {
                rig0.RotateYaw(lane);
                yield return Wait(0.8f);
            }
            else
                homeNotes.Add(
                    id
                        + ": no lane level to 3 m from the home spot, the walk runs on the setup's clear heading"
                );
        }
        Character c = null;
        yield return StanceSetup(x => c = x);
        if (c == null)
            yield break;
        var rig = VRRig.Instance;
        var driver = AvatarPoseDriver.Of(c);
        if (driver == null || LegMeter.For(c, Vector3.zero) == null)
        {
            ReleaseHead();
            Fail("no pose driver or feet");
            yield break;
        }
        var home = CaseHome(rig);
        var level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        bool hand = !VRInput.LeftHanded;
        // The reference walk, both branches: the same stick walk from no offset, its own unjudged window, then back
        // to the start. Its torso peak is the game's own run pose, which the room walk's torso clause also reads (#294).
        var start = homeFeet ?? Feet(c);
        ScriptHead(home, level);
        var reference = StanceSampler.Open();
        Script(hand).Stick = new Vector2(0f, 1f);
        yield return Wait(1.2f);
        Script(hand).Stick = Vector2.zero;
        yield return Wait(1f);
        StanceSampler.Close(reference);
        float torsoRef = reference.TorsoMost;
        yield return WarpStand(c, start);
        yield return Wait(2.2f);
        yield return RecenterHead(rig);
        home = CaseHome(rig);
        level = Quaternion.LookRotation(Flat(VRInput.HeadRotation * Vector3.forward));
        var forward = level * Vector3.forward;
        var hands = HandsNow();
        var held = room ? Vector3.zero : forward * 0.12f;
        ScriptHead(home, level);
        if (!room)
        {
            yield return MoveHead(home, level, hands, Vector3.zero, held, 0.6f);
            yield return Wait(1f);
        }
        else
            yield return Wait(0.3f);
        var along = Flat(rig.Origin.rotation * forward);
        walkLead = walkLag = walkModelLead = float.NegativeInfinity;
        walkSampling = true;
        StartCoroutine(SampleWalkLead(c, rig, along));
        float bend = 0f;
        float walkBend = 0f;
        var meter = LegMeter.For(c, along);
        var tick = new WaitForFixedUpdate();
        float seconds = room ? 2f : 1.2f;
        var w = StanceSampler.Open();
        StanceWindow walking = null;
        var debt0 = RigDriver.StanceDebt;
        var root0 = StanceSampler.Root;
        float t0 = Now;
        if (!room)
            Script(hand).Stick = new Vector2(0f, 1f);
        while (Now - t0 < seconds)
        {
            if (!room && walking == null && Now - t0 >= WalkTorsoFrom)
                walking = StanceSampler.Open();
            if (room)
            {
                var walked = forward * (1.2f * Mathf.SmoothStep(0f, 1f, (Now - t0) / seconds));
                ScriptHead(home + walked, level);
                PlaceHands(hands, home, Quaternion.identity, walked);
            }
            yield return tick;
            bend = Mathf.Max(bend, driver.LeanDegrees);
            if (walking != null)
                walkBend = Mathf.Max(walkBend, driver.LeanDegrees);
            meter.Tick();
        }
        Script(hand).Stick = Vector2.zero;
        walkSampling = false;
        if (!room)
            yield return Wait(1f);
        StanceSampler.Close(w);
        if (walking != null)
            StanceSampler.Close(walking);
        var fails = new List<string>();
        var notes = new List<string>(homeNotes);
        float ratio = meter.Ratio;
        bool legs = ratio >= MinLegRatio && ratio <= MaxLegRatio;
        notes.Add(
            F(
                $"{(room ? "room" : "stick")} walk: drawn eyes led the view by {walkLead:0.000} m at most and trailed it by {walkLag:0.000} m (eye model led {walkModelLead:0.000} m), target bend {bend:0.0} deg at most, {meter.Note()}"
            )
        );
        if (float.IsNaN(ratio))
            fails.Add(F($"the body walked only {meter.Ground:0.000} m at pace: nothing to judge"));
        if (room)
        {
            // How long the body hangs behind a player who has stopped, a reading for #325.
            float stopped = Now;
            yield return WaitFor(() => StanceJudges.EyesOff(c, out _) <= 0.1f, 3f);
            notes.Add(
                F(
                    $"room walk: the drawn eyes {StanceJudges.EyesOff(c, out _):0.000} m off the view {Now - stopped:0.00} s after the head stopped"
                )
            );
            StanceJudges.Judge(
                "I11",
                walkLead <= MaxWalkLead && walkLag <= MaxWalkLag && legs,
                F(
                    $"room walk: drawn eyes led {walkLead:0.000} m and trailed {walkLag:0.000} m, legs {ratio:0.00} x the ground"
                ),
                F(
                    $"lead {MaxWalkLead:0.00} m, lag {MaxWalkLag:0.0} m, legs {MinLegRatio:0.0}-{MaxLegRatio:0.0}"
                ),
                fails,
                notes,
                w
            );
            StanceJudges.Judge(
                "I11-torso@vr.396-walk-forward-room",
                !(w.TorsoMost - torsoRef > StanceJudges.I11Torso),
                F(
                    $"room walk: the physical torso {w.TorsoMost:0.000} m forward of its baseline ({w.TorsoNote}) against {torsoRef:0.000} m on the reference walk, {w.TorsoMost - torsoRef:0.000} m past it"
                ),
                F($"{StanceJudges.I11Torso:0.000} m past the reference walk"),
                fails,
                notes,
                w
            );
        }
        else
        {
            // The torso is read once the walk has faded the held 0.12 m lean, a standing lean vr.45 judges (#293).
            StanceJudges.Judge(
                "vr.395-walk",
                walkLead <= MaxWalkLead
                    && walking != null
                    && !(walking.TorsoMost - torsoRef > StanceJudges.I11Torso)
                    && legs,
                walking == null
                    ? F(
                        $"stick walk: the walk never ran {WalkTorsoFrom:0.0} s, so no walking torso was read (drawn eyes led {walkLead:0.000} m, legs {ratio:0.00} x the ground)"
                    )
                    : F(
                        $"stick walk: drawn eyes led {walkLead:0.000} m, the physical torso {walking.TorsoMost:0.000} m forward of its baseline once the walk faded the lean ({walking.TorsoNote}) against {torsoRef:0.000} m on the reference walk ({w.TorsoMost:0.000} m with the held lean before it, {w.TorsoNote}), legs {ratio:0.00} x the ground"
                    ),
                F(
                    $"lead {MaxWalkLead:0.00} m, torso {StanceJudges.I11Torso:0.000} m past the reference walk, legs {MinLegRatio:0.0}-{MaxLegRatio:0.0}"
                ),
                fails,
                notes,
                w
            );
            StanceJudges.Judge(
                "vr.395-walk-bend",
                // The held lean before the walk has to have bent it, or a closed lean gate would pass.
                walkBend <= MaxWalkBend
                    && bend > MaxWalkBend,
                F(
                    $"stick walk: the lean bent the body {walkBend:0.0} deg at most after its fade, {bend:0.0} deg before it"
                ),
                F($"{MaxWalkBend:0} deg after the fade, more before it"),
                fails,
                notes,
                w
            );
            JudgeStickReturn(
                debt0,
                RigDriver.StanceDebt,
                StanceSampler.Root - root0,
                w,
                fails,
                notes
            );
        }
        yield return StanceSettle();

        // Unjudged repeats for the pictures.
        if (room)
        {
            yield return MoveHead(home, level, hands, forward * 1.2f, Vector3.zero, 2f);
            yield return StanceSettle();
            yield return MoveHead(home, level, hands, Vector3.zero, forward * 1.2f, 2f);
            yield return Wait(0.2f);
            yield return Witness("C17-walk-end");
        }
        else
        {
            Script(hand).Stick = new Vector2(0f, 1f);
            yield return Wait(1f);
            yield return Witness("C18-stick-walk");
            Script(hand).Stick = Vector2.zero;
        }
        yield return StanceSettle();
        ReleaseHead();
        Conclude(fails, notes);
    }

    /// <summary>I18 for vr.395: the offset <paramref name="from"/> at the stick's start and <paramref name="to"/> 1 s after
    /// its release. When the body's own travel (<paramref name="moved"/>) went at least the offset toward the head, the
    /// offset left is within the walk's 0.05 m band; it never ends larger than it started; and the view's displacement
    /// never led the body's along the body's travel (the cumulative lead, <see cref="StanceWindow.LeadMost"/>).</summary>
    static void JudgeStickReturn(
        Vector3 from,
        Vector3 to,
        Vector3 moved,
        StanceWindow w,
        List<string> fails,
        List<string> notes
    )
    {
        var level0 = new Vector2(from.x, from.z);
        float start = level0.magnitude;
        float end = new Vector2(to.x, to.z).magnitude;
        bool past =
            start > 1e-3f && Vector2.Dot(new Vector2(moved.x, moved.z), level0 / start) >= start;
        StanceJudges.Judge(
            "I18",
            (!past || end <= 0.05f)
                && end <= start + 0.005f
                && !(w.LeadMost > 0.002f)
                && w.ViewTravel <= w.RootTravel + 0.01f,
            F(
                $"offset {start:0.000} m at the stick's start, {end:0.000} m 1 s after the stop ({(past ? "the body's travel went past it" : "the body's travel fell short of it")}); the view travelled {w.ViewTravel:0.000} m on the body's {w.RootTravel:0.000} m; the view led the body's travel by at most {w.LeadMost:0.0000} m (per frame {w.ViewPastMost:0.0000} m), the stick share took {w.StickAbsorbed:0.000} m"
            ),
            "0.05 m, not larger, 0.002 m lead",
            fails,
            notes,
            w
        );
    }
}
