using System.Collections;
using System.Collections.Generic;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Interact.Lights;
using PeakXR.Interact.Physical;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.627 (#250): diagnostics for the worn Rocketpack, never a FAIL on what they find. Part 1 asks whether the hand
/// weld taking a held torch back breaks the light of the worn fuse: the torch hand reaches over the shoulder to the
/// fuse fast enough for the weld to let the torch go, then holds still. Part 2 logs the torso's up and the hands
/// through worn flights: one with the hands where part 1 left them, one with the torch hand held far out.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Seconds each leg of vr.627's over-the-shoulder reach takes: a fast reach, which the drawn hand trails
    /// (0.43-0.49 m behind the controller in the runs that lost a light, #235).</summary>
    const float RocketDiagLeg = 0.15f;

    /// <summary>Seconds vr.627 holds the controller still at the fuse after the reach.</summary>
    const float RocketDiagHold = 4f;

    /// <summary>Seconds between two samples of a worn flight's log (about 10 Hz).</summary>
    const float RocketDiagSample = 0.1f;

    IEnumerator RocketWeldDiag(Item rocketItem)
    {
        var c = Character.localCharacter;
        var torchPrefab = FindItem(SandboxActions.Items, "Torch");
        if (rocketItem == null || torchPrefab == null)
        {
            SetupSkip("needs a Rocketpack and a Torch");
            yield break;
        }
        FireGestures.TraceLightFor(30f);
        OnRestore(() => FireGestures.TraceLightFor(0f));
        // A lit torch in hand, as FlameToFuse lights one.
        yield return GiveAndHold(torchPrefab);
        if (!stepOk)
            yield break;
        bool tl = LocalHold.ItemInLeftHand;
        yield return GripForUse(tl);
        Script(tl).Trigger = 1f;
        yield return WaitFor(
            () => HeldItem() != null && HandLights.IsLit(HeldItem()),
            GameTiming.Budget(GameTiming.UseSeconds(HeldItem()))
        );
        Script(tl).Trigger = 0f;
        if (HeldItem() == null || !HandLights.IsLit(HeldItem()))
        {
            SetupSkip("the torch did not light in hand");
            yield break;
        }
        // The flame out to its side while the other hand wears the pack (as use.Rocketpack's clause B).
        HeadFrame(out var head, out var forward, out var right);
        yield return MoveTrack(
            tl,
            head + right * (tl ? -0.35f : 0.35f) + forward * 0.1f - Vector3.up * 0.2f,
            0.4f
        );
        yield return WornWear(rocketItem, !tl);
        if (!stepOk || c.player.backpackSlot.backpackType != BackpackSlot.BackpackType.Rocketpack)
        {
            SetupSkip("the Rocketpack was not worn: " + (failNote ?? wornPick));
            stepOk = true;
            failNote = null;
            yield break;
        }
        var notes = new List<string>();
        yield return RocketDiagReach(tl, notes);
        if (stepSkip != null)
            yield break;
        // Part 2: a flight with the hands as part 1 left them, lit by the game's own cast (RocketFuse.cs:101-111) when
        // the reach did not light it.
        yield return RocketDiagFlight(
            "flight A, torch hand where the reach left it",
            tl,
            null,
            notes
        );
        // Then a fresh pack, the torch hand held far out from the body through the flight.
        warpedForProp = true;
        yield return WarpBack();
        yield return Wait(1f);
        yield return WornWear(rocketItem, !tl);
        if (!stepOk || c.player.backpackSlot.backpackType != BackpackSlot.BackpackType.Rocketpack)
        {
            notes.Add(
                "flight B not run: the second Rocketpack was not worn ("
                    + (failNote ?? wornPick)
                    + ")"
            );
            stepOk = true;
            failNote = null;
        }
        else
        {
            HeadFrame(out head, out forward, out right);
            var far = head + right * (tl ? -0.7f : 0.7f) + forward * 0.3f - Vector3.up * 0.1f;
            yield return RocketDiagFlight("flight B, torch hand held far out", tl, far, notes);
        }
        stepNote = string.Join("; ", notes);
    }

    /// <summary>
    /// vr.627 part 1: the <paramref name="left"/> torch hand from beside the head up over its shoulder and down onto
    /// the worn fuse, each leg in <see cref="RocketDiagLeg"/>, the flame turned onto the fuse once, then the
    /// controller held still for <see cref="RocketDiagHold"/> s (no steer, no clamp to the arm). Every change of the
    /// weld (AvatarPoseDriver.HeldReleased), the flame's touch (0.12 m, FireGestures), the game's held cast on the fuse
    /// (Interaction.currentHeldInteractible, its progress) and the light is noted with its time, and the verdict
    /// says whether the weld took the torch back during the fuse's hold, and whether that hold then ended unlit.
    /// </summary>
    IEnumerator RocketDiagReach(bool left, List<string> notes)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var mv = c.refs.movement;
        var fuseGo = c.refs.backpackHandler.rocketPackFuse;
        yield return WaitFor(() => fuseGo != null && fuseGo.activeInHierarchy, 1f);
        var fuse = fuseGo != null ? fuseGo.GetComponentInChildren<RocketFuse>(true) : null;
        var torch = HeldItem();
        var flame = torch != null ? FireGestures.FlamePoint(torch) : null;
        if (fuse == null || flame == null)
        {
            SetupSkip(
                fuse == null ? "the worn Rocketpack shows no fuse" : "no torch flame in hand"
            );
            yield break;
        }
        var fuseCol = fuse.GetComponentInChildren<Collider>();
        Vector3 Touch() => fuseCol != null ? fuseCol.bounds.center : fuse.transform.position;
        float Off() =>
            fuseCol != null
                ? Vector3.Distance(fuseCol.ClosestPointOnBounds(flame.position), flame.position)
                : Vector3.Distance(Touch(), flame.position);
        Vector3 Track(Vector3 world) => rig.Origin.InverseTransformPoint(world);
        var driver = AvatarPoseDriver.Of(c);
        bool Welded() => driver == null || !driver.HeldReleased;
        bool Lit() => mv.rocketLit || mv.rocketActive;
        bool Held() =>
            Interaction.instance != null
            && ReferenceEquals(Interaction.instance.currentHeldInteractible, fuse);
        FreeTurn(left);
        float lead = Mathf.Min(
            Vector3.Distance(Track(rig.Hand(left).position), Track(flame.position)),
            TorchInHand
        );
        var shoulder = Track(WornShoulder(c, left));
        HeadFrame(out _, out var level, out _);
        var over = shoulder + Vector3.up * 0.25f + level * 0.05f;
        var fuseAt = Track(Touch());
        var grip = fuseAt + (over - fuseAt).normalized * lead;

        var events = new List<string>();
        float t0 = Now;
        bool wasWelded = Welded(),
            wasTouch = false,
            wasHeld = false,
            freed = false,
            backInHold = false,
            heldEndedUnlit = false;
        float backAt = -1f,
            progressAtBack = 0f,
            progress = 0f;
        void Sample()
        {
            float t = Now - t0;
            bool welded = Welded(),
                touch = flame != null && Off() <= 0.12f,
                held = Held();
            if (held)
                progress = Mathf.Max(progress, Interaction.instance.constantInteractableProgress);
            if (welded != wasWelded)
            {
                events.Add(
                    F(
                        $"{t:0.00}s {(welded ? "weld took the torch back" : "torch free of the hand")} (hand {Vector3.Distance(rig.Hand(left).position, BoneNow(left)):0.00} m off its bone, progress {progress:0.00})"
                    )
                );
                if (!welded)
                    freed = true;
                else if (wasHeld)
                {
                    backInHold = true;
                    backAt = t;
                    progressAtBack = progress;
                }
            }
            if (touch != wasTouch)
                events.Add(
                    F(
                        $"{t:0.00}s flame {(touch ? "in" : "out of")} touch ({(flame != null ? Off() : -1f):0.00} m)"
                    )
                );
            if (held != wasHeld)
            {
                events.Add(
                    F(
                        $"{t:0.00}s fuse hold {(held ? "started" : "ended")} (progress {progress:0.00}, lit {Lit()})"
                    )
                );
                if (!held && !Lit() && backInHold && t - backAt <= 0.2f)
                    heldEndedUnlit = true;
                if (!held)
                    progress = 0f;
            }
            wasWelded = welded;
            wasTouch = touch;
            wasHeld = held;
        }
        yield return MoveTrack(left, over, RocketDiagLeg);
        Sample();
        yield return MoveTrack(left, grip, RocketDiagLeg);
        var hand = Track(rig.Hand(left).position);
        HoldTurn(
            left,
            Quaternion.FromToRotation(Track(flame.position) - hand, fuseAt - hand)
                * Script(left).Rotation
        );
        for (float end = Now + RocketDiagHold; Now < end && flame != null && !Lit(); )
        {
            Sample();
            yield return null;
        }
        Sample();
        string verdict =
            !freed ? "the torch never left the hand: the weld's return not seen"
            : !backInHold ? "the weld did not take the torch back during a fuse hold"
            : heldEndedUnlit
                ? F(
                    $"the weld took the torch back during the fuse's hold at {progressAtBack:0.00} and the hold ended unlit: it broke the light"
                )
            : F(
                $"the weld took the torch back during the fuse's hold at {progressAtBack:0.00} and the hold went on"
            );
        string line = F(
            $"part 1 (fast reach over the shoulder, {RocketDiagLeg:0.00} s a leg): {verdict}; lit {Lit()}; fuse {Vector3.Distance(shoulder, fuseAt):0.00} m from the shoulder, controller {Vector3.Distance(shoulder, Script(left).Position):0.00} m; events: {(events.Count > 0 ? string.Join(", ", events) : "none")}"
        );
        Plugin.Log.LogInfo("[selftest] vr.627 " + line);
        notes.Add(line);
    }

    /// <summary>
    /// vr.627 part 2: one worn flight. The worn fuse is lit through the game's own cast end when it is not lit yet
    /// (<c>RocketFuse.Interact_CastFinished</c>, RocketFuse.cs:101-111, which lights it for 3 s, CharacterBackpackHandler.cs:206-226),
    /// the <paramref name="left"/> hand held at <paramref name="hold"/> (tracking space) or left where it is, and
    /// every <see cref="RocketDiagSample"/> s from the light to the landing logs the torso's up against world up (thrust
    /// follows it, CharacterMovement.cs:548), the torso's heading, the stick input that turns it (:556-563), the
    /// body's height and speed, and each hand's controller and bone off its shoulder.
    /// </summary>
    IEnumerator RocketDiagFlight(string what, bool left, Vector3? hold, List<string> notes)
    {
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var mv = c.refs.movement;
        if (hold is { } at)
            yield return MoveTrack(left, at, 0.4f);
        if (!mv.rocketLit && !mv.rocketActive)
        {
            var fuseGo = c.refs.backpackHandler.rocketPackFuse;
            var fuse = fuseGo != null ? fuseGo.GetComponentInChildren<RocketFuse>(true) : null;
            if (fuse == null)
            {
                notes.Add(what + ": no worn fuse to light");
                yield break;
            }
            fuse.Interact_CastFinished(c);
            yield return WaitFor(() => mv.rocketLit || mv.rocketActive, 1f);
            if (!mv.rocketLit && !mv.rocketActive)
            {
                notes.Add(what + ": the worn fuse did not light from its cast end");
                yield break;
            }
        }
        // The flight leaves the body away from home: WarpBack and the use-row teardown bring it back.
        warpedForProp = true;
        var torso = c.refs.ragdoll.partDict.TryGetValue(BodypartType.Torso, out var part)
            ? part
            : null;
        float y0 = c.Center.y,
            top = y0,
            worstTilt = 0f,
            t0 = Now;
        var log = new StringBuilder();
        bool fired = false;
        string Hand(bool l)
        {
            var shoulder = WornShoulder(c, l);
            return F(
                $"{(l ? "L" : "R")} ctrl {Vector3.Distance(rig.Hand(l).position, shoulder):0.00} bone {Vector3.Distance(BoneNow(l), shoulder):0.00}"
            );
        }
        for (float next = Now; Now - t0 < 14f; )
        {
            if (hold is { } keep)
                Script(left).Position = keep;
            fired |= mv.rocketActive;
            top = Mathf.Max(top, c.Center.y);
            if (Now >= next)
            {
                next = Now + RocketDiagSample;
                float tilt = torso != null ? Vector3.Angle(torso.transform.up, Vector3.up) : -1f;
                if (mv.rocketActive)
                    worstTilt = Mathf.Max(worstTilt, tilt);
                var v = c.data.avarageVelocity;
                var input = c.input.movementInput;
                log.Append(
                    F(
                        $" | {Now - t0:0.0}s {(mv.rocketActive ? "fire" : mv.rocketLit ? "lit" : "off")} tilt {tilt:0} yaw {(torso != null ? Yaw(torso.transform.forward) : 0f):0} stick ({input.x:0.0},{input.y:0.0}) up {c.Center.y - y0:0.0} m v {new Vector2(v.x, v.z).magnitude:0.0}/{v.y:0.0} {Hand(true)} {Hand(false)} welded {AvatarPoseDriver.Of(c) is { } d && !d.HeldReleased}"
                    )
                );
            }
            if (fired && !mv.rocketActive && c.data.isGrounded)
                break;
            yield return null;
        }
        Plugin.Log.LogInfo($"[selftest] vr.627 {what}:{log}");
        notes.Add(
            F(
                $"{what}: {(fired ? "fired" : "never fired")}, rose {top - y0:0.0} m, torso tilt at most {worstTilt:0} deg while firing (samples in the log)"
            )
        );
    }
}
