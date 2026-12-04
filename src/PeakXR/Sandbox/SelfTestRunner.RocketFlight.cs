using System.Collections;
using System.Text;
using PeakXR.Avatar;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.630 (#250): a worn Rocketpack's flight must not depend on where the VR hands are. Two flights from the same
/// warp and heading, a Torch in one hand: S with both hands at the sides, F with the torch hand held 0.7 m out. The
/// fuse is lit by the game's own cast end (<c>RocketFuse.Interact_CastFinished</c>, RocketFuse.cs:101-111). The game
/// thrusts every ragdoll part along the torso and skips the held item (CharacterMovement.cs:547-553), so the hand and
/// item it hangs on are the coupling: both are read off the ragdoll in the torso's frame, never from the controller.
/// The flights need not face the same world heading (the warp moves only, Character.cs:2336-2339, and
/// <see cref="WornWear"/> turns the rig to open ground): the game's hold aims the item along the look
/// (CharacterItems.cs:170-178, :696-704) and places it off the animated hip (:706-716), so what the reads depend on is
/// the torso's yaw off the look, which the note carries for both flights.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Metres the torch hand or the item may sit apart in the torso's frame at ignition between vr.630's
    /// flights: both rest on the game's hold. Rig b12 (#250) read the torso's scaled local frame, about 1.7 units a
    /// metre by the hands' 0.5 m height step: released from the same placement, that rest spread up to 0.13 units
    /// (about 0.07 m) between runs, and a rest the hand's start chose (the arm swung across the body) sat 0.97 units
    /// (about 0.5 m) off.</summary>
    const float RocketFlightPlaceTolerance = 0.20f;

    /// <summary>Degrees vr.630's flights may differ in the largest torso tilt over the first second of firing.
    /// Whole flights are not judged: two identical ones spread 84 vs 131 deg (#250).</summary>
    const float RocketFlightTiltTolerance = 15f;

    /// <summary>Metres vr.630's flights may differ in rise 1 s after ignition (whole flights spread 9-25 m, #250).</summary>
    const float RocketFlightRiseTolerance = 1.5f;

    /// <summary>Seconds after ignition vr.630 judges tilt and rise: before the rocket camera detaches the view and
    /// the tip-over the game does not right (ragdoll control is 0 in the burn).</summary>
    const float RocketFlightEarly = 1f;

    /// <summary>One vr.630 flight's numbers.</summary>
    struct RocketFlightRead
    {
        /// <summary>Largest <see cref="AvatarPoseDriver.ArmWeight"/> from 0.5 s after the light to the burn-out.</summary>
        public float Arm;

        /// <summary><see cref="AvatarPoseDriver.HeldItemGap"/> at ignition: below 0 when the hand does not carry it.</summary>
        public float Gap;

        /// <summary>The torch hand's ragdoll part and the item's body in the torso's frame at ignition (metres, the
        /// torso's rotation only).</summary>
        public Vector3 Hand;
        public Vector3 Item;

        /// <summary>The item's distance from where the game holds it (<c>CharacterItems.GetItemHoldPos</c>,
        /// CharacterItems.cs:706-716) at ignition, metres.</summary>
        public float HoldOff;

        /// <summary>The torso's yaw off the look at ignition (degrees): the game's hold aims the item along the look.</summary>
        public float Yaw;
        public float EarlyTilt;
        public float EarlyRise;
        public float Tilt;
        public float Rise;
    }

    IEnumerator RocketFlightHands(Item rocketItem)
    {
        var torchPrefab = FindItem(SandboxActions.Items, "Torch");
        if (rocketItem == null || torchPrefab == null)
        {
            SetupSkip("needs a Rocketpack and a Torch");
            yield break;
        }
        // Unlit: the item's mass is what matters.
        yield return GiveAndHold(torchPrefab);
        if (!stepOk)
            yield break;
        bool tl = LocalHold.ItemInLeftHand;
        var torch = HeldItem();
        Script(true).Stick = Vector2.zero;
        Script(false).Stick = Vector2.zero;
        var reads = new RocketFlightRead[2];
        yield return RocketFlightOne(rocketItem, torch, tl, false, reads);
        if (stepSkip != null || !stepOk)
            yield break;
        yield return RocketFlightOne(rocketItem, torch, tl, true, reads);
        if (stepSkip != null || !stepOk)
            yield break;
        var s = reads[0];
        var f = reads[1];
        string nums = RocketFlightNote("S", s) + "; " + RocketFlightNote("F", f);
        string why =
            Mathf.Max(s.Arm, f.Arm) > 0f ? "arms still tracked through the fuse or flight"
            : s.Gap >= 0f || f.Gap >= 0f ? "item still carried by the hand at ignition"
            : Vector3.Distance(s.Hand, f.Hand) > RocketFlightPlaceTolerance
            || Vector3.Distance(s.Item, f.Item) > RocketFlightPlaceTolerance
                ? "hand placement still shapes the body at ignition"
            : Mathf.Abs(s.EarlyTilt - f.EarlyTilt) > RocketFlightTiltTolerance
            || Mathf.Abs(s.EarlyRise - f.EarlyRise) > RocketFlightRiseTolerance
                ? "flights differ"
            : null;
        if (why != null)
            Fail(why + ": " + nums);
        else
            stepNote = nums;
    }

    static string RocketFlightNote(string name, RocketFlightRead r) =>
        F(
            $"{name}: arm weight after the light {r.Arm:0.00}, item gap {r.Gap:0.00}, at ignition hand {r.Hand:0.00} item {r.Item:0.00} m off the torso, item {r.HoldOff:0.00} m off the game's hold, torso yaw {r.Yaw:0} deg off the look; first {RocketFlightEarly:0} s tilt {r.EarlyTilt:0} deg rise {r.EarlyRise:0.0} m; flight tilt {r.Tilt:0} deg rise {r.Rise:0.0} m"
        );

    /// <summary>
    /// One vr.630 flight into <paramref name="reads"/> (S at 0, <paramref name="far"/> F at 1): warp to the spawn, a
    /// fresh pack worn by the other hand, the hands placed, the fuse lit, then sampled every frame to the landing.
    /// </summary>
    IEnumerator RocketFlightOne(
        Item rocketItem,
        Item torch,
        bool tl,
        bool far,
        RocketFlightRead[] reads
    )
    {
        var c = Character.localCharacter;
        var mv = c.refs.movement;
        string run = far ? "F" : "S";
        // Both flights from the spawn: the same place, not the same heading (see the class comment).
        warpedForProp = true;
        yield return WarpBack();
        yield return Wait(1f);
        // A rocket lit before (vr.627's reach, or S) must be out: a lit flag set before the light hides clause 1.
        yield return WaitFor(() => !mv.rocketLit && !mv.rocketActive, 8f);
        if (mv.rocketLit || mv.rocketActive)
        {
            SetupSkip("flight " + run + ": a rocket lit before this flight is still lit or firing");
            yield break;
        }
        if (torch == null || HeldItem() != torch || LocalHold.ItemInLeftHand != tl)
        {
            SetupSkip("flight " + run + ": the torch is no longer in its hand");
            yield break;
        }
        // The torch out to its side first, as vr.627 does: near the free hand, the free grip takes the torch as its
        // second grip (GripIntent's loose second grip) instead of the pack on the ground.
        HeadFrame(out var head0, out var forward0, out var right0);
        yield return MoveTrack(
            tl,
            head0 + right0 * (tl ? -0.35f : 0.35f) + forward0 * 0.1f - Vector3.up * 0.2f,
            0.4f
        );
        yield return WornWear(rocketItem, !tl);
        if (!stepOk || c.player.backpackSlot.backpackType != BackpackSlot.BackpackType.Rocketpack)
        {
            SetupSkip("flight " + run + ": the Rocketpack was not worn: " + (failNote ?? wornPick));
            stepOk = true;
            failNote = null;
            yield break;
        }
        HeadFrame(out var head, out var forward, out var right);
        Vector3 Side(bool l) => head + right * (l ? -0.25f : 0.25f) - Vector3.up * 0.6f;
        var torchAt = far
            ? head + right * (tl ? -0.7f : 0.7f) + forward * 0.3f - Vector3.up * 0.1f
            : Side(tl);
        yield return MoveTrack(!tl, Side(!tl), 0.4f);
        yield return MoveTrack(tl, torchAt, 0.4f);
        yield return Wait(0.5f);
        var fuseGo = c.refs.backpackHandler.rocketPackFuse;
        yield return WaitFor(() => fuseGo != null && fuseGo.activeInHierarchy, 1f);
        var fuse = fuseGo != null ? fuseGo.GetComponentInChildren<RocketFuse>(true) : null;
        var parts = c.refs.ragdoll.partDict;
        if (
            fuse == null
            || !parts.TryGetValue(BodypartType.Torso, out var torsoPart)
            || !parts.TryGetValue(tl ? BodypartType.Hand_L : BodypartType.Hand_R, out var handPart)
        )
        {
            SetupSkip("flight " + run + ": no worn fuse or no torso and hand parts");
            yield break;
        }
        var torso = torsoPart.transform;
        var hand = handPart.Rig;
        var driver = AvatarPoseDriver.Of(c);
        if (driver == null)
        {
            SetupSkip("flight " + run + ": no pose driver on the local body");
            yield break;
        }
        fuse.Interact_CastFinished(c);
        float lit = Now;
        // The flight leaves the body away from home: the next WarpBack and the use-row teardown bring it back.
        warpedForProp = true;
        yield return WaitFor(() => mv.rocketLit || mv.rocketActive, 1f);
        if (!mv.rocketLit && !mv.rocketActive)
        {
            SetupSkip("flight " + run + ": the worn fuse did not light from its cast end");
            yield break;
        }
        var r = new RocketFlightRead();
        float y0 = c.Center.y,
            top = y0,
            ignited = -1f;
        bool fired = false,
            early = false,
            torchGone = false;
        var log = new StringBuilder();
        for (float next = Now; Now - lit < 14f; )
        {
            if (far)
                Script(tl).Position = torchAt;
            bool firing = mv.rocketActive;
            if (!firing && !fired)
            {
                // Read every frame up to the thrust, so ignition keeps the pose the flight starts from: by the first
                // frame that sees rocketActive the thrust (CharacterMovement.cs:549-553) may already have moved it.
                r.Hand = torso.InverseTransformDirection(hand.position - torso.position);
                torchGone = torch == null || torch.rig == null || HeldItem() != torch;
                if (!torchGone)
                {
                    r.Item = torso.InverseTransformDirection(torch.rig.position - torso.position);
                    r.HoldOff = Vector3.Distance(
                        torch.rig.position,
                        c.refs.items.GetItemHoldPos(torch)
                    );
                }
                r.Gap = driver.HeldItemGap;
                r.Yaw = Mathf.DeltaAngle(Yaw(c.data.lookDirection_Flat), Yaw(torso.forward));
            }
            if (firing && !fired)
            {
                fired = true;
                ignited = Now;
                y0 = top = c.Center.y;
            }
            bool burnt = fired && !firing;
            if (Now - lit >= 0.5f && !burnt)
                r.Arm = Mathf.Max(r.Arm, driver.ArmWeight);
            float tilt = Vector3.Angle(torso.up, Vector3.up);
            if (firing)
            {
                r.Tilt = Mathf.Max(r.Tilt, tilt);
                if (Now - ignited <= RocketFlightEarly)
                    r.EarlyTilt = Mathf.Max(r.EarlyTilt, tilt);
            }
            if (fired)
                top = Mathf.Max(top, c.Center.y);
            if (fired && !early && Now - ignited >= RocketFlightEarly)
            {
                early = true;
                r.EarlyRise = c.Center.y - y0;
            }
            if (Now >= next)
            {
                next = Now + 0.1f;
                log.Append(
                    F(
                        $" | {Now - lit:0.0}s {(firing ? "fire" : mv.rocketLit ? "lit" : "off")} tilt {tilt:0} up {c.Center.y - y0:0.0} m arm {driver.ArmWeight:0.00} hand {torso.InverseTransformDirection(hand.position - torso.position):0.00}"
                    )
                );
            }
            if (burnt && c.data.isGrounded)
                break;
            yield return null;
        }
        r.Rise = top - y0;
        Plugin.Log.LogInfo($"[selftest] vr.630 flight {run}:{log}");
        if (!fired || !early)
        {
            SetupSkip(F($"flight {run}: the lit rocket never fired for {RocketFlightEarly:0} s"));
            yield break;
        }
        if (torchGone)
        {
            SetupSkip("flight " + run + ": the torch was not in its hand at ignition");
            yield break;
        }
        reads[far ? 1 : 0] = r;
    }
}
