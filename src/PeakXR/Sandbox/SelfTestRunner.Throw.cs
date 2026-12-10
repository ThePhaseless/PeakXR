using System.Collections;
using PeakXR.Avatar;
using PeakXR.Core;
using PeakXR.Interact;
using PeakXR.UI.Affordances;
using PeakXR.VR;
using UnityEngine;

namespace PeakXR.Sandbox;

/// <summary>
/// vr.13 made deterministic and self-explaining: one fixed item, and a note that gives the launch (pitch, heading
/// against the body, the hand and hip parts of interact.physical's release velocity), where the item appeared
/// against the controller, its first contact and its rest point, so a short throw says whether it was aimed down,
/// hit the thrower or something on the way, or fell short on open ground (<see cref="SelfTestChecks.JudgeThrow"/>).
/// </summary>
internal sealed partial class SelfTestRunner
{
    /// <summary>The item vr.13 always throws (an exact name, never a fragment match).</summary>
    const string ThrowItemName = "Apple Berry Green";

    /// <summary>Shortest landing that counts as a throw (m).</summary>
    const float MinThrowDistance = 2f;

    /// <summary>
    /// The scripted throw's path in tracking space, 0.9 m swept by <see cref="SwingRelease"/> in 0.15 s (6 m/s, a
    /// casual toss): from cocked beside the ear (0.3 m behind the eyes, about 0.25 m from the shoulder) to 0.6 m
    /// ahead of them (about 0.7 m from the shoulder, inside an adult's 0.6-0.75 m reach). The old path started level
    /// with the eyes and let go 0.9 m ahead, about 1 m from the shoulder: the item appeared clear of the arm and body
    /// a real release has to clear.
    /// </summary>
    /// <param name="left">The throwing hand.</param>
    /// <param name="windup">Where the swing starts.</param>
    /// <param name="release">Where the swing lets go.</param>
    /// <param name="lift">Extra rise (m): the hand cocks half of it lower and lets go half of it higher, a steeper arc.</param>
    static void ThrowArc(bool left, out Vector3 windup, out Vector3 release, float lift = 0f)
    {
        HeadFrame(out var head, out var forward, out var right);
        windup =
            head
            + (left ? -right : right) * 0.25f
            + Vector3.down * (0.15f + lift * 0.5f)
            - forward * 0.3f;
        release = windup + forward * 0.9f + Vector3.up * (0.15f + lift);
    }

    /// <summary>Clear flight (m) a heading needs for the throw: past the step's 2 m landing check with room to fall.</summary>
    const float ThrowClear = 8f;

    /// <summary>Which heading vr.13 threw along (<see cref="FaceOpenThrow"/>), for its note.</summary>
    string throwFacing = "";

    /// <summary>
    /// Turns the view to the first of eight headings (the current one first, then alternately 45 degrees either
    /// side) with nothing within <see cref="ThrowClear"/> of the eye level or 10 degrees above it, and says which.
    /// </summary>
    /// <summary>
    /// Something under eye level the thrown item would meet before it lands 3 m out: ground rising more than 0.3 m
    /// above the feet within 3 m, or anything on the falling line from the release point to 3 m out just over the
    /// ground. Run 51: a face rising 0.5 m off the ground 2.1 m ahead stopped the throw at 2.0 m, and the eye-level
    /// rays passed over it.
    /// </summary>
    static bool LowObstacle(Vector3 eye, Vector3 dir)
    {
        float feet = TrackedFloorY();
        for (float d = 0.75f; d <= 3f; d += 0.75f)
        {
            var at = eye + dir * d;
            if (
                Terrain(new Vector3(at.x, feet + 2f, at.z), Vector3.down, 3f, out var ground)
                && ground.point.y > feet + 0.3f
            )
                return true;
        }
        var release = eye + dir * 0.3f + Vector3.down * 0.2f;
        var landing = eye + dir * 3f;
        landing.y = feet + 0.2f;
        return Physics.Linecast(
            release,
            landing,
            HelperFunctions.terrainMapMask,
            QueryTriggerInteraction.Ignore
        );
    }

