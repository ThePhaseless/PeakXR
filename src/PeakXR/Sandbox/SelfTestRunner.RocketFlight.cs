using System.Collections;
using System.Collections.Generic;
using System.Text;
using PeakXR.Avatar;
using PeakXR.VR;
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
/// the torso's yaw off the look, which the note carries for both flights. Each flight must start from the flat
/// player's state: the torch on the game's own two-hand hold (CharacterItems.cs:641-651), both hands on its grips, the
/// body on the look. vr.631 flies the same two flights with VR off, the game's own baseline for those reads.
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>Metres the torch hand or the item may sit apart in the torso's frame at ignition between vr.630's
    /// flights, which the state clauses already put on the game's hold: this catches what the hold's tolerance lets
    /// through. Rig b12 (#250): released from the same placement, the rest spread about 0.07 m between runs, and a rest
    /// the hand's start chose (the arm swung across the body) sat about 0.5 m off.</summary>
    const float RocketFlightPlaceTolerance = 0.20f;

    /// <summary>Degrees vr.630's flights may differ in the largest torso tilt over the first second of firing.
    /// Whole flights are not judged: two identical ones spread 84 vs 131 deg (#250).</summary>
    const float RocketFlightTiltTolerance = 15f;

    /// <summary>Metres vr.630's flights may differ in rise 1 s after ignition (whole flights spread 9-25 m, #250).</summary>
    const float RocketFlightRiseTolerance = 1.5f;

    /// <summary>Seconds after ignition vr.630 judges tilt and rise: before the rocket camera detaches the view and
    /// the tip-over the game does not right (ragdoll control is 0 in the burn).</summary>
    const float RocketFlightEarly = 1f;

    /// <summary>Metres a ragdoll hand may sit off the torch's grip (<c>Hand_R</c>/<c>Hand_L</c>, CharacterItems.cs:859-867)
    /// at ignition: the game's FixedJoint holds the hand on it.</summary>
    const float RocketGripTolerance = 0.05f;

    /// <summary>Metres the item may sit off the game's hold at ignition: the game's own arms and spring move it; vr.631
    /// calibrates this on flat flights.</summary>
    const float RocketHoldOffTolerance = 0.15f;

    /// <summary>Degrees the torso may yaw off the look at ignition: the game stands the body on the look.</summary>
    const float RocketYawTolerance = 10f;

    /// <summary>Hip speed (m/s) the 0.5 s after the hand-back may reach: idle sway is 0.05-0.10 m/s, and a weld made
    /// off the arms threw the hip at 2.2 m/s (vr.594b, #230).</summary>
    const float RocketHandBackHipSpeed = 1.5f;

    /// <summary>Seconds after landing the hold has to come back to the VR hand: a landing fall, then the arms' 0.5 s
    /// return.</summary>
    const float RocketBackSeconds = 8f;

    /// <summary>One vr.630 or vr.631 flight's numbers.</summary>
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

        /// <summary>Joints on the ragdoll hands at ignition: our one-hand weld (a ConfigurableJoint to the item) on
        /// either, the game's FixedJoint on the right and on the left.</summary>
        public bool Ours;
        public bool GameR;
        public bool GameL;

        /// <summary>Each ragdoll hand's distance from the torch's game grip at ignition, metres (left below 0 when
        /// the torch has no left grip).</summary>
        public float GripR;
        public float GripL;

        /// <summary>The largest hip speed (m/s) over the 0.5 s after the first pre-ignition frame with the game's right
        /// weld on; below 0 when never seen or flat.</summary>
        public float HandBackHip;

        /// <summary>Seconds from landing until the VR hand holds the item again off the game's weld; below 0 when not
        /// within <see cref="RocketBackSeconds"/> or flat.</summary>
        public float Back;
        public float EarlyTilt;
        public float EarlyRise;
        public float Tilt;
        public float Rise;
    }

    IEnumerator RocketFlightHands(Item rocketItem)
    {
        var torchPrefab = FindItem(SandboxActions.Items, "Torch");
        var reads = new RocketFlightRead[2];
        yield return RocketFlightPair(rocketItem, torchPrefab, "S", "F", reads);
        if (stepSkip != null || !stepOk)
            yield break;
        var s = reads[0];
        var f = reads[1];
        string nums = RocketFlightNote("S", s) + "; " + RocketFlightNote("F", f);
        string startS = RocketStartWhy(s, torchPrefab.rightHandOnly);
        string startF = RocketStartWhy(f, torchPrefab.rightHandOnly);
        string why =
            Mathf.Max(s.Arm, f.Arm) > 0f ? "arms still tracked through the fuse or flight"
            : s.Gap >= 0f || f.Gap >= 0f ? "item still carried by the hand at ignition"
            : startS != null ? "S: " + startS
            : startF != null ? "F: " + startF
            : Mathf.Max(s.HandBackHip, f.HandBackHip) > RocketHandBackHipSpeed
                ? "the hand-back threw the body"
            : s.Back < 0f || f.Back < 0f ? "the hold did not come back to the hand after landing"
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

    /// <summary>
    /// vr.631 (#250): the flat player's worn flight with a torch in hand, two flights A and B with VR off, judged by
    /// the same ignition state clauses as vr.630. Flat play runs no PeakXR body code, so a FAIL here means a state
    /// tolerance is wrong for the game's own hold, not a PeakXR bug; the note is the baseline (early tilt and rise,
    /// hold, yaw, grips) vr.630's flights are read against.
    /// </summary>
    IEnumerator RocketFlightFlat(Item rocketItem)
    {
        var torchPrefab = FindItem(SandboxActions.Items, "Torch");
        var reads = new RocketFlightRead[2];
        yield return RocketFlightPair(rocketItem, torchPrefab, "A", "B", reads);
        if (stepSkip != null || !stepOk)
            yield break;
        string nums = RocketFlightNote("A", reads[0]) + "; " + RocketFlightNote("B", reads[1]);
        string why =
            RocketStartWhy(reads[0], torchPrefab.rightHandOnly) is { } a ? "A: " + a
            : RocketStartWhy(reads[1], torchPrefab.rightHandOnly) is { } b ? "B: " + b
            : null;
        if (why != null)
            Fail(why + ": " + nums);
        else
            stepNote = nums;
    }

    /// <summary>An unlit Torch in hand (its mass is what matters), then two flights into <paramref name="reads"/>:
    /// <paramref name="first"/> at 0, <paramref name="second"/> at 1.</summary>
    IEnumerator RocketFlightPair(
        Item rocketItem,
        Item torchPrefab,
        string first,
        string second,
        RocketFlightRead[] reads
    )
    {
        if (rocketItem == null || torchPrefab == null)
        {
            SetupSkip("needs a Rocketpack and a Torch");
            yield break;
        }
        yield return GiveAndHold(torchPrefab);
        if (!stepOk)
            yield break;
        bool tl = LocalHold.ItemInLeftHand;
        var torch = HeldItem();
        if (VRSession.Active)
        {
            Script(true).Stick = Vector2.zero;
            Script(false).Stick = Vector2.zero;
        }
        yield return RocketFlightOne(rocketItem, torch, tl, 0, first, reads);
        if (stepSkip != null || !stepOk)
            yield break;
        yield return RocketFlightOne(rocketItem, torch, tl, 1, second, reads);
    }

    /// <summary>The first ignition state that is not the flat player's, or null: the item on the game's own weld on
    /// both hands (the right only for a <paramref name="rightHandOnly"/> item) and not ours, each judged hand on its
    /// game grip, the item on the game's hold and the torso on the look.</summary>
    static string RocketStartWhy(RocketFlightRead r, bool rightHandOnly) =>
        !r.GameR || (!rightHandOnly && !r.GameL) || r.Ours
            ? "the item is not on the game's own hold at ignition ("
                + (
                    r.Ours ? "ours"
                    : r.GameR ? "one hand"
                    : "none"
                )
                + ")"
        : r.GripR > RocketGripTolerance || (!rightHandOnly && r.GripL > RocketGripTolerance)
            ? "a hand is off its game grip at ignition"
        : r.HoldOff > RocketHoldOffTolerance ? "the item is off the game's hold at ignition"
        : Mathf.Abs(r.Yaw) > RocketYawTolerance ? "the chest is off the look at ignition"
        : null;

    static readonly List<Joint> rocketJoints = [];

    /// <summary>Whether <paramref name="hand"/> carries our one-hand weld to <paramref name="item"/> (a
    /// ConfigurableJoint on the hand, AvatarPoseDriver.Held.cs AttachToHoldingHand) or the game's (a FixedJoint,
    /// CharacterItems.cs:647-651).</summary>
    static void RocketJoints(Rigidbody hand, Rigidbody item, out bool ours, out bool game)
    {
        ours = game = false;
        if (hand == null || item == null)
            return;
        hand.GetComponents(rocketJoints);
        foreach (var j in rocketJoints)
        {
            if (j == null || j.connectedBody != item)
                continue;
            if (j is ConfigurableJoint)
                ours = true;
            else if (j is FixedJoint)
                game = true;
        }
        rocketJoints.Clear();
    }

    static string RocketFlightNote(string name, RocketFlightRead r) =>
        F(
            $"{name}: arm weight after the light {r.Arm:0.00}, item gap {r.Gap:0.00}, at ignition hand {r.Hand:0.00} item {r.Item:0.00} m off the torso, item {r.HoldOff:0.00} m off the game's hold, torso yaw {r.Yaw:0} deg off the look, joints ours {r.Ours} game R {r.GameR} L {r.GameL}, hands {r.GripR:0.00}/{r.GripL:0.00} m off the game's grips, hip {r.HandBackHip:0.0} m/s after the hand-back, hold back {r.Back:0.0} s after landing; first {RocketFlightEarly:0} s tilt {r.EarlyTilt:0} deg rise {r.EarlyRise:0.0} m; flight tilt {r.Tilt:0} deg rise {r.Rise:0.0} m"
        );

    /// <summary>
    /// One flight into <paramref name="reads"/> at <paramref name="slot"/>, named <paramref name="run"/>: warp to the
    /// spawn, a fresh pack worn (in VR by the other hand, flat by the script), in VR the hands placed (slot 1, F, with
    /// the torch hand held far out), the fuse lit, then sampled every frame to the landing; in VR it then waits for the
    /// hold to come back to the hand.
    /// </summary>
    IEnumerator RocketFlightOne(
        Item rocketItem,
        Item torch,
        bool tl,
        int slot,
        string run,
        RocketFlightRead[] reads
    )
    {
        var c = Character.localCharacter;
        var mv = c.refs.movement;
        bool vr = VRSession.Active;
        bool far = vr && slot == 1;
        string id = vr ? "vr.630" : "vr.631";
        // Both flights from the spawn: the same place, not the same heading (see the class comment).
        warpedForProp = true;
        yield return WarpBack();
        yield return Wait(1f);
        // A rocket lit before (vr.627's reach, or the first flight) must be out: a lit flag set before the light hides
        // clause 1.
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
        var torchAt = Vector3.zero;
        if (vr)
        {
            // The torch out to its side first, as vr.627 does: near the free hand, the free grip takes the torch as
            // its second grip (GripIntent's loose second grip) instead of the pack on the ground.
            HeadFrame(out var head0, out var forward0, out var right0);
            yield return MoveTrack(
                tl,
                head0 + right0 * (tl ? -0.35f : 0.35f) + forward0 * 0.1f - Vector3.up * 0.2f,
                0.4f
            );
            yield return WornWear(rocketItem, !tl);
        }
        else
            yield return RocketWearFlat(rocketItem);
        if (!stepOk || c.player.backpackSlot.backpackType != BackpackSlot.BackpackType.Rocketpack)
        {
            SetupSkip("flight " + run + ": the Rocketpack was not worn: " + (failNote ?? wornPick));
            stepOk = true;
            failNote = null;
            yield break;
        }
        if (vr)
        {
            HeadFrame(out var head, out var forward, out var right);
            Vector3 Side(bool l) => head + right * (l ? -0.25f : 0.25f) - Vector3.up * 0.6f;
            torchAt = far
                ? head + right * (tl ? -0.7f : 0.7f) + forward * 0.3f - Vector3.up * 0.1f
                : Side(tl);
            yield return MoveTrack(!tl, Side(!tl), 0.4f);
            yield return MoveTrack(tl, torchAt, 0.4f);
        }
        yield return Wait(0.5f);
        var fuseGo = c.refs.backpackHandler.rocketPackFuse;
        yield return WaitFor(() => fuseGo != null && fuseGo.activeInHierarchy, 1f);
        var fuse = fuseGo != null ? fuseGo.GetComponentInChildren<RocketFuse>(true) : null;
        var parts = c.refs.ragdoll.partDict;
        if (
            fuse == null
            || !parts.TryGetValue(BodypartType.Torso, out var torsoPart)
            || !parts.TryGetValue(BodypartType.Hip, out var hipPart)
            || !parts.TryGetValue(BodypartType.Hand_R, out var handRPart)
            || !parts.TryGetValue(BodypartType.Hand_L, out var handLPart)
        )
        {
            SetupSkip("flight " + run + ": no worn fuse or no torso, hip and hand parts");
            yield break;
        }
        var torso = torsoPart.transform;
        var hand = (tl ? handLPart : handRPart).Rig;
        var handR = handRPart.Rig;
        var handL = handLPart.Rig;
        var hip = hipPart.Rig;
        // The game's grips the hands are welded onto (CharacterItems.cs:859-867, AttachItem :641-651).
        var gripR = torch.transform.Find("Hand_R");
        var gripL = torch.transform.Find("Hand_L");
        if (gripR == null)
        {
            SetupSkip("flight " + run + ": the torch has no game grips");
            yield break;
        }
        // Flat play runs no PeakXR body: the driver's reads (arm weight, item gap) stay at rest there.
        var driver = vr ? AvatarPoseDriver.Of(c) : null;
        if (vr && driver == null)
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
        var r = new RocketFlightRead
        {
            Gap = -1f,
            GripL = -1f,
            HandBackHip = -1f,
            Back = -1f,
        };
        float y0 = c.Center.y,
            top = y0,
            ignited = -1f,
            backAt = -1f;
        bool fired = false,
            early = false,
            torchGone = false;
        var log = new StringBuilder();
        for (float next = Now; Now - lit < 14f; )
        {
            if (far)
                Script(tl).Position = torchAt;
            bool firing = mv.rocketActive;
            float arm = driver != null ? driver.ArmWeight : 0f;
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
                    RocketJoints(handR, torch.rig, out bool oursR, out r.GameR);
                    RocketJoints(handL, torch.rig, out bool oursL, out r.GameL);
                    r.Ours = oursR || oursL;
                    r.GripR = Vector3.Distance(handR.position, gripR.position);
                    if (gripL != null)
                        r.GripL = Vector3.Distance(handL.position, gripL.position);
                }
                if (driver != null)
                    r.Gap = driver.HeldItemGap;
                r.Yaw = Mathf.DeltaAngle(Yaw(c.data.lookDirection_Flat), Yaw(torso.forward));
                // The hand-back (VR): the hip's speed over the 0.5 s after the game's weld first shows.
                if (vr && r.GameR && backAt < 0f)
                    backAt = Now;
                if (backAt >= 0f && Now - backAt <= 0.5f)
                    r.HandBackHip = Mathf.Max(r.HandBackHip, hip.linearVelocity.magnitude);
            }
            if (firing && !fired)
            {
                fired = true;
                ignited = Now;
                y0 = top = c.Center.y;
            }
            bool burnt = fired && !firing;
            if (Now - lit >= 0.5f && !burnt)
                r.Arm = Mathf.Max(r.Arm, arm);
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
                        $" | {Now - lit:0.0}s {(firing ? "fire" : mv.rocketLit ? "lit" : "off")} tilt {tilt:0} up {c.Center.y - y0:0.0} m arm {arm:0.00} hand {torso.InverseTransformDirection(hand.position - torso.position):0.00}"
                    )
                );
            }
            if (burnt && c.data.isGrounded)
                break;
            yield return null;
        }
        r.Rise = top - y0;
        Plugin.Log.LogInfo($"[selftest] {id} flight {run}:{log}");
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
        if (vr)
        {
            // The hold comes back to the VR hand after the landing: our weld or the free carry, off the game's weld.
            // The second flight's return is the second with the same torch (#250: the weld swap once per item).
            bool HoldBack()
            {
                if (
                    torch == null
                    || torch.rig == null
                    || driver.ArmWeight < 1f
                    || driver.HeldItemGap < 0f
                )
                    return false;
                RocketJoints(handR, torch.rig, out _, out bool gameR);
                RocketJoints(handL, torch.rig, out _, out bool gameL);
                return !gameR && !gameL;
            }
            float landed = Now;
            yield return WaitFor(HoldBack, RocketBackSeconds);
            if (HoldBack())
                r.Back = Now - landed;
        }
        reads[slot] = r;
    }

    /// <summary>
    /// Wears <paramref name="rocketItem"/> with VR off: spawned ahead of the body, held still (as <see cref="WornWear"/>,
    /// #235) and put on by the game's own <c>Backpack.Wear</c> (Backpack.cs:51-54), the path WornWear takes with the
    /// pack panel off. Sets <see cref="useRowWore"/> once it is on the back.
    /// </summary>
    IEnumerator RocketWearFlat(Item rocketItem)
    {
        var c = Character.localCharacter;
        if (!SandboxActions.SpawnItemAt(rocketItem, c.Center + Flat(c.data.lookDirection) * 0.8f))
        {
            Fail(SandboxActions.LastMessage);
            yield break;
        }
        var go = SandboxActions.LastSpawned;
        spawned.Add(go);
        var pack = go != null ? go.GetComponent<Backpack>() : null;
        if (pack == null)
        {
            Fail("could not set up: the spawned pack has no Backpack");
            yield break;
        }
        if (pack.rig != null)
            pack.rig.isKinematic = true;
        yield return Wait(0.3f);
        if (pack == null)
        {
            Fail("could not set up: the spawned pack is gone");
            yield break;
        }
        pack.Wear(c);
        wornPick = "worn by the script, VR off";
        yield return Until(() => !c.player.backpackSlot.IsEmpty(), 3f, "the pack was not worn");
        useRowWore = !c.player.backpackSlot.IsEmpty();
        yield return Wait(0.5f);
    }
}
