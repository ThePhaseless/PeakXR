using System;
using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.Interact.Climb;
using PeakXR.Interact.Lights;
using PeakXR.Interact.Physical;
using PeakXR.Inventory;
using PeakXR.Rig;
using PeakXR.UI.Affordances;
using PeakXR.UI.Common;
using PeakXR.VR;
using PeakXR.XR;
using PeakXR.XRInput;
using UnityEngine;
using UnityEngine.XR;

namespace PeakXR.Sandbox;

/// <summary>
/// Clauses of existing steps that stand in for a person in a headset: a recenter lying down (#343, vr.341c), a lit torch
/// carried past one's own fuse (#352, use.Rocketpack), two resting hands on a line (#357, vr.42 and vr.43), the eye
/// tracker's direction (#303, vr.632), and a press that drifts and a hand on a slot's edge (#324, vr.22 and vr.495).
/// Each fails as <c>setup:</c> when it did not meet the case it is about.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>How far (m) and how often (Hz) a resting hand shakes.</summary>
    const float HandShake = 0.003f;
    const float HandShakeHz = 8f;

    static float ShakeAt(float t) => HandShake * Mathf.Sin(2f * Mathf.PI * HandShakeHz * t);

    // ---------------------------------------------------------------- #343

    /// <summary>The tall player of the clause: far from the standing adult's 1.65 m a lying head used to fall back to.</summary>
    const float TallEye = 1.85f;

    /// <summary>
    /// #343, in a run: recenters at <see cref="TallEye"/>, lying down at 0.3 m with the headset known to be worn, and
    /// without floor tracking. Each time the eyes must be at the scout's standing eye height, and the Auto world scale
    /// the standing player's: lying down does not resize the world. Without a floor nobody's height is known, so there it
    /// is a standing adult's. The caller recenters on the real head afterwards.
    /// </summary>
    IEnumerator RecentersAtHeights(Character c, VRRig rig, List<string> fails, List<string> notes)
    {
        var mode = CameraFeature.WorldScaleModeEntry;
        var modeWas = mode.Value;
        bool floorWas = XRRuntimeInfo.FloorTracking;
        void Back()
        {
            XRBootstrapDriver.SelfTestPresence = null;
            XRRuntimeInfo.FloorTracking = floorWas;
            mode.Value = modeWas;
        }
        bool over = false;
        OnRestore(() =>
        {
            if (over)
                return;
            Back();
            rig.Recenter();
        });
        mode.Value = WorldScaleMode.Auto;
        XRBootstrapDriver.SelfTestPresence = () => true;
        yield return Wait(0.1f);
        var at = headAt;
        var level = headTurn;
        var hands = HandsNow();
        float standing = float.NaN;
        float tallScale = float.NaN;
        IEnumerator Case(string what, bool floor, float y, float real)
        {
            XRRuntimeInfo.FloorTracking = floor;
            ScriptHead(new Vector3(at.x, y, at.z), level);
            PlaceHands(hands, at, Quaternion.identity, Vector3.up * (y - at.y));
            yield return Wait(0.1f);
            bool recentered = false;
            Action on = () => recentered = true;
            rig.Recentered += on;
            rig.Recenter();
            yield return WaitFor(() => recentered, 2f);
            rig.Recentered -= on;
            // A scale that would change does so behind this blink or the next one, and a crouched body stands up.
            yield return Wait(1f);
            float Want() => WorldScale.RigScale(WorldScale.Auto(real, RigDriver.ScaleEyes.Avatar));
            yield return WaitFor(
                () =>
                    FadeView.Alpha < FadedAbove
                    && Mathf.Abs(rig.Scale - Want()) <= 0.002f
                    && !c.data.isCrouching
                    && c.data.isGrounded,
                3f
            );
            var head = rig.Head.position;
            float eye = Terrain(head, Vector3.down, 4f, out var ground)
                ? head.y - ground.point.y
                : float.NaN;
            var note = F(
                $"{what}, headset at {y:0.00} m: the eyes {eye:0.00} over the ground, world scale {1f / rig.Scale:0.000} for {RigDriver.ScaleEyes.Real:0.00} m eyes"
            );
            notes.Add(note);
            if (!recentered)
                fails.Add($"{what}: no recenter");
            else if (float.IsNaN(standing))
            {
                standing = eye;
                tallScale = rig.Scale;
            }
            if (!(Mathf.Abs(eye - standing) <= 0.05f))
                fails.Add(F($"{note}, want the {standing:0.00} of the standing player"));
            if (Mathf.Abs(rig.Scale - Want()) > 0.002f)
                fails.Add(F($"{note}, want scale {1f / Want():0.000} ({real:0.00} m eyes)"));
        }
        yield return Case("standing tall", true, TallEye, TallEye);
        float avatar = RigDriver.ScaleEyes.Avatar;
        if (RigDriver.StandingEyeMeasured && !(Mathf.Abs(standing - avatar) <= 0.1f))
            fails.Add(
                F($"the tall player's eyes are at {standing:0.00}, the scout's {avatar:0.00}")
            );
        yield return Case("lying down, worn", true, 0.3f, TallEye);
        yield return Case(
            "no floor tracking",
            false,
            0.1f,
            HeightCalibration.DefaultStandingEyeHeight
        );
        if (Mathf.Abs(tallScale - rig.Scale) < 0.05f)
            fails.Add(
                F(
                    $"setup: scale {1f / tallScale:0.000} for the tall player is a standing adult's, so nothing shows a fallback"
                )
            );
        Back();
        over = true;
        yield return Wait(0.1f);
    }

    // ---------------------------------------------------------------- #357

    string lineHoldNote = "";
    string lineHoldFail;

    /// <summary>
    /// #357: both hands hold the rope or vine for 5 s with <see cref="HandShake"/> of shake along it. The climb point may
    /// not move and the arms may ask for nothing. Stamina falls by the game's own cost of hanging there
    /// (<paramref name="idlePerSecond"/>, half or less of what climbing costs) and by no more. God mode, under which
    /// nothing is spent, is off meanwhile.
    /// </summary>
    IEnumerator HoldTheLine(
        Func<bool> climbing,
        Func<float> percent,
        Func<float, Vector3> point,
        Vector3 along,
        float idlePerSecond
    )
    {
        lineHoldNote = "";
        lineHoldFail = null;
        yield return WaitFor(
            () => ClimbHands.HandAnchored(true) && ClimbHands.HandAnchored(false),
            0.5f
        );
        if (!ClimbHands.HandAnchored(true) || !ClimbHands.HandAnchored(false))
        {
            lineHoldFail =
                $"setup: not both hands hold the line (left {ClimbHands.HandAnchored(true)}, right {ClimbHands.HandAnchored(false)}): {TraversalGrips.LastNote}";
            yield break;
        }
        var c = Character.localCharacter;
        bool god = SandboxActions.GodMode;
        SandboxActions.SetStamina(1f, 0f);
        // The pull that brought the hand here has run out by then.
        yield return Wait(0.5f);
        var axis = VRRig.Instance.Origin.InverseTransformDirection(along);
        Vector3 left = Script(true).Position,
            right = Script(false).Position;
        float from = percent(),
            low = from,
            high = from,
            stick = 0f;
        float before = c.data.currentStamina;
        float game = Time.time;
        bool held = true;
        for (float start = Now; Now - start < 5f && held; )
        {
            var off = axis * ShakeAt(Now - start);
            Script(true).Position = left + off;
            Script(false).Position = right + off;
            yield return null;
            held = climbing() && ClimbHands.HandAnchored(true) && ClimbHands.HandAnchored(false);
            low = Mathf.Min(low, percent());
            high = Mathf.Max(high, percent());
            stick = Mathf.Max(stick, Mathf.Abs(ClimbHands.StickInput.y));
        }
        game = Time.time - game;
        float spent = before - c.data.currentStamina;
        float idle = idlePerSecond * Ascents.climbStaminaMultiplier * game;
        Script(true).Position = left;
        Script(false).Position = right;
        if (god)
            SandboxActions.SetGodMode(true);
        float moved = held ? Vector3.Distance(point(low), point(high)) : float.NaN;
        lineHoldNote = F(
            $"both hands held {game:0.0} s with {HandShake * 1000f:0} mm of {HandShakeHz:0} Hz shake: climb point moved {moved:0.000} m, arm stick at most {stick:0.00}, stamina {before:0.000} less {spent:0.000} (the game's hang costs {idle:0.000})"
        );
        if (!held)
            lineHoldFail = "two still hands lost the line: " + lineHoldNote;
        else if (moved > 0.01f || stick > 0f)
            lineHoldFail = "two still hands climbed: " + lineHoldNote;
        else if (spent > idle * 1.2f + 0.002f)
            lineHoldFail = "two still hands cost more stamina than hanging does: " + lineHoldNote;
        else if (idle > 0f && spent <= 0f)
            lineHoldFail =
                "setup: no stamina was spent at all, so the cost is unproven: " + lineHoldNote;
    }

    // ---------------------------------------------------------------- #352

    /// <summary>
    /// #352: the touch on one's own fuse grows with the world scale, so at its largest (<see cref="WorldScale.Max"/>,
    /// scripted) a lit torch held with a natural wrist beside the hip, at each belt slot and at both shoulders, 1.5 s
    /// each, must not light the pack on one's own back. The light takes <see cref="RocketFuseHold"/>.
    /// </summary>
    IEnumerator NoLightByAccident(bool left)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var inv = BodyInventory.Instance;
        var mv = c.refs.movement;
        var fuseGo = c.refs.backpackHandler.rocketPackFuse;
        yield return WaitFor(() => fuseGo != null && fuseGo.activeInHierarchy, 1f);
        var fuse = fuseGo != null ? fuseGo.GetComponentInChildren<RocketFuse>(true) : null;
        var fuseCol = fuse != null ? fuse.GetComponentInChildren<Collider>(true) : null;
        var flame = HeldItem() != null ? FireGestures.FlamePoint(HeldItem()) : null;
        if (fuseCol == null || flame == null || !inv.Valid)
        {
            Fail(
                $"setup: fuse collider {fuseCol != null}, flame {flame != null}, body slots {inv.Valid}: no light by accident to rule out"
            );
            yield break;
        }
        var mode = CameraFeature.WorldScaleModeEntry;
        var scale = CameraFeature.WorldScaleEntry;
        var modeWas = mode.Value;
        float scaleWas = scale.Value;
        float rigWas = rig.Scale;
        void Back()
        {
            mode.Value = modeWas;
            scale.Value = scaleWas;
        }
        OnRestore(Back);
        IEnumerator Landed(float want)
        {
            yield return WaitFor(
                () => Mathf.Abs(rig.Scale - want) <= 0.002f && FadeView.Alpha < FadedAbove,
                4f
            );
            yield return Wait(0.5f);
        }
        scale.Value = WorldScale.Max;
        mode.Value = WorldScaleMode.Manual;
        yield return Landed(1f / WorldScale.Max);
        if (Mathf.Abs(rig.Scale - 1f / WorldScale.Max) > 0.002f)
        {
            Fail(F($"setup: world scale {1f / rig.Scale:0.00}, not {WorldScale.Max:0.00}"));
            yield break;
        }
        FreeTurn(left);
        bool Lit() => mv.rocketLit || mv.rocketActive;
        string spots = "";
        float nearest = float.MaxValue;
        IEnumerator Hold(string where, Func<Vector3> at)
        {
            yield return MoveTrack(left, at(), 0.4f);
            float gap = float.MaxValue,
                progress = 0f;
            for (float start = Now; Now - start < 1.5f && !Lit(); )
            {
                SetHand(left, at());
                yield return null;
                var torch = HeldItem();
                if (torch == null || !HandLights.IsLit(torch) || !(Lit() || fuse.IsInteractible(c)))
                {
                    Fail(
                        $"setup: at {where} no lit torch in hand or a fuse that takes no light, so this proves nothing"
                    );
                    yield break;
                }
                gap = Mathf.Min(gap, FireGestures.OwnFuseGap(c, fuseCol, flame.position));
                var game = Interaction.instance;
                if (game != null && ReferenceEquals(game.currentHeldInteractible, fuse))
                    progress = Mathf.Max(progress, game.constantInteractableProgress);
            }
            nearest = Mathf.Min(nearest, gap);
            spots += F(
                $"{where} {gap:0.00}{(progress > 0f ? F($" (light begun, {progress:0.00})") : "")}, "
            );
        }
        HeadFrame(out var head, out _, out var right);
        var side = left ? -right : right;
        yield return Hold("beside the hip", () => head + side * 0.3f + Vector3.down * 0.75f);
        for (int i = 0; i < inv.Count && stepOk && !Lit(); i++)
        {
            int slot = i;
            string where =
                inv.Slot(i).GameSlot < BodySlotLayout.MaxHotbar ? $"belt slot {i}"
                : !inv.Slot(i).Back ? "the pack's belt slot"
                : Vector3.Dot(inv.Anchor(i) - head, side) > 0f ? "the torch's shoulder"
                : "the other shoulder";
            yield return Hold(where, () => inv.Anchor(slot));
        }
        noLightNote = F(
            $"at world scale {1f / rig.Scale:0.00} the lit torch kept {nearest:0.00} or more off the own fuse (touch {FireGestures.OwnFuseTouch:0.00}): {spots.TrimEnd(',', ' ')}"
        );
        if (Lit())
        {
            // Lit: the flight is waited out, or the teardown warps a flying body.
            warpedForProp = true;
            yield return StandUp(left);
            yield return WaitFor(() => mv.rocketActive, WornRocketFuse + 1f);
            yield return WaitFor(() => !mv.rocketActive, 8f);
            yield return WaitFor(() => c.data.isGrounded, 6f);
            Fail("a torch carried past lit the player's own fuse: " + noLightNote);
            yield break;
        }
        if (!stepOk)
            yield break;
        Back();
        yield return MoveTrack(
            left,
            head
                + side * 0.35f
                + Vector3.down * 0.2f
                + Flat(VRInput.HeadRotation * Vector3.forward) * 0.1f,
            0.4f
        );
        yield return Landed(rigWas);
    }

    string noLightNote = "";

    // ---------------------------------------------------------------- #303

    const string EyeGazeId = "vr.632-eye-gaze";

    /// <summary>
    /// #303: the direction the eye tracker's gaze is read in. A driver outside (rig 2's own headset, or SteamVR-MCP) turns
    /// the eyes left, right, up and down; <see cref="VRInput.GazeRotation"/> in the head's frame must read the angle sent
    /// within 1 degree, the own scout's pupils, which the mirror and friends draw, must go to that side, and the pose
    /// ride (<paramref name="ride"/>) must carry it. All three are judged against the angle sent, so a sign turned in one
    /// cannot hide in the next. With pictures of the face.
    /// </summary>
    IEnumerator SentGaze(
        Renderer eye,
        Vector2 scale,
        float settle,
        float residual,
        Func<PosePacket?> ride,
        List<string> notes
    )
    {
        if (!RigDriven(EyeGazeId))
        {
            notes.Add("the tracker's direction not read (no -peakxr-rig-driver, step not named)");
            yield break;
        }
        var trackers = new List<InputDevice>();
        InputDevices.GetDevicesWithCharacteristics(
            InputDeviceCharacteristics.EyeTracking,
            trackers
        );
        if (trackers.Count == 0)
        {
            notes.Add("the tracker's direction not read: this runtime offers no eye tracker");
            yield break;
        }
        // Yaw left and pitch up are positive for the driver, as for the head (RigDrive.MoveHead).
        var sent = new (string Name, float Yaw, float Pitch)[]
        {
            ("left", 20f, 0f),
            ("right", -20f, 0f),
            ("up", 0f, 12f),
            ("down", 0f, -12f),
        };
        static Quaternion Read() =>
            Quaternion.Inverse(XRInputSampler.SampledHeadRotation) * VRInput.GazeRotation;
        for (int i = 0; i < sent.Length; i++)
        {
            var (name, yaw, pitch) = sent[i];
            var want = Quaternion.Euler(-pitch, -yaw, 0f);
            var from = EyeAt(eye);
            EmitDrive(
                EyeGazeId,
                F($"{i + 1}/{sent.Length} set_eye_gaze yaw {yaw:0} pitch {pitch:0}"),
                new[] { RigDrive.EyeGaze(0f, yaw, pitch) }
            );
            yield return WaitFor(
                () => VRInput.GazeTracked && Quaternion.Angle(Read(), want) <= 1f,
                i == 0 ? 10f : 3f
            );
            if (!VRInput.GazeTracked)
            {
                Fail($"gaze {name}: sent, never read as tracked");
                break;
            }
            var read = Read() * Vector3.forward;
            var aim = want * Vector3.forward;
            yield return Wait(settle);
            var at = EyeAt(eye);
            notes.Add(
                F(
                    $"gaze {name}: sent ({aim.x:0.000}, {aim.y:0.000}), read ({read.x:0.000}, {read.y:0.000}), pupils ({at.x:0.000}, {at.y:0.000})"
                )
            );
            if (Vector3.Angle(read, aim) > 1f)
                Fail(
                    F(
                        $"gaze {name}: read {Vector3.Angle(read, aim):0.0} deg off the angle sent: right {read.x:0.000}, up {read.y:0.000}, want {aim.x:0.000}, {aim.y:0.000}"
                    )
                );
            JudgeEye($"gaze {name}", at, ExpectEye(want, scale), from, residual);
            var packet = ride();
            if (
                packet is not { HasGaze: true } p
                || Mathf.Abs(p.Gaze.X - aim.x) > 0.02f
                || Mathf.Abs(p.Gaze.Y - aim.y) > 0.02f
            )
                Fail(
                    F(
                        $"gaze {name}: the pose ride carries {(packet is { HasGaze: true } q ? F($"({q.Gaze.X:0.000}, {q.Gaze.Y:0.000})") : "none")}, want ({aim.x:0.000}, {aim.y:0.000})"
                    )
                );
            yield return Witness("gaze-" + name);
        }
        EmitDrive(EyeGazeId, "the gaze lost", new[] { RigDrive.EyeGaze(0f, 0f, 0f, false) });
        yield return WaitFor(() => !VRInput.GazeTracked, 3f);
    }

    // ---------------------------------------------------------------- #324

    /// <summary>Latest (s) a press may begin once the hand rests on the chest: the dwell
    /// (<see cref="SelfUseDwell.BodyDwell"/>, 0.6) and a few slow frames.</summary>
    const float SlowestPressStart = 1f;

    /// <summary>Use times (s) long enough for <see cref="DriftInThePress"/>.</summary>
    const float DriftMinUse = 3f;

    /// <summary>What the last <see cref="DriftInThePress"/> met, and why it proves nothing (null: it does).</summary>
    string driftNote = "";
    string driftVoid;

    /// <summary>
    /// #324, one frame per step while a press is under way: the hand goes out from the chest, its wrist kept, to the last
    /// place a press could have started (the item touching, the hand counting), then 4 cm farther over 0.4 s, rests, comes
    /// back, and the head nods down at it. Only <c>Body.Exit</c> and <see cref="BodyZones.HandRideOut"/>
    /// keep the press out there, so a press that goes on proves them.
    /// </summary>
    IEnumerator DriftInThePress(bool left, Vector3 chest, Vector3 forward)
    {
        driftNote = "";
        driftVoid = "the drift and the nod did not finish before the use did";
        const float drift = 0.04f;
        HoldTurn(left, Script(left).Rotation);
        float edge = 0f;
        // Out until a fresh press would no longer count. Two frames a step: the hand's pose reaches the gesture then.
        for (float off = 0f; off < 0.4f; off += 0.02f)
        {
            SetHand(left, chest + forward * off);
            yield return null;
            yield return null;
            if (!HeldGestures.HandAtBody || HeldGestures.BodyGap > 0f)
                break;
            edge = off;
        }
        for (float start = Now; Now - start < 0.6f; )
        {
            SetHand(left, chest + forward * (edge + drift * Mathf.Clamp01((Now - start) / 0.4f)));
            yield return null;
        }
        bool hand = HeldGestures.HandAtBody;
        float gap = HeldGestures.BodyGap;
        driftNote = F(
            $"4 cm out from {edge:0.00} m ahead of the chest: the hand counting {hand}, the item {gap:0.000} m off the body"
        );
        for (float start = Now; Now - start < 0.3f; )
        {
            SetHand(
                left,
                chest + forward * ((edge + drift) * (1f - Mathf.Clamp01((Now - start) / 0.3f)))
            );
            yield return null;
        }
        FreeTurn(left);
        // A nod on the neck, as a person's: pitched about the eyes, the belt would rise into the hand.
        var eye = VRInput.HeadPosition;
        var level = LevelNow();
        for (float start = Now; Now - start < 0.7f; )
        {
            float t = Now - start;
            float down = Mathf.Min(Mathf.Clamp01(t / 0.2f), Mathf.Clamp01((0.7f - t) / 0.2f));
            ScriptHead(eye, level, level * Quaternion.Euler(45f * down, 0f, 0f));
            yield return null;
        }
        ReleaseHead();
        driftNote += ", then a 45 degree nod";
        driftVoid =
            hand && gap <= 0f
                ? "a fresh press would have counted at the drift's end too: " + driftNote
                : null;
    }

    /// <summary>
    /// #324: a holding hand at the edge of its lit slot, <see cref="HandShake"/> either way across where a release starts
    /// to count, for 2 s: the slot keeps it, its cue stays up and no tick repeats. Null, or why it failed.
    /// </summary>
    IEnumerator ShakeAtSlotEdge(bool left, int slot)
    {
        var inv = BodyInventory.Instance;
        var c = Character.localCharacter;
        float edge = inv.Slot(slot).Radius * BodySlotLayout.ReleaseReach;
        HeadFrame(out var head, out _, out _);
        var outward = Flat(inv.Anchor(slot) - head);
        Vector3 At(float off) => inv.Anchor(slot) + outward * (edge + off);
        float Over() => Vector3.Distance(VRInput.Hand(left).Position, inv.Anchor(slot)) - edge;
        // Well clear of the slot it was just drawn from first: a draw's own grip stows only after that (and ticks). Then
        // just inside its edge, at rest there until the cue says what a release does.
        yield return MoveTrack(left, At(0.15f), 0.4f);
        yield return MoveTrack(left, At(-0.006f), 0.3f);
        for (float start = Now; Now - start < SelfUseDwell.BodyDwell + 0.4f; )
        {
            SetHand(left, At(-0.006f));
            yield return null;
        }
        bool cue = AffordanceDrawn(left);
        if (inv.HeldSlot(c, left) != slot || !cue)
        {
            Fail(
                $"setup: resting just inside slot {slot}'s edge, the release answers at slot {inv.HeldSlot(c, left)} and the cue shows {cue}"
            );
            yield break;
        }
        int ticks = inv.StowTicks,
            crossed = 0,
            lost = 0,
            dark = 0,
            frames = 0;
        bool outside = false;
        float cast = 0f;
        for (float start = Now; Now - start < 2f; frames++)
        {
            SetHand(left, At(ShakeAt(Now - start)));
            yield return null;
            bool over = Over() > 0f;
            if (over != outside)
                crossed++;
            outside = over;
            lost += inv.HeldSlot(c, left) == slot && inv.Hovered(slot) ? 0 : 1;
            dark += AffordanceDrawn(left) ? 0 : 1;
            cast = Mathf.Max(cast, HeldItem() != null ? HeldItem().castProgress : 0f);
        }
        ticks = inv.StowTicks - ticks;
        slotEdgeNote = F(
            $"a hand shaking on slot {slot}'s edge crossed it {crossed} times in {frames} frames: slot lost on {lost}, cue dark on {dark}, {ticks} more stow ticks, cast {cast:0.00}"
        );
        if (crossed < 6)
            Fail("setup: the shake barely crossed the edge: " + slotEdgeNote);
        else if (lost > 0 || dark > 0 || ticks > 0 || cast > 0f)
            Fail("the lit slot flickers at its edge: " + slotEdgeNote);
    }

    string slotEdgeNote = "";

    static bool AffordanceDrawn(bool left) => AffordanceRuntime.HoverDrawn(left, out _);
}