    /// <summary>Something within <see cref="ThrowClear"/> of the eye level or 10 degrees above it along
    /// <paramref name="dir"/> (level), or a <see cref="LowObstacle"/>: a throw that way would stop short.</summary>
    static bool ThrowHeadingClosed(Vector3 eye, Vector3 dir)
    {
        var up = Quaternion.AngleAxis(-10f, Vector3.Cross(Vector3.up, dir)) * dir;
        return Physics.Raycast(
                eye,
                dir,
                ThrowClear,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
            || Physics.Raycast(
                eye,
                up,
                ThrowClear,
                HelperFunctions.terrainMapMask,
                QueryTriggerInteraction.Ignore
            )
            || LowObstacle(eye, dir);
    }

    static string FaceOpenThrow()
    {
        var rig = VRRig.Instance;
        var eye = rig.Head.position;
        var start = Flat(rig.Head.forward);
        for (int i = 0; i < 8; i++)
        {
            float yaw = (i + 1) / 2 * 45f * (i % 2 == 0 ? 1f : -1f);
            if (ThrowHeadingClosed(eye, Quaternion.Euler(0f, yaw, 0f) * start))
                continue;
            rig.RotateYaw(yaw);
            return F($"threw {yaw:0} deg off the home heading, {ThrowClear:0} m clear");
        }
        return F($"no heading {ThrowClear:0} m clear; threw along the home heading");
    }

    /// <summary>vr.13: the fixed item, thrown along the head's level forward, judged with <see cref="ThrowReport"/>.</summary>
    IEnumerator ThrowCheck()
    {
        Item item = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it != null && it.name == ThrowItemName)
                item = it;
        }
        if (item == null)
        {
            Fail($"no '{ThrowItemName}' item to throw");
            yield break;
        }
        // A player throws into open space, not into the rock in front of them (run 50: a 79 degree face 2.3 m ahead
        // of the home heading stopped the Apple at 1.6 m).
        throwFacing = FaceOpenThrow();
        yield return Wait(0.3f);
        yield return GiveAndHold(item);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        var held = HeldItem();
        ushort heldId = held.itemID;
        bool left = LocalHold.ItemInLeftHand;
        float multiplier = held.throwForceMultiplier;
        yield return GripTo(left, 1f, 0.1f);

        ThrowArc(left, out var windup, out var release);
        yield return MoveTrack(left, windup, 0.4f);
        yield return Wait(0.3f);
        SnapshotItems();
        int throwsBefore = PhysicalInteraction.ThrowCount;
        float consumedBefore = c.data.lastConsumedItem;
        int slotsBefore = SlotsHolding(c, heldId);
        float clamp =
            (c.refs.hip != null ? c.refs.hip.Rig.linearVelocity.magnitude : 0f)
            + 0.5f * c.refs.items.maxThrowForce * multiplier;
        var from = c.Center;
        var bodyForward = c.data.lookDirection_Flat;

