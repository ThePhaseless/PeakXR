using System.Collections;
using System.Collections.Generic;
using System.Text;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.630 (#250): a worn Rocketpack's flight must not depend on where the VR hands are. Three flights from the same
/// warp, a Torch in one hand: S1 and S2 with both hands at the sides, F between them with the torch hand held 0.7 m
/// out, so S1 against S2 is order and repeat spread, and F against them is placement. Every flight faces one world
/// heading, the spawn's (<c>SpawnPoint.allSpawnPoints[0]</c>, the one <c>WarpToSpawn</c> uses, Character.cs:2338): the
/// warp moves only (Character.cs:2336-2339) and <see cref="WornWear"/> turns the rig to open ground, so the beach slope
/// under the body was another confound. The fuse is lit by the game's own cast end
/// (<c>RocketFuse.Interact_CastFinished</c>, RocketFuse.cs:101-111). The game thrusts every ragdoll part along the
/// torso and skips the held item (CharacterMovement.cs:547-553), so the hand and item it hangs on are the coupling:
/// both are read off the ragdoll in the torso's frame, never from the controller. Each flight must start from the flat
/// player's state: the torch on the game's own two-hand hold (CharacterItems.cs:641-651), both hands on its grips, the
/// body on the look, standing and swaying as flat's does through the fuse. vr.631 flies three flights A, B, C with VR
/// off at the same heading, the game's own baseline for those reads.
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

    /// <summary>Metres the item may sit off the game's hold at ignition: the game's own hold rests the torch 0.31-0.33 m
    /// off GetItemHoldPos (b15, three clean flat flights; VR 0.33-0.34); our one-hand weld's 0.48-0.54 m (b13) stays
    /// out.</summary>
    const float RocketHoldOffTolerance = 0.40f;

    /// <summary>The flat player's largest torso tilt over the first second of firing (degrees), the band vr.630's
    /// flights are judged against with <see cref="RocketFlightTiltTolerance"/>: b17's six vr.631 flights at the spawn
    /// heading read 40-55 (the first flight of a run is the steep one, 53-55).</summary>
    const float RocketFlatEarlyTiltLow = 40f;
    const float RocketFlatEarlyTiltHigh = 55f;

    /// <summary>The flat player's rise 1 s after ignition (metres), judged with <see cref="RocketFlightRiseTolerance"/>.
    /// b17's six vr.631 flights at the spawn heading read 10.7-12.0.</summary>
    const float RocketFlatEarlyRiseLow = 10.7f;
    const float RocketFlatEarlyRiseHigh = 12.0f;

    /// <summary>Seconds after the light the fuse window starts: the hand-back is at about 0.25 s, and the hand reached
    /// its grip by 0.5 s (b15 r2 F).</summary>
    const float RocketFuseSettle = 1f;

    /// <summary>Largest torso tilt (degrees) in the fuse window: clean flat fuses peak at 5, and VR's own idle held
    /// 8-9 (b15). Over the one-decimal runs (#300) flat read 5.0-5.2 (15 flights) and VR flights with no PeakXR push in
    /// the fuse 4.0-5.4; every flight over 5.4 (6.0-6.3 on F) had the stance walk pushing the body in the fuse, which
    /// <see cref="RocketRideMovedWhy"/> names, so the limit stays.</summary>
    const float RocketFuseTiltMax = 6f;

    /// <summary>Smallest tilt sway (max minus min, degrees) in the fuse window: the game's item idle sways clean flat
    /// fuses by 4, and VR's frozen own idle swayed 1-2 (b15).</summary>
    const float RocketFuseSwayMin = 2.5f;

    /// <summary>Seconds the flat look is ramped onto the spawn heading after each warp.</summary>
    const float RocketFlatTurnSeconds = 0.5f;

    /// <summary>Degrees the torso may yaw off the look at ignition: the game stands the body on the look.</summary>
    const float RocketYawTolerance = 10f;

    /// <summary>Hip speed (m/s) the 0.5 s after the hand-back may reach, the ride's stand-up taken off
    /// (<see cref="HipThrow"/>): idle sway is 0.05-0.10 m/s, and a weld made off the arms threw the hip at 2.2 m/s
    /// (vr.594b, #230).</summary>
    const float RocketHandBackHipSpeed = 1.5f;

    /// <summary>Metres the hip may pass its stand over the same 0.5 s, for a throw straight up that the stand-up hides:
    /// 159 saved flights passed it by 0.05 m at most, and 1.5 m/s up carries a standing body 0.11 m.</summary>
    const float RocketHandBackHipOver = 0.10f;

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

        /// <summary><see cref="HipThrow.Speed"/>'s largest over the same frames: what is judged.</summary>
        public float HandBackThrow;

        /// <summary>The hip's velocity on that frame along the look, to its right and up (m/s), and seconds after the
        /// weld (below 0 when never read): which way a fast hip went. About one flight in ten reads 1.4-1.8 m/s while the whole
        /// body's level jolt is the quiet flights', and no log said where the hip was going (#300).</summary>
        public Vector3 HandBackVelocity;
        public float HandBackAt;

        /// <summary>The farthest the hip got on the level, and down, from where it stood as the weld first showed
        /// (metres): a body thrown leaves its place, a hip that only twitches does not.</summary>
        public float HandBackOff;
        public float HandBackDip;

        /// <summary>The hip's highest point over the same frames, and its stand on the last frame before ignition
        /// (world metres).</summary>
        public float HandBackTop;
        public float HipStand;

        /// <summary>Seconds from landing until the VR hand holds the item again off the game's weld; below 0 when not
        /// within <see cref="RocketBackSeconds"/> or flat.</summary>
        public float Back;
        public float EarlyTilt;

        /// <summary>The torso's signed tip on the frame <see cref="EarlyTilt"/> peaks (degrees): pitch along the look at
        /// the light (positive forward), roll to its right (positive right).</summary>
        public float EarlyPitch;
        public float EarlyRoll;
        public float EarlyRise;

        /// <summary>The look's world yaw at the light (degrees).</summary>
        public float Heading;

        /// <summary>The item's distance from the game's hold before the wear (metres), and whether flat re-seated it
        /// through the game's equip because it started off the hold.</summary>
        public float SeatOff;
        public bool Reseated;

        /// <summary>The tracked lean's bend at the light (<see cref="AvatarPoseDriver.LeanDegrees"/>, degrees); below 0
        /// flat.</summary>
        public float LightBend;

        /// <summary>The torso tilt's range (degrees) from <see cref="RocketFuseSettle"/> after the light to ignition;
        /// both -1 when the window was empty.</summary>
        public float FuseTiltMin;
        public float FuseTiltMax;

        /// <summary>Seconds after the light <see cref="FuseTiltMax"/> was read; -1 when the window was empty.</summary>
        public float FuseTiltAt;

        /// <summary>The largest movement input the game read (<c>c.input.movementInput</c>) from the light to
        /// burn-out, the frames <see cref="AvatarPoseDriver.RocketRide"/> covers, and when (seconds after the light):
        /// the script's sticks sit at zero, and the burn reads that input as steering torque
        /// (CharacterMovement.cs:555-564), so anything here moved the body on the ride (#300).</summary>
        public float RideMove;
        public float RideMoveAt;
        public float Tilt;
        public float Rise;
    }

    IEnumerator RocketFlightHands(Item rocketItem)
    {
        var torchPrefab = FindItem(SandboxActions.Items, "Torch");
        string[] names = ["S1", "F", "S2"];
        var reads = new RocketFlightRead[names.Length];
        yield return RocketFlightSet(rocketItem, torchPrefab, names, reads);
        if (stepSkip != null || !stepOk)
            yield break;
        string nums = RocketFlightNotes(names, reads);
        string why = RocketFlightHandsWhy(names, reads, torchPrefab.rightHandOnly);
        if (why != null)
            Fail(why + ": " + nums);
        else
            stepNote = nums;
    }

    /// <summary>vr.630's verdict over S1, F, S2 (<paramref name="reads"/> 0..2), the first clause that holds, or
    /// null.</summary>
    static string RocketFlightHandsWhy(string[] names, RocketFlightRead[] reads, bool rightHandOnly)
    {
        float arm = 0f;
        bool carried = false,
            thrown = false,
            notBack = false;
        foreach (var r in reads)
        {
            arm = Mathf.Max(arm, r.Arm);
            carried |= r.Gap >= 0f;
            thrown |=
                r.HandBackHip >= 0f
                && (
                    r.HandBackThrow > RocketHandBackHipSpeed
                    || r.HandBackTop - r.HipStand > RocketHandBackHipOver
                );
            notBack |= r.Back < 0f;
        }
        if (arm > 0f)
            return "arms still tracked through the fuse or flight";
        if (carried)
            return "item still carried by the hand at ignition";
        if (RocketRideMovedWhy(names, reads) is { } moved)
            return moved;
        if (RocketStartsWhy(names, reads, rightHandOnly) is { } start)
            return start;
        if (thrown)
            return "the hand-back threw the body";
        int fuse = RocketFuseNotFlat(reads);
        if (fuse >= 0)
            return F(
                $"{names[fuse]}: the body in the fuse is not flat's (tilt {reads[fuse].FuseTiltMin:0.0}-{reads[fuse].FuseTiltMax:0.0} deg, max at {reads[fuse].FuseTiltAt:0.0} s)"
            );
        if (notBack)
            return "the hold did not come back to the hand after landing";
        var s1 = reads[0];
        var f = reads[1];
        var s2 = reads[2];
        if (
            Vector3.Distance(f.Hand, s1.Hand) > RocketFlightPlaceTolerance
            || Vector3.Distance(f.Item, s1.Item) > RocketFlightPlaceTolerance
        )
            return "hand placement still shapes the body at ignition";
        if (
            Mathf.Abs(s1.EarlyTilt - s2.EarlyTilt) > RocketFlightTiltTolerance
            || Mathf.Abs(s1.EarlyRise - s2.EarlyRise) > RocketFlightRiseTolerance
        )
            return "the S flights differ: order or repeat spread";
        if (
            !InBand(
                f.EarlyTilt,
                Mathf.Min(s1.EarlyTilt, s2.EarlyTilt),
                Mathf.Max(s1.EarlyTilt, s2.EarlyTilt),
                RocketFlightTiltTolerance
            )
            || !InBand(
                f.EarlyRise,
                Mathf.Min(s1.EarlyRise, s2.EarlyRise),
                Mathf.Max(s1.EarlyRise, s2.EarlyRise),
                RocketFlightRiseTolerance
            )
        )
            return "flights differ: the torch hand's placement";
        for (int i = 0; i < reads.Length; i++)
        {
            if (
                !InBand(
                    reads[i].EarlyTilt,
                    RocketFlatEarlyTiltLow,
                    RocketFlatEarlyTiltHigh,
                    RocketFlightTiltTolerance
                )
                || !InBand(
                    reads[i].EarlyRise,
                    RocketFlatEarlyRiseLow,
                    RocketFlatEarlyRiseHigh,
                    RocketFlightRiseTolerance
                )
            )
                return names[i] + " is off the flat baseline";
        }
        return null;
    }

    /// <summary>
    /// vr.631 (#250): the flat player's worn flight with a torch in hand, three flights A, B, C with VR off at the
    /// spawn's heading, judged by the same ignition state and fuse clauses as vr.630. Flat play runs no PeakXR body
    /// code, so a FAIL here means a constant is wrong for the game's own hold, not a PeakXR bug; the note is the
    /// baseline (early tilt and rise, hold, yaw, grips, fuse tilt) vr.630's flights are read against.
    /// </summary>
    IEnumerator RocketFlightFlat(Item rocketItem)
    {
        var torchPrefab = FindItem(SandboxActions.Items, "Torch");
        string[] names = ["A", "B", "C"];
        var reads = new RocketFlightRead[names.Length];
        yield return RocketFlightSet(rocketItem, torchPrefab, names, reads);
        if (stepSkip != null || !stepOk)
            yield break;
        string nums = RocketFlightNotes(names, reads);
        string why =
            RocketRideMovedWhy(names, reads)
            ?? RocketStartsWhy(names, reads, torchPrefab.rightHandOnly);
        int fuse = RocketFuseNotFlat(reads);
        if (why == null && fuse >= 0)
            why = names[fuse] + ": the flat fuse is outside the fuse constants";
        if (why == null)
        {
            float tiltLo = float.MaxValue,
                tiltHi = float.MinValue,
                riseLo = float.MaxValue,
                riseHi = float.MinValue;
            foreach (var r in reads)
            {
                tiltLo = Mathf.Min(tiltLo, r.EarlyTilt);
                tiltHi = Mathf.Max(tiltHi, r.EarlyTilt);
                riseLo = Mathf.Min(riseLo, r.EarlyRise);
                riseHi = Mathf.Max(riseHi, r.EarlyRise);
            }
            if (
                tiltHi - tiltLo > RocketFlightTiltTolerance
                || riseHi - riseLo > RocketFlightRiseTolerance
            )
                why = "the flat flights spread past the flights-differ tolerance";
        }
        if (why != null)
            Fail(why + ": " + nums);
        else
            stepNote = nums;
    }

    /// <summary>The first flight's ignition state clause (<see cref="RocketStartWhy"/>) that holds, prefixed with its
    /// name, or null.</summary>
    static string RocketStartsWhy(string[] names, RocketFlightRead[] reads, bool rightHandOnly)
    {
        for (int i = 0; i < reads.Length; i++)
        {
            if (RocketStartWhy(reads[i], rightHandOnly) is { } why)
                return names[i] + ": " + why;
        }
        return null;
    }

    /// <summary>The largest movement input that reached the game during the ride (#300).</summary>
    const float RocketRideMoveMax = 0.01f;

    /// <summary>The first flight whose ride read movement input over <see cref="RocketRideMoveMax"/> with the
    /// script's sticks at zero, or null: PeakXR's stance walk pushed the body in the fuse (b48 q630lb: `Push: debt
    /// 0.200 m` 1.9 s after the light, then the fuse tilt's 6.3 deg peak) and steered the burn (#300).</summary>
    static string RocketRideMovedWhy(string[] names, RocketFlightRead[] reads)
    {
        for (int i = 0; i < reads.Length; i++)
        {
            if (reads[i].RideMove > RocketRideMoveMax)
                return F(
                    $"{names[i]}: movement input reached the game during the ride (max {reads[i].RideMove:0.00} at {reads[i].RideMoveAt:0.0} s after the light)"
                );
        }
        return null;
    }

    /// <summary>Whether <paramref name="v"/> lies in [<paramref name="lo"/>, <paramref name="hi"/>] widened by
    /// <paramref name="tol"/> on both sides.</summary>
    static bool InBand(float v, float lo, float hi, float tol) => v >= lo - tol && v <= hi + tol;

    /// <summary>Whether a flight's standing fuse is not the flat player's: leaned past <see cref="RocketFuseTiltMax"/>,
    /// or swaying less than <see cref="RocketFuseSwayMin"/> (the game's item idle sways; an empty window fails).</summary>
    static bool FuseNotFlat(RocketFlightRead r) =>
        r.FuseTiltMax > RocketFuseTiltMax || r.FuseTiltMax - r.FuseTiltMin < RocketFuseSwayMin;

    /// <summary>The first flight with <see cref="FuseNotFlat"/>, or -1.</summary>
    static int RocketFuseNotFlat(RocketFlightRead[] reads)
    {
        for (int i = 0; i < reads.Length; i++)
        {
            if (FuseNotFlat(reads[i]))
                return i;
        }
        return -1;
    }

    /// <summary>An unlit Torch in hand (its mass is what matters), then one flight per name into
    /// <paramref name="reads"/>, all facing the spawn's world heading (see the class comment).</summary>
    IEnumerator RocketFlightSet(
        Item rocketItem,
        Item torchPrefab,
        string[] names,
        RocketFlightRead[] reads
    )
    {
        if (rocketItem == null || torchPrefab == null)
        {
            SetupSkip("needs a Rocketpack and a Torch");
            yield break;
        }
        var spawn = SpawnPoint.allSpawnPoints.Count > 0 ? SpawnPoint.allSpawnPoints[0] : null;
        if (spawn == null)
        {
            SetupSkip("no spawn point");
            yield break;
        }
        float rocketYaw = Yaw(spawn.transform.forward);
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
        for (int slot = 0; slot < names.Length; slot++)
        {
            yield return RocketFlightOne(
                rocketItem,
                torch,
                tl,
                slot,
                names[slot],
                rocketYaw,
                reads
            );
            if (stepSkip != null || !stepOk)
                yield break;
        }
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

    static string RocketFlightNotes(string[] names, RocketFlightRead[] reads)
    {
        var notes = new StringBuilder();
        for (int i = 0; i < reads.Length; i++)
        {
            if (i > 0)
                notes.Append("; ");
            notes.Append(RocketFlightNote(names[i], reads[i]));
        }
        return notes.ToString();
    }

    static string RocketFlightNote(string name, RocketFlightRead r) =>
        F(
            $"{name}: heading {r.Heading:0} deg, {r.SeatOff:0.00} m off the hold before the wear, re-seated {r.Reseated}, lean at the light {r.LightBend:0} deg, fuse tilt {r.FuseTiltMin:0.0}-{r.FuseTiltMax:0.0} deg (max {r.FuseTiltAt:0.0} s after the light), ride stick max {r.RideMove:0.00} at {r.RideMoveAt:0.0} s after the light, arm weight after the light {r.Arm:0.00}, item gap {r.Gap:0.00}, at ignition hand {r.Hand:0.00} item {r.Item:0.00} m off the torso, item {r.HoldOff:0.00} m off the game's hold, torso yaw {r.Yaw:0} deg off the look, joints ours {r.Ours} game R {r.GameR} L {r.GameL}, hands {r.GripR:0.00}/{r.GripL:0.00} m off the game's grips, hip {r.HandBackHip:0.0} m/s after the hand-back ({r.HandBackThrow:0.0} without the ride's stand-up: {r.HandBackVelocity.x:0.0} forward {r.HandBackVelocity.y:0.0} right {r.HandBackVelocity.z:0.0} up at {r.HandBackAt:0.00} s, {r.HandBackOff:0.00} m off its place and {r.HandBackDip:0.00} m down, at most {(r.HandBackHip >= 0f ? r.HandBackTop - r.HipStand : 0f):0.00} m over its stand), hold back {r.Back:0.0} s after landing; first {RocketFlightEarly:0} s tilt {r.EarlyTilt:0} deg (pitch {r.EarlyPitch:0} roll {r.EarlyRoll:0}) rise {r.EarlyRise:0.0} m; flight tilt {r.Tilt:0} deg rise {r.Rise:0.0} m"
        );

    /// <summary>
    /// One flight into <paramref name="reads"/> at <paramref name="slot"/>, named <paramref name="run"/>: warp to the
    /// spawn, flat the look ramped onto <paramref name="rocketYaw"/>, the torch's state read (flat re-seated by the
    /// game's equip when it starts off the hold), a fresh pack worn (in VR by the other hand, then the rig turned onto
    /// <paramref name="rocketYaw"/>; flat by the script), in VR the hands placed (slot 1, F, with the torch hand held
    /// far out), the fuse lit, then sampled every frame to the landing; in VR it then waits for the hold to come back
    /// to the hand, flat for the body to settle.
    /// </summary>
    IEnumerator RocketFlightOne(
        Item rocketItem,
        Item torch,
        bool tl,
        int slot,
        string run,
        float rocketYaw,
        RocketFlightRead[] reads
    )
    {
        var c = Character.localCharacter;
        var mv = c.refs.movement;
        bool vr = VRSession.Active;
        bool far = vr && slot == 1;
        string id = vr ? "vr.630" : "vr.631";
        // Every flight from the spawn, facing its heading (see the class comment).
        warpedForProp = true;
        yield return WarpBack();
        yield return Wait(1f);
        // A rocket lit before (vr.627's reach, or the flight before) must be out: a lit flag set before the light hides
        // clause 1.
        yield return WaitFor(() => !mv.rocketLit && !mv.rocketActive, 8f);
        if (mv.rocketLit || mv.rocketActive)
        {
            SetupSkip("flight " + run + ": a rocket lit before this flight is still lit or firing");
            yield break;
        }
        if (!vr)
        {
            // A ramp, as the Compass step turns the flat look (SelfTestRunner.Compass.cs:56-64): an instant yaw turns the
            // animation rig in one tick (Character.SetRotation, Character.cs:1582-1585) and swings the welded torch after
            // it; before the read below, so whatever the turn did is read and re-seated.
            float startYaw = c.data.lookValues.x;
            float turn = Mathf.DeltaAngle(startYaw, rocketYaw);
            float turnStart = Now;
            while (true)
            {
                float t = Mathf.Clamp01((Now - turnStart) / RocketFlatTurnSeconds);
                c.data.lookValues.x = startYaw + turn * t;
                if (t >= 1f)
                    break;
                yield return null;
            }
            yield return Wait(0.3f);
        }
        if (
            torch == null
            || torch.rig == null
            || HeldItem() != torch
            || LocalHold.ItemInLeftHand != tl
        )
        {
            SetupSkip("flight " + run + ": the torch is no longer in its hand");
            yield break;
        }
        var parts = c.refs.ragdoll.partDict;
        if (!parts.TryGetValue(BodypartType.Torso, out var torsoPart))
        {
            SetupSkip("flight " + run + ": no torso part");
            yield break;
        }
        var torso = torsoPart.transform;
        // The torch's state before the wear: b15's f1 B started its flight with the torch behind the torso, 0.99 m off
        // the hold. In VR it rides our weld at the hand here (about 0.5 m off the hold), so it is only logged.
        float seatOff = Vector3.Distance(torch.rig.position, c.refs.items.GetItemHoldPos(torch));
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {id} flight {run} before the wear: item {torso.InverseTransformDirection(torch.rig.position - torso.position):0.00} m off the torso, {seatOff:0.00} m off the game's hold"
            )
        );
        bool reseated = false;
        if (!vr && seatOff > RocketHoldOffTolerance)
        {
            // The game's own seat and attach (CharacterItems.Equip, CharacterItems.cs:582-640).
            c.refs.items.Equip(torch);
            yield return Wait(0.5f);
            reseated = true;
            Plugin.Log.LogInfo(
                F(
                    $"[selftest] {id} flight {run} re-seated by the game's equip: item {(torch != null && torch.rig != null ? Vector3.Distance(torch.rig.position, c.refs.items.GetItemHoldPos(torch)) : -1f):0.00} m off the game's hold"
                )
            );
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
            // WornWear turns the rig to open ground with no stance wait; every slot turns onto the spawn's heading and
            // waits for the stance walk. Yaw is SignedAngle(forward, dir), so this turns the head onto the heading.
            yield return TurnRigAndSettle(
                Mathf.DeltaAngle(Yaw(VRRig.Instance.Head.forward), rocketYaw),
                "rocket heading"
            );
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
        if (
            fuse == null
            || !parts.TryGetValue(BodypartType.Hip, out var hipPart)
            || !parts.TryGetValue(BodypartType.Hand_R, out var handRPart)
            || !parts.TryGetValue(BodypartType.Hand_L, out var handLPart)
        )
        {
            SetupSkip("flight " + run + ": no worn fuse or no hip and hand parts");
            yield break;
        }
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
        // Flat play runs no PeakXR body: the driver's reads (arm weight, item gap, lean) stay at rest there.
        var driver = vr ? AvatarPoseDriver.Of(c) : null;
        if (vr && driver == null)
        {
            SetupSkip("flight " + run + ": no pose driver on the local body");
            yield break;
        }
        // The look at the light: the signed tip is read along it, and every flight must face the spawn's heading.
        var lookFwd = Flat(c.data.lookDirection);
        var lookRight = Vector3.Cross(Vector3.up, lookFwd);
        float heading = Yaw(lookFwd);
        // Checked before the light: a skip after it would leave a lit pack for the teardown.
        if (!vr && Mathf.Abs(Mathf.DeltaAngle(heading, rocketYaw)) > 2f)
        {
            SetupSkip(
                F(
                    $"flight {run}: the flat look did not take the heading ({heading:0} vs {rocketYaw:0} deg)"
                )
            );
            yield break;
        }
        // Read before the light: the ride's gate closes the tracked lean (and zeroes LeanDegrees) at the hand-back.
        float lightBend = driver != null ? driver.LeanDegrees : -1f;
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
            HandBackTop = float.MinValue,
            HandBackAt = -1f,
            Back = -1f,
            Heading = heading,
            SeatOff = seatOff,
            Reseated = reseated,
            LightBend = lightBend,
            FuseTiltMin = float.MaxValue,
            FuseTiltMax = -1f,
            FuseTiltAt = -1f,
        };
        float y0 = c.Center.y,
            top = y0,
            ignited = -1f,
            backAt = -1f;
        var backHip = Vector3.zero;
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
            float moveIn = c.input != null ? c.input.movementInput.magnitude : 0f;
            // The ride ends at burn-out (fired, no longer firing): the walk may come back after it.
            if (moveIn > r.RideMove && !(fired && !firing))
            {
                r.RideMove = moveIn;
                r.RideMoveAt = Now - lit;
            }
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
                {
                    backAt = Now;
                    backHip = hip.position;
                }
                r.HipStand = hip.position.y;
                if (backAt >= 0f && Now - backAt <= 0.5f)
                {
                    var v = hip.linearVelocity;
                    r.HandBackHip = Mathf.Max(r.HandBackHip, v.magnitude);
                    float thrown = HipThrow.Speed(v.N());
                    if (thrown > r.HandBackThrow)
                    {
                        r.HandBackThrow = thrown;
                        r.HandBackVelocity = new Vector3(
                            Vector3.Dot(v, lookFwd),
                            Vector3.Dot(v, lookRight),
                            v.y
                        );
                        r.HandBackAt = Now - backAt;
                    }
                    r.HandBackOff = Mathf.Max(r.HandBackOff, FlatDistance(hip.position, backHip));
                    r.HandBackDip = Mathf.Max(r.HandBackDip, backHip.y - hip.position.y);
                    r.HandBackTop = Mathf.Max(r.HandBackTop, r.HipStand);
                }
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
            var up = torso.up;
            float tilt = Vector3.Angle(up, Vector3.up);
            float pitch = RocketTip(up, lookFwd);
            float roll = RocketTip(up, lookRight);
            // The standing fuse, past the hand-back and the arms' settle onto the grips.
            if (!firing && !fired && Now - lit >= RocketFuseSettle)
            {
                if (tilt > r.FuseTiltMax)
                {
                    r.FuseTiltMax = tilt;
                    r.FuseTiltAt = Now - lit;
                }
                r.FuseTiltMin = Mathf.Min(r.FuseTiltMin, tilt);
            }
            if (firing)
            {
                r.Tilt = Mathf.Max(r.Tilt, tilt);
                if (Now - ignited <= RocketFlightEarly && tilt > r.EarlyTilt)
                {
                    r.EarlyTilt = tilt;
                    r.EarlyPitch = pitch;
                    r.EarlyRoll = roll;
                }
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
                        $" | {Now - lit:0.0}s {(firing ? "fire" : mv.rocketLit ? "lit" : "off")} tilt {tilt:0} up {c.Center.y - y0:0.0} m arm {arm:0.00} hand {torso.InverseTransformDirection(hand.position - torso.position):0.00} pitch {pitch:0} roll {roll:0} mv {moveIn:0.00}"
                    )
                );
                if (driver != null)
                    log.Append(F($" bend {driver.LeanDegrees:0}"));
            }
            if (burnt && c.data.isGrounded)
                break;
            yield return null;
        }
        r.Rise = top - y0;
        // An empty fuse window reads -1 for both ends (FuseNotFlat fails it).
        if (r.FuseTiltMax < 0f)
            r.FuseTiltMin = -1f;
        Plugin.Log.LogInfo(
            F(
                $"[selftest] {id} flight {run}: fuse tilt {r.FuseTiltMin:0.0}-{r.FuseTiltMax:0.0} deg (max {r.FuseTiltAt:0.0} s after the light){log}"
            )
        );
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
            // Each later flight's return is another with the same torch (#250: the weld swap once per item).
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
        else
        {
            // The loop exits on the first grounded frame with the body still tumbling (b15 f1 A at 71 deg, f2 A at
            // 94); VR already waits for its hold to return.
            yield return WaitFor(
                () =>
                    c.data.fullyConscious
                    && c.data.fallSeconds <= 0f
                    && c.data.currentRagdollControll >= 0.9f
                    && c.data.isGrounded,
                RocketBackSeconds
            );
        }
        reads[slot] = r;
    }

    /// <summary>The signed tip (degrees) of <paramref name="up"/> toward the level direction <paramref name="along"/>,
    /// positive along it.</summary>
    static float RocketTip(Vector3 up, Vector3 along) =>
        Mathf.Atan2(Vector3.Dot(up, along), Vector3.Dot(up, Vector3.up)) * Mathf.Rad2Deg;

    /// <summary>
    /// Wears <paramref name="rocketItem"/> with VR off: spawned 1.5 m above the body, held still (as <see cref="WornWear"/>,
    /// #235) and put on by the game's own <c>Backpack.Wear</c> (Backpack.cs:51-54), the path WornWear takes with the
    /// pack panel off. Sets <see cref="useRowWore"/> once it is on the back.
    /// </summary>
    IEnumerator RocketWearFlat(Item rocketItem)
    {
        var c = Character.localCharacter;
        // The held torch rests 0.7 m ahead at chest height; a kinematic pack there can shove it (#250 f1 B).
        // Backpack.Wear has no reach check (Backpack.cs:51-54, Item.Interact).
        if (!SandboxActions.SpawnItemAt(rocketItem, c.Center + Vector3.up * 1.5f))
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