        // The swing, watching every frame for the thrown instance so the contact probe is on before it lands.
        Item thrown = null;
        ThrowProbe probe = null;
        float releasedAt = 0f;
        var spawnAt = Vector3.zero;
        var controllerAt = Vector3.zero;
        var firstVelocity = Vector3.zero;
        var swing = SwingRelease(left, windup, release);
        float end = Now + 2f;
        bool swinging = true;
        while (Now < end && (swinging || thrown == null))
        {
            if (swinging)
                swinging = swing.MoveNext();
            if (thrown == null && (thrown = NewItem(heldId)) != null)
            {
                releasedAt = Now;
                spawnAt = thrown.Center();
                controllerAt = rig.Hand(left).position;
                firstVelocity = thrown.rig != null ? thrown.rig.linearVelocity : Vector3.zero;
                probe = (
                    thrown.rig != null ? thrown.rig.gameObject : thrown.gameObject
                ).AddComponent<ThrowProbe>();
                probe.Thrower = c;
                probe.Since = Now;
            }
            yield return null;
        }
        if (thrown == null)
        {
            // Where it went instead: still in hand (the release was not a throw), pocketed into a slot, eaten.
            var now = HeldItem();
            Fail(
                F(
                    $"no thrown {held.name} in the world: in hand {(now != null ? now.name : "nothing")}, throws {PhysicalInteraction.ThrowCount - throwsBefore}, slots holding it {slotsBefore} -> {SlotsHolding(c, heldId)}, eaten {c.data.lastConsumedItem != consumedBefore}, last grip {PhysicalInteraction.LastGripNote}"
                )
            );
            yield break;
        }
        float launch = firstVelocity.magnitude;
        for (int i = 0; i < 5 && thrown != null; i++)
        {
            if (thrown.rig != null)
                launch = Mathf.Max(launch, thrown.rig.linearVelocity.magnitude);
            yield return null;
        }
        yield return Wait(0.25f);
        // Follows the apple to the capture frame from 1 m: aimed where it was at the call, it had moved on by the capture.
        yield return ShotFollowing(
            "vr-13-throw",
            () => thrown != null ? thrown.Center() : HandsMid(),
            1f
        );
        float still = 0f;
        end = Now + 5f;
        while (thrown != null && Now < end && still < 0.3f)
        {
            float speed = thrown.rig != null ? thrown.rig.linearVelocity.magnitude : 0f;
            still = speed < 0.2f ? still + Time.unscaledDeltaTime : 0f;
            yield return null;
        }
        if (thrown == null)
        {
            Fail($"thrown {ThrowItemName} vanished (launch {launch:0.0} m/s)");
            yield break;
        }
        var landed = thrown.Center();
        bool rested = still >= 0.3f;
        ThrowReport(
            from,
            bodyForward,
            spawnAt,
            controllerAt,
            firstVelocity,
            launch,
            clamp,
            probe,
            releasedAt,
            landed,
            rested
        );
        if (probe != null)
            Destroy(probe);
    }

    /// <summary>
    /// vr.249: a button throw (the drop button held to charge, CharacterItems.cs:299-306) with the holding hand aimed
    /// 50 degrees right of the look. While it charges, where the game shows its throw reticle (GUIManager.cs:716),
    /// the aim cue draws an arc (<see cref="ThrowAimCue"/>) that leaves along the hand; the thrown item flies along
    /// the hand's aim, not the head's look (CharacterItems.cs:414; tester: "the throw goes where your head looks").
    /// </summary>
    IEnumerator ButtonThrowAimStep()
    {
        Item item = null;
        foreach (var it in SandboxActions.Items)
        {
            if (it != null && it.name == ThrowItemName)
                item = it;
        }
        if (item == null)
        {
            Fail($"no '{ThrowItemName}' item to throw");
            yield break;
        }
        yield return GiveAndHold(item);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var rig = VRRig.Instance;
        ushort heldId = HeldItem().itemID;
        bool left = LocalHold.ItemInLeftHand;
        yield return GripTo(left, 1f, 0.1f);
        HeadFrame(out var head, out var forward, out var right);
        SetHand(
            left,
            head + forward * 0.3f + Vector3.down * 0.2f + right * (left ? -0.15f : 0.15f)
        );
        yield return null;
        var look = ThrowAimCue.LookDirection(c);
        var target =
            rig.Head.position
            + Quaternion.AngleAxis(50f, Vector3.up) * Flat(look) * 10f
            + Vector3.up * 2f;
        AimHand(rig, left, target);
        yield return Wait(0.3f);
        SnapshotItems();
        bool dropHand = VRInput.LeftHanded;
        Script(dropHand).Secondary = true;
        int dots = 0;
        var aim = Vector3.zero;
        var cueLaunch = Vector3.zero;
        float end = Now + 2.5f;
        while (Now < end && c.refs.items.throwChargeLevel < 0.6f)
        {
            AimHand(rig, left, target);
            if (ThrowAimCue.Dots > dots)
            {
                dots = ThrowAimCue.Dots;
                cueLaunch = ThrowAimCue.Launch;
            }
            ThrowAimCue.TryAim(out aim);
            yield return null;
        }
        float charge = c.refs.items.throwChargeLevel;
        Script(dropHand).Secondary = false;
        Item thrown = null;
        end = Now + 1.5f;
        while (Now < end && (thrown = NewItem(heldId)) == null)
            yield return null;
        var launch =
            thrown != null && thrown.rig != null ? thrown.rig.linearVelocity : Vector3.zero;
        float offAim = Vector3.Angle(Flat(launch), Flat(aim));
        float offLook = Vector3.Angle(Flat(launch), Flat(look));
        var note =
            $"charge {charge:0.00}, cue dots {dots} (launch {Vector3.Angle(Flat(cueLaunch), Flat(aim)):0} deg off the hand), thrown {thrown != null}, flight {offAim:0} deg off the hand aim and {offLook:0} deg off the look";
        if (dots == 0)
            Fail("no throw aim cue while the throw charged: " + note);
        else if (thrown == null)
            Fail("the button throw threw nothing: " + note);
        else if (offAim > 15f || offAim >= offLook)
            Fail("the button throw did not follow the hand: " + note);
        else
            Note(note);
    }

    static readonly byte[] PocketSlots = { 0, 1, 2, 250 };

    /// <summary>Hotbar slots and the overflow slot (<c>Player.GetItemSlot</c>, Player.cs:250-263) holding
    /// <paramref name="id"/>.</summary>
    static int SlotsHolding(Character c, ushort id)
    {
        int n = 0;
        foreach (byte i in PocketSlots)
        {
            var slot = c.player != null ? c.player.GetItemSlot(i) : null;
            if (slot != null && !slot.IsEmpty() && slot.prefab != null && slot.prefab.itemID == id)
                n++;
        }
        return n;
    }

    /// <summary>The vr.13 note and verdict.</summary>
    void ThrowReport(
        Vector3 from,
        Vector3 bodyForward,
        Vector3 spawnAt,
        Vector3 controllerAt,
        Vector3 velocity,
        float launch,
        float clamp,
        ThrowProbe probe,
        float releasedAt,
        Vector3 landed,
        bool rested
    )
    {
        float g = Physics.gravity.magnitude;
        var level = new Vector3(velocity.x, 0f, velocity.z);
        float pitch =
            velocity.sqrMagnitude > 1e-6f
                ? Mathf.Asin(velocity.y / velocity.magnitude) * Mathf.Rad2Deg
                : 0f;
        float heading = Vector3.SignedAngle(bodyForward, level, Vector3.up);
        float height = GroundBelow(spawnAt, 20f);
        float flatRange = SelfTestChecks.FlatRange(
            level.magnitude,
            velocity.y,
            Mathf.Max(0f, height),
            g
        );
        float distance = Vector2.Distance(
            new Vector2(from.x, from.z),
            new Vector2(landed.x, landed.z)
        );
        bool contact = probe != null && probe.Hit;
        float contactAt = contact
            ? Vector2.Distance(
                new Vector2(spawnAt.x, spawnAt.z),
                new Vector2(probe.Point.x, probe.Point.z)
            )
            : 0f;
        float slope = contact ? Vector3.Angle(probe.Normal, Vector3.up) : 0f;
        // The clamp bounds the flight, which ends at the first contact: a roll or bounce after it (run 21: an apple
        // touched down 9 m out and rolled downhill to 43 m, still moving) is the slope's, not the throw's.
        var flightEnd = contact && !probe.OwnBody ? probe.Point : landed;
        float flight = Vector2.Distance(
            new Vector2(from.x, from.z),
            new Vector2(flightEnd.x, flightEnd.z)
        );
        float range = SelfTestChecks.MaxThrowRange(clamp, from.y - flightEnd.y + 1f, g);
        var verdict = SelfTestChecks.JudgeThrow(
            distance,
            MinThrowDistance,
            pitch,
            contact && probe.OwnBody,
            contact,
            slope,
            contactAt,
            flatRange
        );
        string firstContact = contact
            ? F(
                $"first contact {probe.Collider}{(probe.OwnBody ? " (own body)" : "")} at {probe.Point}, {slope:0} deg from up, {contactAt:0.0} m out, {probe.Time - releasedAt:0.00} s after release"
            )
            : "no contact seen";
        string launchNote = F(
            $"landed {distance:0.0} m away at {landed}{(rested ? "" : " (still moving after 5 s: not its rest)")}, flew {flight:0.0} m, launch {launch:0.0} m/s (clamp {clamp:0.0}), max range {range:0.0} m"
        );
        string releaseNote = F(
            $"release {velocity} m/s, pitch {pitch:0} deg, heading {heading:0} deg off the body forward, hand {PhysicalInteraction.LastThrowHand} + hip {PhysicalInteraction.LastThrowBody}"
        );
        string spawnNote = F(
            $"appeared at {spawnAt}, {Vector3.Distance(spawnAt, controllerAt):0.00} m from the controller, {height:0.00} m over the ground, flat range {flatRange:0.0} m"
        );
        var note =
            $"{ThrowItemName}: {launchNote}; {releaseNote}; {spawnNote}; {firstContact}; {throwFacing}; {ScaleNote()}";
        switch (verdict)
        {
            case ThrowVerdict.Ok:
                if (launch > clamp * 1.1f + 0.5f || flight > range + 1f)
                    Fail("throw beyond the vanilla clamp: " + note);
                else
                    stepNote = note;
                break;
            case ThrowVerdict.OwnBody:
                Fail("throw too short, hit the player's own arm or body: " + note);
                break;
            case ThrowVerdict.AimedDown:
                Fail("throw too short, aimed down: " + note);
                break;
            case ThrowVerdict.HitOnTheWay:
                Fail("throw too short, hit something on the way: " + note);
                break;
            default:
                Fail("throw too short on flat ground: " + note);
                break;
        }
    }

    /// <summary>vr.170: food held on the trigger until its cast is under way (Item.progress above 0, Item.cs:346), then
    /// swung and let go like vr.13. The game ignores a throw mid-cast (CharacterItems.DoDropping,
    /// CharacterItems.cs:254-258), so the release gets the TooSoon buzz (no ring, no tint), the item stays in the hand and no
    /// throw is counted. The trigger lets go after, so the cast stops unfinished.</summary>
    IEnumerator ThrowMidCastStep(Item prefab)
    {
        if (!Affordance.Enabled)
        {
            stepSkip = "ui.affordance not installed";
            yield break;
        }
        yield return GiveAndHold(prefab);
        if (!stepOk)
            yield break;
        var c = Character.localCharacter;
        var item = HeldItem();
        bool left = LocalHold.ItemInLeftHand;
        float useTime = GameTiming.UseSeconds(item);
        if (useTime < MinCancelSeconds)
        {
            stepSkip = $"{item.name}'s cast ({useTime:0.00} s) is too short to throw part way";
            yield break;
        }
        yield return GripTo(left, 1f, 0.1f);
        ThrowArc(left, out var windup, out var release);
        yield return MoveTrack(left, windup, 0.4f);
        Script(left).TriggerTouch = true;
        Script(left).Trigger = 1f;
        float end = Now + GameTiming.Budget(useTime * 0.3f, 2f);
        while (Now < end && item != null && item.castProgress < 0.15f)
            yield return null;
        float progress = item != null ? item.progress : 0f;
        if (progress <= 0f)
        {
            Script(left).Trigger = 0f;
            Fail($"the trigger started no cast on {prefab.name}");
            yield break;
        }
        int throwsBefore = PhysicalInteraction.ThrowCount;
        float consumedBefore = c.data.lastConsumedItem;
        Affordance.ResetGate();
        LookAtHand(left);
        float mark = CueMark();
        yield return SwingRelease(left, windup, release);
        yield return ExpectBuzz(left, DenyReason.TooSoon, mark);
        var cue = cueNote;
        Script(left).Trigger = 0f;
        Script(left).TriggerTouch = false;
        yield return Wait(0.3f);
        bool kept = item != null && ReferenceEquals(c.data.currentItem, item);
        int throws = PhysicalInteraction.ThrowCount - throwsBefore;
        var note =
            $"{prefab.name}: cast {progress:0.00} at the release, still held {kept}, throws {throws}, eaten {c.data.lastConsumedItem != consumedBefore}";
        if (!stepOk)
            yield break;
        if (!kept)
            Fail("left the hand on a mid-cast throw: " + note);
        else if (throws != 0)
            Fail("counted a throw the game ignored: " + note);
        else
            Note($"{note}; {cue}");
    }

    /// <summary>Records a thrown item's first contact (point, normal, collider, time) and whether it was the
    /// thrower's own body.</summary>
    internal sealed class ThrowProbe : MonoBehaviour
    {
        public Character Thrower;
        public float Since;
        public bool Hit;
        public bool OwnBody;
        public Vector3 Point;
        public Vector3 Normal;
        public string Collider;
        public float Time;

        void OnCollisionEnter(Collision collision)
        {
            if (Hit)
                return;
            Hit = true;
            Time = Now;
            var contact = collision.GetContact(0);
            Point = contact.point;
            Normal = contact.normal;
            Collider = collision.collider.name;
            OwnBody =
                Thrower != null && collision.collider.GetComponentInParent<Character>() == Thrower;
        }
    }
}
